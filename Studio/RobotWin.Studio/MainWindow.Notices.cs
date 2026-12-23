using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [ui-bildirim] The notices: the newest in the bottom-right corner (it goes by itself, later when it offers an action, and
    /// not while the pointer is on it), the bell in the status bar counting those not seen, its list the last 200 with their
    /// times and, while they can still be taken, their actions (Undo).
    /// </summary>
    public partial class MainWindow
    {
        private DispatcherTimer? _toastTimer;
        private Notice? _shownNotice;

        /// <summary>When the list last closed: a click on the bell that closed it (the popup closes on the press) must not open it again.</summary>
        private DateTime _noticeListClosed;

        private void InitNotices()
        {
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _toastTimer.Tick += (_, _) =>
            {
                if (NoticeToast.IsMouseOver) return;   // read to the end first
                HideNoticeToast();
            };
            Notices.Raised += n => Dispatcher.BeginInvoke(new Action(() => ShowNoticeToast(n)));
            Notices.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateNoticeBell();
                if (_shownNotice is { ActionLabel: not null, Spent: true }) HideNoticeToast();   // [montaj-ortami] done another way: it goes
            }));
            NoticePopup.Closed += (_, _) =>
            {
                _noticeListClosed = DateTime.UtcNow;
                Notices.MarkSeen();
            };
            UpdateNoticeBell();
        }

        private static Brush KindBrush(NoticeKind kind) => (Brush)Application.Current.FindResource(kind switch
        {
            NoticeKind.Error => "B.Danger",
            NoticeKind.Warning => "B.Warning",
            NoticeKind.Success => "B.Success",
            _ => "B.Info",
        });

        private void ShowNoticeToast(Notice n)
        {
            _shownNotice = n;
            NoticeToastText.Text = Lang.T(n.Text);
            NoticeToastMark.Fill = KindBrush(n.Kind);
            NoticeToastAction.Visibility = n.CanAct || n.Detail != null ? Visibility.Visible : Visibility.Collapsed;
            NoticeToastAction.Content = n.ActionLabel != null ? Lang.T(n.ActionLabel) : n.Detail != null ? Lang.T("Ayrıntı") : null;
            NoticeToast.Visibility = Visibility.Visible;
            _toastTimer!.Interval = TimeSpan.FromSeconds(n.Kind >= NoticeKind.Warning ? 15 : n.CanAct ? 10 : 6);   // a warning or an error stays to be read
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void HideNoticeToast()
        {
            _toastTimer?.Stop();
            NoticeToast.Visibility = Visibility.Collapsed;
            _shownNotice = null;
        }

        private void OnNoticeToastClose(object sender, RoutedEventArgs e) => HideNoticeToast();

        private void OnNoticeToastAction(object sender, RoutedEventArgs e)
        {
            var n = _shownNotice;
            HideNoticeToast();
            if (n is { ActionLabel: null, Detail: { } detail })
            {
                Dialog.Detail(this, Lang.T(n.Text), detail);
                return;
            }

            if (n != null && !Notices.Act(n)) W.Status = "Bu artık geri alınamıyor: ardından başka bir değişiklik yapıldı";
        }

        private void UpdateNoticeBell()
        {
            int unseen = Notices.Unseen;
            NoticeCountBadge.Visibility = unseen > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoticeCount.Text = unseen > 99 ? "99+" : unseen.ToString(System.Globalization.CultureInfo.CurrentCulture);
            NoticeCountBadge.Background = KindBrush(Notices.UnseenWorst ?? NoticeKind.Info);
            if (NoticePopup.IsOpen) FillNoticeList();
        }

        private void OnNoticeBell(object sender, RoutedEventArgs e)
        {
            // the press on the bell already closed an open list (StaysOpen false): this click is that closing, not a new opening
            if ((DateTime.UtcNow - _noticeListClosed).TotalMilliseconds < 300) return;
            FillNoticeList();
            NoticePopup.IsOpen = true;
        }

        private void OnNoticesClear(object sender, RoutedEventArgs e)
        {
            Notices.Clear();
            FillNoticeList();
        }

        private void FillNoticeList()
        {
            NoticeList.Children.Clear();
            var all = Notices.History;
            NoticeEmpty.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var n in all)
            {
                var row = new DockPanel { Margin = new Thickness(12, 4, 8, 4) };
                var mark = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = KindBrush(n.Kind), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 10, 0) };
                DockPanel.SetDock(mark, Dock.Left);
                row.Children.Add(mark);
                if (n.CanAct)
                {
                    var act = new Button { Content = Lang.T(n.ActionLabel ?? string.Empty), Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                    act.Click += (_, _) =>
                    {
                        if (!Notices.Act(n)) W.Status = "Bu artık geri alınamıyor: ardından başka bir değişiklik yapıldı";
                        FillNoticeList();
                    };
                    DockPanel.SetDock(act, Dock.Right);
                    row.Children.Add(act);
                }
                else if (n.Detail is { } detail)
                {
                    var more = new Button { Content = Lang.T("Ayrıntı"), Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                    more.Click += (_, _) =>
                    {
                        NoticePopup.IsOpen = false;
                        Dialog.Detail(this, Lang.T(n.Text), detail);
                    };
                    DockPanel.SetDock(more, Dock.Right);
                    row.Children.Add(more);
                }

                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = Lang.T(n.Text), TextWrapping = TextWrapping.Wrap });
                text.Children.Add(new TextBlock { Text = n.Time.ToString("HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture), Style = (Style)FindResource("Text.Caption") });
                row.Children.Add(text);
                NoticeList.Children.Add(row);
            }
        }

        /// <summary>--snapshot --fault notices: a few notices of each kind, the newest in the corner and the list open.</summary>
        /// <summary>[b64-hata-iletileri] What the system really throws for a file another program holds (--fault error-dialog, notices).</summary>
        internal static Exception HeldFile()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "robotwin-" + Guid.NewGuid().ToString("N"), "servo-kol.rwproj");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            try
            {
                using var held = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None);
                System.IO.File.WriteAllText(path, string.Empty);
                return new InvalidOperationException();
            }
            catch (System.IO.IOException ex)
            {
                return ex;
            }
            finally
            {
                System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(path)!, true);
            }
        }

        internal void StageNoticesForSnapshot(bool openList)
        {
            W.Fail("Proje kaydedilemedi", HeldFile());
            Notices.Show("R1 ile C3 serigrafisi üst üste", NoticeKind.Warning);
            Notices.Show("Kart üretime hazır", NoticeKind.Success);
            Notices.Show("3 öğe silindi", NoticeKind.Info, "Geri al", () => true);
            if (openList)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    OnNoticeBell(NoticeBell, new RoutedEventArgs());
                    App.SnapshotTarget = (FrameworkElement)NoticePopup.Child;   // a popup is a window of its own: the picture is of the list
                }), DispatcherPriority.Background);
        }
    }
}
