using System;
using System.Diagnostics;
using System.IO;

namespace PingoMeter
{
    /// <summary> Writes log.txt next to PingoMeter.exe. </summary>
    internal static class Log
    {
        public static readonly string FilePath =
            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");

        static readonly object sync = new object();

        public static void Info(string message)
        {
            Write("INFO ", message);
        }

        public static void Error(string message)
        {
            Write("ERROR", message);
        }

        public static void Error(Exception ex, string context)
        {
            Write("ERROR", context + ": " + ex);
        }

        static void Write(string level, string message)
        {
            try
            {
                lock (sync)
                {
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message + Environment.NewLine);
                }
            }
            catch
            {
                // Logging must never crash the app.
            }
        }

        /// <summary> Opens the log in Notepad, creating it if it does not exist yet. </summary>
        public static void Open()
        {
            try
            {
                if (!File.Exists(FilePath))
                    File.WriteAllText(FilePath, "");

                Process.Start("notepad.exe", "\"" + FilePath + "\"");
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show("Could not open the log: " + ex.Message, "PingoMeter");
            }
        }
    }
}
