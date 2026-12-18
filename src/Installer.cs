using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AutoSetuper
{
    public class InstallOptions
    {
        public string Dir;
        public bool Desktop = true;
        public bool StartMenu = true;
        public bool Verify = true;
    }

    public class InstalledGame
    {
        public string Key;
        public string Name;
        public string Build;
        public string Dir;
    }

    public static class Installer
    {
        public const string RegPrefix = "AutoSetuper_";
        public const string UninstallerName = "AutoSetuper-Uninstall.exe";
        private const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        public static string SafeName(string s)
        {
            if (s == null) s = "";
            var sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in s)
                sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            string r = sb.ToString().Trim().TrimEnd('.', ' ');
            if (r.Length > 60) r = r.Substring(0, 60).TrimEnd('.', ' ');
            if (r.Length == 0) r = "Game";
            return r;
        }

        public static string DefaultDir(PackageMeta m)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "Programs", SafeName(m.Name));
        }

        public static string KeyName(PackageMeta m)
        {
            return RegPrefix + SafeName(m.Name);
        }

        public static void Log(string text)
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "Auto-setuper.log"),
                    DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ установка

        public static void Install(PackageInfo pkg, InstallOptions o, Action<int, string> progress, Func<bool> cancelled)
        {
            if (progress == null) progress = delegate { };
            if (cancelled == null) cancelled = () => false;

            string root = Path.GetFullPath(o.Dir).TrimEnd('\\');
            string prefix = root + "\\";
            if (root.Length <= 3) throw new InvalidOperationException("Выберите папку, а не корень диска.");

            int baseP = 0;
            if (o.Verify)
            {
                progress(0, "Проверка целостности…");
                bool good = PackageReader.Verify(pkg, p => progress(p * 30 / 100, "Проверка целостности…"), cancelled);
                if (!good) throw new InvalidDataException("Файл повреждён: контрольная сумма не совпала. Скопируйте установщик заново.");
                baseP = 30;
            }

            Directory.CreateDirectory(root);

            long totalBytes = 0;
            using (var fs = new FileStream(pkg.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            using (var sub = new SubStream(fs, pkg.PayloadOffset, pkg.PayloadLength))
            using (var zip = new ZipArchive(sub, ZipArchiveMode.Read))
            {
                long total = 0;
                foreach (var e in zip.Entries) total += Math.Max(1, e.Length);
                long done = 0;
                int lastPct = -1;
                byte[] buf = new byte[1 << 20];

                foreach (var e in zip.Entries)
                {
                    if (cancelled()) throw new OperationCanceledException();
                    string dest = Path.GetFullPath(Path.Combine(root, e.FullName.Replace('/', '\\')));
                    if (!dest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Небезопасный путь в пакете: " + e.FullName);

                    if (e.FullName.EndsWith("/") || string.IsNullOrEmpty(e.Name))
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    progress(baseP + Math.Max(0, lastPct), "Установка: " + e.FullName);
                    using (var es = e.Open())
                    using (var outf = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20))
                    {
                        int n;
                        while ((n = es.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (cancelled()) throw new OperationCanceledException();
                            outf.Write(buf, 0, n);
                            done += n;
                            totalBytes += n;
                            int pct = (int)(done * (95 - baseP) / total);
                            if (pct != lastPct) { lastPct = pct; progress(baseP + pct, "Установка: " + e.FullName); }
                        }
                    }
                    if (e.Length == 0) done += 1;
                    try { File.SetLastWriteTime(dest, e.LastWriteTime.DateTime); } catch (Exception) { }
                }
            }

            progress(96, "Завершение…");

            string unPath = Path.Combine(root, UninstallerName);
            PackageWriter.CopyExeWithoutPackage(Application.ExecutablePath, unPath);

            string gameExe = Path.Combine(root, pkg.Meta.MainExe);
            string name = pkg.Meta.Name;
            string desktopLnk = "";
            string startDir = "";

            if (o.Desktop && File.Exists(gameExe))
            {
                desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), SafeName(name) + ".lnk");
                TryShortcut(desktopLnk, gameExe, root, gameExe, name);
            }
            if (o.StartMenu && File.Exists(gameExe))
            {
                startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), SafeName(name));
                Directory.CreateDirectory(startDir);
                TryShortcut(Path.Combine(startDir, SafeName(name) + ".lnk"), gameExe, root, gameExe, name);
                TryShortcut(Path.Combine(startDir, "Удалить " + SafeName(name) + ".lnk"), unPath, root, unPath, "Удалить " + name);
            }

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallRoot + "\\" + KeyName(pkg.Meta)))
            {
                k.SetValue("DisplayName", name);
                k.SetValue("DisplayVersion", pkg.Meta.Build);
                k.SetValue("Publisher", "Auto-setuper");
                k.SetValue("InstallLocation", root);
                k.SetValue("DisplayIcon", File.Exists(gameExe) ? gameExe : unPath);
                k.SetValue("UninstallString", "\"" + unPath + "\" /uninstall \"" + KeyName(pkg.Meta) + "\"");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, totalBytes / 1024), RegistryValueKind.DWord);
                k.SetValue("AS_Desktop", desktopLnk);
                k.SetValue("AS_StartMenuDir", startDir);
            }

            progress(100, "Готово");
        }

        private static void TryShortcut(string lnk, string target, string workDir, string icon, string desc)
        {
            try { CreateShortcut(lnk, target, workDir, icon, desc); }
            catch (Exception ex) { Log("Ярлык не создан: " + lnk + " — " + ex.Message); }
        }

        public static void CreateShortcut(string lnkPath, string target, string workDir, string icon, string description)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new InvalidOperationException("WScript.Shell недоступен");
            object sh = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { icon + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { description });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }

        public static void LaunchGame(PackageMeta meta, string dir)
        {
            string exe = Path.Combine(dir, meta.MainExe);
            if (!File.Exists(exe)) return;
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
        }

        // ------------------------------------------------------------ список и удаление

        public static List<InstalledGame> ListInstalled()
        {
            var res = new List<InstalledGame>();
            using (var root = Registry.CurrentUser.OpenSubKey(UninstallRoot))
            {
                if (root == null) return res;
                foreach (string sk in root.GetSubKeyNames())
                {
                    if (!sk.StartsWith(RegPrefix, StringComparison.Ordinal)) continue;
                    using (var k = root.OpenSubKey(sk))
                    {
                        if (k == null) continue;
                        res.Add(new InstalledGame
                        {
                            Key = sk,
                            Name = Convert.ToString(k.GetValue("DisplayName", sk)),
                            Build = Convert.ToString(k.GetValue("DisplayVersion", "")),
                            Dir = Convert.ToString(k.GetValue("InstallLocation", ""))
                        });
                    }
                }
            }
            res.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return res;
        }

        public static string FindKeyByDir(string dir)
        {
            string d = (dir ?? "").TrimEnd('\\');
            foreach (var g in ListInstalled())
                if (string.Equals(g.Dir.TrimEnd('\\'), d, StringComparison.OrdinalIgnoreCase)) return g.Key;
            return null;
        }

        public static void Uninstall(string key)
        {
            string sub = UninstallRoot + "\\" + key;
            string dir, desktop, startDir;
            using (var k = Registry.CurrentUser.OpenSubKey(sub))
            {
                if (k == null) throw new InvalidOperationException("Игра не найдена в списке установленных.");
                dir = Convert.ToString(k.GetValue("InstallLocation", ""));
                desktop = Convert.ToString(k.GetValue("AS_Desktop", ""));
                startDir = Convert.ToString(k.GetValue("AS_StartMenuDir", ""));
            }

            dir = (dir ?? "").TrimEnd('\\');
            if (dir.Length > 3 && Directory.Exists(dir))
            {
                // защита: удаляем только папку, куда мы сами ставили игру
                if (!File.Exists(Path.Combine(dir, UninstallerName)))
                    throw new InvalidOperationException("Папка не похожа на установленную Auto-setuper, удаление отменено: " + dir);

                Exception last = null;
                for (int i = 0; i < 20; i++)
                {
                    try { Directory.Delete(dir, true); last = null; break; }
                    catch (Exception ex) { last = ex; Thread.Sleep(500); }
                }
                if (last != null) throw last;
            }

            try { if (!string.IsNullOrEmpty(desktop) && File.Exists(desktop)) File.Delete(desktop); } catch (Exception) { }
            try { if (!string.IsNullOrEmpty(startDir) && Directory.Exists(startDir)) Directory.Delete(startDir, true); } catch (Exception) { }
            Registry.CurrentUser.DeleteSubKeyTree(sub, false);
        }

        /// <summary>Точка входа режима /uninstall. Если мы запущены из папки игры, перезапускаемся из TEMP.</summary>
        public static int RunUninstall(string key, CmdArgs a)
        {
            bool silent = a.Has("/silent");
            string self = Application.ExecutablePath;

            string dir = null;
            foreach (var g in ListInstalled())
                if (g.Key == key) dir = g.Dir;

            if (!a.Has("/yes") && !silent)
            {
                string nm = key.StartsWith(RegPrefix) ? key.Substring(RegPrefix.Length) : key;
                if (MessageBox.Show("Удалить «" + nm + "» с этого компьютера?", "Auto-setuper",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 0;
            }

            bool inside = dir != null && self.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            if (inside && !a.Has("/fromtemp"))
            {
                string tmp = Path.Combine(Path.GetTempPath(), "as-un-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(self, tmp, true);
                string args = "/uninstall \"" + key + "\" /yes /fromtemp" + (silent ? " /silent" : "");
                Process.Start(new ProcessStartInfo(tmp, args) { UseShellExecute = false });
                return 0;
            }

            try
            {
                Uninstall(key);
                if (!silent) MessageBox.Show("Готово, игра удалена.", "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                Log("Ошибка удаления: " + ex);
                if (!silent) MessageBox.Show("Не удалось удалить: " + ex.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            finally
            {
                if (a.Has("/fromtemp"))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + self + "\"")
                        {
                            CreateNoWindow = true,
                            UseShellExecute = false,
                            WindowStyle = ProcessWindowStyle.Hidden
                        });
                    }
                    catch (Exception) { }
                }
            }
        }
    }
}
