using System;
using System.IO;
using System.Windows.Forms;

namespace AutoSetuper
{
    public class CmdArgs
    {
        public readonly string[] All;
        public CmdArgs(string[] a) { All = a ?? new string[0]; }

        public bool Has(string flag)
        {
            foreach (string x in All)
                if (string.Equals(x, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public string Next(string flag)
        {
            for (int i = 0; i < All.Length - 1; i++)
                if (string.Equals(All[i], flag, StringComparison.OrdinalIgnoreCase)) return All[i + 1];
            return null;
        }

        public string Prefixed(string prefix)
        {
            foreach (string x in All)
                if (x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return x.Substring(prefix.Length);
            return null;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] argv)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var a = new CmdArgs(argv);
            try
            {
                if (a.Has("/selftest")) return SelfTest.Run();

                string self = Application.ExecutablePath;

                string unKey = a.Next("/uninstall");
                if (unKey == null && string.Equals(Path.GetFileName(self), Installer.UninstallerName, StringComparison.OrdinalIgnoreCase))
                    unKey = Installer.FindKeyByDir(Path.GetDirectoryName(self));
                if (unKey != null) return Installer.RunUninstall(unKey, a);

                PackageInfo pkg = PackageReader.Read(self);
                if (pkg == null)
                {
                    foreach (string arg in a.All)
                    {
                        if (arg.EndsWith(".asetup", StringComparison.OrdinalIgnoreCase) && File.Exists(arg))
                        {
                            pkg = PackageReader.Read(arg);
                            if (pkg == null) throw new InvalidDataException("Файл повреждён или не является пакетом Auto-setuper.");
                            break;
                        }
                    }
                }

                if (pkg != null) return RunInstaller(pkg, a);

                Application.Run(new MainForm());
                return 0;
            }
            catch (Exception ex)
            {
                Installer.Log(ex.ToString());
                if (!a.Has("/silent"))
                    MessageBox.Show(ex.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int RunInstaller(PackageInfo pkg, CmdArgs a)
        {
            string dirArg = a.Prefixed("/dir=");
            string dir = dirArg ?? Installer.DefaultDir(pkg.Meta);
            bool desk = !a.Has("/nodesktop");
            bool start = !a.Has("/nostartmenu");
            bool verify = !a.Has("/noverify");

            if (a.Has("/silent"))
            {
                try
                {
                    Installer.Install(pkg, new InstallOptions { Dir = dir, Desktop = desk, StartMenu = start, Verify = verify }, null, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    Installer.Log("Ошибка установки: " + ex);
                    return 1;
                }
            }

            bool auto = pkg.Meta.AutoInstall && !a.Has("/manual");
            Application.Run(new InstallerForm(pkg, auto, dir, desk, start, verify));
            return 0;
        }
    }
}
