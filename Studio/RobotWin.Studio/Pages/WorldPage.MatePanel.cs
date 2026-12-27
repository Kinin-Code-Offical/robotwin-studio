using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [bag-secim] The mate panel, open while the mate tool is in hand: what a pick may take, the two ends (each picked again by
    /// clicking it, or made a reference between two faces, edges or points of its part), the relations as icons in fixed places,
    /// the value, and what the mates leave free. The parts are shown where the mate would put them; the document changes with Ekle.
    /// docs/gelistirici/tasarim/bag-paneli.md.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>One end of the mate being made.</summary>
        private sealed class MateEnd
        {
            public MateEnd(MateFeature feature, SurfaceSpot? spot) => (Feature, Spot) = (feature, spot);

            public string Part => Feature.Object;
            public MateFeature Feature;

            /// <summary>What of the surface was picked; null for a reference, which is no place on it.</summary>
            public SurfaceSpot? Spot;

            /// <summary>[ara-referans] The next pick on this part is joined with this one.</summary>
            public bool Joins;

            /// <summary>What was picked first, where this end is a reference, and what else it could be.</summary>
            public (MateFeature Feature, SurfaceSpot? Spot)? First;

            public IReadOnlyList<MateFeature> Others = Array.Empty<MateFeature>();
        }

        private static readonly (MateKind Kind, string Icon)[] MateIcons =
        {
            (MateKind.Mate, "I.MateFace"), (MateKind.Flush, "I.MateFlush"), (MateKind.Concentric, "I.MateConcentric"), (MateKind.Coincident, "I.MateCoincident"),
            (MateKind.Parallel, "I.MateParallel"), (MateKind.Perpendicular, "I.MatePerpendicular"), (MateKind.Distance, "I.Dimension"), (MateKind.Angle, "I.MateAngle"),
            (MateKind.Symmetric, "I.Mirror"), (MateKind.Width, "I.MateWidth"), (MateKind.Gear, "I.MateGear"),
        };

        private readonly MateEnd?[] _mateEnds = new MateEnd?[4];
        private int _mateAt;               // the end the next pick is for
        private MateKind? _mateKind;       // chosen by hand; null: the likely one
        private bool _mateRange, _mateTurned;
        private double? _mateValue, _mateValue2;   // m or degrees (teeth for a gear); null: as the parts stand
        private WorldMate? _mateEdited;    // a mate of the document being changed
        private MateResult? _mateShown;    // what the preview came to
        private WorldDocument? _mateShownIn;
        private int _mateTurn;

        /// <summary>The preview being worked out (beside the window); done when the view shows it.</summary>
        private Task _mateWork = Task.CompletedTask;

        private Border? _matePanel;
        private StackPanel? _mateRows, _mateValues;
        private Theme.Segmented? _mateFilter;
        private readonly Dictionary<MateKind, ToggleButton> _mateButtons = new Dictionary<MateKind, ToggleButton>();
        private TextBlock? _mateName, _mateSays;
        private ToggleButton? _mateRangeButton;
        private Button? _mateFlip, _mateOk;
        private string _mateValuesOf = string.Empty;

        // ------------------------------------------------------------------ open and close

        private void OpenMatePanel()
        {
            if (_matePanel == null) BuildMatePanel();
            Scene.SpotWanted = SpotFilter.Any;
            _mateFilter!.Select(nameof(SpotFilter.Any));
            MateChanged();
        }

        private void CloseMatePanel()
        {
            ForgetMate();
            if (_matePanel != null) Scene.Children.Remove(_matePanel);
            _matePanel = null;
            Scene.MarkSpots(Array.Empty<SpotMark>());
            Scene.SpotOnly = null;
            Scene.SpotWanted = SpotFilter.Any;
            Scene.ShowPoses(null);
        }

        /// <summary>Nothing picked and nothing chosen.</summary>
        private void ForgetMate()
        {
            Array.Clear(_mateEnds);
            (_mateAt, _mateKind, _mateRange, _mateTurned, _mateValue, _mateValue2, _mateEdited, _mateShown) = (0, null, false, false, null, null, null, null);
            _mateTurn++;
        }

        /// <summary>[bag-duzenle] A mate of the document in the panel: its relation, its ends and its value change there, as one step.</summary>
        private void EditMate(WorldMate mate)
        {
            if (World?.IsAssembly != true) return;
            SetTool(WorldTool.Mate);
            ForgetMate();
            _mateEdited = mate;
            (_mateKind, _mateRange) = mate.Kind switch
            {
                MateKind.LimitDistance => (MateKind.Distance, true),
                MateKind.LimitAngle => (MateKind.Angle, true),
                _ => (mate.Kind, false)
            };
            (_mateValue, _mateValue2) = (mate.Value, mate.Value2);
            int i = 0;
            foreach (var f in mate.Features) _mateEnds[i++] = new MateEnd(f.Clone(), SpotOf(f));
            _mateAt = 1;
            MateChanged();
            _matePanel?.Focus();
        }

        // the face or the edge a stored end lies on, to show it as it was picked
        private SurfaceSpot? SpotOf(MateFeature f)
        {
            if (f.Kind == MateFeatureKind.Point || Scene.SurfaceMapOf(f.Object) is not { IsCompletedSuccessfully: true, Result: { } map }) return null;
            if (f.Kind == MateFeatureKind.Plane)
                return map.FaceAt(f.Origin, f.Direction) is { Kind: SurfaceSpotKind.Face } face && Math.Abs(face.Direction.Dot(f.Direction)) > 0.9999 && Math.Abs((face.At - f.Origin).Dot(f.Direction)) < 1e-6 ? face : null;
            return map.Faces().Where(s => s.Kind == SurfaceSpotKind.Wall).Concat(map.Edges()).FirstOrDefault(s =>
                Math.Abs(s.Direction.Dot(f.Direction)) > 0.9999 && (s.At - f.Origin).Length < 1e-6);
        }

        // ------------------------------------------------------------------ picking

        private void OnSpot(PickedSpot spot)
        {
            if (Scene.Tool == WorldTool.Measure)
            {
                OnMeasureSpot(spot);
                return;
            }

            if (World?.Find(spot.Id) is not { } part) return;
            int at = _mateAt;
            var picked = spot.Spot.Of(spot.Id);
            if (_mateEnds[at] is { Joins: true } joined && joined.Part == spot.Id)
            {
                var first = joined.First ?? (joined.Feature, joined.Spot);
                var between = MateReference.Between(first.Feature, picked);
                if (between.Count == 0)
                {
                    W.Status = Lang.T("Bu ikisi arasında referans yok");
                    return;
                }

                (joined.First, joined.Others, joined.Feature, joined.Spot, joined.Joins) = (first, between, between[0], null, false);
                NextEnd();
                MateChanged();
                return;
            }

            // a relation's two ends are two parts: picked on the other's part, it takes the other's place
            if (at < 2 && _mateEnds[1 - at] is { } other && other.Part == spot.Id)
            {
                _mateEnds[1 - at] = new MateEnd(picked, spot.Spot);
                if (at == 0) _mateEnds[0] = null;
                MateChanged();
                return;
            }

            if (at >= 2 && picked.Kind != MateFeatureKind.Plane)
            {
                W.Status = Lang.T("Yüz gerekli");
                return;
            }

            _mateEnds[at] = new MateEnd(picked, spot.Spot);
            if (_mateEdited == null) _mateValue = _mateValue2 = null;   // as the parts stand, measured on what is picked now
            W.Status = Lang.ObjectName(part.Name) + " · " + Lang.T(FeatureName(picked));
            NextEnd();
            MateChanged();
        }

        private int EndsNeeded => EndsOf(ChosenKind());

        private static int EndsOf(MateKind? kind) => kind switch { MateKind.Symmetric => 3, MateKind.Width => 4, _ => 2 };

        // the first end still empty; with all of them there, a further pick is for the last
        private void NextEnd()
        {
            for (int i = 0; i < EndsNeeded; i++)
                if (_mateEnds[i] == null)
                {
                    _mateAt = i;
                    return;
                }

            _mateAt = Math.Min(Math.Max(_mateAt, 1), EndsNeeded - 1);
        }

        /// <summary>The relation: the one chosen while it can join what is picked, else the one the picks most likely mean.</summary>
        private MateKind? ChosenKind()
        {
            if (_mateEnds[0] is not { } a || _mateEnds[1] is not { } b) return _mateKind;
            if (_mateKind is { } kind && WorldMates.Fits(kind, a.Feature.Kind, b.Feature.Kind)) return kind;
            if (World is not { } world || world.Find(a.Part) == null || world.Find(b.Part) == null) return null;
            var likely = WorldMates.Likely(a.Feature.Kind, Where(world, a.Feature).D, b.Feature.Kind, Where(world, b.Feature).D);
            if (likely is { } l && WorldMates.Fits(l, a.Feature.Kind, b.Feature.Kind)) return l;
            foreach (var (k, _) in MateIcons)
                if (WorldMates.Fits(k, a.Feature.Kind, b.Feature.Kind)) return k;
            return null;
        }

        private MateKind? RangedKind() => ChosenKind() switch
        {
            MateKind.Distance when _mateRange => MateKind.LimitDistance,
            MateKind.Angle when _mateRange => MateKind.LimitAngle,
            var k => k
        };

        /// <summary>The value (m, degrees, teeth): the one typed, else as the parts stand.</summary>
        private (double First, double Second) MateValues(MateKind kind)
        {
            double Now() => World is { } w && _mateEnds[0] is { } a && _mateEnds[1] is { } b ? WorldMates.Now(w, kind, a.Feature, b.Feature) : 0;
            switch (kind)
            {
                case MateKind.Distance: return (_mateValue ?? Math.Round(Now(), 5), 0);
                case MateKind.Angle: return (_mateValue ?? Math.Round(Now(), 2), 0);
                case MateKind.LimitDistance:
                {
                    double now = Math.Round(Now(), 5);
                    return (_mateValue ?? now - 0.01, _mateValue2 ?? now + 0.01);
                }

                case MateKind.LimitAngle:
                {
                    double now = Math.Round(Now(), 1);
                    return (_mateValue ?? Math.Max(0, now - 15), _mateValue2 ?? Math.Min(_mateEnds[0]?.Feature.Kind == _mateEnds[1]?.Feature.Kind ? 180 : 90, now + 15));
                }

                case MateKind.Gear: return (_mateValue ?? 20, _mateValue2 ?? 20);
                case MateKind.Mate or MateKind.Flush or MateKind.Width: return (_mateValue ?? 0, 0);
                default: return (0, 0);
            }
        }

        /// <summary>The mate as the panel has it; null while an end is missing.</summary>
        private WorldMate? DraftMate()
        {
            if (World is not { } world || RangedKind() is not { } kind) return null;
            int ends = EndsOf(kind);
            for (int i = 0; i < ends; i++)
                if (_mateEnds[i] == null || world.Find(_mateEnds[i]!.Part) == null) return null;
            var (value, value2) = MateValues(kind);
            var mate = new WorldMate
            {
                Id = _mateEdited?.Id ?? WorldMates.NewId(world), Robot = _mateEdited?.Robot, PressFit = kind == MateKind.Concentric && _mateEdited?.PressFit == true, Kind = kind,
                A = _mateEnds[0]!.Feature.Clone(), B = _mateEnds[1]!.Feature.Clone(), C = ends > 2 ? _mateEnds[2]!.Feature.Clone() : null, D = ends > 3 ? _mateEnds[3]!.Feature.Clone() : null,
                Value = value, Value2 = value2
            };
            return WorldMates.Fits(mate) ? mate : null;
        }

        // ------------------------------------------------------------------ the preview

        /// <summary>Anything of the draft changed: the panel, the marks in the view, and the parts where the mate would put them.</summary>
        private void MateChanged()
        {
            if (_matePanel == null) return;
            var end = _mateEnds[_mateAt];
            Scene.SpotOnly = end?.Joins == true ? end.Part : null;
            var wanted = _mateAt >= 2 ? SpotFilter.Face : Enum.TryParse(_mateFilter!.Value, out SpotFilter f) ? f : SpotFilter.Any;
            if (Scene.SpotWanted != wanted) Scene.SpotWanted = wanted;
            PreviewMate();
            ShowMateDraft();
        }

        private void PreviewMate()
        {
            int turn = ++_mateTurn;
            if (World is not { } world || DraftMate() is not { } mate)
            {
                _mateShown = null;
                Scene.ShowPoses(null);
                return;
            }

            bool turned = _mateTurned;
            var trial = world.Clone();
            _mateWork = Work();

            async Task Work()
            {
                var was = trial.Objects.ToDictionary(o => o.Id, o => (o.Pose.Position, o.Pose.Orientation));
                MateResult result;
                try
                {
                    result = await Task.Run(() => WorldMates.Put(trial, mate, turned));
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    if (turn == _mateTurn) W.Status = Lang.Of(ex);
                    return;
                }

                if (turn != _mateTurn || _matePanel == null) return;   // the draft went on meanwhile
                (_mateShown, _mateShownIn) = (result, trial);
                if (result.State == MateState.Conflicting) Scene.ShowPoses(null);
                else
                    Scene.ShowPoses(trial.Objects.Where(o => was.TryGetValue(o.Id, out var p) && ((o.Pose.Position - p.Position).Length > 1e-9 || Math.Abs((p.Orientation.Conjugate * o.Pose.Orientation).Normalized().W) < 1 - 1e-13))
                        .ToDictionary(o => o.Id, o => (o.Pose.Position, o.Pose.Orientation)));
                ShowMateDraft();
            }
        }

        /// <summary>The draft becomes the document's, in one step: the parts stand where the view shows them.</summary>
        private bool AddMateDraft()
        {
            if (World is not { } world || DraftMate() is not { } mate) return false;
            bool turned = _mateTurned;
            var trial = world.Clone();
            var tried = WorldMates.Put(trial, mate.Clone(), turned);   // on a copy first: a contradiction leaves no step to undo
            if (tried.State == MateState.Conflicting)
            {
                _mateResult = tried;
                W.Status = MateName(mate.Kind) + ": " + Describe(trial, tried);
                return false;
            }

            bool edits = _mateEdited != null;
            MateResult? r = null;
            Scene.DropPoses();
            ForgetMate();
            Edit(edits ? MateName(mate.Kind) + " değişti" : MateName(mate.Kind), () => r = WorldMates.Put(world, mate, turned));
            _mateResult = r;
            if (r != null) W.Status = MateName(mate.Kind) + ": " + Describe(world, r, mate.B.Object);
            if (edits) SetTool(WorldTool.Select);
            else
            {
                MateChanged();
                Scene.Focus();
            }

            return true;
        }

        /// <summary>The keys of the mate tool: Enter adds, Tab goes on to the next thing under the pointer, Backspace takes the last pick back, Esc all of them.</summary>
        private bool MateKeys(Key key, ModifierKeys mods)
        {
            if (Scene.Tool == WorldTool.Measure) return key == Key.Tab && Scene.NextSpot(mods == ModifierKeys.Shift ? -1 : 1);
            if (Scene.Tool != WorldTool.Mate || _matePanel == null) return false;
            switch (key)
            {
                case Key.Enter:
                    return AddMateDraft();
                case Key.Tab:
                    return Scene.NextSpot(mods == ModifierKeys.Shift ? -1 : 1);
                case Key.Back:
                {
                    int last = Array.FindLastIndex(_mateEnds, e => e != null);
                    if (last < 0) return false;
                    _mateEnds[last] = null;
                    _mateAt = last;
                    MateChanged();
                    return true;
                }

                case Key.Escape when _mateEdited == null && (_mateEnds.Any(e => e != null) || _mateKind != null):
                    ForgetMate();
                    MateChanged();
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------ the panel

        private static TextBlock Quiet(string text, string brush = "B.TextSecondary")
        {
            var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        private T IconButton<T>(string icon, string name, double size = 28, double mark = 16) where T : ButtonBase, new()
        {
            var b = new T { Width = size, Height = size, ToolTip = Lang.T(name), Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = mark } };
            b.SetResourceReference(StyleProperty, typeof(T) == typeof(ToggleButton) ? "Toggle.Tool" : "Btn.Icon");
            AutomationProperties.SetName(b, Lang.T(name));
            return b;
        }

        private void BuildMatePanel()
        {
            var root = new StackPanel { Width = 252 };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var close = IconButton<Button>("I.Close", "Kapat", 22, 11);
            close.Click += (_, _) => SetTool(WorldTool.Select);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var title = Quiet(Lang.T("Bağ"), "B.Text");
            title.FontWeight = FontWeights.SemiBold;
            head.Children.Add(title);
            MovesPanel(head);
            root.Children.Add(head);

            _mateFilter = new Theme.Segmented(new (string, string, string?)[]
            {
                (nameof(SpotFilter.Any), "Otomatik", "I.Pointer"), (nameof(SpotFilter.Face), "Yüz", "I.SpotFace"), (nameof(SpotFilter.Edge), "Kenar", "I.SpotEdge"),
                (nameof(SpotFilter.Axis), "Eksen", "I.SpotAxis"), (nameof(SpotFilter.Point), "Nokta, köşe", "I.SpotPoint")
            }, nameof(SpotFilter.Any)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            _mateFilter.Changed += _ => MateChanged();
            root.Children.Add(_mateFilter);

            _mateRows = new StackPanel();
            root.Children.Add(_mateRows);

            var kinds = new UniformGrid { Columns = 6, Margin = new Thickness(0, 8, 0, 6) };
            _mateButtons.Clear();
            foreach (var (kind, icon) in MateIcons)
            {
                var b = IconButton<ToggleButton>(icon, MateName(kind), 34, 20);
                b.Margin = new Thickness(0, 0, 0, 2);
                b.Click += (_, _) =>
                {
                    if (_mateKind != kind) (_mateValue, _mateValue2, _mateTurned) = (null, null, false);   // a length is no angle
                    _mateKind = kind;
                    NextEnd();
                    MateChanged();
                };
                _mateButtons[kind] = b;
                kinds.Children.Add(b);
            }

            root.Children.Add(kinds);

            var line = new DockPanel { MinHeight = 28 };
            _mateFlip = IconButton<Button>("I.FlipSide", "Ters çevir");
            _mateFlip.Click += (_, _) => TurnMate();
            DockPanel.SetDock(_mateFlip, Dock.Right);
            line.Children.Add(_mateFlip);
            _mateRangeButton = IconButton<ToggleButton>("I.Range", "Aralık sınırı");
            _mateRangeButton.Click += (_, _) =>
            {
                _mateRange = _mateRangeButton.IsChecked == true;
                (_mateValue, _mateValue2) = (null, null);
                MateChanged();
            };
            DockPanel.SetDock(_mateRangeButton, Dock.Right);
            line.Children.Add(_mateRangeButton);
            _mateName = Quiet(string.Empty, "B.Text");
            line.Children.Add(_mateName);
            root.Children.Add(line);
            _mateValues = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            _mateValuesOf = string.Empty;
            root.Children.Add(_mateValues);

            var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            _mateOk = new Button { MinWidth = 76 };
            _mateOk.SetResourceReference(StyleProperty, "Btn.Primary");
            _mateOk.Click += (_, _) => AddMateDraft();
            DockPanel.SetDock(_mateOk, Dock.Right);
            foot.Children.Add(_mateOk);
            _mateSays = Quiet(string.Empty);
            _mateSays.TextWrapping = TextWrapping.Wrap;
            _mateSays.FontSize = TypeScale.Caption;
            _mateSays.Margin = new Thickness(0, 0, 8, 0);
            foot.Children.Add(_mateSays);
            root.Children.Add(foot);

            _matePanel = new Border
            {
                Child = root, Padding = new Thickness(12, 10, 12, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Focusable = true, FocusVisualStyle = null,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 56, 0, 0),
            };
            AutomationProperties.SetName(_matePanel, Lang.T("Bağ"));
            _matePanel.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            _matePanel.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            _matePanel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _mateOk.Focus();   // what is typed is taken first
                    AddMateDraft();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Scene.Focus();
                    if (!MateKeys(Key.Escape, ModifierKeys.None)) SetTool(WorldTool.Select);
                    e.Handled = true;
                }
            };
            // the view under it neither lights nor turns
            _matePanel.MouseEnter += (_, _) => Scene.SpotMove(null);
            _matePanel.MouseMove += (_, e) => e.Handled = true;
            _matePanel.MouseDown += (_, e) => e.Handled = true;
            _matePanel.MouseWheel += (_, e) => e.Handled = true;
            Panel.SetZIndex(_matePanel, 960);
            Scene.Children.Add(_matePanel);
        }

        // the panel taken by its head to where it hides nothing
        private void MovesPanel(DockPanel head)
        {
            Point? from = null;
            var was = default(Thickness);
            head.Background = Brushes.Transparent;
            head.MouseLeftButtonDown += (_, e) =>
            {
                if (e.OriginalSource is not (DockPanel or TextBlock)) return;
                (from, was) = (e.GetPosition(Scene), _matePanel!.Margin);
                head.CaptureMouse();
                e.Handled = true;
            };
            head.MouseMove += (_, e) =>
            {
                if (from is not { } at || _matePanel == null) return;
                var by = e.GetPosition(Scene) - at;
                _matePanel.Margin = new Thickness(Math.Max(0, Math.Min(Scene.ActualWidth - _matePanel.ActualWidth, was.Left + by.X)), Math.Max(0, Math.Min(Scene.ActualHeight - 40, was.Top + by.Y)), 0, 0);
            };
            head.MouseLeftButtonUp += (_, _) => head.ReleaseMouseCapture();
            head.LostMouseCapture += (_, _) => from = null;
        }

        private void TurnMate()
        {
            if (RangedKind() is not { } kind) return;
            if (kind == MateKind.Angle) _mateValue = 180 - MateValues(kind).First;
            else _mateTurned = !_mateTurned;
            _mateValuesOf = string.Empty;
            MateChanged();
        }

        /// <summary>The panel's rows, buttons and value as the draft stands, and its ends marked in the view.</summary>
        private void ShowMateDraft()
        {
            if (_matePanel == null || World is not { } world) return;
            var kind = ChosenKind();
            var ranged = RangedKind();
            bool wrong = _mateShown?.State == MateState.Conflicting;
            int ends = EndsOf(kind);

            _mateRows!.Children.Clear();
            for (int i = 0; i < ends; i++) MateRow(world, i, wrong);
            Scene.MarkSpots(Enumerable.Range(0, ends).Where(i => _mateEnds[i] != null)
                .Select(i => new SpotMark(_mateEnds[i]!.Part, _mateEnds[i]!.Spot, _mateEnds[i]!.Feature, (i + 1).ToString(CultureInfo.InvariantCulture), wrong && i < 2)).ToList());

            foreach (var (k, b) in _mateButtons)
            {
                b.IsChecked = k == kind;
                b.IsEnabled = _mateEnds[0] is not { } a || _mateEnds[1] is not { } c || WorldMates.Fits(k, a.Feature.Kind, c.Feature.Kind);
                b.Opacity = b.IsEnabled ? 1 : 0.35;
            }

            _mateName!.Text = kind is { } named ? Lang.T(MateName(named)) : string.Empty;
            _mateRangeButton!.Visibility = kind is MateKind.Distance or MateKind.Angle ? Visibility.Visible : Visibility.Collapsed;
            _mateRangeButton.IsChecked = _mateRange;
            _mateFlip!.Visibility = ranged is { } r && _mateEnds[0] is { } e0 && _mateEnds[1] is { } e1 && (r == MateKind.Angle ? e0.Feature.Kind == e1.Feature.Kind : WorldMates.TurnsOver(r, e0.Feature.Kind, e1.Feature.Kind))
                ? Visibility.Visible : Visibility.Collapsed;
            MateFields(ranged);

            bool ready = _mateShown != null && _mateEnds[0] != null && _mateEnds[1] != null;
            bool still = wrong && Enumerable.Range(0, ends).All(i => _mateEnds[i] is not { } e || world.Find(e.Part)?.IsStatic == true);
            _mateSays!.Text = !ready ? string.Empty : still ? Lang.T("Parçaların hepsi sabit")
                : Lang.Sentence(Lang.T(_mateShown!.State == MateState.Redundant ? "başka bağları tekrarlıyor" : Describe(_mateShownIn!, _mateShown!, _mateEnds[1]!.Part)));
            _mateSays.SetResourceReference(TextBlock.ForegroundProperty, wrong ? "B.Danger" : "B.TextSecondary");
            _mateOk!.Content = Lang.T(_mateEdited != null ? "Uygula" : "Ekle");
            _mateOk.IsEnabled = DraftMate() != null && !wrong;
        }

        // the value's fields: made again only when they are other fields, so that typing goes on in them
        private void MateFields(MateKind? kind)
        {
            bool all = _mateEnds[0] != null && _mateEnds[1] != null;
            bool used = Keyboard.FocusedElement is Visual typed && _mateValues!.IsAncestorOf(typed) || Mouse.Captured is Visual dragged && _mateValues!.IsAncestorOf(dragged);
            string of = kind == null || !all ? string.Empty : kind + "|" + (used ? "" : MateValues(kind.Value).ToString());
            if (_mateValuesOf.Split('|')[0] == of.Split('|')[0] && (of.EndsWith("|", StringComparison.Ordinal) || of == _mateValuesOf)) return;
            _mateValuesOf = of;
            _mateValues!.Children.Clear();
            if (kind is not { } k || !all) return;
            var (first, second) = MateValues(k);
            void Field(string label, double shown, string unit, double scale, bool isSecond, double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false)
            {
                var field = new Modeling.NumberField(Lang.T(label), shown * scale, unit, whole ? 1 : unit == "°" ? 5 : 1, whole ? 0 : 3) { Min = min, Max = max, Integer = whole };
                void Set(double v)
                {
                    if (isSecond) _mateValue2 = v / scale;
                    else _mateValue = v / scale;
                    if (k is MateKind.LimitDistance or MateKind.LimitAngle or MateKind.Gear)
                    {
                        // the other of the two stays what it shows
                        if (isSecond) _mateValue ??= first;
                        else _mateValue2 ??= second;
                    }

                    MateChanged();
                }

                field.Typed += Set;
                field.Committed += Set;
                field.Scrubbed += Set;
                field.ScrubEnded += Set;
                _mateValues.Children.Add(field);
            }

            double most = _mateEnds[0]!.Feature.Kind == _mateEnds[1]!.Feature.Kind ? 180 : 90;   // an axis to a face
            switch (k)
            {
                case MateKind.Mate or MateKind.Flush:
                    Field("Öteleme", first, "mm", 1000, false);
                    break;
                case MateKind.Distance:
                    Field("Mesafe", first, "mm", 1000, false);
                    break;
                case MateKind.Width:
                    Field("Ortadan kayma", first, "mm", 1000, false);
                    break;
                case MateKind.Angle:
                    Field("Açı", first, "°", 1, false, 0, most);
                    break;
                case MateKind.LimitDistance:
                    Field("Alt sınır", first, "mm", 1000, false);
                    Field("Üst sınır", second, "mm", 1000, true);
                    break;
                case MateKind.LimitAngle:
                    Field("Alt sınır", first, "°", 1, false, 0, most);
                    Field("Üst sınır", second, "°", 1, true, 0, most);
                    break;
                case MateKind.Gear:
                    Field("Diş sayısı (ilk)", first, string.Empty, 1, false, 1, 10000, whole: true);
                    Field("Diş sayısı (ikinci)", second, string.Empty, 1, true, 1, 10000, whole: true);
                    break;
            }
        }

        private static string SpotIcon(MateFeatureKind kind, SurfaceSpotKind? spot) => spot is SurfaceSpotKind.Edge or SurfaceSpotKind.Rim ? "I.SpotEdge"
            : kind switch { MateFeatureKind.Axis => "I.SpotAxis", MateFeatureKind.Point => "I.SpotPoint", _ => "I.SpotFace" };

        private static string MateEndName(int i) => i switch { 0 => "İlk parça", 1 => "İkinci parça", 2 => "Üçüncü yüz", _ => "Dördüncü yüz" };

        /// <summary>One end: its number, what it is, its part and size; a reference in place of it; empty it.</summary>
        private void MateRow(WorldDocument world, int i, bool wrong)
        {
            var end = _mateEnds[i];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            if (end != null)
            {
                var clear = IconButton<Button>("I.Close", "Seçimi kaldır", 24, 10);
                clear.Click += (_, _) =>
                {
                    _mateEnds[i] = null;
                    _mateAt = i;
                    MateChanged();
                };
                DockPanel.SetDock(clear, Dock.Right);
                row.Children.Add(clear);
                var join = IconButton<ToggleButton>("I.Between", "Ara referans", 26, 15);
                join.IsChecked = end.Joins || end.First != null;
                join.Click += (_, _) => JoinEnd(i, join.IsChecked == true);
                DockPanel.SetDock(join, Dock.Right);
                row.Children.Add(join);
            }

            var line = new DockPanel();
            var number = Quiet((i + 1).ToString(CultureInfo.InvariantCulture), wrong && i < 2 ? "B.Danger" : "B.TextMuted");
            number.FontWeight = FontWeights.SemiBold;
            number.Width = 16;
            Lang.SetKeep(number, true);
            line.Children.Add(number);
            if (end != null)
            {
                line.Children.Add(new Theme.Icon { Data = (Geometry)FindResource(SpotIcon(end.Feature.Kind, end.Spot?.Kind)), Size = 15, Margin = new Thickness(0, 0, 6, 0) });
                if (Measured(end) is { Length: > 0 } size)
                {
                    var measure = Quiet(size, "B.TextMuted");
                    measure.Margin = new Thickness(6, 0, 0, 0);
                    Lang.SetKeep(measure, true);
                    DockPanel.SetDock(measure, Dock.Right);
                    line.Children.Add(measure);
                }

                line.Children.Add(Quiet(Lang.ObjectName(world.Find(end.Part)?.Name ?? end.Part), "B.Text"));
            }

            var pick = new ToggleButton { Content = line, IsChecked = i == _mateAt, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 30 };
            pick.SetResourceReference(StyleProperty, "List.Item");
            pick.Resources["PadX"] = 0;
            AutomationProperties.SetName(pick, Lang.T(MateEndName(i)));
            pick.Click += (_, _) =>
            {
                _mateAt = i;
                MateChanged();
            };
            row.Children.Add(pick);
            _mateRows!.Children.Add(row);
            if (end == null || (!end.Joins && (end.First == null || end.Others.Count < 2))) return;

            // the part's own planes, axes and middle, or what the two picks give between them
            var strip = new WrapPanel { Margin = new Thickness(16, 0, 0, 4) };
            var own = end.Joins || end.Others.Count == 0 ? OwnReferences(world, end.Part) : end.Others;
            for (int k = 0; k < own.Count; k++)
            {
                var f = own[k];
                string letter = own.Count == 7 && k < 6 ? new[] { "X", "Y", "Z" }[k % 3] : string.Empty;
                string name = f.Kind switch { MateFeatureKind.Plane => "Düzlem", MateFeatureKind.Axis => "Eksen", _ => own.Count == 7 ? "Merkez" : "Nokta, köşe" };
                var b = IconButton<ToggleButton>(SpotIcon(f.Kind, null), name, letter.Length > 0 ? 34 : 28, 15);
                if (letter.Length > 0)
                {
                    b.ToolTip = Lang.T(name) + " " + letter;
                    AutomationProperties.SetName(b, Lang.T(name) + " " + letter);
                    var both = new StackPanel { Orientation = Orientation.Horizontal };
                    both.Children.Add(new Theme.Icon { Data = (Geometry)FindResource(SpotIcon(f.Kind, null)), Size = 15 });
                    both.Children.Add(new TextBlock { Text = letter, FontSize = TypeScale.Caption, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                    b.Content = both;
                    Lang.SetKeep(b, true);
                }

                b.IsChecked = !end.Joins && end.Feature.Kind == f.Kind && (end.Feature.Origin - f.Origin).Length < 1e-9 && Math.Abs(end.Feature.Direction.Normalized().Dot(f.Direction.Normalized())) > 1 - 1e-9;
                b.Click += (_, _) =>
                {
                    end.First ??= (end.Feature, end.Spot);
                    (end.Others, end.Feature, end.Spot, end.Joins) = (own, f, null, false);
                    _mateAt = i;
                    NextEnd();
                    MateChanged();
                };
                strip.Children.Add(b);
            }

            _mateRows.Children.Add(strip);
        }

        private void JoinEnd(int i, bool on)
        {
            if (_mateEnds[i] is not { } end) return;
            if (on) end.Joins = true;
            else if (end.First is { } first) (end.Feature, end.Spot, end.First, end.Others, end.Joins) = (first.Feature, first.Spot, null, Array.Empty<MateFeature>(), false);
            else end.Joins = false;
            _mateAt = i;
            if (!on) NextEnd();
            MateChanged();
        }

        private IReadOnlyList<MateFeature> OwnReferences(WorldDocument world, string id)
        {
            if (world.Find(id) is not { } o) return Array.Empty<MateFeature>();
            var g = Scene.GeometryOf(o);
            return MateReference.OwnOf(id, g.Min, g.Max);
        }

        /// <summary>A round one's diameter, an edge's length.</summary>
        private static string Measured(MateEnd end) => end.Spot switch
        {
            { Radius: > 0 } s => "Ø" + LengthUnits.Format(2000 * s.Radius, 2, CultureInfo.CurrentCulture),
            { Kind: SurfaceSpotKind.Edge } s => LengthUnits.Format(1000 * s.Length, 2, CultureInfo.CurrentCulture),
            _ => string.Empty
        };

        /// <summary>The document changed under the panel (an undo, a part taken away): the ends still there are kept, a mate that is gone is no longer edited.</summary>
        private void MateWorldChanged()
        {
            if (_matePanel == null || World is not { } world) return;
            if (_mateEdited is { } edited && world.Mates?.Any(m => m.Id == edited.Id) != true) ForgetMate();
            else if (_mateEdited is { } same) _mateEdited = world.Mates!.First(m => m.Id == same.Id);
            for (int i = 0; i < _mateEnds.Length; i++)
                if (_mateEnds[i] is { } end && world.Find(end.Part) == null) _mateEnds[i] = null;
            NextEnd();
            MateChanged();
        }

        /// <summary>
        /// [montaj-ortami] A part with mates dragged: it moves only along what its mates leave free (towards where the
        /// pointer would put it), the parts mated to it following. False when it has no mates (the drag goes on as before).
        /// </summary>
        private bool MateDrag(string id, Vec3 target)
        {
            var world = World;
            if (world?.Mates is not { Count: > 0 } mates || !mates.Any(m => m.A.Object == id || m.B.Object == id || m.C?.Object == id || m.D?.Object == id)) return false;
            MateSolver.Drag(world, id, target);
            return true;
        }

        // ------------------------------------------------------------------ checks

        /// <summary>Waits for the preview being worked out, the window going on meanwhile.</summary>
        private void AwaitMatePreview()
        {
            for (int k = 0; k < 20 && !_mateWork.IsCompleted; k++)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                _mateWork.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
        }

        /// <summary>
        /// [bag-secim] --snapshot --page world --fault mate-panel, and the self-test: the panel used as with the pointer. A shaft into
        /// a hub and a block on a table picked on screen; the parts shown where the mate would put them while the document stays; the
        /// value typed; Ekle leaves them where they were shown; a mate changed in place; a reference between a groove's two faces.
        /// </summary>
        /// <param name="leave">What is left in the view: "reference" the plane between a block's two sides; else the shaft shown in its hub.</param>
        internal string MatePanelSnapshot(string leave = "")
        {
            var lines = new List<string>();
            int failures = 0;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failures++;
                lines.Add((ok ? "OK   " : "FAIL ") + what + (detail.Length > 0 ? " — " + detail : string.Empty));
            }

            var w = new WorldDocument { Title = "Montaj", IsAssembly = true };
            var hub = w.AddBody("cylinder", 0.03, 0.03, 0.03, new WorldPose { X = 0.32, Y = -0.03, Z = 0.02 });
            hub.Name = "Göbek";
            hub.IsStatic = true;
            var shaft = w.AddBody("cylinder", 0.008, 0.008, 0.12, new WorldPose { X = 0.31, Y = -0.09, Z = 0.014, Roll = 30, Yaw = 20 });
            shaft.Name = "Mil";
            var table = w.AddBody("box", 0.3, 0.2, 0.02, new WorldPose { X = 0.1 });
            table.Name = "Masa";
            table.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.12, Z = 0.12, Yaw = 20 });
            block.Name = "Kutu";
            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.UpdateLayout();
            var world = World!;
            (hub, shaft, table, block) = (world.Find(hub.Id)!, world.Find(shaft.Id)!, world.Find(table.Id)!, world.Find(block.Id)!);
            SetTool(WorldTool.Mate);
            Check("the panel is there with the tool", _matePanel != null);
            _matePanel!.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            Point? On(WorldObject o, Vec3 local)
            {
                var at = o.Pose.ToWorld(local);
                return Scene.ScreenOf(new Point3D(at.X, at.Y, at.Z));
            }

            bool Pick(WorldObject o, Vec3 local, MateFeatureKind kind)
            {
                if (On(o, local) is not { } p) return false;
                var there = Scene.SpotAt(p);
                bool right = there != null && there.Id == o.Id && there.Spot.Feature == kind;
                if (!right) lines.Add("     " + o.Name + ": " + (there == null ? "nothing" : world.Find(there.Id)?.Name + " " + there.Spot.Kind));
                Scene.SpotClick(p);
                return right;
            }

            string Placed(WorldObject o) => string.Format(CultureInfo.InvariantCulture, "{0:0.00000} {1:0.00000} {2:0.00000} / {3:0.00} {4:0.00} {5:0.00}", o.Pose.X, o.Pose.Y, o.Pose.Z, o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw);
            string all() => string.Join("; ", world.Objects.Select(Placed));

            // what lies under the pointer, the nearest first, and Tab through the rest
            var corner = On(table, new Vec3(-0.15, -0.1, 0.02));
            var edge = On(table, new Vec3(0, -0.1, 0.02));
            Check("a corner", corner is { } c0 && Scene.SpotAt(c0 + new Vector(3, 1)) is { Spot.Kind: SurfaceSpotKind.Corner });
            Check("an edge", edge is { } c1 && Scene.SpotAt(c1 + new Vector(0, 2)) is { Spot.Kind: SurfaceSpotKind.Edge });
            var first = Scene.Hovered;
            Check("Tab: the next thing there", MateKeys(Key.Tab, ModifierKeys.None) && Scene.Hovered is { Spot.Kind: SurfaceSpotKind.Face } && first != Scene.Hovered);
            Scene.SpotWanted = SpotFilter.Face;
            Check("only faces asked for", edge is { } c2 && Scene.SpotAt(c2 + new Vector(0, 2)) is { Spot.Kind: SurfaceSpotKind.Face });
            Scene.SpotWanted = SpotFilter.Any;

            string before = all();
            Check("the hub's round side is its axis", Pick(hub, new Vec3(0, -0.015, 0.015), MateFeatureKind.Axis));
            Check("the shaft's round side is its axis", Pick(shaft, new Vec3(0.004, 0, 0.06), MateFeatureKind.Axis));
            AwaitMatePreview();
            Check("two axes: concentric", ChosenKind() == MateKind.Concentric, ChosenKind()?.ToString() ?? "-");
            Check("shown where the mate would put them", Scene.PosesShown && _mateShown?.State is { } st && st != MateState.Conflicting, _mateShown?.State.ToString() ?? "-");
            Check("the document is as it was", all() == before && world.Mates == null);
            string shown = Placed(_mateShownIn!.Find(shaft.Id)!);
            AddMateDraft();
            shaft = world.Find(shaft.Id)!;
            Check("Ekle: where it was shown", Placed(shaft) == shown && world.Mates?.Count == 1, Placed(shaft));
            Check("the tool stays, nothing picked", _matePanel != null && _mateEnds.All(e => e == null) && Scene.Tool == WorldTool.Mate);

            Check("the table's top", Pick(table, new Vec3(-0.1, -0.06, 0.02), MateFeatureKind.Plane));
            Check("the block's top", Pick(block, new Vec3(0, 0, 0.05), MateFeatureKind.Plane));
            _mateButtons[MateKind.Flush].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            AwaitMatePreview();
            _mateValue = 0.05;
            MateChanged();
            AwaitMatePreview();
            AddMateDraft();
            block = world.Find(block.Id)!;
            Check("flush 50 mm over the table's top", Math.Abs(block.Pose.Z + 0.05 - 0.07) < 1e-6, Placed(block));

            var flush = world.Mates!.Last();
            EditMate(flush);
            _mateValue = 0.09;
            MateChanged();
            AwaitMatePreview();
            string id = flush.Id;
            AddMateDraft();
            block = world.Find(block.Id)!;
            Check("changed in place", world.Mates!.Count == 2 && world.Mates.Last().Id == id && Math.Abs(block.Pose.Z + 0.05 - 0.11) < 1e-6, Placed(block));
            Check("editing done: the tool is put away", Scene.Tool == WorldTool.Select && _matePanel == null);

            // a block flush on the table keeps its height when dragged
            double z = block.Pose.Z;
            bool handled = MateDrag(block.Id, new Vec3(block.Pose.X + 0.03, block.Pose.Y, block.Pose.Z + 0.05));
            block = world.Find(block.Id)!;
            Check("dragged along what the mates leave", handled && Math.Abs(block.Pose.Z - z) < 1e-6, Placed(block));
            Refresh();

            // left for the picture: the block's middle plane, between two of its sides, on the hub's axis
            SetTool(WorldTool.Mate);
            Check("the hub again", Pick(hub, new Vec3(0, -0.015, 0.015), MateFeatureKind.Axis));
            Check("the block's side", Pick(block, new Vec3(0.01, -0.025, 0.03), MateFeatureKind.Plane));
            int at = Array.FindIndex(_mateEnds, e => e?.Part == block.Id);
            if (at >= 0)
            {
                JoinEnd(at, true);
                Check("a reference is made on that part only", Scene.SpotOnly == block.Id);
                var other = SpotOf(MateFeature.In(block.Id, MateFeatureKind.Plane, new Vec3(0, 0.025, 0.025), new Vec3(0, 1, 0)));
                Check("the side behind", other != null);
                if (other != null) OnSpot(new PickedSpot(block.Id, other, default));
                Check("the middle plane between them", _mateEnds[at]!.First != null && _mateEnds[at]!.Feature.Kind == MateFeatureKind.Plane && Math.Abs(_mateEnds[at]!.Feature.Origin.Y) < 1e-6,
                    _mateEnds[at]!.Feature.Origin.ToString()!);
            }

            AwaitMatePreview();
            Check("an upright axis and an upright plane: parallel, already so", RangedKind() == MateKind.Parallel && _mateShown?.State == MateState.Redundant, RangedKind() + " " + _mateShown?.State);
            if (leave != "reference")
            {
                Check("Esc lets go of both", MateKeys(Key.Escape, ModifierKeys.None) && _mateEnds.All(e => e == null) && Scene.Tool == WorldTool.Mate);
                W.Undo();   // the block's change, then the block's mate, then the shaft's
                W.Undo();
                W.Undo();
                world = World!;
                (hub, shaft, table, block) = (world.Find(hub.Id)!, world.Find(shaft.Id)!, world.Find(table.Id)!, world.Find(block.Id)!);
                Check("undone: no mates, the panel still there", world.Mates == null && _matePanel != null && all() == before);
                Check("the hub, the shaft", Pick(hub, new Vec3(0, -0.015, 0.015), MateFeatureKind.Axis) && Pick(shaft, new Vec3(0.004, 0, 0.06), MateFeatureKind.Axis));
                AwaitMatePreview();
                if (On(block, new Vec3(0.01, -0.025, 0.03)) is { } over) Scene.SpotMove(over);
            }

            lines.Insert(0, failures == 0 ? "PASS" : failures + " FAILED");
            return string.Join("\n", lines);
        }
    }
}
