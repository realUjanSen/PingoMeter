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

        bool timeOutAgain;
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
        /// <param name="value"> Current ping. If the value is less that 0 - no ping. </param>
        // Scrolls the graph one pixel and draws a new column at the right edge.
        private void PushGraphColumn(Pen color, float top)
        {
            g.DrawLine(Config.BgColor, 15, 15, 15, 1);
            g.DrawLine(color, 15, 15, 15, top);
            g.DrawImage(drawable, -1f, 0f);
            g.DrawRectangle(Pens.Black, 0, 0, 15, 15);
            SetIcon();
        }

        private void DrawGraph(long value)
        {
            if (value < 0)
            {
                if (!Config.UseNumbers)
                {
                    // Graph mode: an unanswered ping is a full-height red column.
                    PushGraphColumn(Pens.Red, 1f);
                }
                else if (!Config.OfflineCounter)
                {
                    notifyIcon.Icon = noneIcon;
                }
                else
                {

                    // Show offline seconds on icon
                    long offlineElapsed = 0;
                    if (!offlineTimer.HasValue)
                    {
                        offlineTimer = DateTime.Now;
                    }
                    else
                    {
                        offlineElapsed = (long)(DateTime.Now - offlineTimer).Value.TotalSeconds;
                    }

                    var useFont = font;
                    if (offlineElapsed > 100) useFont = font100;
                    if (offlineElapsed > 999) offlineElapsed = 999;

                    g.FillRectangle(Brushes.Red, 0, 0, 16, 16);
                    g.DrawString(offlineElapsed.ToString(), useFont, Brushes.Black, -1, 1);
                    SetIcon();
                }
            }
            else
            {
                notifyIcon.Text = $"Ping [{Config.GetIPName}]: {value.ToString()} ms";

                offlineTimer = null;
                var pingHealth = PingHealthEnum.Bad;

                if (value < Config.MaxPing / 3)
                {
                    pingHealth = PingHealthEnum.Good;
                }
                else if (value < Config.MaxPing / 2)
                {
                    pingHealth = PingHealthEnum.Normal;
                }

                if (Config.UseNumbers)
                {
                    Brush bgBrush = null;
                    Brush fontBrush = null;

                    /*
                    if(value>99)
                    {
                        bgBrush = Brushes.Red;
                        fontBrush = Brushes.Black;
                    }
                    else if(value >= 50)
                    {
                        bgBrush = Brushes.Orange;
                        fontBrush = Brushes.Black;
                    }
                    else
                    {
                        bgBrush = Brushes.Green;
                        fontBrush = Brushes.White;
                    }
                     */

                    switch (pingHealth)
                    {
                        case PingHealthEnum.Good:
                            bgBrush = Brushes.Green;
                            fontBrush = Brushes.White;
                            break;

                        case PingHealthEnum.Normal:
                            bgBrush = Brushes.Orange;
                            fontBrush = Brushes.Black;
                            break;

                        case PingHealthEnum.Bad:
                            bgBrush = Brushes.Red;
                            fontBrush = Brushes.Black;
                            break;
                    }

                    if (value > 99)
                        value = 99;

                    g.FillRectangle(bgBrush, 0, 0, 16, 16);
                    g.DrawString(value.ToString(), font, fontBrush, -1, 1);
                    SetIcon();
                }
                else
                {
                    Pen lineColor = null;

                    switch (pingHealth)
                    {
                        case PingHealthEnum.Good:
                            lineColor = Config.GoodColor;
                            break;

                        case PingHealthEnum.Normal:
                            lineColor = Config.NormalColor;
                            break;

                        case PingHealthEnum.Bad:
                            lineColor = Config.BadColor;
                            break;
                    }

                    // from 1 to 15
                    value = Math.Min(value, Config.MaxPing);
                    float newValue = value * 14f / Config.MaxPing + 1f;

                    g.DrawLine(Config.BgColor, 15, 15, 15, 1);

                    g.DrawLine(lineColor, 15, 15, 15, 15 - newValue);
                    g.DrawImage(drawable, -1f, 0f);
                    g.DrawRectangle(Pens.Black, 0, 0, 15, 15);
                    SetIcon();
                }
            }
        }

        // Ping on thread pool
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

        private async void SendPing()
        {
            Ping p = new Ping();
            try
            {
                byte[] buffer = new byte[4];
                PingReply reply = await p.SendPingAsync(Config.TheIPAddress, 5000, buffer);
                HandleReply(reply.Status, reply.RoundtripTime);
            }
            catch (PingException)
            {
                lock (pingLock)
                {
                    DrawGraph(-1L);
                    HandleConnectionLost("Connection lost");
                }
            }
            catch (Exception ex)
            {
                lock (pingLock)
                {
                    DrawGraph(-1L);
                    notifyIcon.Text = "Status: Error.";
                    Log.Error(ex, "ping");
                    notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Error: " + ex.Message, ToolTipIcon.Error);
                    alarmStatus = AlarmEnum.None;
                }
            }
            finally
            {
                p.Dispose();
            }
        }

        private void HandleReply(IPStatus status, long roundtrip)
        {
            lock (pingLock)
            {
                switch (status)
                {
                    case IPStatus.TimedOut:
                        DrawGraph(-1L);

                        if (timeOutAgain)
                        {
                            notifyIcon.Text = "Status: Time out";
                            if (alarmStatus == AlarmEnum.OK)
                            {
                                if (Config.AlarmTimeOut)
                                    notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Ping time out", ToolTipIcon.Warning);

                                PlaySound(SFXTimeOut, Config.SFXTimeOut);
                            }

                            Log.Info("Ping timed out");
                            alarmStatus = AlarmEnum.TimeOut;
                        }
                        else
                        {
                            notifyIcon.Text = "Status: Time out?";
                            timeOutAgain = true;
                        }
                        break;

                    case IPStatus.Success:
                        DrawGraph(roundtrip);

                        if (alarmStatus != AlarmEnum.None && alarmStatus != AlarmEnum.OK)
                        {
                            PlaySound(SFXResumed, Config.SFXResumed);

                            if (Config.AlarmResumed)
                                notifyIcon.ShowBalloonTip(BALLOON_TIP_TIME_OUT, "PingoMeter", "Ping resumed", ToolTipIcon.Info);
                        }

                        alarmStatus = AlarmEnum.OK;
                        timeOutAgain = false;
                        break;

                    default:
                        DrawGraph(-1L);
                        HandleConnectionLost(GetIPStatusName(status));
                        break;
                }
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
