using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace AutoSetuper
{
    /// <summary>Источник игры: папка или ZIP.</summary>
    public class SourceScan : IDisposable
    {
        public List<SourceItem> Items = new List<SourceItem>();
        public string SuggestedName = "";
        private ZipArchive zip;

        public static SourceScan Open(string path)
        {
            var s = new SourceScan();
            try
            {
                if (Directory.Exists(path)) s.FromFolder(path);
                else if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) s.FromZip(path);
                else throw new InvalidOperationException("Выберите папку или ZIP-файл.");
            }
            catch
            {
                s.Dispose();
                throw;
            }
            return s;
        }

        private void FromFolder(string root)
        {
            root = Path.GetFullPath(root).TrimEnd('\\');
            SuggestedName = Path.GetFileName(root);
            if (string.IsNullOrEmpty(SuggestedName)) SuggestedName = "Game";
            foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var fi = new FileInfo(f);
                string full = f;
                Items.Add(new SourceItem
                {
                    Rel = f.Substring(root.Length + 1),
                    Length = fi.Length,
                    Time = fi.LastWriteTime,
                    Open = () => new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20)
                });
            }
        }

        private void FromZip(string path)
        {
            zip = ZipFile.OpenRead(path);
            SuggestedName = Path.GetFileNameWithoutExtension(path);
            var list = new List<ZipArchiveEntry>();
            foreach (var e in zip.Entries)
                if (!e.FullName.EndsWith("/") && !string.IsNullOrEmpty(e.Name)) list.Add(e);

            // Если всё лежит в одной общей папке внутри архива, убираем её.
            string prefix = null;
            bool common = list.Count > 0;
            foreach (var e in list)
            {
                int i = e.FullName.IndexOf('/');
                if (i <= 0) { common = false; break; }
                string p = e.FullName.Substring(0, i + 1);
                if (prefix == null) prefix = p;
                else if (p != prefix) { common = false; break; }
            }
            int strip = common ? prefix.Length : 0;

            foreach (var e in list)
            {
                string rel = e.FullName.Substring(strip).Replace('/', '\\');
                bool bad = false;
                foreach (string seg in rel.Split('\\'))
                    if (seg == "..") bad = true;
                if (bad || rel.Length == 0 || rel.IndexOf(':') >= 0) continue;
                var ent = e;
                Items.Add(new SourceItem
                {
                    Rel = rel,
                    Length = e.Length,
                    Time = e.LastWriteTime.DateTime,
                    Open = () => ent.Open()
                });
            }
        }

        private static readonly string[] Bad =
        {
            "unins", "uninstall", "vcredist", "vc_redist", "dxsetup", "dotnet", "crashhandler",
            "crashreport", "crashpad", "redist", "setup", "installer", "updater", "unitycrash"
        };

        /// <summary>Список .exe, где самый вероятный главный файл игры стоит первым.</summary>
        public List<string> ExeCandidates()
        {
            var exes = new List<SourceItem>();
            foreach (var it in Items)
                if (it.Rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exes.Add(it);

            exes.Sort((a, b) =>
            {
                int sa = Score(a), sb = Score(b);
                if (sa != sb) return sa.CompareTo(sb);
                return b.Length.CompareTo(a.Length);
            });

            var res = new List<string>();
            foreach (var it in exes)
            {
                res.Add(it.Rel);
                if (res.Count >= 200) break;
            }
            return res;
        }

        private static int Score(SourceItem it)
        {
            string name = Path.GetFileName(it.Rel).ToLowerInvariant();
            int depth = 0;
            foreach (char c in it.Rel) if (c == '\\') depth++;
            int s = depth;
            foreach (string b in Bad)
                if (name.Contains(b)) { s += 100; break; }
            return s;
        }

        public bool HasItem(string rel)
        {
            foreach (var it in Items)
                if (string.Equals(it.Rel, rel, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void Dispose()
        {
            if (zip != null) { zip.Dispose(); zip = null; }
        }
    }
}
