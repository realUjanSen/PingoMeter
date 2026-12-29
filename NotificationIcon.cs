using PingoMeter.vendor;
using PingoMeter.vendor.StartupCreator;

using System;
using System.Drawing;
using System.IO;
using System.Media;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PingoMeter
{
    internal sealed class NotificationIcon
    {
        const int BALLOON_TIP_TIME_OUT = 3000;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        extern static bool DestroyIcon(IntPtr handle);
        IntPtr hicon;

        NotifyIcon notifyIcon;
        ContextMenu notificationMenu;

        IntPtr hiconOriginal;
        Icon noneIcon;
        Bitmap drawable;
        Graphics g;
        Font font;
        Font font100;

        SoundPlayer SFXConnectionLost;
        SoundPlayer SFXTimeOut;
        SoundPlayer SFXResumed;

        enum PingHealthEnum
        {
            Good,
            Normal,
            Bad
        }

        enum AlarmEnum
        {
            None,
            ConnectionLost,
            TimeOut,
            Resumed,
            OK
        }

        AlarmEnum alarmStatus;

        const int TopRow = 1;        // top row of the graph area (row 0 is the frame)
        const int BaselineRow = 14;  // bottom row of the graph area (row 15 is the frame)
        const int OfflineAfterMisses = 3;   // misses in a row before it counts as a disconnect
        int missedInRow;
        bool offlineBox;                    // true while the seconds box is on the icon
        long shiftCount;                    // number of graph scrolls so far
        DateTime lastReply = DateTime.Now;  // time of the last answered ping
        readonly object pingLock = new object();

        StartupCreator startupManager = new StartupViaLink(EnsureStartupIcon());

        // Writes the embedded icon to %AppData%\PingoMeter so the startup shortcut has a file to point to.
        static string EnsureStartupIcon()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PingoMeter");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "op.ico");
            using (FileStream f = File.Create(path))
            {
                Properties.Resources.op.Save(f);
            }
            return path;
        }

        public NotificationIcon()
        {
            Config.Load();
            alarmStatus = AlarmEnum.None;

            notificationMenu = new ContextMenu(
                new MenuItem[]
                {
                    new MenuItem("Setting", MenuSetting),
                    new MenuItem("Exit", MenuExitClick)
                });

            notifyIcon = new NotifyIcon
            {
                ContextMenu = notificationMenu,
                Visible = true
            };

            SFXConnectionLost = new SoundPlayer();
            SFXTimeOut        = new SoundPlayer();
            SFXResumed        = new SoundPlayer();

            drawable = Properties.Resources.none;
            hiconOriginal = Properties.Resources.none.GetHicon();
            noneIcon = Icon.FromHandle(hiconOriginal);
            g = Graphics.FromImage(drawable);
            font = new Font("Consolas", 9f, FontStyle.Bold);
            font100 = new Font("Consolas", 7f, FontStyle.Bold);;
            SetIcon();
        }

        ~NotificationIcon()
        {
            DestroyIcon(hicon);
            DestroyIcon(hiconOriginal);
            g.Dispose();
        }

        public void Run()
        {
            notifyIcon.Visible = true;

            // Windows registers the icon a moment after it appears, so retry for a short while.
            ThreadPool.QueueUserWorkItem(delegate
            {
                for (int i = 0; i < 5; i++)
                {
                    Thread.Sleep(3000);
                    TrayPromotion.Promote();
                }
            });

            ThreadPool.QueueUserWorkItem(PingPool, null);
            Application.Run();
        }

        private void SetIcon()
        {
            // Update the notification icon to use our new icon,
            // and destroy the old icon so we don't leak memory.
            Icon oldIcon = notifyIcon.Icon;

            hicon = drawable.GetHicon();
            notifyIcon.Icon = Icon.FromHandle(hicon);

            if (oldIcon != null)
            {
                DestroyIcon(oldIcon.Handle);
                oldIcon.Dispose();
            }
        }

        private DateTime? offlineTimer = null;
        /// <summary>
        /// Drawing icon.
        /// </summary>
        // Ping on thread pool
        // Each sent ping owns one graph column. The column is painted when its reply
        // arrives, or stays red if the ping times out. Replies can arrive late and still fix it.

        // Scrolls the graph one pixel to make room for a new column.
        // Returns the new column's index, or -1 when no column is drawn.
        private long ScrollGraph()
        {
            if (Config.UseNumbers || offlineBox)
                return -1;

            using (Brush bg = new SolidBrush(Config.BgColor.Color))
            {
                g.FillRectangle(bg, 15, TopRow, 1, BaselineRow - TopRow + 1);
            }
            g.DrawImage(drawable, -1f, 0f);
            g.DrawRectangle(Pens.Black, 0, 0, 15, 15);
            SetIcon();

            return shiftCount++;
        }

        // Paints the column of an earlier ping, if it is still visible on the graph.
        private void PaintColumn(long index, Color color, int rows)
        {
            if (index < 0 || offlineBox || Config.UseNumbers)
                return;

            long x = 15 - (shiftCount - index);   // 14 = most recent column
            if (x < 1 || x > 14)
                return;

            int height = BaselineRow - TopRow + 1;
            if (rows < 1) rows = 1;
            if (rows > height) rows = height;

            using (Brush bg = new SolidBrush(Config.BgColor.Color))
            using (Brush fg = new SolidBrush(color))
            {
                g.FillRectangle(bg, (int)x, TopRow, 1, height);                 // clear the column
                g.FillRectangle(fg, (int)x, BaselineRow - rows + 1, 1, rows);   // the bar, from the baseline up
            }
            SetIcon();
        }

        // Red box with the number of seconds since the last answered ping.
        private void DrawOfflineBox()
        {
            long elapsed = (long)(DateTime.Now - lastReply).TotalSeconds;
            var useFont = font;
            if (elapsed > 100) useFont = font100;
            if (elapsed > 999) elapsed = 999;

            g.FillRectangle(Brushes.Red, 0, 0, 16, 16);
            g.DrawString(elapsed.ToString(), useFont, Brushes.Black, -1, 1);
            SetIcon();
        }

        private PingHealthEnum GetHealth(long ms)
        {
            if (ms < Config.MaxPing / 3) return PingHealthEnum.Good;
            if (ms < Config.MaxPing / 2) return PingHealthEnum.Normal;
            return PingHealthEnum.Bad;
        }

        private Pen GetLinePen(PingHealthEnum health)
        {
            switch (health)
            {
                case PingHealthEnum.Good: return Config.GoodColor;
                case PingHealthEnum.Normal: return Config.NormalColor;
                default: return Config.BadColor;
            }
        }

        private void DrawNumber(long ms, PingHealthEnum health)
        {
            Brush bgBrush;
            Brush fontBrush;
            switch (health)
            {
                case PingHealthEnum.Good:
                    bgBrush = Brushes.Green;
                    fontBrush = Brushes.White;
                    break;
                case PingHealthEnum.Normal:
                    bgBrush = Brushes.Orange;
                    fontBrush = Brushes.Black;
                    break;
                default:
                    bgBrush = Brushes.Red;
                    fontBrush = Brushes.Black;
                    break;
            }

            long shown = Math.Min(ms, 99);
            g.FillRectangle(bgBrush, 0, 0, 16, 16);
            g.DrawString(shown.ToString(), font, fontBrush, -1, 1);
            SetIcon();
        }

        private async void SendPing()
        {
            long index;
            lock (pingLock)
            {
                index = ScrollGraph();
            }

            Ping p = new Ping();
            try
            {
                byte[] buffer = new byte[4];
                PingReply reply = await p.SendPingAsync(Config.TheIPAddress, 5000, buffer);

                if (reply.Status == IPStatus.Success)
                    HandleSuccess(index, reply.RoundtripTime);
                else
                    HandleMiss(index, reply.Status == IPStatus.TimedOut ? "Time out" : GetIPStatusName(reply.Status));
            }
            catch (PingException)
            {
                HandleMiss(index, "Connection lost");
            }
            catch (Exception ex)
            {
                lock (pingLock)
                {
                    Log.Error(ex, "ping");
                    notifyIcon.Text = "Status: Error.";
                    notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Error: " + ex.Message, ToolTipIcon.Error);
                    alarmStatus = AlarmEnum.None;
                }
            }
            finally
            {
                p.Dispose();
            }
        }

        private void HandleSuccess(long index, long ms)
        {
            lock (pingLock)
            {
                bool wasBox = offlineBox;

                missedInRow = 0;
                offlineBox = false;
                lastReply = DateTime.Now;
                Log.Info("Reply " + ms.ToString() + " ms");

                notifyIcon.Text = $"Ping [{Config.GetIPName}]: {ms.ToString()} ms";
                PingHealthEnum health = GetHealth(ms);

                if (Config.UseNumbers)
                {
                    DrawNumber(ms, health);
                }
                else
                {
                    if (wasBox)
                    {
                        // Drop the offline box before the graph resumes.
                        g.Clear(Config.BgColor.Color);
                        SetIcon();
                    }

                    long clamped = Math.Min(ms, Config.MaxPing);
                    // Whole rows: 1 row at 0 ms, the full graph height at MaxPing.
                    int rows = (int)Math.Round(clamped * (double)(BaselineRow - TopRow) / Config.MaxPing) + 1;
                    PaintColumn(index, GetLinePen(health).Color, rows);
                }

                if (alarmStatus != AlarmEnum.None && alarmStatus != AlarmEnum.OK)
                {
                    PlaySound(SFXResumed, Config.SFXResumed);

                    if (Config.AlarmResumed)
                        notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Ping resumed", ToolTipIcon.Info);
                }

                alarmStatus = AlarmEnum.OK;
            }
        }

        private void HandleMiss(long index, string statusName)
        {
            lock (pingLock)
            {
                missedInRow++;
                Log.Info("No reply: " + statusName + " (misses in a row: " + missedInRow.ToString() + ")");

                // A single unanswered ping is just a red column. It may still be answered later.
                PaintColumn(index, Color.Red, BaselineRow - TopRow + 1);

                if (missedInRow == OfflineAfterMisses - 1)
                {
                    // Two misses in a row: time out warning, as before.
                    notifyIcon.Text = "Status: Time out?";

                    if (alarmStatus == AlarmEnum.OK)
                    {
                        if (Config.AlarmTimeOut)
                            notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Ping time out", ToolTipIcon.Warning);

                        PlaySound(SFXTimeOut, Config.SFXTimeOut);
                    }

                    alarmStatus = AlarmEnum.TimeOut;
                }
                else if (missedInRow >= OfflineAfterMisses)
                {
                    // Several misses in a row: a real disconnect, not noise.
                    if (Config.OfflineCounter)
                    {
                        offlineBox = true;
                        DrawOfflineBox();
                    }
                    else if (Config.UseNumbers)
                    {
                        notifyIcon.Icon = noneIcon;
                    }

                    if (alarmStatus != AlarmEnum.ConnectionLost)
                        HandleConnectionLost(statusName);
                }
            }
        }

        private void PingPool(object _)
        {
            Thread.Sleep(999);

            // Fire-and-forget: send a ping every Config.Delay ms, whether or not
            // earlier pings have come back. Each reply is handled when it arrives.
            // Config.Delay is read on every pass, so Settings changes apply at once.
            for (; ; )
            {
                SendPing();
                Thread.Sleep(Math.Max(1, Config.Delay));
            }
        }

        private void HandleConnectionLost(string statusName)
        {
            notifyIcon.Text = "Status: " + statusName;

            if (alarmStatus != AlarmEnum.ConnectionLost)
            {
                Log.Info("Connection lost: " + statusName);
                PlaySound(SFXConnectionLost, Config.SFXConnectionLost);

                if (Config.AlarmConnectionLost)
                    notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", statusName, ToolTipIcon.Error);
            }

            alarmStatus = AlarmEnum.ConnectionLost;
        }

        private void PlaySound(SoundPlayer soundPlayer, string pathToSound)
        {
            if (!string.IsNullOrWhiteSpace(pathToSound) && pathToSound != Config.NONE_SFX)
            {
                if (soundPlayer.SoundLocation == null || soundPlayer.SoundLocation != pathToSound)
                {
                    // new sound
                    try
                    {
                        soundPlayer.SoundLocation = pathToSound;
                        soundPlayer.Load();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message + "\n\nFile: " + pathToSound, "Load sound error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }

                if (soundPlayer.IsLoadCompleted)
                    soundPlayer.Play();
            }
        }

        // Event Handlers
        private void MenuExitClick(object sender, EventArgs e)
        {
            notifyIcon.Visible = false;
            Application.Exit();
        }

        private void MenuSetting(object sender, EventArgs e)
        {
            var dlgResult = new Setting().ShowDialog();

            if (dlgResult == DialogResult.OK)
            {
                if (Utils.IsWindows8Next()) // bug in win8+ for startup
                {
                    if (Config.RunOnStartup)
                    {
                        if (!startupManager.IsInStartup())
                        {
                            if (!startupManager.RunOnStartup())
                            {
                                MessageBox.Show("Adding to autorun is failed!");
                            }
                        }
                    }
                    else
                    {
                        if (startupManager.IsInStartup())
                        {
                            if (!startupManager.RemoveFromStartup())
                            {
                                MessageBox.Show("Failed on disabling autorun!");
                            }
                        }
                    }
                }
            }
        }

        private string GetIPStatusName(IPStatus status)
        {
            switch (status)
            {
                case IPStatus.DestinationNetworkUnreachable:
                    return "Destination network unreachable";

                case IPStatus.DestinationHostUnreachable:
                    return "Destination host unreachable";

                case IPStatus.DestinationProtocolUnreachable:
                    return "Destination protocol unreachable";

                case IPStatus.DestinationPortUnreachable:
                    return "Destination port unreachable";

                //case IPStatus.DestinationProhibited:
                //    return "";

                case IPStatus.NoResources:
                    return "No resources";

                case IPStatus.BadOption:
                    return "Bad option";

                case IPStatus.HardwareError:
                    return "Hardware error";

                case IPStatus.PacketTooBig:
                    return "Packet too big";

                case IPStatus.TimedOut:
                    return "Timed out";

                case IPStatus.BadRoute:
                    return "Bad route";

                case IPStatus.TtlExpired:
                    return "TTL expired";

                case IPStatus.TtlReassemblyTimeExceeded:
                    return "TTL reassembly time exceeded";

                case IPStatus.ParameterProblem:
                    return "Parameter problem";

                case IPStatus.SourceQuench:
                    return "Source quench";

                case IPStatus.BadDestination:
                    return "Bad destination";

                case IPStatus.DestinationUnreachable:
                    return "Destination unreachable";

                case IPStatus.TimeExceeded:
                    return "Time exceeded";

                case IPStatus.BadHeader:
                    return "Bad header";

                case IPStatus.UnrecognizedNextHeader:
                    return "Unrecognized next header";

                case IPStatus.IcmpError:
                    return "ICMP error";

                case IPStatus.DestinationScopeMismatch:
                    return "Destination scope mismatch";

                default:
                    return status.ToString();
            }
        }

    }
}
