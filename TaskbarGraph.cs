using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PingoMeter
{
    /// <summary>
    /// Draws a live ping graph inside the Windows taskbar, just left of the
    /// notification area (clock and tray icons). Works on Windows 10 and 11;
    /// on Windows 11 it is best effort because the taskbar layout differs.
    /// Horizontal taskbars only.
    /// </summary>
    internal sealed class TaskbarGraph : Form
    {
        const int GraphWidthPx = 64;   // width at 96 DPI
        const int GapPx = 4;           // gap between graph and tray area
        const int CheckMs = 2000;      // how often placement is re-checked

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);
        [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr hWnd, int x, int y, int w, int h, bool repaint);
        [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        struct Sample { public long Value; public Color Color; }

        readonly List<Sample> samples = new List<Sample>();
        readonly Timer timer;

        IntPtr taskbar = IntPtr.Zero;
        IntPtr rebar = IntPtr.Zero;     // taskbar child we shrink to make room
        bool rebarSaved;
        RECT rebarOriginal;             // taskbar-client coords, restored on exit

        public TaskbarGraph()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopLevel = false;
            BackColor = Color.Black;
            DoubleBuffered = true;

            IntPtr created = Handle;    // create the native window up front
            timer = new Timer { Interval = CheckMs };
            timer.Tick += delegate { Place(); };
        }

        public void Start()
        {
            Place();
            timer.Start();
        }

        public void Stop()
        {
            timer.Stop();
            RestoreRebar();
            if (IsHandleCreated) SetParent(Handle, IntPtr.Zero);
            Hide();
        }

        /// <summary>Called from the ping thread. Value below 0 means no reply.</summary>
        public void AddSample(long value, Color color)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(delegate { AddSample(value, color); }));
                return;
            }

            samples.Add(new Sample { Value = value, Color = color });
            int keep = Math.Max(1, ClientSize.Width);
            while (samples.Count > keep) samples.RemoveAt(0);
            Invalidate();
        }

        /// <summary>Finds the taskbar, attaches this window next to the tray and makes room.</summary>
        bool Place()
        {
            IntPtr tb = FindWindow("Shell_TrayWnd", null);
            if (tb == IntPtr.Zero) return false;

            IntPtr tray = FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray == IntPtr.Zero) return false;

            IntPtr rb = FindWindowEx(tb, IntPtr.Zero, "ReBarWindow32", null);

            RECT tbScreen;
            GetWindowRect(tb, out tbScreen);
            int tbW = tbScreen.Right - tbScreen.Left;
            int tbH = tbScreen.Bottom - tbScreen.Top;
            if (tbW < tbH) return false;    // vertical taskbar: not supported

            // Anchor on the hidden-icons arrow (a Button inside the tray);
            // fall back to the left edge of the tray if it is not found.
            IntPtr chevron = FindWindowEx(tray, IntPtr.Zero, "Button", null);
            IntPtr anchor = chevron != IntPtr.Zero ? chevron : tray;

            RECT anchorScreen;
            GetWindowRect(anchor, out anchorScreen);
            POINT anchorPt = new POINT { X = anchorScreen.Left, Y = anchorScreen.Top };
            ScreenToClient(tb, ref anchorPt);

            int width = Scale(GraphWidthPx);
            int x = anchorPt.X - width - Scale(GapPx);
            if (x <= 0) return false;

            if (rb != IntPtr.Zero)
            {
                if (rebar != rb) { rebarSaved = false; rebar = rb; }

                RECT rbScreen;
                GetWindowRect(rb, out rbScreen);
                POINT rbPt = new POINT { X = rbScreen.Left, Y = rbScreen.Top };
                ScreenToClient(tb, ref rbPt);
                int rbW = rbScreen.Right - rbScreen.Left;
                int rbH = rbScreen.Bottom - rbScreen.Top;

                if (!rebarSaved)
                {
                    rebarOriginal = new RECT
                    {
                        Left = rbPt.X, Top = rbPt.Y,
                        Right = rbPt.X + rbW, Bottom = rbPt.Y + rbH
                    };
                    rebarSaved = true;
                }

                int newW = x - rbPt.X;
                if (newW > 0) MoveWindow(rb, rbPt.X, rbPt.Y, newW, rbH, true);
            }

            if (GetParent(Handle) != tb) SetParent(Handle, tb);
            MoveWindow(Handle, x, 0, width, tbH, true);
            taskbar = tb;

            if (!Visible) Show();
            Invalidate();
            return true;
        }

        void RestoreRebar()
        {
            if (rebarSaved && IsWindow(rebar))
            {
                MoveWindow(rebar, rebarOriginal.Left, rebarOriginal.Top,
                           rebarOriginal.Right - rebarOriginal.Left,
                           rebarOriginal.Bottom - rebarOriginal.Top, true);
            }
            rebarSaved = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Config.BgColor.Color);

            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int n = samples.Count;

            // Newest sample on the right edge, one pixel per sample.
            for (int i = 0; i < n; i++)
            {
                int x = w - 1 - i;
                if (x < 0) break;

                Sample s = samples[n - 1 - i];
                if (s.Value < 0) continue;      // no reply: leave a gap

                long clamped = Math.Min(s.Value, Config.MaxPing);
                int bar = (int)Math.Round(clamped * (double)(h - 2) / Config.MaxPing) + 1;

                using (SolidBrush brush = new SolidBrush(s.Color))
                {
                    g.FillRectangle(brush, x, h - 1 - bar, 1, bar);
                }
            }

            g.DrawRectangle(Pens.Black, 0, 0, w - 1, h - 1);
        }

        int Scale(int px)
        {
            using (Graphics g = CreateGraphics())
            {
                return (int)Math.Round(px * g.DpiX / 96.0);
            }
        }
    }
}
