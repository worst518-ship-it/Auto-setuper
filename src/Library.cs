using System;
using System.Collections.Generic;
using System.IO;

namespace AutoSetuper
{
    /// <summary>Библиотека билдов: папка с файлами .asetup.</summary>
    public static class Library
    {
        public static string AppDataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Auto-setuper");
            }
        }

        private static string SettingsFile { get { return Path.Combine(AppDataDir, "settings.ini"); } }

        public static string Dir
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsFile))
                        foreach (string line in File.ReadAllLines(SettingsFile))
                            if (line.StartsWith("library=", StringComparison.OrdinalIgnoreCase))
                            {
                                string d = line.Substring(8).Trim();
                                if (d.Length > 0) return d;
                            }
                }
                catch (Exception) { }
                return Path.Combine(AppDataDir, "Library");
            }
        }

        public static void SetDir(string dir)
        {
            Directory.CreateDirectory(AppDataDir);
            File.WriteAllText(SettingsFile, "library=" + dir + Environment.NewLine);
        }

        public static string PathFor(PackageMeta m)
        {
            string id = (m.Id ?? "x") + "000000";
            return Path.Combine(Dir, Installer.SafeName(m.Name) + " - " + Installer.SafeName(m.Build) + " - " + id.Substring(0, 6) + ".asetup");
        }

        public static List<PackageInfo> List()
        {
            var res = new List<PackageInfo>();
            string d = Dir;
            if (!Directory.Exists(d)) return res;
            foreach (string f in Directory.GetFiles(d, "*.asetup"))
            {
                PackageInfo p = PackageReader.Read(f);
                if (p != null) res.Add(p);
            }
            res.Sort((a, b) =>
            {
                int c = string.Compare(a.Meta.Name, b.Meta.Name, StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return c;
                return b.Meta.CreatedLocal().CompareTo(a.Meta.CreatedLocal());
            });
            return res;
        }

        /// <summary>Копирует чужой .asetup в библиотеку. Возвращает путь копии.</summary>
        public static string Import(string file)
        {
            PackageInfo p = PackageReader.Read(file);
            if (p == null || p.IsSetupExe) throw new InvalidDataException("Это не файл .asetup.");
            Directory.CreateDirectory(Dir);
            string dest = PathFor(p.Meta);
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) return dest;
            string baseName = Path.GetFileNameWithoutExtension(dest);
            int n = 2;
            while (File.Exists(dest))
                dest = Path.Combine(Dir, baseName + " (" + (n++) + ").asetup");
            File.Copy(file, dest);
            return dest;
        }

        public static string FormatSize(long bytes)
        {
            string[] u = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.#") + " " + u[i];
        }
    }
}
