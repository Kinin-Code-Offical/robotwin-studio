using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio
{
    /// <summary>
    /// [guide] "İlk robotun": an interactive first-run guide that gets a new user from nothing to a working, measured and
    /// saved robot in 5–10 minutes — the ready servo arm, its Arduino code changed, the motors seen moving, the current
    /// measured, the result saved. A card in the corner says what to do and outlines the control to press; each step
    /// notices by itself when it is done (polled twice a second) and moves on; the card's button does it for you.
    /// Offered once on the first start; Başlangıç and Yardım open it again.
    /// </summary>
    public partial class MainWindow
    {
        private sealed class GuideStep
        {
            public string Title = string.Empty;
            public string Text = string.Empty;
            public string? DoText;
            public Action? Do;
            public Func<bool> Done = () => false;
            public Func<FrameworkElement?>? Target;

            /// <summary>Runs when the step is shown (puts the user where the step starts).</summary>
            public Action? Enter;

            /// <summary>[rehber-guncel] How long what the step brought up stays in view before the next step, in seconds (a table to read).</summary>
            public double Look;

            /// <summary>[learning] A step the guide cannot see done (reading a value, an edit of one's own): "Yaptım, sonraki".</summary>
            public bool Manual;

            /// <summary>[adim-kalir] What it opens is only its beginning: the card keeps its text while the learner works there, then "Yaptım, sonraki".</summary>
            public bool Stay;
        }

        /// <summary>[learning] The card's heading: the guide's name ("İLK ROBOTUN", "ÖĞRENME YOLU · DÜZEY 2").</summary>
        private string _guideName = "İLK PROJEN";

        private Border? _guideCard;
        private TextBlock _guideStepText = null!, _guideTitle = null!, _guideBody = null!;
        private Button _guideDo = null!, _guideSkip = null!;
        private StackPanel _guideDots = null!;
        private List<GuideStep> _guide = new List<GuideStep>();
        private int _guideIndex;
        private DispatcherTimer? _guideTimer;
        private GuideHighlight? _guideMark;
        private FrameworkElement? _guideMarked;
        private WorldDocument? _guideWorld;
        private bool _guideUploaded;
        private DateTime _guideStepShown;
        private DateTime? _guideStepDone;

        /// <summary>
        /// First start: [quicksetup] the language, the theme, the interface size and the first-robot guide, once (never during
        /// snapshots or automation). A new language opens the app again, and the guide starts there.
        /// </summary>
        private void OfferGuideOnFirstStart()
        {
            if (Unattended.Active) return;
            if (AppSettings.Current.StartGuideOnNextStart)
            {
                AppSettings.Current.StartGuideOnNextStart = false;
                AppSettings.Current.Save();
                StartGuide();
                return;
            }

            if (AppSettings.Current.FirstRunGuideOffered) return;
            AppSettings.Current.FirstRunGuideOffered = true;
            AppSettings.Current.Save();
            var answer = QuickSetup.Show(this);
            if (answer.Restart)
            {
                AppSettings.Current.StartGuideOnNextStart = answer.StartGuide;
                AppSettings.Current.Save();
                Restart();
                return;
            }

            if (answer.StartGuide) StartGuide();   // [guide] asked once here; later from Yardım › İlk robot rehberi
        }

        /// <summary>Starts (or restarts) the first-robot guide.</summary>
        public void StartGuide() => StartGuide("İLK PROJEN", BuildGuide());

        /// <summary>[learning] Starts a guide on the card: the first robot's, or a level of the learning path.</summary>
        private void StartGuide(string name, List<GuideStep> steps)
        {
            _guideName = name;
            _guideWorld = null;
            _guideUploaded = false;
            _code.Uploaded -= OnGuideUpload;
            _code.Uploaded += OnGuideUpload;
            _guide = steps;
            _guideIndex = 0;
            ShowGuideCard();
            ShowGuideStep();
            _guideTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            _guideTimer.Tick -= OnGuideTick;
            _guideTimer.Tick += OnGuideTick;
            _guideTimer.Start();
        }

        private void OnGuideUpload(Pages.CodeTarget target)
        {
            if (GuideUno() is { } uno && target.Key == "w:" + uno.Id) _guideUploaded = true;
        }

        /// <summary>
        /// [k27] The guide's servo arm: the one its first step opened, or one the user opened by hand (from the templates,
        /// or with the first step skipped), the active world first. The guide used to know its world only by the first step's
        /// button, so every later step waited for nothing and its "do it for me" did nothing or saved another document.
        /// </summary>
        private WorldDocument? GuideWorld()
        {
            bool Open(WorldDocument? w) => w != null && W.Documents.Any(d => d.World == w);
            if (Open(_guideWorld)) return _guideWorld;
            var arm = W.ActiveWorld is { } active && IsServoArm(active) ? active : W.Documents.Select(d => d.World).FirstOrDefault(w => w != null && IsServoArm(w));
            _guideWorld = arm;
            return arm;
        }

        /// <summary>A world like the servo-arm template: an Arduino Uno and two SG90 servos.</summary>
        private static bool IsServoArm(WorldDocument w) =>
            w.Objects.Any(o => o.PartId == "arduino-uno") && w.Objects.Count(o => o.PartId == "servo-sg90") >= 2;

        /// <summary>[k27] The guide's world, opening the servo arm first when there is none (a later step's "do it for me").</summary>
        private WorldDocument? EnsureGuideWorld()
        {
            if (GuideWorld() is { } w) return w;
            OpenGuideArm();
            return GuideWorld();
        }

        private void OpenGuideArm()
        {
            if (Examples.WorldTemplates.Find("servo-arm") is not { } t) return;
            var world = t.Build();
            NewWorld(world);
            _guideWorld = world;
        }

        private void ActivateGuideWorld()
        {
            if (EnsureGuideWorld() is { } gw && W.Documents.FirstOrDefault(d => d.World == gw) is { } doc) W.Activate(doc);
        }

        /// <summary>The Arduino Uno of the guide's servo arm.</summary>
        private WorldObject? GuideUno() => GuideWorld()?.Objects.FirstOrDefault(o => o.PartId == "arduino-uno");

        private bool GuideWorldRunning(double seconds) =>
            GuideWorld() is { } gw && W.ActiveWorld == gw && _world.SimulationState.State == SimState.Running && _world.SimulationState.Time >= seconds;

        private static readonly Regex StepValue = new Regex(@"\bstep\s*=\s*(\d+)", RegexOptions.Compiled);

        private List<GuideStep> BuildGuide() => new List<GuideStep>
        {
            new GuideStep
            {
                Title = "Hazır servo kolunu açın",
                Text = "Arduino Uno'nun iki SG90 servoyu sürdüğü iki eklemli bir kol. Uno kendi yazılımıyla çalışır, servolar gerçek fizikle döner.",
                DoText = "Servo kolu aç",
                Do = OpenGuideArm,
                Done = () => GuideWorld() != null
            },
            new GuideStep
            {
                Title = "Çalıştırın ve izleyin",
                Text = "Üstteki ▶ düğmesine basın (F5). Arduino kodu çalışır, omuz 0–180° tarar, dirsek onu izler.",
                DoText = "Çalıştır",
                Do = () =>
                {
                    ActivateGuideWorld();
                    RunWorld();
                },
                Done = () => GuideWorldRunning(2.0),
                Target = () => _world.RunButtonElement
            },
            new GuideStep
            {
                Title = "Kodu açın",
                Text = "Gezginde Arduino'nun altındaki Kod'a tıklayın: kolun kodu açılır. İki servoya 50 Hz'lik darbeler gönderen kısa bir çizimdir.",
                DoText = "Kod'a geç",
                Do = () =>
                {
                    EnsureGuideWorld();
                    if (GuideUno() is { } uno)
                    {
                        Navigate("code");
                        _code.ShowBoard("w:" + uno.Id);
                    }
                },
                Done = () => _current == "code" && GuideUno() is { } uno && _code.CurrentTarget?.Key == "w:" + uno.Id,
                Target = () => StageTarget("code")
            },
            new GuideStep
            {
                Title = "Kodu değiştirin",
                Text = "23. satırdaki “int angle = 0, step = 2;” içinde 2 seçili: 6 yazın. Kol her adımda 6° döner, üç kat hızlı tarar.",
                DoText = "Benim yerime değiştir",
                Enter = () => _code.SelectInEditor(StepValue, 1),
                Do = () => _code.ReplaceInEditor(StepValue, "step = 6"),
                Done = () => _current == "code" && StepValue.Match(_code.EditorText) is { Success: true } m && m.Groups[1].Value != "2"
            },
            new GuideStep
            {
                Title = "Karta yükleyin",
                Text = "Üstteki ▶ düğmesine basın (F5). Kod derlenir, Uno'ya yüklenir ve dünya baştan çalışır: kol artık hızlı tarar.",
                DoText = "Yükle ve çalıştır",
                Do = () => _code.Upload(),
                Done = () => _guideUploaded && GuideWorldRunning(1.0),
                Target = () => _code.UploadButtonElement
            },
            new GuideStep
            {
                Title = "Akımı ölçün",
                Text = "Alttaki Ölçüm'ü açın. Her kablonun akımı canlı görünür; servoların 5V kabloları kol hareket ederken birkaç yüz mA çeker.",
                DoText = "Sekmeyi aç",
                Look = 7,
                Do = () =>
                {
                    if (_current != "world") Navigate("world");
                    _world.ShowCables();
                },
                Done = () => _current == "world" && _world.CablesShowing && GuideWorldRunning(0.5),
                Target = () => _world.CablesChipElement
            },
            new GuideStep
            {
                Title = "Kaydedin",
                Text = "Ctrl+S ile kaydedin: dünya, değiştirdiğiniz kodla birlikte bir .rwworld dosyasında saklanır.",
                DoText = "Kaydet…",
                Do = () =>
                {
                    ActivateGuideWorld();
                    OnSave(this, new RoutedEventArgs());
                },
                Done = () => GuideWorld() is { } gw && W.Documents.FirstOrDefault(d => d.World == gw) is { FilePath: not null, IsDirty: false },
                Target = () => SaveButton
            },
            new GuideStep
            {
                Title = "Tebrikler, ilk projeniz çalıştı!",
                Text = "Kol çalıştıkça taban yavaşça kayar: masaya vidalı değildir, hızlı kolun tepkisi onu yürütür. Tabanı seçip Özellikler'de Yerinde sabit'i açarsanız yerinde durur. " +
                       "Sırada: Yeni proje ile kendi devrenizi çizin, gövdesini Parça'da modelleyin, hepsini Montaj'da birleştirin.",
                DoText = "Bitir",
                Do = CloseGuide
            }
        };

        private void ShowGuideCard()
        {
            if (_guideCard != null)
            {
                _guideCard.Visibility = Visibility.Visible;
                return;
            }

            var close = new Button { Content = "✕", Style = (Style)FindResource("Btn.Icon"), Width = 26, Height = 26, ToolTip = "Rehberi kapat", HorizontalAlignment = HorizontalAlignment.Right };
            close.Click += (_, _) => CloseGuide();
            _guideStepText = new TextBlock { Style = (Style)FindResource("Text.Overline"), VerticalAlignment = VerticalAlignment.Center };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(_guideStepText);
            head.Background = System.Windows.Media.Brushes.Transparent;
            head.Cursor = System.Windows.Input.Cursors.SizeAll;
            _guideTitle = new TextBlock { FontSize = Shell.TypeScale.Subtitle, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            _guideTitle.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            _guideBody = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Text.Body"), Margin = new Thickness(0, 0, 0, 12) };
            _guideDo = new Button { Style = (Style)FindResource("Btn.Primary"), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left };
            _guideDo.Click += (_, _) =>
            {
                if (_guideIndex < _guide.Count) _guide[_guideIndex].Do?.Invoke();
            };
            _guideSkip = new Button { Content = "Bu adımı atla", Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
            _guideSkip.Click += (_, _) => NextGuideStep();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_guideDo);
            buttons.Children.Add(_guideSkip);
            _guideDots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var body = new StackPanel();
            body.Children.Add(head);
            body.Children.Add(_guideTitle);
            body.Children.Add(_guideBody);
            body.Children.Add(buttons);
            body.Children.Add(_guideDots);
            _guideCard = new Border
            {
                Child = body,
                Width = 380,
                Padding = new Thickness(16, 12, 16, 14),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 18, 18)
            };
            _guideCard.SetResourceReference(Border.BackgroundProperty, "B.Raised");
            _guideCard.SetResourceReference(Border.BorderBrushProperty, "B.Accent");   // flat: an accent edge, no shadow
            Panel.SetZIndex(_guideCard, 80);
            Grid.SetRow(_guideCard, 1);
            Root.Children.Add(_guideCard);
            MoveByHead(_guideCard, head);
        }

        /// <summary>[rehber-guncel] The card taken by its head and put elsewhere in the window: it lay over the very panel a step spoke of.</summary>
        private void MoveByHead(FrameworkElement card, UIElement head)
        {
            var at = new System.Windows.Media.TranslateTransform();
            card.RenderTransform = at;
            Point from = default;
            Vector start = default;
            FrameworkElement Host() => card.Parent as FrameworkElement ?? Root;
            head.MouseLeftButtonDown += (_, e) =>
            {
                from = e.GetPosition(Host());
                start = new Vector(at.X, at.Y);
                e.Handled = head.CaptureMouse();
            };
            head.MouseMove += (_, e) =>
            {
                if (!head.IsMouseCaptured) return;
                var host = Host();
                var d = e.GetPosition(host) - from + start;
                var own = System.Windows.Media.VisualTreeHelper.GetOffset(card);   // where the layout puts it, without the shift
                double top = host == Root ? 48 : 0;   // the title bar stays free
                at.X = Math.Clamp(d.X, -own.X, Math.Max(-own.X, host.ActualWidth - card.ActualWidth - own.X));
                at.Y = Math.Clamp(d.Y, top - own.Y, Math.Max(top - own.Y, host.ActualHeight - card.ActualHeight - own.Y));
            };
            head.MouseLeftButtonUp += (_, _) => head.ReleaseMouseCapture();
            Root.SizeChanged += (_, _) => (at.X, at.Y) = (0, 0);
        }

        /// <summary>
        /// [rehber-onde] The card stands in the window in front: the render window opened over it, and the steps that speak of that
        /// window were hidden under it. There it takes the lower left, away from the settings and the button that starts a render.
        /// </summary>
        private void GuideFollowsFront()
        {
            var front = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
            Panel? host = front == this ? Root : front is Analysis.RenderWindow { Content: Panel p } ? p : null;
            if (_guideCard == null || host == null || _guideCard.Parent == host) return;
            (_guideCard.Parent as Panel)?.Children.Remove(_guideCard);
            Grid.SetRow(_guideCard, host == Root ? 1 : 0);
            _guideCard.HorizontalAlignment = host == Root ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _guideCard.Margin = host == Root ? new Thickness(18) : new Thickness(18, 18, 18, 128);   // clear of the playback row
            if (_guideCard.RenderTransform is System.Windows.Media.TranslateTransform at) (at.X, at.Y) = (0, 0);
            host.Children.Add(_guideCard);
        }

        private void ShowGuideStep()
        {
            if (_guideCard == null || _guideIndex >= _guide.Count) return;
            var step = _guide[_guideIndex];
            int last = _guide.Count - 1;
            _guideStepText.Text = Lang.T(_guideIndex < last ? $"{_guideName} · ADIM {_guideIndex + 1}/{last}" : _guideName);
            _guideTitle.Text = Lang.T(step.Title);
            _guideBody.Text = Lang.T(step.Text);
            _guideDo.Content = Lang.T(step.DoText ?? "Benim yerime yap");
            _guideSkip.Visibility = _guideIndex < last ? Visibility.Visible : Visibility.Collapsed;   // the last card only closes
            GuideButtons(step, begun: false);
            _guideDots.Children.Clear();
            for (int i = 0; i < last; i++)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, i < _guideIndex ? "B.Success" : i == _guideIndex ? "B.Accent" : "B.Border");
                _guideDots.Children.Add(dot);
            }

            _guideStepShown = DateTime.UtcNow;
            _guideStepDone = null;
            try
            {
                step.Enter?.Invoke();
            }
            catch (InvalidOperationException)
            {
            }

            MarkGuideTarget(step);
        }

        private void GuideButtons(GuideStep step, bool begun)
        {
            bool own = step.Do != null && !begun;
            _guideDo.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
            _guideSkip.Margin = new Thickness(own ? 8 : -8, 0, 0, 0);   // alone, its words stand under the text's
            _guideSkip.Content = Lang.T(step.Manual || begun ? "Yaptım, sonraki" : "Bu adımı atla");   // [learning] a step it cannot see
        }

        private void MarkGuideTarget(GuideStep? step)
        {
            var target = step?.Target?.Invoke();
            if (target == _guideMarked && _guideMark != null) return;
            _guideMark?.Remove();
            _guideMark = null;
            _guideMarked = target;
            if (target != null) _guideMark = GuideHighlight.Show(target);
        }

        private void OnGuideTick(object? sender, EventArgs e)
        {
            if (_guideCard == null || _guideCard.Visibility != Visibility.Visible || _guideIndex >= _guide.Count) return;
            GuideFollowsFront();
            var step = _guide[_guideIndex];
            bool done;
            try
            {
                done = step.Done();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NullReferenceException)
            {
                done = false;
            }

            if (step.Stay)
            {
                GuideButtons(step, begun: done);
                MarkGuideTarget(done ? null : step);   // begun, it no longer points at the way there
                return;
            }

            if (!done) _guideStepDone = null;
            else _guideStepDone ??= DateTime.UtcNow;
            if (_guideStepDone is { } at && (DateTime.UtcNow - _guideStepShown).TotalSeconds > 0.6 && (DateTime.UtcNow - at).TotalSeconds >= step.Look) NextGuideStep();
            else MarkGuideTarget(step);   // the control may have appeared (another page) since the step began
        }

        private void NextGuideStep()
        {
            if (_guideIndex >= _guide.Count - 1)
            {
                CloseGuide();
                return;
            }

            _guideIndex++;
            ShowGuideStep();
        }

        /// <summary>
        /// --snapshot --fault guide-e2e: walks the guide through the real app — each step's "do it for me", then waits
        /// for the step to notice it is done (the code really compiles with arduino-cli and runs; the world is saved to a
        /// temporary file). Results go to a log; the snapshot shows the card at the end.
        /// </summary>
        internal async void RunGuideCheck(string logPath, int steps = int.MaxValue, bool byHand = false)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            try
            {
                StartGuide();
                _guideTimer?.Stop();   // driven step by step here
                int first = 0;
                if (byHand)
                {
                    // [k27] guide-e2e-hand: the arm opened from the templates by hand and the first step skipped, as a user may
                    if (Examples.WorldTemplates.Find("servo-arm") is { } t) NewWorld(t.Build());
                    NextGuideStep();
                    first = 1;
                    log.AppendLine("--  1. servo kolu elle açıldı, adım atlandı");
                }

                for (int i = first; i < Math.Min(_guide.Count - 1, steps); i++)
                {
                    var step = _guide[_guideIndex];
                    if (step.Title == "Kaydedin" && GuideWorld() is { } gw && W.Documents.FirstOrDefault(d => d.World == gw) is { } doc)
                    {
                        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "robotwin-guide-e2e", "servo-kol.rwworld");
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                        W.SaveWorld(doc, path);   // what Ctrl+S does after the file dialog
                    }
                    else
                    {
                        step.Do?.Invoke();
                    }

                    var start = DateTime.UtcNow;
                    while (!step.Done() && (DateTime.UtcNow - start).TotalSeconds < 60) await System.Threading.Tasks.Task.Delay(250);
                    bool ok = step.Done();
                    if (!ok) failures++;
                    log.AppendLine($"{(ok ? "OK  " : "FAIL")} {i + 1}. {step.Title} ({(DateTime.UtcNow - start).TotalSeconds:F1} s)" + (ok ? string.Empty : " — " + W.Status));
                    if (!ok) break;
                    NextGuideStep();
                }
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            System.IO.File.WriteAllText(logPath, log.ToString());
            if (_guideCard?.Visibility == Visibility.Visible) _guideTimer?.Start();   // stopped part-way: the card goes on as it does for the user (it outlines its control)
        }

        private void CloseGuide()
        {
            _guideTimer?.Stop();
            _guideMark?.Remove();
            _guideMark = null;
            _guideMarked = null;
            _code.Uploaded -= OnGuideUpload;
            if (_guideCard != null) _guideCard.Visibility = Visibility.Collapsed;
        }
    }
}
