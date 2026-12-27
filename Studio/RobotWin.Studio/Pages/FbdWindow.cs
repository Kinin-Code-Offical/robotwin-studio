using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Industrial;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [plc-fbd] The PLC's function block diagram (IEC 61131-3 FBD) in the node editor: one network at a time (picked at the
    /// top, each with its comment), its blocks on the canvas with typed pins (BOOL green, a number blue, a TIME orange), the
    /// picked block's variable or instance and value at the right with the program's VAR blocks under them, and what does
    /// not build at the bottom. While the world runs each link shows its value (TRUE / FALSE, a number, a time) and the band
    /// says RUN, STOP or FAULT. Saving loads it into a running PLC, as a download does.
    /// </summary>
    public sealed class FbdWindow : Window
    {
        private FbdProgram _fbd;
        private readonly SnapshotUndo<string> _history;   // [dugum-geri-al]
        private readonly Action<FbdProgram> _save;
        private readonly Func<string, double>? _live;
        private readonly Func<(string Text, string Kind)>? _status;
        private readonly NodeCanvas _canvas = new NodeCanvas();
        private readonly ComboBox _networks = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 6, 0) };
        private readonly TextBox _comment = new TextBox { Width = 260, Margin = new Thickness(0, 0, 12, 0) };
        private readonly StackPanel _settings = new StackPanel();
        private readonly TextBox _declarations = new TextBox { VerticalContentAlignment = VerticalAlignment.Top, AcceptsReturn = true, AcceptsTab = true, Height = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock _check = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6, 12, 10) };
        private readonly TextBlock _band = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        private readonly Popup _add = new Popup();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        private static string T(string s) => Shell.Lang.T(s);

        private FbdNetwork Net => _fbd.Networks[Math.Max(0, Math.Min(_fbd.Networks.Count - 1, _networks.SelectedIndex))];

        public FbdWindow(FbdProgram fbd, Action<FbdProgram> save, Func<string, double>? live, string title, Func<(string Text, string Kind)>? status = null, Action? restart = null)
        {
            _fbd = FbdProgram.Load(fbd.Save());
            if (_fbd.Networks.Count == 0) _fbd.Networks.Add(new FbdNetwork());
            _history = new SnapshotUndo<string>(() => _fbd.Save(), s =>
            {
                int at = _networks.SelectedIndex, count = _fbd.Networks.Count;
                _fbd = FbdProgram.Load(s);
                _declarations.Text = _fbd.Declarations;
                if (_fbd.Networks.Count != count) FillNetworks(at);
                else _comment.Text = Net.Comment;
                ShowProgram();
            });
            _history.Keys(this);
            _save = save;
            _live = live;
            _status = status;
            Title = T("Fonksiyon blok diyagramı") + " — " + title;
            Width = 1240;
            Height = 780;
            MinWidth = 800;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "fbd");
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(BackgroundProperty, "B.Surface");
            SetResourceReference(ForegroundProperty, "B.Text");

            var root = new DockPanel();
            root.SetResourceReference(Panel.BackgroundProperty, "B.Surface");
            var bar = new WrapPanel { Margin = new Thickness(12, 10, 12, 8) };
            bar.Children.Add(_history.Buttons());
            bar.Children.Add(_networks);
            bar.Children.Add(Button("Ağ ekle", "Yeni, boş bir ağ ekler (ağlar yukarıdan aşağı sırayla çalışır)", () =>
            {
                _fbd.Networks.Add(new FbdNetwork());
                FillNetworks(_fbd.Networks.Count - 1);
                Changed();
            }));
            bar.Children.Add(Button("Ağı sil", "Bu ağı ve bloklarını siler", () =>
            {
                if (_fbd.Networks.Count <= 1) Net.Blocks.Clear();
                else _fbd.Networks.RemoveAt(_networks.SelectedIndex);
                Net.Links.RemoveAll(l => Net.Block(l.From) == null || Net.Block(l.To) == null);
                FillNetworks(Math.Max(0, _networks.SelectedIndex - 1));
                Changed();
            }));
            _comment.Tag = T("Ağın açıklaması");
            _comment.TextChanged += (_, _) =>
            {
                if (Net.Comment == _comment.Text) return;
                Net.Comment = _comment.Text;
                _history.Changed();
            };
            bar.Children.Add(_comment);
            var add = Button("Blok ekle", "Arayarak bir blok ekler (tuvalde Shift+A ya da çift tık)", () => { });
            add.Click += (_, _) => OpenAdd(_canvas.ToGraph(new Point(_canvas.ActualWidth / 2 - 100, _canvas.ActualHeight / 2 - 40)), add);
            bar.Children.Add(add);
            bar.Children.Add(Button("Sığdır", "Bütün bloklar görünsün (F)", () => _canvas.FitAll()));
            var saveButton = Button("Kaydet ve yükle", "Kaydeder; dünya çalışıyorsa PLC'ye yükler ve soğuk başlatır", SaveNow);
            saveButton.Style = R<Style>("Btn.Primary");
            bar.Children.Add(saveButton);
            if (restart != null) bar.Children.Add(Button("Yeniden başlat", "PLC'yi STOP'tan RUN'a alır (değişkenler baştan)", restart));
            bar.Children.Add(_band);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _check.Style = R<Style>("Text.Caption");
            DockPanel.SetDock(_check, Dock.Bottom);
            root.Children.Add(_check);

            var side = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
            side.Children.Add(_settings);
            side.Children.Add(new TextBlock { Text = T("Değişkenler (VAR … END_VAR)"), Margin = new Thickness(0, 14, 0, 4), FontWeight = FontWeights.SemiBold });
            _declarations.FontFamily = R<FontFamily>("F.Mono");
            _declarations.Text = _fbd.Declarations;
            _declarations.LostKeyboardFocus += (_, _) =>
            {
                string text = _declarations.Text.Replace("\r", string.Empty);
                if (text == _fbd.Declarations) return;
                _fbd.Declarations = text;
                Changed();
            };
            side.Children.Add(_declarations);
            var sideBorder = new Border { Width = 300, BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            sideBorder.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            DockPanel.SetDock(sideBorder, Dock.Right);
            root.Children.Add(sideBorder);
            var frame = new Border { BorderThickness = new Thickness(0, 1, 0, 1), Child = _canvas };
            frame.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            root.Children.Add(frame);
            Content = root;

            _canvas.UseFbdTypes();
            _canvas.Connect = (from, output, to, input) =>
            {
                try
                {
                    _fbd.Connect(Net, from, output, to, input);
                    Changed();
                    return null;
                }
                catch (ArgumentException ex)
                {
                    return Shell.Lang.Of(ex);
                }
            };
            _canvas.Unlinked += (to, input) =>
            {
                Net.Links.RemoveAll(l => l.To == to && l.Input == input);
                Changed();
            };
            _canvas.Moved += moved =>
            {
                bool any = false;
                foreach (var (id, x, y) in moved)
                {
                    if (Net.Block(id) is not { } b || (b.X == x && b.Y == y)) continue;
                    b.X = x;
                    b.Y = y;
                    any = true;
                }

                if (any) _history.Changed();
            };
            _canvas.DeleteRequested += Remove;
            // [b50-kucuk-duzenleyiciler] copied blocks: their links with them, a timer under a name of its own
            _canvas.ClipFormat = "RobotWin.Fbd";
            _canvas.AddText = "Blok ekle";
            _canvas.CopyOf = ids =>
            {
                _fbd.Declarations = _declarations.Text.Replace("\r", string.Empty);
                return _fbd.Part(Net, ids).Save();
            };
            _canvas.PasteOf = (text, at) =>
            {
                var part = FbdProgram.Load(text);
                var blocks = part.Networks.SelectMany(n => n.Blocks).ToList();
                if (blocks.Count == 0) return Array.Empty<string>();
                var p = at ?? new Point(blocks.Min(b => b.X) + 24, blocks.Min(b => b.Y) + 48);
                _fbd.Declarations = _declarations.Text.Replace("\r", string.Empty);
                var made = _fbd.Insert(Net, part, p.X, p.Y);
                if (_declarations.Text.Replace("\r", string.Empty) != _fbd.Declarations) _declarations.Text = _fbd.Declarations;
                Changed();
                return made;
            };
            _canvas.AddRequested += at => OpenAdd(at, null);
            _canvas.SelectionChanged += ShowSettings;
            _canvas.ValueOf = LinkValue;
            _networks.SelectionChanged += (_, _) =>
            {
                if (_networks.SelectedIndex < 0) return;
                _comment.Text = Net.Comment;
                _canvas.Select(null);
                Rebuild();
                Dispatcher.BeginInvoke(new Action(_canvas.FitAll), DispatcherPriority.Loaded);
            };
            Simulation.SimThread.OnTick(_timer, () =>
            {
                if (_live != null) _canvas.InvalidateVisual();
                ShowBand();
            });
            Loaded += (_, _) =>
            {
                FillNetworks(0);
                _canvas.FitAll();
                _timer.Start();
            };
            Closed += (_, _) => _timer.Stop();
            Closing += (_, e) =>
            {
                System.Windows.Input.Keyboard.ClearFocus();   // what is being typed counts
                if (!_history.Dirty) return;
                int r = Shell.Dialog.Show(this, T("Kaydedilmemiş FBD"), string.Format(CultureInfo.CurrentCulture, T("'{0}' diyagramındaki değişiklikler kaydedilsin mi?"), title), T("Kaydet"), T("Kaydetme"), T("Vazgeç"));
                if (r == 0) SaveNow();
                else if (r != 1) e.Cancel = true;
            };
            Check();
            ShowSettings();
        }

        private Button Button(string text, string tip, Action click)
        {
            var b = new Button { Content = T(text), ToolTip = T(tip), Style = R<Style>("Btn.Ghost"), Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => click();
            return b;
        }

        private void FillNetworks(int select)
        {
            _networks.Items.Clear();
            for (int i = 0; i < _fbd.Networks.Count; i++) _networks.Items.Add(string.Format(CultureInfo.CurrentCulture, T("{0}. ağ"), i + 1));
            _networks.SelectedIndex = Math.Max(0, Math.Min(select, _fbd.Networks.Count - 1));
        }

        internal void SaveNow()
        {
            _fbd.Declarations = _declarations.Text.Replace("\r", string.Empty);
            _save(FbdProgram.Load(_fbd.Save()));
            _history.MarkSaved();
            Check();
        }

        /// <summary>A link's value while the world runs: its hidden variable, as its type reads.</summary>
        private string? LinkValue(string block, string output)
        {
            if (_live == null || Net.Block(block) is not { } b) return null;
            double v = _live(FbdProgram.Hidden(_networks.SelectedIndex, block, output));
            if (double.IsNaN(v)) return null;
            return _fbd.OutputType(Net, b, output) switch
            {
                FbdType.Bool => v != 0 ? "TRUE" : "FALSE",
                FbdType.Time => (v / 1000).ToString("0.###", CultureInfo.CurrentCulture) + " s",
                _ => v.ToString("0.###", CultureInfo.CurrentCulture)
            };
        }

        private void ShowBand()
        {
            if (_status?.Invoke() is not { } s || s.Text.Length == 0)
            {
                _band.Text = string.Empty;
                return;
            }

            _band.Text = s.Text;
            _band.SetResourceReference(TextBlock.ForegroundProperty, s.Kind == "run" ? "B.Success" : s.Kind == "fault" ? "B.Danger" : s.Kind == "stop" ? "B.Warning" : "B.TextSecondary");
        }

        private void Changed()
        {
            _history.Changed();
            ShowProgram();
        }

        private void ShowProgram()
        {
            Rebuild();
            Check();
            ShowSettings();
        }

        private void Check()
        {
            var program = _fbd.Compile(out var errors);
            _check.Text = program != null
                ? string.Format(CultureInfo.CurrentCulture, T("Diyagram geçerli: {0} ağ, {1} blok."), _fbd.Networks.Count, _fbd.Networks.Sum(n => n.Blocks.Count))
                : string.Join("\n", errors.Take(4).Select(e => Shell.Lang.Current == "tr" ? e.Message : e.English)) + (errors.Count > 4 ? "\n…" : string.Empty);
            _check.SetResourceReference(TextBlock.ForegroundProperty, program != null ? "B.Success" : "B.Warning");
        }

        private static int Type(FbdType t) => (int)t;

        private void Rebuild()
        {
            _canvas.Nodes.Clear();
            _canvas.Links.Clear();
            var net = Net;
            foreach (var b in net.Blocks)
            {
                var k = FbdProgram.KindOf(b.Kind);
                if (k == null) continue;
                var item = new NodeItem { Id = b.Id, X = b.X, Y = b.Y, Title = TitleOf(b, k) };
                foreach (var (key, _) in k.Outputs) item.Outputs.Add((key, key == "OUT" && k.Key is "in" or "const" ? "" : key, Type(_fbd.OutputType(net, b, key))));
                foreach (var (key, _, def) in k.Inputs)
                {
                    bool linked = net.Links.Any(l => l.To == b.Id && l.Input == key);
                    string label = key == "IN" && k.Key == "out" ? "" : key;
                    if (!linked && def == "VALUE" && b.Value.Length > 0) label += " = " + b.Value;   // PT = T#2s
                    item.Inputs.Add((key, label, Type(_fbd.InputType(b, key))));
                }

                if (k.Instance && b.Name.Length > 0) item.Lines.Add(b.Name);
                _canvas.Nodes.Add(item);
            }

            foreach (var l in net.Links) _canvas.Links.Add((l.From, l.Output, l.To, l.Input));
            _canvas.KeepPicked();
            _canvas.InvalidateVisual();
        }

        private static string TitleOf(FbdBlock b, FbdKind k) => k.Key switch
        {
            "in" => b.Name.Length > 0 ? b.Name : T(k.Label),
            "out" => b.Name.Length > 0 ? "→ " + b.Name : T(k.Label),
            "const" => b.Value.Length > 0 ? b.Value : T(k.Label),
            _ => k.Instance ? k.Key : T(k.Label)
        };

        private void Remove(IReadOnlyCollection<string> ids)
        {
            foreach (string id in ids) FbdProgram.Remove(Net, id);
            _canvas.Select(null);
            Changed();
        }

        private void ShowSettings()
        {
            if (Theme.FieldFocus.Waits(_settings, ShowSettings)) return;   // [ui-tik-kaybi]
            _settings.Children.Clear();
            if (_canvas.Picked.Count > 1)
            {
                _settings.Children.Add(new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, T("{0} blok seçili"), _canvas.Picked.Count), Style = R<Style>("Text.Title") });
                return;
            }

            var b = _canvas.Selected != null ? Net.Block(_canvas.Selected) : null;
            var k = b != null ? FbdProgram.KindOf(b.Kind) : null;
            if (b == null || k == null)
            {
                _settings.Children.Add(new TextBlock { Text = T("Blok seçilmedi"), TextWrapping = TextWrapping.Wrap, Style = R<Style>("Text.Caption") });
                return;
            }

            _settings.Children.Add(new TextBlock { Text = T(k.Label), Style = R<Style>("Text.Title"), Margin = new Thickness(0, 0, 0, 2) });
            _settings.Children.Add(new TextBlock { Text = b.Id, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 10) });
            if (k.Key is "in" or "out")
            {
                _settings.Children.Add(new TextBlock { Text = T("Değişken ya da adres"), Margin = new Thickness(0, 0, 0, 3) });
                var names = StDeclarations.Read(_declarations.Text.Replace("\r", string.Empty)).Select(v => v.Name).ToList();
                var box = new ComboBox { IsEditable = true, ItemsSource = names, Text = b.Name, Margin = new Thickness(0, 0, 0, 10), ToolTip = T("Bildirilen bir değişken ya da doğrudan adres (%IX0.0, %QX0.1, %MW2)") };
                box.LostKeyboardFocus += (_, _) => Set(() => b.Name = box.Text.Trim(), b.Name != box.Text.Trim());
                box.SelectionChanged += (_, _) =>
                {
                    if (box.SelectedItem is string v) Set(() => b.Name = v, b.Name != v);
                };
                _settings.Children.Add(box);
            }

            if (k.Instance)
            {
                _settings.Children.Add(new TextBlock { Text = T("Örnek adı"), Margin = new Thickness(0, 0, 0, 3) });
                var box = new TextBox { Text = b.Name, Margin = new Thickness(0, 0, 0, 10), ToolTip = T("Bloğun belleği bu adla (T1, Sayac); boş: bir ad verilir") };
                box.LostKeyboardFocus += (_, _) => Set(() => b.Name = box.Text.Trim(), b.Name != box.Text.Trim());
                _settings.Children.Add(box);
            }

            if (k.Key == "const" || k.Inputs.Any(i => i.Default == "VALUE"))
            {
                string what = k.Key == "const" ? T("Değer (TRUE, 5, 2.5, T#2s)") : k.Inputs.First(i => i.Default == "VALUE").Key + " " + T("(bağlı değilken)");
                _settings.Children.Add(new TextBlock { Text = what, Margin = new Thickness(0, 0, 0, 3) });
                var box = new TextBox { Text = b.Value, Margin = new Thickness(0, 0, 0, 10) };
                box.LostKeyboardFocus += (_, _) => Set(() => b.Value = box.Text.Trim(), b.Value != box.Text.Trim());
                _settings.Children.Add(box);
            }

            var remove = new Button { Content = T("Bloğu sil"), Style = R<Style>("Btn.Ghost"), HorizontalAlignment = HorizontalAlignment.Left };
            remove.Click += (_, _) => Remove(new[] { b.Id });
            _settings.Children.Add(remove);
        }

        private void Set(Action apply, bool changed)
        {
            if (!changed) return;
            apply();
            _history.Changed();
            Dispatcher.BeginInvoke(new Action(ShowProgram));
        }

        private void OpenAdd(Point at, UIElement? from)
        {
            var items = FbdProgram.Kinds.Select(k => (k.Group, k.Label, (object)k.Key)).ToList();
            NodeAddMenu.Open(_add, from ?? _canvas, from != null ? PlacementMode.Bottom : PlacementMode.MousePoint, items, tag =>
            {
                var b = _fbd.Add(Net, (string)tag, Math.Round(at.X / 4) * 4, Math.Round(at.Y / 4) * 4);
                Changed();
                _canvas.Select(b.Id);
                _canvas.Focus();
            });
        }

        /// <summary>[dugum-geri-al] For the self-test: a block deleted with its links comes back by undo, goes by redo; a saved program is not asked about.</summary>
        internal NodeCanvas Canvas => _canvas;

        internal bool UndoHolds()
        {
            FillNetworks(0);
            int blocks = Net.Blocks.Count, links = Net.Links.Count;
            string id = Net.Links[0].To;
            FbdProgram.Remove(Net, id);
            Changed();
            bool gone = Net.Blocks.Count == blocks - 1 && Net.Links.Count < links && _history.Dirty;
            _history.Undo();
            bool back = Net.Blocks.Count == blocks && Net.Links.Count == links && _canvas.Nodes.Count == blocks && !_history.Dirty;
            _history.Redo();
            SaveNow();
            return gone && back && Net.Block(id) == null && !_history.Dirty;
        }

        /// <summary>For the picture: the first network's last block picked, its values live.</summary>
        internal void ShowForSnapshot(int network)
        {
            FillNetworks(network);
            UpdateLayout();
            _canvas.FitAll();
            ShowBand();
        }
    }
}
