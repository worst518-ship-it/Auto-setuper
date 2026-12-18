using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows.Forms;

namespace AutoSetuper
{
    public class MainForm : Form
    {
        private TabControl tabs;
        private ProgressBar bar;
        private Label statusLbl;

        // вкладка «Упаковать»
        private TextBox srcBox, nameBox, buildBox, noteBox, outBox;
        private ComboBox exeCombo, levelCombo;
        private CheckBox cbAsetup, cbExe, cbAuto;
        private Button createBtn, cancelBtn;

        // библиотека
        private ListView libView;
        // установленные
        private ListView instView;

        private volatile bool cancelFlag;
        private bool busy;

        public MainForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text = "Auto-setuper";
            ClientSize = new Size(800, 600);
            MinimumSize = new Size(760, 560);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48 };
            bar = new ProgressBar { Left = 12, Top = 6, Width = 776, Height = 16, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            statusLbl = new Label { Left = 12, Top = 26, Width = 776, Height = 18, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, AutoEllipsis = true, Text = "Готово к работе." };
            bottom.Controls.Add(bar);
            bottom.Controls.Add(statusLbl);

            tabs = new TabControl { Dock = DockStyle.Fill };
            var tPack = new TabPage("Упаковать");
            var tLib = new TabPage("Библиотека билдов");
            var tInst = new TabPage("Установленные");
            tabs.TabPages.Add(tPack);
            tabs.TabPages.Add(tLib);
            tabs.TabPages.Add(tInst);

            BuildPackTab(tPack);
            BuildLibraryTab(tLib);
            BuildInstalledTab(tInst);

            Controls.Add(bottom);
            Controls.Add(tabs);
            tabs.BringToFront();
            ResumeLayout(false);

            tabs.SelectedIndexChanged += delegate
            {
                if (tabs.SelectedIndex == 1) RefreshLibrary();
                if (tabs.SelectedIndex == 2) RefreshInstalled();
            };
            Shown += delegate { RefreshLibrary(); RefreshInstalled(); };
        }

        // ------------------------------------------------------------ помощники

        private void UI(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        private void Prog(int p, string text)
        {
            UI(() =>
            {
                bar.Value = Math.Max(0, Math.Min(100, p));
                statusLbl.Text = text;
            });
        }

        private static Label Lbl(Control parent, string text, int x, int y, int w)
        {
            var l = new Label { Left = x, Top = y + 3, Width = w, Height = 20, Text = text };
            parent.Controls.Add(l);
            return l;
        }

        private static TextBox Txt(Control parent, int x, int y, int w)
        {
            var t = new TextBox { Left = x, Top = y, Width = w };
            parent.Controls.Add(t);
            return t;
        }

        private static Button Btn(Control parent, string text, int x, int y, int w, EventHandler click)
        {
            var b = new Button { Left = x, Top = y, Width = w, Height = 27, Text = text };
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        // ------------------------------------------------------------ вкладка «Упаковать»

        private void BuildPackTab(TabPage p)
        {
            p.AutoScroll = true;
            Lbl(p, "Папка или ZIP с игрой", 14, 14, 150);
            srcBox = Txt(p, 170, 14, 420);
            Btn(p, "Папка…", 600, 13, 80, delegate { PickFolder(); });
            Btn(p, "ZIP…", 686, 13, 70, delegate { PickZip(); });

            Lbl(p, "Название игры", 14, 52, 150);
            nameBox = Txt(p, 170, 52, 300);

            Lbl(p, "Билд / версия", 14, 90, 150);
            buildBox = Txt(p, 170, 90, 200);
            buildBox.Text = "1.0";

            Lbl(p, "Подпись / заметка", 14, 128, 150);
            noteBox = Txt(p, 170, 128, 586);
            noteBox.Multiline = true;
            noteBox.Height = 56;

            Lbl(p, "Главный .exe игры", 14, 198, 150);
            exeCombo = new ComboBox { Left = 170, Top = 198, Width = 586, DropDownStyle = ComboBoxStyle.DropDownList };
            p.Controls.Add(exeCombo);

            Lbl(p, "Сжатие", 14, 236, 150);
            levelCombo = new ComboBox { Left = 170, Top = 236, Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
            levelCombo.Items.AddRange(new object[] { "Быстро (рекомендуется)", "Без сжатия (самый быстрый)", "Максимальное (медленно)" });
            levelCombo.SelectedIndex = 0;
            p.Controls.Add(levelCombo);

            Lbl(p, "Что создать", 14, 278, 150);
            cbAsetup = new CheckBox { Left = 170, Top = 278, Width = 560, Checked = true, Text = "Файл для приложения (.asetup), попадает в библиотеку билдов" };
            cbExe = new CheckBox { Left = 170, Top = 304, Width = 560, Checked = true, Text = "Setup.exe: ставится двойным кликом, приложение не нужно" };
            cbAuto = new CheckBox { Left = 190, Top = 330, Width = 560, Checked = true, Text = "Автоустановка без вопросов (иначе покажет выбор папки и ярлыков)" };
            p.Controls.Add(cbAsetup);
            p.Controls.Add(cbExe);
            p.Controls.Add(cbAuto);

            Lbl(p, "Куда сохранить Setup.exe", 14, 368, 156);
            outBox = Txt(p, 170, 368, 420);
            outBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Btn(p, "Обзор…", 600, 367, 80, delegate
            {
                using (var f = new FolderBrowserDialog())
                    if (f.ShowDialog(this) == DialogResult.OK) outBox.Text = f.SelectedPath;
            });

            createBtn = Btn(p, "Создать", 170, 416, 150, delegate { DoPack(); });
            createBtn.Height = 34;
            cancelBtn = Btn(p, "Отмена", 330, 416, 100, delegate { cancelFlag = true; });
            cancelBtn.Height = 34;
            cancelBtn.Enabled = false;
        }

        private void PickFolder()
        {
            using (var f = new FolderBrowserDialog())
            {
                f.Description = "Папка с игрой";
                if (f.ShowDialog(this) == DialogResult.OK) LoadSource(f.SelectedPath);
            }
        }

        private void PickZip()
        {
            using (var f = new OpenFileDialog())
            {
                f.Filter = "ZIP-архив (*.zip)|*.zip";
                if (f.ShowDialog(this) == DialogResult.OK) LoadSource(f.FileName);
            }
        }

        private void LoadSource(string path)
        {
            srcBox.Text = path;
            try
            {
                Cursor = Cursors.WaitCursor;
                using (var scan = SourceScan.Open(path))
                {
                    if (string.IsNullOrWhiteSpace(nameBox.Text)) nameBox.Text = scan.SuggestedName;
                    exeCombo.Items.Clear();
                    foreach (string rel in scan.ExeCandidates()) exeCombo.Items.Add(rel);
                    if (exeCombo.Items.Count > 0) exeCombo.SelectedIndex = 0;
                    statusLbl.Text = "Файлов: " + scan.Items.Count + ". Проверьте главный .exe.";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; }
        }

        private void SetBusy(bool b)
        {
            busy = b;
            createBtn.Enabled = !b;
            cancelBtn.Enabled = b;
            tabs.Enabled = true;
        }

        private void DoPack()
        {
            if (busy) return;
            string src = srcBox.Text.Trim();
            string name = nameBox.Text.Trim();
            string build = buildBox.Text.Trim();
            string note = noteBox.Text.Trim();
            string exe = exeCombo.SelectedItem as string;
            bool makeAsetup = cbAsetup.Checked, makeExe = cbExe.Checked, auto = cbAuto.Checked;
            string outDir = outBox.Text.Trim();

            if (src.Length == 0) { MessageBox.Show("Выберите папку или ZIP с игрой."); return; }
            if (name.Length == 0) { MessageBox.Show("Введите название игры."); return; }
            if (exe == null) { MessageBox.Show("Не найден .exe игры. Выберите источник заново."); return; }
            if (!makeAsetup && !makeExe) { MessageBox.Show("Отметьте, что создать: .asetup или Setup.exe."); return; }
            if (makeExe && outDir.Length == 0) { MessageBox.Show("Укажите папку для Setup.exe."); return; }

            CompressionLevel level = CompressionLevel.Fastest;
            if (levelCombo.SelectedIndex == 1) level = CompressionLevel.NoCompression;
            else if (levelCombo.SelectedIndex == 2) level = CompressionLevel.Optimal;

            cancelFlag = false;
            SetBusy(true);

            var t = new Thread(() =>
            {
                string resultMsg = null;
                string resultFile = null;
                Exception err = null;
                string asetup = null;
                try
                {
                    using (var scan = SourceScan.Open(src))
                    {
                        if (!scan.HasItem(exe)) throw new InvalidOperationException("Главный .exe не найден среди файлов.");
                        var meta = new PackageMeta
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Name = name,
                            Build = build,
                            Note = note,
                            MainExe = exe,
                            CreatedUtc = DateTime.UtcNow.ToString("o"),
                            AutoInstall = auto
                        };
                        asetup = makeAsetup ? Library.PathFor(meta)
                                            : Path.Combine(Path.GetTempPath(), "as-" + meta.Id + ".asetup");
                        Directory.CreateDirectory(Path.GetDirectoryName(asetup));

                        PackageWriter.Write(asetup, meta, scan.Items, level,
                            (p, text) => Prog(makeExe ? p * 70 / 100 : p, text), () => cancelFlag);

                        if (makeExe)
                        {
                            Directory.CreateDirectory(outDir);
                            string fname = Installer.SafeName(name) + (build.Length > 0 ? " " + Installer.SafeName(build) : "") + " Setup.exe";
                            resultFile = Path.Combine(outDir, fname);
                            PackageWriter.BuildSetupExe(Application.ExecutablePath, asetup, resultFile,
                                (p, text) => Prog(70 + p * 30 / 100, text));
                        }
                        if (resultFile == null) resultFile = asetup;
                        resultMsg = makeExe ? "Готово: " + resultFile : "Билд добавлен в библиотеку.";
                    }
                }
                catch (Exception ex) { err = ex; }
                finally
                {
                    if (!makeAsetup && asetup != null)
                    {
                        try { File.Delete(asetup); } catch (Exception) { }
                    }
                }

                UI(() =>
                {
                    SetBusy(false);
                    if (err == null)
                    {
                        bar.Value = 100;
                        statusLbl.Text = resultMsg;
                        RefreshLibrary();
                        if (resultFile != null && File.Exists(resultFile))
                            Process.Start("explorer.exe", "/select,\"" + resultFile + "\"");
                    }
                    else if (err is OperationCanceledException)
                    {
                        bar.Value = 0;
                        statusLbl.Text = "Отменено.";
                    }
                    else
                    {
                        Installer.Log("Ошибка упаковки: " + err);
                        bar.Value = 0;
                        statusLbl.Text = "Ошибка.";
                        MessageBox.Show(err.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        // ------------------------------------------------------------ вкладка «Библиотека»

        private void BuildLibraryTab(TabPage p)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 74, Padding = new Padding(6) };
            Btn(flow, "Установить", 0, 0, 120, delegate { InstallSelected(); });
            Btn(flow, "В Setup.exe…", 0, 0, 120, delegate { ExportSelected(); });
            Btn(flow, "Подпись / билд…", 0, 0, 130, delegate { EditSelected(); });
            Btn(flow, "Удалить", 0, 0, 100, delegate { DeleteSelected(); });
            Btn(flow, "Добавить файл…", 0, 0, 130, delegate { ImportFile(); });
            Btn(flow, "Открыть папку", 0, 0, 120, delegate { OpenLibraryFolder(); });
            Btn(flow, "Сменить папку…", 0, 0, 130, delegate { ChangeLibraryFolder(); });

            libView = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
            libView.Columns.Add("Игра", 190);
            libView.Columns.Add("Билд", 90);
            libView.Columns.Add("Подпись", 250);
            libView.Columns.Add("Создан", 120);
            libView.Columns.Add("Размер", 80);
            libView.DoubleClick += delegate { InstallSelected(); };

            p.Controls.Add(flow);
            p.Controls.Add(libView);
            libView.BringToFront();
        }

        private void RefreshLibrary()
        {
            libView.Items.Clear();
            foreach (PackageInfo info in Library.List())
            {
                var it = new ListViewItem(new[]
                {
                    info.Meta.Name,
                    info.Meta.Build,
                    info.Meta.Note.Replace("\r", " ").Replace("\n", " "),
                    info.Meta.CreatedLocal().ToString("dd.MM.yyyy HH:mm"),
                    Library.FormatSize(info.FileSize)
                });
                it.Tag = info;
                libView.Items.Add(it);
            }
        }

        private PackageInfo Selected()
        {
            if (libView.SelectedItems.Count == 0)
            {
                MessageBox.Show("Выберите билд в списке.");
                return null;
            }
            return libView.SelectedItems[0].Tag as PackageInfo;
        }

        private void InstallSelected()
        {
            PackageInfo info = Selected();
            if (info == null) return;
            using (var f = new InstallerForm(info, false, null, true, true, true))
                f.ShowDialog(this);
            RefreshInstalled();
        }

        private void ExportSelected()
        {
            PackageInfo info = Selected();
            if (info == null || busy) return;
            string def = Installer.SafeName(info.Meta.Name) + " " + Installer.SafeName(info.Meta.Build) + " Setup.exe";
            using (var f = new SaveFileDialog())
            {
                f.Filter = "Установщик (*.exe)|*.exe";
                f.FileName = def;
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string outPath = f.FileName;
                SetBusy(true);
                var t = new Thread(() =>
                {
                    Exception err = null;
                    try { PackageWriter.BuildSetupExe(Application.ExecutablePath, info.Path, outPath, Prog); }
                    catch (Exception ex) { err = ex; }
                    UI(() =>
                    {
                        SetBusy(false);
                        if (err != null) MessageBox.Show(err.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        else statusLbl.Text = "Готово: " + outPath;
                    });
                });
                t.IsBackground = true;
                t.Start();
            }
        }

        private void EditSelected()
        {
            PackageInfo info = Selected();
            if (info == null) return;
            using (var dlg = new EditForm(info.Meta.Build, info.Meta.Note))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    PackageReader.UpdateMeta(info.Path, m => { m.Build = dlg.BuildText; m.Note = dlg.NoteText; });
                    RefreshLibrary();
                }
                catch (Exception ex) { MessageBox.Show(ex.Message); }
            }
        }

        private void DeleteSelected()
        {
            PackageInfo info = Selected();
            if (info == null) return;
            if (MessageBox.Show("Удалить билд «" + info.Meta.Name + " " + info.Meta.Build + "» из библиотеки?\nФайл будет удалён с диска.",
                    "Auto-setuper", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { File.Delete(info.Path); RefreshLibrary(); }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
        }

        private void ImportFile()
        {
            using (var f = new OpenFileDialog())
            {
                f.Filter = "Пакет Auto-setuper (*.asetup)|*.asetup";
                f.Multiselect = true;
                if (f.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    foreach (string file in f.FileNames) Library.Import(file);
                    RefreshLibrary();
                }
                catch (Exception ex) { MessageBox.Show(ex.Message); }
            }
        }

        private void OpenLibraryFolder()
        {
            Directory.CreateDirectory(Library.Dir);
            Process.Start("explorer.exe", "\"" + Library.Dir + "\"");
        }

        private void ChangeLibraryFolder()
        {
            using (var f = new FolderBrowserDialog())
            {
                f.Description = "Папка для библиотеки билдов (уже сохранённые файлы не переносятся)";
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Library.SetDir(f.SelectedPath);
                RefreshLibrary();
            }
        }

        // ------------------------------------------------------------ вкладка «Установленные»

        private void BuildInstalledTab(TabPage p)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(6) };
            Btn(flow, "Запустить папку", 0, 0, 130, delegate
            {
                if (instView.SelectedItems.Count == 0) return;
                var g = (InstalledGame)instView.SelectedItems[0].Tag;
                if (Directory.Exists(g.Dir)) Process.Start("explorer.exe", "\"" + g.Dir + "\"");
            });
            Btn(flow, "Удалить игру", 0, 0, 120, delegate { UninstallSelected(); });
            Btn(flow, "Обновить", 0, 0, 100, delegate { RefreshInstalled(); });

            instView = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
            instView.Columns.Add("Игра", 220);
            instView.Columns.Add("Билд", 100);
            instView.Columns.Add("Папка", 400);

            p.Controls.Add(flow);
            p.Controls.Add(instView);
            instView.BringToFront();
        }

        private void RefreshInstalled()
        {
            instView.Items.Clear();
            foreach (InstalledGame g in Installer.ListInstalled())
            {
                var it = new ListViewItem(new[] { g.Name, g.Build, g.Dir });
                it.Tag = g;
                instView.Items.Add(it);
            }
        }

        private void UninstallSelected()
        {
            if (instView.SelectedItems.Count == 0) { MessageBox.Show("Выберите игру в списке."); return; }
            var g = (InstalledGame)instView.SelectedItems[0].Tag;
            if (MessageBox.Show("Удалить «" + g.Name + "» с этого компьютера?\nПапка " + g.Dir + " будет удалена.",
                    "Auto-setuper", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                Installer.Uninstall(g.Key);
                statusLbl.Text = "Игра удалена.";
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
            finally { Cursor = Cursors.Default; }
            RefreshInstalled();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy)
            {
                if (MessageBox.Show("Идёт работа. Прервать и выйти?", "Auto-setuper", MessageBoxButtons.YesNo) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                cancelFlag = true;
            }
            base.OnFormClosing(e);
        }
    }

    /// <summary>Небольшое окно для правки билда и подписи.</summary>
    public class EditForm : Form
    {
        private TextBox buildBox, noteBox;
        public string BuildText { get { return buildBox.Text.Trim(); } }
        public string NoteText { get { return noteBox.Text.Trim(); } }

        public EditForm(string build, string note)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text = "Подпись билда";
            ClientSize = new Size(440, 230);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Left = 14, Top = 17, Width = 90, Text = "Билд / версия" });
            buildBox = new TextBox { Left = 110, Top = 14, Width = 310, Text = build };
            Controls.Add(buildBox);
            Controls.Add(new Label { Left = 14, Top = 53, Width = 90, Text = "Подпись" });
            noteBox = new TextBox { Left = 110, Top = 50, Width = 310, Height = 100, Multiline = true, Text = note };
            Controls.Add(noteBox);

            var ok = new Button { Left = 250, Top = 180, Width = 80, Height = 28, Text = "OK", DialogResult = DialogResult.OK };
            var cancel = new Button { Left = 340, Top = 180, Width = 80, Height = 28, Text = "Отмена", DialogResult = DialogResult.Cancel };
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            ResumeLayout(false);
        }
    }
}
