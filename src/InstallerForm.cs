using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AutoSetuper
{
    /// <summary>Окно установки игры из пакета (Setup.exe или .asetup).</summary>
    public class InstallerForm : Form
    {
        private readonly PackageInfo pkg;
        private readonly bool auto;
        private readonly bool verify;

        private TextBox dirBox;
        private Button browse, installBtn, cancelBtn;
        private CheckBox cbDesktop, cbStart;
        private ProgressBar bar;
        private Label status;

        private volatile bool cancelRequested;
        private bool working;
        private bool finished;
        private string installedDir;

        public InstallerForm(PackageInfo pkg, bool auto, string dir, bool desktop, bool startMenu, bool verify)
        {
            this.pkg = pkg;
            this.auto = auto;
            this.verify = verify;
            if (string.IsNullOrEmpty(dir)) dir = Installer.DefaultDir(pkg.Meta);

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text = "Установка: " + pkg.Meta.Name;
            ClientSize = new Size(520, 330);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var title = new Label { Left = 20, Top = 16, Width = 480, Height = 28, Text = pkg.Meta.Name, Font = new Font("Segoe UI", 14F, FontStyle.Bold) };
            string sub = string.IsNullOrEmpty(pkg.Meta.Build) ? "" : "Билд: " + pkg.Meta.Build + "    ";
            sub += "Размер: " + Library.FormatSize(pkg.Meta.UncompressedSize);
            var subLbl = new Label { Left = 20, Top = 48, Width = 480, Height = 20, Text = sub, ForeColor = SystemColors.GrayText };
            var note = new Label { Left = 20, Top = 72, Width = 480, Height = 44, Text = pkg.Meta.Note, AutoEllipsis = true };

            var dirLbl = new Label { Left = 20, Top = 124, Width = 300, Height = 18, Text = "Папка установки:" };
            dirBox = new TextBox { Left = 20, Top = 146, Width = 380, Text = dir };
            browse = new Button { Left = 410, Top = 144, Width = 90, Height = 27, Text = "Обзор…" };
            browse.Click += delegate
            {
                using (var f = new FolderBrowserDialog())
                {
                    f.Description = "Куда установить игру";
                    if (f.ShowDialog(this) == DialogResult.OK)
                        dirBox.Text = Path.Combine(f.SelectedPath, Installer.SafeName(pkg.Meta.Name));
                }
            };
            cbDesktop = new CheckBox { Left = 20, Top = 182, Width = 300, Text = "Ярлык на рабочем столе", Checked = desktop };
            cbStart = new CheckBox { Left = 20, Top = 206, Width = 300, Text = "Ярлык в меню «Пуск»", Checked = startMenu };

            bar = new ProgressBar { Left = 20, Top = 242, Width = 480, Height = 20, Minimum = 0, Maximum = 100 };
            status = new Label { Left = 20, Top = 268, Width = 480, Height = 18, AutoEllipsis = true, Text = "" };

            installBtn = new Button { Left = 310, Top = 290, Width = 90, Height = 30, Text = "Установить" };
            cancelBtn = new Button { Left = 410, Top = 290, Width = 90, Height = 30, Text = "Отмена" };
            installBtn.Click += OnInstallClick;
            cancelBtn.Click += delegate
            {
                if (working) { cancelRequested = true; status.Text = "Отмена…"; }
                else Close();
            };

            Controls.AddRange(new Control[] { title, subLbl, note, dirLbl, dirBox, browse, cbDesktop, cbStart, bar, status, installBtn, cancelBtn });
            ResumeLayout(false);

            if (auto)
            {
                dirBox.Visible = browse.Visible = cbDesktop.Visible = cbStart.Visible = false;
                dirLbl.Text = "Папка установки: " + dir;
                installBtn.Visible = false;
                Shown += delegate { StartInstall(); };
            }
        }

        private void Ui(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            if (finished)
            {
                try { Installer.LaunchGame(pkg.Meta, installedDir); } catch (Exception ex) { MessageBox.Show(ex.Message); }
                Close();
                return;
            }
            StartInstall();
        }

        private void StartInstall()
        {
            if (working) return;
            string dir = dirBox.Text.Trim();
            if (dir.Length == 0) { MessageBox.Show("Укажите папку установки."); return; }

            var opt = new InstallOptions { Dir = dir, Desktop = cbDesktop.Checked, StartMenu = cbStart.Checked, Verify = verify };
            working = true;
            cancelRequested = false;
            installBtn.Enabled = false;
            browse.Enabled = dirBox.Enabled = cbDesktop.Enabled = cbStart.Enabled = false;
            bar.Value = 0;

            var t = new Thread(() =>
            {
                Exception err = null;
                try
                {
                    Installer.Install(pkg, opt,
                        (p, text) => Ui(() => { bar.Value = Math.Max(0, Math.Min(100, p)); status.Text = text; }),
                        () => cancelRequested);
                }
                catch (Exception ex) { err = ex; }
                Ui(() => Finished(err, opt.Dir));
            });
            t.IsBackground = true;
            t.Start();
        }

        private void Finished(Exception err, string dir)
        {
            working = false;
            if (err == null)
            {
                finished = true;
                installedDir = Path.GetFullPath(dir);
                bar.Value = 100;
                status.Text = "Готово! Игра установлена.";
                installBtn.Text = "Запустить";
                installBtn.Enabled = true;
                installBtn.Visible = true;
                cancelBtn.Text = "Закрыть";
                return;
            }

            if (err is OperationCanceledException) status.Text = "Установка отменена.";
            else
            {
                Installer.Log("Ошибка установки: " + err);
                status.Text = "Ошибка.";
                MessageBox.Show(err.Message, "Auto-setuper", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            if (auto) { cancelBtn.Text = "Закрыть"; return; }
            installBtn.Enabled = true;
            browse.Enabled = dirBox.Enabled = cbDesktop.Enabled = cbStart.Enabled = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working)
            {
                cancelRequested = true;
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }
    }
}
