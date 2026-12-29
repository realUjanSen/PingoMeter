using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PingoMeter
{
    /// <summary>
    /// Marks PingoMeter's tray icon as "always shown" so it stays in the main
    /// notification area instead of the hidden-icons (^) overflow.
    /// Windows stores this per program under HKCU\Control Panel\NotifyIconSettings.
    /// </summary>
    internal static class TrayPromotion
    {
        const string SettingsKey = @"Control Panel\NotifyIconSettings";

        public static void Promote()
        {
            try
            {
                string exe = Application.ExecutablePath;

                using (RegistryKey root = Registry.CurrentUser.OpenSubKey(SettingsKey, true))
                {
                    if (root == null)
                    {
                        Log.Info("Tray: NotifyIconSettings not found");
                        return;
                    }

                    int found = 0;
                    foreach (string name in root.GetSubKeyNames())
                    {
                        using (RegistryKey entry = root.OpenSubKey(name, true))
                        {
                            if (entry == null)
                                continue;

                            object path = entry.GetValue("ExecutablePath");
                            if (path is string && string.Equals((string)path, exe, StringComparison.OrdinalIgnoreCase))
                            {
                                entry.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                                found++;
                            }
                        }
                    }

                    Log.Info("Tray: promoted " + found.ToString() + " icon(s)");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "tray promotion");
            }
        }
    }
}
