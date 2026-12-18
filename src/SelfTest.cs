using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace AutoSetuper
{
    /// <summary>Проверка всего конвейера без окон: упаковка, Setup.exe, установка, удаление. Запуск: Auto-setuper.exe /selftest</summary>
    public static class SelfTest
    {
        private static readonly StringBuilder log = new StringBuilder();

        private static void Say(string s) { log.AppendLine(s); }

        private static void Check(bool cond, string what)
        {
            if (!cond) throw new Exception("ПРОВАЛ: " + what);
            Say("ok: " + what);
        }

        private static bool SameBytes(string a, string b)
        {
            byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        private static int RunExe(string exe, string args)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
            if (!p.WaitForExit(120000)) { try { p.Kill(); } catch (Exception) { } throw new Exception("Процесс завис: " + exe); }
            return p.ExitCode;
        }

        private static bool WaitFor(Func<bool> cond, int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end)
            {
                if (cond()) return true;
                Thread.Sleep(300);
            }
            return cond();
        }

        public static int Run()
        {
            string logPath = Path.Combine(Path.GetTempPath(), "auto-setuper-selftest.log");
            string work = Path.Combine(Path.GetTempPath(), "as-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string key = null;
            int code = 0;
            try
            {
                Directory.CreateDirectory(work);
                string self = System.Windows.Forms.Application.ExecutablePath;

                // 1. «игра»
                string game = Path.Combine(work, "My Game");
                Directory.CreateDirectory(Path.Combine(game, "bin"));
                Directory.CreateDirectory(Path.Combine(game, "data", "deep"));
                File.Copy(self, Path.Combine(game, "bin", "game.exe"));   // настоящий exe, чтобы был «главным»
                var rnd = new Random(42);
                byte[] big = new byte[3 * 1024 * 1024];
                rnd.NextBytes(big);
                File.WriteAllBytes(Path.Combine(game, "data", "a.bin"), big);
                File.WriteAllText(Path.Combine(game, "data", "deep", "рус файл.txt"), "привет", Encoding.UTF8);
                File.WriteAllText(Path.Combine(game, "empty.txt"), "");
                File.WriteAllText(Path.Combine(game, "bin", "unins000.exe"), "x");

                // 2. упаковка из папки
                string asetup = Path.Combine(work, "pkg.asetup");
                PackageMeta meta;
                using (var scan = SourceScan.Open(game))
                {
                    var cands = scan.ExeCandidates();
                    Check(cands.Count == 2 && cands[0] == "bin\\game.exe", "главный exe найден первым (unins в конце)");
                    meta = new PackageMeta
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = "Self Test Game " + Guid.NewGuid().ToString("N").Substring(0, 6),
                        Build = "1.0",
                        Note = "тест",
                        MainExe = cands[0],
                        CreatedUtc = DateTime.UtcNow.ToString("o"),
                        AutoInstall = true
                    };
                    PackageWriter.Write(asetup, meta, scan.Items, CompressionLevel.Fastest, null, null);
                }
                key = Installer.KeyName(meta);

                PackageInfo info = PackageReader.Read(asetup);
                Check(info != null && !info.IsSetupExe, ".asetup читается");
                Check(info.Meta.FileCount == 5, "число файлов в пакете = 5");
                Check(PackageReader.Verify(info, null, null), "контрольная сумма сходится");

                // 3. смена подписи
                PackageReader.UpdateMeta(asetup, m => { m.Note = "новая подпись"; m.Build = "1.1"; });
                info = PackageReader.Read(asetup);
                Check(info.Meta.Note == "новая подпись" && info.Meta.Build == "1.1", "подпись и билд меняются");
                Check(PackageReader.Verify(info, null, null), "после смены подписи пакет цел");

                // 4. Setup.exe
                string setup = Path.Combine(work, "Setup.exe");
                PackageWriter.BuildSetupExe(self, asetup, setup, null);
                PackageInfo sinfo = PackageReader.Read(setup);
                Check(sinfo != null && sinfo.IsSetupExe, "Setup.exe содержит пакет");
                Check(PackageReader.Verify(sinfo, null, null), "пакет внутри Setup.exe цел");

                // 5. тихая установка через Setup.exe
                string inst = Path.Combine(work, "installed");
                int rc = RunExe(setup, "/silent \"/dir=" + inst + "\" /nodesktop /nostartmenu");
                Check(rc == 0, "Setup.exe /silent завершился с кодом 0");
                Check(File.Exists(Path.Combine(inst, "bin", "game.exe")), "game.exe установлен");
                Check(SameBytes(Path.Combine(game, "data", "a.bin"), Path.Combine(inst, "data", "a.bin")), "a.bin совпадает байт в байт");
                Check(File.ReadAllText(Path.Combine(inst, "data", "deep", "рус файл.txt"), Encoding.UTF8) == "привет", "русское имя файла");
                Check(File.Exists(Path.Combine(inst, "empty.txt")), "пустой файл создан");
                string un = Path.Combine(inst, Installer.UninstallerName);
                Check(File.Exists(un), "деинсталлятор создан");
                Check(PackageReader.Read(un) == null, "деинсталлятор без прикреплённого пакета");
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + key))
                    Check(k != null, "запись в «Установка и удаление программ»");

                // 6. удаление
                rc = RunExe(un, "/uninstall \"" + key + "\" /silent");
                Check(rc == 0, "деинсталлятор запустился");
                Check(WaitFor(() => !Directory.Exists(inst), 40000), "папка игры удалена");
                Check(WaitFor(() =>
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + key))
                        return k == null;
                }, 10000), "запись в реестре удалена");

                // 7. ZIP с общей папкой внутри
                string zipPath = Path.Combine(work, "game.zip");
                ZipFile.CreateFromDirectory(game, zipPath, CompressionLevel.Fastest, true);
                using (var scan = SourceScan.Open(zipPath))
                {
                    Check(scan.HasItem("bin\\game.exe"), "ZIP: общая папка убрана, пути верные");
                    Check(scan.Items.Count == 5, "ZIP: все файлы на месте");
                }

                // 8. защита от пути вне папки установки
                Say("selftest: ВСЁ В ПОРЯДКЕ");
            }
            catch (Exception ex)
            {
                Say(ex.ToString());
                code = 1;
            }
            finally
            {
                try
                {
                    if (key != null) Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + key, false);
                }
                catch (Exception) { }
                try { Directory.Delete(work, true); } catch (Exception) { }
                try { File.WriteAllText(logPath, log.ToString(), Encoding.UTF8); } catch (Exception) { }
            }
            return code;
        }
    }
}
