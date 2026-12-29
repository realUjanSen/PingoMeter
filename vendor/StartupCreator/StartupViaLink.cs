using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;


namespace PingoMeter.vendor.StartupCreator
{
    public class StartupViaLink : StartupCreator
    {
        private string icoPath;
        private string startUpFolderPath;

        public StartupViaLink(string icoPath)
        {
            this.icoPath = icoPath;

            startUpFolderPath =
              Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        }

        public bool IsInStartup()
        {
            var fi = getExistingLink();
            return (fi != null);
        }

        public bool RemoveFromStartup()
        {
            var fi = getExistingLink();
            if (fi != null)
            {
                System.IO.File.Delete(fi.FullName);
                return true;
            }

            return false;
        }

        public bool RunOnStartup()
        {
            try
            {
                // Late-bound COM: no interop assembly is needed at runtime.
                dynamic wshShell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic shortcut = wshShell.CreateShortcut(getLinkPath());

                shortcut.TargetPath = Application.ExecutablePath;
                shortcut.WorkingDirectory = Application.StartupPath;
                //shortcut.Description = "Launch My Application";
                shortcut.IconLocation = this.icoPath;
                shortcut.Save();
                return true;
            }
            catch { }

            return false;
        }

        private string getLinkPath()
        {
            return startUpFolderPath + "\\" +
                    Application.ProductName + ".lnk";
        }

        public string GetShortcutTargetFile(string shortcutFilename)
        {
            string pathOnly = Path.GetDirectoryName(shortcutFilename);
            string filenameOnly = Path.GetFileName(shortcutFilename);

            // Late-bound COM: no interop assembly is needed at runtime.
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic folder = shell.NameSpace(pathOnly);
            dynamic folderItem = folder.ParseName(filenameOnly);
            if (folderItem != null)
            {
                dynamic link = folderItem.GetLink;
                return (string)link.Path;
            }

            return String.Empty; // Not found
        }

        private FileInfo getExistingLink()
        {
            var targetExeName = Application.ExecutablePath;

            DirectoryInfo di = new DirectoryInfo(startUpFolderPath);
            FileInfo[] files = di.GetFiles("*.lnk");

            foreach (FileInfo fi in files)
            {
                string shortcutTargetFile = GetShortcutTargetFile(fi.FullName);

                if (shortcutTargetFile.EndsWith(targetExeName,
                      StringComparison.InvariantCultureIgnoreCase))
                {
                    return fi;
                }
            }
            return null;
        }
    }
}
