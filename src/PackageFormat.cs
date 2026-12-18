using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace AutoSetuper
{
    /// <summary>Описание билда, хранится в конце пакета в виде JSON.</summary>
    [DataContract]
    public class PackageMeta
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string Build { get; set; }
        [DataMember] public string Note { get; set; }
        [DataMember] public string MainExe { get; set; }
        [DataMember] public string CreatedUtc { get; set; }
        [DataMember] public string Sha256 { get; set; }
        [DataMember] public long UncompressedSize { get; set; }
        [DataMember] public int FileCount { get; set; }
        [DataMember] public bool AutoInstall { get; set; }

        public void Normalize()
        {
            if (Id == null) Id = Guid.NewGuid().ToString("N");
            if (Name == null) Name = "Game";
            if (Build == null) Build = "";
            if (Note == null) Note = "";
            if (MainExe == null) MainExe = "";
            if (CreatedUtc == null) CreatedUtc = "";
            if (Sha256 == null) Sha256 = "";
        }

        public DateTime CreatedLocal()
        {
            DateTime d;
            if (DateTime.TryParse(CreatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out d))
                return d.ToLocalTime();
            return DateTime.MinValue;
        }
    }

    public class PackageInfo
    {
        public string Path;
        public PackageMeta Meta;
        public long PayloadOffset;   // начало ZIP внутри файла
        public long PayloadLength;   // длина ZIP
        public long ExeLength;       // для Setup.exe: сколько байт занимает сам exe до пакета
        public bool IsSetupExe;
        public long FileSize;
    }

    public class SourceItem
    {
        public string Rel;
        public long Length;
        public DateTime Time;
        public Func<Stream> Open;
    }

    /// <summary>Поток-окно над частью другого потока (для чтения ZIP внутри Setup.exe).</summary>
    public class SubStream : Stream
    {
        private readonly Stream inner;
        private readonly long offset;
        private readonly long length;
        private long pos;

        public SubStream(Stream inner, long offset, long length)
        {
            this.inner = inner;
            this.offset = offset;
            this.length = length;
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position
        {
            get { return pos; }
            set { Seek(value, SeekOrigin.Begin); }
        }

        public override int Read(byte[] buffer, int off, int count)
        {
            long remain = length - pos;
            if (remain <= 0) return 0;
            if (count > remain) count = (int)remain;
            inner.Position = offset + pos;
            int n = inner.Read(buffer, off, count);
            pos += n;
            return n;
        }

        public override long Seek(long off, SeekOrigin origin)
        {
            long np;
            switch (origin)
            {
                case SeekOrigin.Begin: np = off; break;
                case SeekOrigin.Current: np = pos + off; break;
                default: np = length + off; break;
            }
            if (np < 0) throw new IOException("Seek before start");
            pos = np;
            return pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int off, int count) { throw new NotSupportedException(); }
    }

    public static class PackageReader
    {
        public static readonly byte[] MagicPkg = Encoding.ASCII.GetBytes("ASETUP01");
        public static readonly byte[] MagicExe = Encoding.ASCII.GetBytes("ASETUPEX");
        public const int FooterSize = 20;

        private static byte[] ReadAt(Stream s, long pos, int count)
        {
            s.Position = pos;
            byte[] b = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = s.Read(b, got, count - got);
                if (n <= 0) throw new EndOfStreamException();
                got += n;
            }
            return b;
        }

        private static bool Same(byte[] a, int aOff, byte[] b)
        {
            for (int i = 0; i < b.Length; i++)
                if (a[aOff + i] != b[i]) return false;
            return true;
        }

        /// <summary>Читает пакет (.asetup или Setup.exe с пакетом на конце). Возвращает null, если пакета нет.</summary>
        public static PackageInfo Read(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    if (len < FooterSize + 1) return null;
                    long start = 0, end = len, exeLen = 0;
                    bool isExe = false;

                    byte[] tail = ReadAt(fs, len - 8, 8);
                    if (Same(tail, 0, MagicExe))
                    {
                        long cl = BitConverter.ToInt64(ReadAt(fs, len - 16, 8), 0);
                        end = len - 16;
                        start = end - cl;
                        if (cl < FooterSize || start < 0) return null;
                        exeLen = start;
                        isExe = true;
                    }

                    byte[] f = ReadAt(fs, end - FooterSize, FooterSize);
                    if (!Same(f, 12, MagicPkg)) return null;
                    long payloadLen = BitConverter.ToInt64(f, 0);
                    int metaLen = BitConverter.ToInt32(f, 8);
                    if (payloadLen < 0 || metaLen <= 0 || metaLen > (1 << 20)) return null;
                    if (start + payloadLen + metaLen + FooterSize != end) return null;

                    PackageMeta meta = FromJson(ReadAt(fs, start + payloadLen, metaLen));
                    if (meta == null) return null;
                    meta.Normalize();

                    return new PackageInfo
                    {
                        Path = path,
                        Meta = meta,
                        PayloadOffset = start,
                        PayloadLength = payloadLen,
                        ExeLength = exeLen,
                        IsSetupExe = isExe,
                        FileSize = len
                    };
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SerializationException) { return null; }
        }

        public static string ToJson(PackageMeta m)
        {
            var ser = new DataContractJsonSerializer(typeof(PackageMeta));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, m);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static PackageMeta FromJson(byte[] bytes)
        {
            var ser = new DataContractJsonSerializer(typeof(PackageMeta));
            using (var ms = new MemoryStream(bytes))
            {
                return ser.ReadObject(ms) as PackageMeta;
            }
        }

        public static string HashRange(Stream s, long offset, long length, Action<int> progress, Func<bool> cancelled)
        {
            using (var sha = SHA256.Create())
            {
                s.Position = offset;
                byte[] buf = new byte[1 << 20];
                long left = length;
                int lastPct = -1;
                while (left > 0)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    int n = s.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) throw new EndOfStreamException();
                    sha.TransformBlock(buf, 0, n, null, 0);
                    left -= n;
                    if (progress != null && length > 0)
                    {
                        int pct = (int)((length - left) * 100 / length);
                        if (pct != lastPct) { lastPct = pct; progress(pct); }
                    }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>Проверяет контрольную сумму. Если суммы в пакете нет, считает пакет целым.</summary>
        public static bool Verify(PackageInfo pkg, Action<int> progress, Func<bool> cancelled)
        {
            if (string.IsNullOrEmpty(pkg.Meta.Sha256)) return true;
            using (var fs = new FileStream(pkg.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            {
                string h = HashRange(fs, pkg.PayloadOffset, pkg.PayloadLength, progress, cancelled);
                return string.Equals(h, pkg.Meta.Sha256, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Меняет описание (билд, подпись и т.п.) в .asetup, не трогая сами файлы игры.</summary>
        public static void UpdateMeta(string path, Action<PackageMeta> change)
        {
            PackageInfo info = Read(path);
            if (info == null || info.IsSetupExe) throw new InvalidOperationException("Это не файл .asetup.");
            change(info.Meta);
            info.Meta.Normalize();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                fs.SetLength(info.PayloadLength);
                fs.Seek(0, SeekOrigin.End);
                PackageWriter.WriteTail(fs, info.PayloadLength, info.Meta);
            }
        }
    }

    public static class PackageWriter
    {
        public static void WriteTail(Stream s, long payloadLen, PackageMeta meta)
        {
            byte[] m = Encoding.UTF8.GetBytes(PackageReader.ToJson(meta));
            s.Write(m, 0, m.Length);
            s.Write(BitConverter.GetBytes(payloadLen), 0, 8);
            s.Write(BitConverter.GetBytes(m.Length), 0, 4);
            s.Write(PackageReader.MagicPkg, 0, 8);
        }

        /// <summary>Создаёт файл .asetup: ZIP с игрой, затем описание и «хвост».</summary>
        public static void Write(string outPath, PackageMeta meta, IList<SourceItem> items, CompressionLevel level,
                                 Action<int, string> progress, Func<bool> cancelled)
        {
            if (progress == null) progress = delegate { };
            string tmp = outPath + ".part";
            long total = 0;
            foreach (var it in items) total += Math.Max(1, it.Length);
            long done = 0;
            long payloadLen;
            bool ok = false;

            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20))
                {
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, true))
                    {
                        byte[] buf = new byte[1 << 20];
                        int lastPct = -1;
                        foreach (var it in items)
                        {
                            if (cancelled != null && cancelled()) throw new OperationCanceledException();
                            var entry = zip.CreateEntry(it.Rel.Replace('\\', '/'), level);
                            try { entry.LastWriteTime = new DateTimeOffset(it.Time); } catch (Exception) { }
                            progress(Math.Max(0, lastPct), "Упаковка: " + it.Rel);
                            using (var es = entry.Open())
                            using (var src = it.Open())
                            {
                                int n;
                                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                                    es.Write(buf, 0, n);
                                    done += n;
                                    int pct = (int)(done * 90 / total);
                                    if (pct != lastPct) { lastPct = pct; progress(pct, "Упаковка: " + it.Rel); }
                                }
                            }
                            if (it.Length == 0) done += 1;
                        }
                    }
                    fs.Flush();
                    payloadLen = fs.Length;

                    progress(90, "Подсчёт контрольной суммы…");
                    meta.Sha256 = PackageReader.HashRange(fs, 0, payloadLen,
                        p => progress(90 + p / 10, "Подсчёт контрольной суммы…"), cancelled);

                    long unc = 0;
                    foreach (var it in items) unc += it.Length;
                    meta.UncompressedSize = unc;
                    meta.FileCount = items.Count;
                    meta.Normalize();

                    fs.Seek(0, SeekOrigin.End);
                    WriteTail(fs, payloadLen, meta);
                }

                if (File.Exists(outPath)) File.Delete(outPath);
                File.Move(tmp, outPath);
                ok = true;
                progress(100, "Готово");
            }
            finally
            {
                if (!ok) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
            }
        }

        /// <summary>Копирует «чистый» exe (без прикреплённого пакета) в поток.</summary>
        public static void CopyExePart(string selfExe, Stream dest, Action<int> progress)
        {
            PackageInfo own = PackageReader.Read(selfExe);
            using (var src = new FileStream(selfExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long len = own != null ? own.ExeLength : src.Length;
                CopyRange(src, len, dest, progress);
            }
        }

        public static void CopyRange(Stream src, long length, Stream dest, Action<int> progress)
        {
            byte[] buf = new byte[1 << 20];
            long left = length;
            int lastPct = -1;
            while (left > 0)
            {
                int n = src.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) throw new EndOfStreamException();
                dest.Write(buf, 0, n);
                left -= n;
                if (progress != null && length > 0)
                {
                    int pct = (int)((length - left) * 100 / length);
                    if (pct != lastPct) { lastPct = pct; progress(pct); }
                }
            }
        }

        public static void CopyExeWithoutPackage(string selfExe, string destPath)
        {
            using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                CopyExePart(selfExe, dst, null);
        }

        /// <summary>Собирает Setup.exe: сам exe приложения + пакет .asetup + «хвост».</summary>
        public static void BuildSetupExe(string selfExe, string asetupPath, string outExe, Action<int, string> progress)
        {
            if (progress == null) progress = delegate { };
            if (string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(outExe), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Нельзя перезаписать само приложение.");
            string tmp = outExe + ".part";
            bool ok = false;
            try
            {
                using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    progress(0, "Создание Setup.exe…");
                    CopyExePart(selfExe, dst, null);
                    long containerLen;
                    using (var src = new FileStream(asetupPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
                    {
                        containerLen = src.Length;
                        CopyRange(src, containerLen, dst, p => progress(p, "Создание Setup.exe…"));
                    }
                    dst.Write(BitConverter.GetBytes(containerLen), 0, 8);
                    dst.Write(PackageReader.MagicExe, 0, 8);
                }
                if (File.Exists(outExe)) File.Delete(outExe);
                File.Move(tmp, outExe);
                ok = true;
                progress(100, "Готово");
            }
            finally
            {
                if (!ok) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
            }
        }
    }
}
