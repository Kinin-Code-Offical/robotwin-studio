using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [malzeme-editor] The material editor (docs/yol-haritasi/arayuz.html#malzeme-editor): the project's materials and the
    /// library's on the left, the chosen one's curve in the middle (stress–strain, S-N, temperature; points dragged, a
    /// measured curve read from CSV and fitted), its values on the right, typed. A library material is never changed:
    /// saving makes a copy in the project, which every solver uses by its name (CoreSim Analysis/Fem/ProjectMaterial.cs).
    /// Each save and removal is one undoable edit of the world.
    /// </summary>
    public sealed class MaterialEditorWindow : Window
    {
        private readonly Func<WorldDocument> _world;   // the page's world now (an undo may give it a new one)
        private readonly Action<string, Action> _edit;
        private readonly ListBox _list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        private readonly MaterialChart _chart = new MaterialChart();
        private readonly StackPanel _fields = new StackPanel();
        private readonly TextBlock _fit = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Theme.Segmented _tabs;
        private ProjectMaterial _working = new ProjectMaterial();
        private string? _original;   // the project material being edited (its saved name); null: a library one, saved as a new copy
        private string _libraryKey = "PLA";
        private bool _filling;
        private object? _shown;   // the list row of the shown material, picked again when the change to another is taken back
        private readonly Shell.SnapshotUndo<ProjectMaterial> _history;   // [malzeme-sor]

        public MaterialEditorWindow(Window owner, Func<WorldDocument> world, Action<string, Action> edit, string? select, string tab = "ss")
        {
            _world = world;
            _edit = edit;
            _history = new Shell.SnapshotUndo<ProjectMaterial>(() => _working.Copy(), m =>
            {
                _working = m.Copy();
                _chart.Material = _working;
                _chart.InvalidateVisual();
                Fill();
                ShowFit();
            });
            Shell.SnapshotUndoWindow.Keys(_history, this);
            Closing += (_, e) =>
            {
                _list.Focus();   // a value still being typed is taken first
                if (!MayLeave("Kaydetmeden kapat")) e.Cancel = true;
            };
            Owner = owner;
            Title = "Malzemeler";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 1180;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Shell.WindowPlace.Keep(this, "materials");
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(ForegroundProperty, "B.Text");

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            var close = new Button { Width = 28, Height = 28, ToolTip = "Kapat", Content = new Theme.Icon { Data = R<Geometry>("I.Close"), Size = 12 }, IsCancel = true };
            close.SetResourceReference(StyleProperty, "Btn.Icon");
            close.Click += (_, _) => Close();
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var steps = Shell.SnapshotUndoWindow.Buttons(_history);
            steps.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(steps, Dock.Right);
            head.Children.Add(steps);
            head.Children.Add(new TextBlock { Text = "Malzemeler", Style = R<Style>("Text.Title"), FontSize = Shell.TypeScale.Heading });
            head.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            // the list
            var listPane = Pane(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, new Thickness(0, 0, 10, 0));
            grid.Children.Add(listPane);
            _list.SelectionChanged += (_, _) =>
            {
                if (_filling || _list.SelectedItem is not ListBoxItem { Tag: (bool project, string key) } row) return;
                if (!MayLeave("Kaydetmeden geç"))
                {
                    _filling = true;
                    _list.SelectedItem = _shown;
                    _filling = false;
                    return;
                }

                if (!ReferenceEquals(_list.SelectedItem, row))   // it was saved: the list was made again with that one picked
                {
                    Refresh(key);
                    return;
                }

                _shown = row;
                Choose(project, key);
            };

            // the curve
            _tabs = new Theme.Segmented(new (string, string, string?)[] { ("ss", "σ–ε", null), ("sn", "S-N", null), ("t", "Sıcaklık", null) }, tab);
            _tabs.Changed += v =>
            {
                _chart.Mode = v;
                _chart.InvalidateVisual();
                ShowFit();
            };
            _chart.Mode = tab;
            _chart.Changed += () =>
            {
                Fill();
                ShowFit();
                _history.Changed();
            };
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var import = new Button { Content = "CSV içe al…", Margin = new Thickness(8, 0, 0, 0) };
            import.SetResourceReference(StyleProperty, "Btn.Ghost");
            import.Click += (_, _) => Import();
            var clear = new Button { Width = 28, Height = 28, ToolTip = "Ölçülmüş noktaları kaldır", Content = new Theme.Icon { Data = R<Geometry>("I.Delete"), Size = 12 }, Margin = new Thickness(4, 0, 0, 0) };
            clear.SetResourceReference(StyleProperty, "Btn.Icon");
            clear.Click += (_, _) => ClearMeasured();
            DockPanel.SetDock(clear, Dock.Right);
            DockPanel.SetDock(import, Dock.Right);
            bar.Children.Add(clear);
            bar.Children.Add(import);
            bar.Children.Add(new ContentControl { Content = _tabs, HorizontalAlignment = HorizontalAlignment.Left, Focusable = false });
            var middle = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            middle.Children.Add(bar);
            _fit.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            DockPanel.SetDock(_fit, Dock.Bottom);
            middle.Children.Add(_fit);
            middle.Children.Add(_chart);
            var chartPane = Pane(middle, new Thickness(0, 0, 10, 0));
            Grid.SetColumn(chartPane, 1);
            grid.Children.Add(chartPane);

            // the values
            var right = new DockPanel();
            var save = new Button { Content = "Projeye kaydet", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            save.SetResourceReference(StyleProperty, "Btn.Primary");
            save.Click += (_, _) => Save();
            var foot = new StackPanel();
            foot.Children.Add(save);
            foot.Children.Add(_status);
            DockPanel.SetDock(foot, Dock.Bottom);
            right.Children.Add(foot);
            right.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var valuesPane = Pane(right, new Thickness(0));
            Grid.SetColumn(valuesPane, 2);
            grid.Children.Add(valuesPane);
            root.Children.Add(grid);

            Content = new Border
            {
                Margin = new Thickness(20), Background = R<Brush>("B.Overlay"), BorderBrush = R<Brush>("B.BorderStrong"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Child = root,
            };
            SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");

            Refresh(select);
        }

        private WorldDocument Doc => _world();

        private T R<T>(string key) => (T)Application.Current.FindResource(key);

        private Border Pane(UIElement child, Thickness margin)
        {
            var b = new Border { Child = child, Padding = new Thickness(10), Margin = margin, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BackgroundProperty, "B.Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            return b;
        }

        /// <summary>The material shown (for the check).</summary>
        internal ProjectMaterial Working => _working;

        internal MaterialChart Chart => _chart;

        /// <summary>Shows a tab as its button would ("ss", "sn", "t").</summary>
        internal void ShowTab(string tab) => _tabs.Select(tab);

        internal string StatusText => _status.Text;

        // ------------------------------------------------------------------ the list

        /// <summary>The list again, with a name chosen (a project material's or a library key) or the first.</summary>
        private void Refresh(string? select)
        {
            _filling = true;
            _list.Items.Clear();
            ListBoxItem? chosen = null;
            void Group(string title)
            {
                var head = new ListBoxItem { IsEnabled = false, Margin = new Thickness(0, 6, 0, 2), Focusable = false };
                head.Content = new TextBlock { Text = title, Style = R<Style>("Text.Overline") };
                _list.Items.Add(head);
            }

            ListBoxItem Item(string text, bool project, string key)
            {
                var it = new ListBoxItem { Content = text, Tag = (project, key), Padding = new Thickness(8, 4, 8, 4) };
                _list.Items.Add(it);
                return it;
            }

            if (Doc.Materials is { Count: > 0 } own)
            {
                Group("Projede");
                foreach (var m in own)
                {
                    var it = Item(m.Name, true, m.Name);
                    if (string.Equals(m.Name, select, StringComparison.OrdinalIgnoreCase)) chosen = it;
                }
            }

            Group("Kütüphane");
            string? simulated = select == null || UserMaterials.IsProjectMaterial(select) ? null : StructuralMaterial.Library(select).Name;
            foreach (var key in StructuralMaterial.Names)
            {
                var it = Item(Shell.Lang.T(StructuralMaterial.Library(key).Name), false, key);
                if (chosen == null && simulated != null && StructuralMaterial.Library(key).Name == simulated) chosen = it;
            }

            chosen ??= _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag != null);
            _list.SelectedItem = chosen;
            _shown = chosen;
            _filling = false;
            if (chosen?.Tag is (bool p, string k)) Choose(p, k);
        }

        private void Choose(bool project, string key)
        {
            if (project && Doc.Materials?.FirstOrDefault(m => m.Name == key) is { } own)
            {
                _working = own.Copy();
                _original = own.Name;
                _libraryKey = own.Base;
            }
            else
            {
                _libraryKey = key;
                _working = ProjectMaterial.From(key, Unique($"{Shell.Lang.T(StructuralMaterial.Library(key).Name)} ({Shell.Lang.T("proje")})", null));
                _original = null;
            }

            _chart.Material = _working;
            _chart.InvalidateVisual();
            _status.Text = string.Empty;
            Fill();
            ShowFit();
            _history.Reset();
        }

        /// <summary>[malzeme-sor] The shown material may go: unchanged, saved in the project now, or dropped by choice.</summary>
        private bool MayLeave(string leave) => Shell.SnapshotUndoWindow.MayClose(_history, this, "Malzeme", "Projeye kaydet", () =>
        {
            Save();
            return true;
        }, leave);

        /// <summary>A name no library material and no other project material has: the wanted one, else with a number.</summary>
        private string Unique(string wanted, string? except)
        {
            wanted = string.IsNullOrWhiteSpace(wanted) ? "Malzeme" : wanted.Trim();
            bool Taken(string n) => StructuralMaterial.IsLibrary(n) ||
                                    (Doc.Materials?.Any(m => string.Equals(m.Name, n, StringComparison.OrdinalIgnoreCase) && !string.Equals(m.Name, except, StringComparison.OrdinalIgnoreCase)) ?? false);
            if (!Taken(wanted)) return wanted;
            for (int i = 2; ; i++)
                if (!Taken($"{wanted} {i}")) return $"{wanted} {i}";
        }

        // ------------------------------------------------------------------ the values

        private void Fill()
        {
            var m = _working;
            _fields.Children.Clear();
            var name = new TextBox { Text = m.Name, Margin = new Thickness(0, 0, 0, 4) };
            name.TextChanged += (_, _) =>
            {
                m.Name = name.Text.Trim();
                _history.Changed();
            };
            _fields.Children.Add(Caption("Ad"));
            _fields.Children.Add(name);
            var from = new TextBlock { Text = Shell.Lang.T("Temel") + ": " + Shell.Lang.T(StructuralMaterial.Library(m.Base).Name), Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 0, 0, 6) };
            _fields.Children.Add(from);

            // [gevrek-olcut] what it bears pressed, where it breaks without flowing; its base's ratio while none is given
            (Grid Row, Action<double> Show) pressed = default, even = default;
            void Pressed()
            {
                pressed.Row.Visibility = even.Row.Visibility = m.Elongation < 0.05 ? Visibility.Visible : Visibility.Collapsed;
                if (!(m.Weibull > 0)) even.Show(m.ToStructural().Weibull);
                if (!(m.Crushes > 0)) pressed.Show(m.ToStructural().Crushes / 1e6);
            }

            _fields.Children.Add(Caption("Mekanik"));
            Field("Elastisite modülü (GPa)", m.E / 1e9, v => m.E = v * 1e9, 1e-4, 2000, "0.###");
            Field("Poisson oranı", m.Nu, v => m.Nu = v, 0, 0.499, "0.###");
            Field("Akma dayanımı (MPa)", m.Yield / 1e6, v => m.Yield = v * 1e6, 0.01, 1e5, "0.#");
            Field("Çekme dayanımı (MPa)", m.Ultimate / 1e6, v =>
            {
                m.Ultimate = Math.Max(v * 1e6, m.Yield);
                Pressed();
            }, 0.01, 1e5, "0.#");
            pressed = Field("Basma dayanımı (MPa)", m.ToStructural().Crushes / 1e6, v => m.Crushes = v > 0 ? Math.Max(v * 1e6, m.Ultimate) : 0, 0, 1e6, "0.#");
            even = Field("Weibull modülü", m.ToStructural().Weibull, v => m.Weibull = v > 0 ? Math.Max(1, v) : 0, 0, 200, "0.#");   // [kucuk-parca]
            Pressed();
            Field("Kopma uzaması (%)", m.Elongation * 100, v =>
            {
                m.Elongation = v / 100;
                Pressed();
            }, 0.001, 2000, "0.##");
            Field("Yorulma dayanımı (MPa)", m.FatigueStrength / 1e6, v => m.FatigueStrength = v * 1e6, 0.01, 1e5, "0.#");
            var endurance = new CheckBox { Content = "Yorulma sınırı", IsChecked = m.EnduranceLimit, Margin = new Thickness(0, 2, 0, 6) };
            endurance.Style = R<Style>("Switch");
            endurance.Click += (_, _) =>
            {
                m.EnduranceLimit = endurance.IsChecked == true;
                _chart.InvalidateVisual();
                _history.Changed();
            };
            _fields.Children.Add(endurance);
            Field("Yoğunluk (kg/m³)", m.Density, v => m.Density = v, 1, 30000, "0");
            var s = m.ToStructural();
            if (m.Elongation > 3 * m.Yield / Math.Max(1, m.E)) _fields.Children.Add(Pair("Pekleşme modülü", (s.Hardening / 1e6).ToString("0", Shell.Lang.Culture) + " MPa"));

            _fields.Children.Add(Caption("Isıl"));
            Field("Isı iletimi (W/m·K)", m.Conductivity, v => m.Conductivity = v, 1e-4, 5000, "0.###");
            Field("Özgül ısı (J/kg·K)", m.SpecificHeat, v => m.SpecificHeat = v, 1, 50000, "0");
            Field("Isıl genleşme (µm/m·K)", m.Alpha * 1e6, v => m.Alpha = v / 1e6, 0.001, 1000, "0.##");
            Field("Işınım (ε)", m.Emissivity, v => m.Emissivity = v, 0.001, 1, "0.##");
            if (_original != null)
            {
                var remove = new Button { Content = "Projeden kaldır", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                remove.SetResourceReference(StyleProperty, "Btn.Ghost");
                remove.Click += (_, _) => Remove();
                _fields.Children.Add(remove);
            }
        }

        /// <summary>Takes the shown project material out; objects made of it go back to the library material it came from.</summary>
        private void Remove()
        {
            string? name = _original;
            var gone = name == null ? null : Doc.Materials?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (gone == null) return;
            _edit("Malzeme projeden kaldırıldı", () =>
            {
                var doc = Doc;
                doc.Materials?.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                doc.MaterialRenamed(gone.Name, gone.Base);   // the flexible regions, second layers and friction pairs too
                if (doc.Materials is { Count: 0 }) doc.Materials = null;
            });
            Refresh(gone.Base);
        }

        private TextBlock Caption(string text) => new TextBlock { Text = text, Style = R<Style>("Text.Overline"), Margin = new Thickness(0, 10, 0, 4) };

        private FrameworkElement Pair(string label, string value)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var v = new TextBlock { Text = value, Style = R<Style>("Text.Mono") };
            DockPanel.SetDock(v, Dock.Right);
            row.Children.Add(v);
            row.Children.Add(new TextBlock { Text = label, Style = R<Style>("Text.Caption") });
            return row;
        }

        /// <summary>A typed value with its unit (the label's), refused outside the range; the label dragged sideways changes it.</summary>
        private (Grid Row, Action<double> Show) Field(string label, double value, Action<double> set, double min, double max, string format)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            grid.Children.Add(caption);
            var box = new TextBox { Text = value.ToString(format, CultureInfo.CurrentCulture), HorizontalContentAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            var unit = System.Text.RegularExpressions.Regex.Match(label, @"\(([^()]+)\)\s*$");
            var check = Theme.NumberCheck.Attach(box, unit.Success && unit.Groups[1].Value.Length <= 8 ? unit.Groups[1].Value : string.Empty, min, max);
            void Take(double v)
            {
                value = v;
                check.SetQuietly(v.ToString(format, CultureInfo.CurrentCulture));
                set(v);
                _chart.InvalidateVisual();
                ShowFit();
                _history.Changed();
            }

            void Apply()
            {
                string shown = value.ToString(format, CultureInfo.CurrentCulture);
                if (box.Text.Trim() == shown) return;
                var r = check.Take();
                if (r.Ok) Take(r.Value);
                else check.SetQuietly(shown);
            }

            box.LostFocus += (_, _) => Apply();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Apply();
            };
            Theme.NumberScrub.Attach(caption, box, () => value, Take, min, max, format);
            _fields.Children.Add(grid);
            return (grid, v =>
            {
                value = v;
                check.SetQuietly(v.ToString(format, CultureInfo.CurrentCulture));
            });
        }

        // ------------------------------------------------------------------ measured curves

        /// <summary>The fit of the tab's measured curve, under the chart: values only.</summary>
        private void ShowFit()
        {
            var m = _working;
            string F(double v, string f) => v.ToString(f, Shell.Lang.Culture);
            _fit.Text = _chart.Mode switch
            {
                "ss" when m.StressStrain is { Count: > 2 } c && MaterialFit.StressStrain(c.Select(p => (p[0], p[1])).ToList()) is { } f =>
                    Shell.Lang.T($"Ölçülen: E {F(f.E / 1e9, "0.##")} GPa · akma {F(f.Yield / 1e6, "0.#")} MPa · çekme {F(f.Ultimate / 1e6, "0.#")} MPa · kopma %{F(f.Elongation * 100, "0.#")} · sapma {F(f.Rms / 1e6, "0.#")} MPa"),
                "sn" when m.SN is { Count: > 1 } c && MaterialFit.Basquin(c.Select(p => (p[0], p[1])).ToList()) is { } b =>
                    Shell.Lang.T($"Basquin: σ'f {F(b.Coefficient / 1e6, "0")} MPa · b {F(b.Exponent, "0.###")} · 10⁷'de {F(MaterialFit.BasquinAt(b.Coefficient, b.Exponent, 1e7) / 1e6, "0.#")} MPa"),
                "t" when m.Temperature is { Count: > 0 } t =>
                    Shell.Lang.T($"Tablo: {t.Count} satır, {F(t.Min(r => r[0]), "0")}–{F(t.Max(r => r[0]), "0")} °C"),
                _ => string.Empty,
            };
        }

        private void Import()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Shell.Lang.Filter("CSV (*.csv;*.txt)|*.csv;*.txt") };
            if (dlg.ShowDialog(this) != true) return;
            string text;
            try
            {
                text = File.ReadAllText(dlg.FileName);
            }
            catch (Exception ex)
            {
                _status.Text = Shell.Lang.T("Okunamadı: " + Shell.Lang.Of(ex));
                return;
            }

            ImportText(text);
        }

        /// <summary>A measured curve for the shown tab from CSV text: the stress–strain curve fitted, the S-N curve fitted, or the table.</summary>
        internal void ImportText(string text)
        {
            var m = _working;
            switch (_chart.Mode)
            {
                case "sn":
                {
                    var rows = MaterialFit.SnCsv(text);
                    if (MaterialFit.Basquin(rows.Select(r => (r[0], r[1])).ToList()) is not { } b)
                    {
                        _status.Text = Shell.Lang.T("S-N eğrisi okunamadı");
                        return;
                    }

                    m.SN = rows;
                    m.FatigueStrength = Math.Min(0.89 * m.Ultimate, MaterialFit.BasquinAt(b.Coefficient, b.Exponent, 1e7));
                    break;
                }

                case "t":
                {
                    var rows = MaterialFit.TemperatureCsv(text, m.E, m.Yield);
                    if (rows.Count == 0)
                    {
                        _status.Text = Shell.Lang.T("Sıcaklık tablosu okunamadı");
                        return;
                    }

                    m.Temperature = rows;
                    break;
                }

                default:
                {
                    var rows = MaterialFit.StressStrainCsv(text);
                    if (MaterialFit.StressStrain(rows.Select(r => (r[0], r[1])).ToList()) is not { } f)
                    {
                        _status.Text = Shell.Lang.T("Gerilme–şekil değiştirme eğrisi okunamadı");
                        return;
                    }

                    m.StressStrain = rows;
                    m.E = f.E;
                    m.Yield = f.Yield;
                    m.Ultimate = f.Ultimate;
                    m.Elongation = f.Elongation;
                    break;
                }
            }

            _status.Text = string.Empty;
            _chart.InvalidateVisual();
            Fill();
            ShowFit();
            _history.Changed();
        }

        private void ClearMeasured()
        {
            switch (_chart.Mode)
            {
                case "sn": _working.SN = null; break;
                case "t": _working.Temperature = null; break;
                default: _working.StressStrain = null; break;
            }

            _chart.InvalidateVisual();
            ShowFit();
            _history.Changed();
        }

        // ------------------------------------------------------------------ saving

        /// <summary>Saves the shown material in the project (a library one as a new copy); what names a renamed one follows it.</summary>
        internal void Save()
        {
            var m = _working.Copy();
            m.Name = Unique(m.Name, _original);
            if (m.Ultimate < m.Yield) m.Ultimate = m.Yield;
            string? was = _original;
            _edit(was == null ? "Malzeme projeye eklendi" : "Malzeme değişti", () =>
            {
                var doc = Doc;
                doc.Materials ??= new List<ProjectMaterial>();
                int i = was == null ? -1 : doc.Materials.FindIndex(x => string.Equals(x.Name, was, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) doc.Materials[i] = m;
                else doc.Materials.Add(m);
                if (was != null && !string.Equals(was, m.Name, StringComparison.Ordinal))
                    doc.MaterialRenamed(was, m.Name);
                UserMaterials.Use(doc.Materials);
            });
            Refresh(m.Name);
            _status.Text = Shell.Lang.T("Kaydedildi: " + m.Name);
        }
    }
}
