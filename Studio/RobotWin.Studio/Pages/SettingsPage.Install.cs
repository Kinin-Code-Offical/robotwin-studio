using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [kurulum-yonetici] Settings → Updates: the copy checked file by file against what its setup installed
    /// (install.files), repaired by its own setup, its install records saved for a report, and the downloads' speed limit.
    /// </summary>
    public partial class SettingsPage
    {
        private FrameworkElement InstallCheckRow(Updates.InstallInfo info)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var check = new Button { Content = "Denetle" };
            var repair = new Button { Content = "Onar", Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(8, 0, 0, 0) };
            var log = new Button { Content = "Günlüğü kaydet…", Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(8, 0, 0, 0) };
            var state = new TextBlock { Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            row.Children.Add(check);
            row.Children.Add(repair);
            row.Children.Add(log);
            panel.Children.Add(row);
            panel.Children.Add(state);

            check.Click += async (_, _) =>
            {
                var lists = Updates.InstallCheck.Read(info.AppDirectory);
                if (lists == null)
                {
                    state.Text = "Kurulumun dosya listesi yok";
                    return;
                }

                int total = lists.Values.Sum(l => l.Count);
                check.IsEnabled = false;
                state.ClearValue(TextBlock.ForegroundProperty);
                state.ToolTip = null;
                var progress = new Progress<int>(n => state.Text = string.Format(CultureInfo.InvariantCulture, "Denetleniyor · {0} / {1} dosya", n, total));
                List<Updates.InstallCheck.Damage> damaged;
                try
                {
                    damaged = await Task.Run(() => Updates.InstallCheck.Verify(info.AppDirectory, lists, progress));
                }
                finally
                {
                    check.IsEnabled = true;
                }

                if (damaged.Count == 0)
                {
                    state.Text = string.Format(CultureInfo.InvariantCulture, "Kurulum sağlam · {0} dosya", total);
                    state.Foreground = (Brush)FindResource("B.Success");
                    return;
                }

                state.Text = string.Join(" · ", damaged.Select(d => string.Format(CultureInfo.InvariantCulture, "{0}: eksik ya da bozuk dosya: {1}", Updates.InstallProfile.NameOf(d.Component), d.Files)));
                state.Foreground = (Brush)FindResource("B.Warning");
                state.ToolTip = string.Join("\n", damaged.Select(d => d.First));
            };

            repair.Click += (_, _) =>
            {
                var owner = Window.GetWindow(this);
                if (Dialog.Show(owner, "Kurulum onarılsın mı?", "RobotWin Studio kapanıp eksik ya da bozuk bileşenleriyle yeniden kurulacak ve yeniden açılacak.",
                        "Onar ve yeniden başlat", "Vazgeç") != 0) return;
                var shell = Application.Current.MainWindow as MainWindow;
                if (shell != null && !shell.ConfirmCloseAll()) return;
                try
                {
                    Updates.InstallEnvironment.StartRepair(info);
                }
                catch (Updates.UpdateException ex)
                {
                    Dialog.Show(owner, "Onarım başlatılamadı", ex.Message, "Tamam");
                    return;
                }

                // the setup waits for this process to close before it changes anything
                shell?.ForceClose();
                Application.Current.Shutdown();
            };

            log.Click += (_, _) => SaveInstallLog(info, state);
            return panel;
        }

        /// <summary>install.json, install.log, install.files and the setup's last log in one ZIP (for a report).</summary>
        private void SaveInstallLog(Updates.InstallInfo info, TextBlock state)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = "RobotWinStudio-kurulum-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".zip",
                Filter = "ZIP (*.zip)|*.zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            var files = new List<(string Path, string Name)>();
            foreach (string name in new[] { "install.json", "install.log", "install.files" })
                files.Add((Path.Combine(info.AppDirectory, name), name));
            files.Add((Path.Combine(Path.GetTempPath(), "RobotWinStudio-Setup.log"), "RobotWinStudio-Setup.log"));
            try
            {
                if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                using var zip = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create);
                int added = 0;
                foreach (var (path, name) in files)
                {
                    if (!File.Exists(path)) continue;
                    zip.CreateEntryFromFile(path, name);
                    added++;
                }

                state.ClearValue(TextBlock.ForegroundProperty);
                state.ToolTip = null;
                state.Text = string.Format(CultureInfo.InvariantCulture, "{0} dosya kaydedildi · {1}", added, dlg.FileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                state.Text = ex.Message;
                state.Foreground = (Brush)FindResource("B.Danger");
            }
        }

        /// <summary>
        /// [kurulum-yan-yana] The copies on this computer (the main installation and those beside it), when there is more
        /// than this one: each opens with its button.
        /// </summary>
        private FrameworkElement? InstalledCopiesRow(Updates.InstallInfo info)
        {
            var copies = Updates.InstallEnvironment.InstalledCopies();
            if (copies.Count < 2) return null;
            var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            panel.Children.Add(new TextBlock { Text = "Bu bilgisayarda", Margin = new Thickness(0, 0, 0, 6), Foreground = (Brush)FindResource("B.TextSecondary") });
            foreach (var (version, folder, side) in copies)
            {
                var row = new DockPanel { Margin = (Thickness)FindResource("Gap.Row") };
                bool self = Updates.UpdateLogic.SamePath(folder, info.AppDirectory);
                if (!self)
                {
                    string exe = Path.Combine(folder, "RobotWinStudio.exe");
                    var open = new Button { Content = "Aç", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(10, 2, 10, 2) };
                    open.Click += (_, _) =>
                    {
                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder });
                        }
                        catch (System.ComponentModel.Win32Exception ex)
                        {
                            Dialog.Show(Window.GetWindow(this), "Açılamadı", ex.Message, "Tamam");
                        }
                    };
                    DockPanel.SetDock(open, Dock.Right);
                    row.Children.Add(open);
                }

                row.Children.Add(new TextBlock
                {
                    Text = version + (side ? " · yan yana" : string.Empty) + (self ? " · bu kopya" : string.Empty) + " · " + folder,
                    Style = (Style)FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
                });
                panel.Children.Add(row);
            }

            return panel;
        }

        /// <summary>The update's download speed limit (KB/s, 0 none): typed, kept when the box is left or Enter pressed.</summary>
        private FrameworkElement DownloadLimitRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(new TextBlock { Text = "İndirme hızı sınırı", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var box = new TextBox
            {
                Width = 80, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Text = S.UpdateDownloadLimitKBps.ToString(CultureInfo.InvariantCulture), ToolTip = "0: sınırsız"
            };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = "KB/s", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Foreground = (Brush)FindResource("B.TextSecondary") });
            void Commit()
            {
                if (int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int kb) && kb >= 0)
                {
                    S.UpdateDownloadLimitKBps = Math.Min(kb, 10_000_000);
                    S.Save();
                }

                box.Text = S.UpdateDownloadLimitKBps.ToString(CultureInfo.InvariantCulture);
            }

            box.LostKeyboardFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Commit();
                e.Handled = true;
            };
            return row;
        }
    }
}
