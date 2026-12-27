using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [proje] Yeni proje: a name, a place (Documents\RobotWin Projects unless another is picked) and what it starts from:
    /// an empty project, a circuit or robot example, or a world template. The project is a folder of that name; the
    /// template's documents are saved into it and the main one opens. Further documents are added in the project explorer.
    /// </summary>
    internal sealed class NewProjectWindow : Window
    {
        private readonly TextBox _name = new TextBox { Text = Lang.T("Yeni proje") };
        private readonly TextBox _where = new TextBox();
        private readonly TextBlock _folder = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
        private readonly ListBox _templates = new ListBox();

        /// <summary>[secim-kayma] The list and what is told of the chosen one beside it: one height whatever is chosen. The window used to grow at the first choice, the list
        /// slid under the pressed mouse, and the row above was the one picked.</summary>
        internal readonly Grid Pick = new Grid();

        private const double PickHeight = 380;

        /// <summary>What is told of the chosen template: its picture, name and facts.</summary>
        internal readonly StackPanel Side = new StackPanel();
        private readonly Image _cover = new Image { Stretch = Stretch.UniformToFill };
        private readonly Border _coverBox = new Border { Height = 176, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1) };

        /// <summary>A template on the list: its title, what it is, and what it writes into the new folder (its main document's path).</summary>
        internal sealed class Template
        {
            public string Key = string.Empty;
            public string Title = string.Empty;
            public string Description = string.Empty;
            public string Page = "schematic";
            public Func<string, string, string?> Make = (_, _) => null;

            /// <summary>[ui-sablon-detay] What it holds, as a small table (boards, parts, cables, code, level); built when chosen.</summary>
            public Func<(string Label, string? Value)[]>? Facts;
        }

        /// <summary>[ui-sablon-detay] The chosen template's name, what it is and what it holds, beside its cover.</summary>
        private readonly StackPanel _about = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

        private static readonly Dictionary<string, (string, string?)[]> FactsSeen = new Dictionary<string, (string, string?)[]>();

        /// <summary>The project's folder, once made.</summary>
        public string? Folder { get; private set; }

        /// <summary>The document to open first (null: the project is empty).</summary>
        public string? MainDocument { get; private set; }

        /// <summary>The page the main document opens on.</summary>
        public string Page { get; private set; } = "schematic";

        public NewProjectWindow(Window owner, string? template = null)
        {
            Owner = owner;
            Title = Lang.T("Yeni proje");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlace.FitToScreen(this);
            ShowInTaskbar = false;

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), Width = 680 };
            panel.Children.Add(new TextBlock { Text = Lang.T("Yeni proje"), Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = TypeScale.Heading });
            panel.Children.Add(Label("Adı"));
            panel.Children.Add(_name);
            panel.Children.Add(Label("Yeri"));
            var where = new DockPanel();
            var browse = new Button { Content = "…", Width = 34, Margin = new Thickness(6, 0, 0, 0), ToolTip = Lang.T("Başka bir klasör seç") };
            browse.SetResourceReference(StyleProperty, "Btn");
            browse.Click += (_, _) => Browse();
            DockPanel.SetDock(browse, Dock.Right);
            where.Children.Add(browse);
            where.Children.Add(_where);
            panel.Children.Add(where);
            _folder.SetResourceReference(StyleProperty, "Text.Caption");
            panel.Children.Add(_folder);
            panel.Children.Add(Label("Neyle başlasın"));
            // [kapak] the list at the left, the chosen template's cover and what it is at the right
            var pick = Pick;
            pick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            pick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            pick.ColumnDefinitions.Add(new ColumnDefinition());
            pick.Children.Add(_templates);
            var side = Side;
            Grid.SetColumn(side, 2);
            RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
            _coverBox.Child = _cover;
            _coverBox.SetResourceReference(Border.BackgroundProperty, "B.Canvas");
            _coverBox.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            side.Children.Add(_coverBox);
            side.Children.Add(_about);
            pick.Children.Add(side);
            panel.Children.Add(pick);

            var ok = new Button { Content = Lang.T("Oluştur"), MinWidth = 96, IsDefault = true };
            ok.SetResourceReference(StyleProperty, "Btn.Primary");
            ok.Click += (_, _) => Create();
            panel.Children.Add(ButtonRow.Of(new Thickness(0, 14, 0, 0), ok, ButtonRow.Cancel(Close)));

            // on a low screen the list and the cover give way, so that the buttons stay in sight
            Pick.Height = 0;
            Content = CardWindow.Card(this, panel);   // [siniflar] the dialogs' one card
            ((UIElement)Content).Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Pick.Height = Math.Max(240, Math.Min(PickHeight, MaxHeight - ((UIElement)Content).DesiredSize.Height));
            _coverBox.Height -= PickHeight - Pick.Height;

            _where.Text = ProjectActions.Root;
            _name.TextChanged += (_, _) =>
            {
                if (!_naming) _named = true;
                ShowFolder();
            };
            _where.TextChanged += (_, _) => ShowFolder();
            Fill(template);
            _templates.SelectionChanged += (_, _) => ShowAbout();
            _templates.MouseDoubleClick += (_, _) =>
            {
                if (_templates.SelectedItem is ListBoxItem { Tag: Template }) Create();
            };
            ShowFolder();
            ShowAbout();
            Loaded += (_, _) =>
            {
                _name.Focus();
                _name.SelectAll();
            };
            // the name taken whole when the box is clicked again (after picking a template the typed name went beside the
            // old one: "New Araba")
            _name.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (_name.IsKeyboardFocusWithin) return;
                e.Handled = true;
                _name.Focus();
            };
            _name.GotKeyboardFocus += (_, _) => _name.SelectAll();
        }

        private static TextBlock Label(string text)
        {
            var t = new TextBlock { Text = Lang.T(text), Margin = new Thickness(0, 14, 0, 4) };
            t.SetResourceReference(StyleProperty, "Text.Overline");
            return t;
        }

        /// <summary>Every template, each under its heading: an empty project, the circuit and robot examples, the world templates.</summary>
        internal static List<(string Heading, Template Template)> Templates()
        {
            var list = new List<(string, Template)>();
            string heading = "Boş";
            void Add(Template t) => list.Add((heading, t));
            Add(new Template
            {
                Key = "empty", Title = Lang.T("Boş proje"), Description = Lang.T("Boş bir klasör: devreyi, parçaları ve dünyaları proje gezgininden Yeni ekle ile siz eklersiniz."),
            });
            heading = "Devre ve montaj örnekleri";
            foreach (var ex in Examples.ExampleProjects.All)
            {
                var x = ex;
                Add(new Template
                {
                    Key = "example:" + x.Id, Title = x.Title, Description = x.Description, Page = x.Page,
                    Facts = () =>
                    {
                        var sch = x.Build();
                        var lib = PartLibrary.Default;
                        int boards = sch.Parts.Count(p => lib.Find(p.PartId)?.Symbol == SymbolKind.Board);
                        return new (string, string?)[]
                        {
                            ("Kart sayısı", boards > 0 ? boards.ToString(CultureInfo.CurrentCulture) : null), ("Parça sayısı", sch.Parts.Count.ToString(CultureInfo.CurrentCulture)),
                            ("Kablo sayısı", sch.Wires.Count.ToString(CultureInfo.CurrentCulture)), ("Kod", boards > 0 ? Lang.T("var") : null), ("Düzey", Lang.T(x.Level)),
                        };
                    },
                    Make = (folder, name) =>
                    {
                        string path = ProjectActions.Unique(folder, name, RobotWinFormats.ProjectExtension);
                        var package = new ProjectPackage { Schematic = x.Build(), Preview = TemplateCovers.Preview("example:" + x.Id) };
                        package.Schematic.Title = Path.GetFileNameWithoutExtension(path);
                        package.Save(path);
                        return path;
                    },
                });
            }

            heading = "Dünyalar";
            foreach (var wt in Examples.WorldTemplates.All)
            {
                var t = wt;
                Add(new Template
                {
                    Key = "world:" + t.Id, Title = t.Title, Description = t.Description, Page = "world",
                    Facts = () =>
                    {
                        var w = t.Build();
                        var devices = TemplateSplit.Devices(w, t.Title);
                        int boards = w.Objects.Count(o => o.Kind == WorldObjectKind.Board);
                        return new (string, string?)[]
                        {
                            ("Montaj sayısı", devices.Count > 0 ? devices.Count.ToString(CultureInfo.CurrentCulture) : null), ("Nesne sayısı", w.Objects.Count.ToString(CultureInfo.CurrentCulture)),
                            ("Kart sayısı", boards > 0 ? boards.ToString(CultureInfo.CurrentCulture) : null), ("Kablo sayısı", w.Cables.Count > 0 ? w.Cables.Count.ToString(CultureInfo.CurrentCulture) : null),
                            ("Eklem sayısı", w.Joints.Count > 0 ? w.Joints.Count.ToString(CultureInfo.CurrentCulture) : null),
                        };
                    },
                    // [montaj-ortami] its devices as assemblies and the world they stand in (Shell/TemplateProject.cs)
                    Make = (folder, name) => TemplateProject.Write(t.Build(), folder, name, picture: TemplateCovers.Preview("world:" + t.Id)),
                });
            }

            return list;
        }

        /// <summary>
        /// Makes a project: a folder named <paramref name="name"/> under <paramref name="parent"/> (numbered when taken) with
        /// the template's documents in it; its folder, main document and the page that opens it.
        /// </summary>
        internal static (string Folder, string? Main, string Page) Create(string parent, string name, Template t)
        {
            Directory.CreateDirectory(parent);
            string folder = ProjectActions.UniqueFolder(parent, ProjectActions.Clean(name));
            Directory.CreateDirectory(folder);
            return (folder, t.Make(folder, ProjectActions.Clean(name)), t.Page);
        }

        /// <summary>The templates on the list under their headings; <paramref name="select"/> chosen.</summary>
        private void Fill(string? select)
        {
            string? last = null;
            foreach (var (heading, t) in Templates())
            {
                if (heading != last)
                {
                    _templates.Items.Add(new ListBoxItem { Content = Lang.T(heading), IsEnabled = false, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, _templates.Items.Count == 0 ? 0 : 8, 0, 2) });
                    last = heading;
                }

                var item = new ListBoxItem { Content = t.Title, Tag = t, Padding = new Thickness(10, 4, 10, 4) };
                _templates.Items.Add(item);
                if (t.Key == select || (select == null && _templates.SelectedItem == null)) _templates.SelectedItem = item;
            }

            if (_templates.SelectedItem is ListBoxItem sel) _templates.ScrollIntoView(sel);
        }

        /// <summary>For the self-test: each template chosen in turn, its name told.</summary>
        internal IEnumerable<string> EachTemplate()
        {
            foreach (var item in _templates.Items.OfType<ListBoxItem>().Where(i => i.Tag is Template).ToList())
            {
                _templates.SelectedItem = item;
                ShowAbout();
                yield return ((Template)item.Tag).Title;
            }
        }

        private Template? Chosen => (_templates.SelectedItem as ListBoxItem)?.Tag as Template;

        private bool _named;   // the user typed a name: the template no longer gives it

        private void ShowAbout()
        {
            _cover.Source = Chosen is { } chosen ? TemplateCovers.Get(chosen.Key) : null;   // [kapak] what it makes
            _coverBox.Visibility = _cover.Source != null ? Visibility.Visible : Visibility.Collapsed;
            // [ui-sablon-detay] its name, what it is in a line, and what it holds
            _about.Children.Clear();
            if (Chosen is { } about && about.Key != "empty")
            {
                var name = new TextBlock { Text = Lang.T(about.Title), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                _about.Children.Add(name);
                var what = new TextBlock { Text = Lang.T(about.Description), TextWrapping = TextWrapping.Wrap, MaxHeight = 54, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 8) };
                what.SetResourceReference(StyleProperty, "Text.Caption");
                _about.Children.Add(what);
                if (about.Facts != null)
                {
                    if (!FactsSeen.TryGetValue(about.Key, out var facts))
                    {
                        try
                        {
                            facts = about.Facts();
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is KeyNotFoundException)
                        {
                            facts = Array.Empty<(string, string?)>();
                        }

                        FactsSeen[about.Key] = facts;
                    }

                    _about.Children.Add(Theme.InfoTable.Build(facts.Select(f => (Lang.T(f.Item1), f.Item2)).ToArray()));
                }
            }

            // the project is called after its template until the user names it
            if (!_named && Chosen is { } t)
            {
                _naming = true;
                _name.Text = t.Key == "empty" ? Lang.T("Yeni proje") : Lang.T(t.Title);
                _naming = false;
            }
        }

        private bool _naming;

        private string TargetFolder() => Path.Combine(_where.Text.Trim(), ProjectActions.Clean(_name.Text));

        private void ShowFolder()
        {
            string target;
            try
            {
                target = TargetFolder();
            }
            catch (ArgumentException)
            {
                target = _where.Text;
            }

            // the folder the project will get (a numbered one beside a name already taken)
            string made = Directory.Exists(target) && Path.GetDirectoryName(target) is { } parent ? ProjectActions.UniqueFolder(parent, Path.GetFileName(target)) : target;
            _folder.Text = Lang.T("Klasör") + ": " + made;
        }

        private void Browse()
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Lang.T("Projenin yeri") };
            if (Directory.Exists(_where.Text)) dlg.InitialDirectory = _where.Text;
            if (dlg.ShowDialog(this) == true) _where.Text = dlg.FolderName;
        }

        private void Create()
        {
            if (Chosen is not { } t) return;
            string name = ProjectActions.Clean(_name.Text);
            try
            {
                string parent = _where.Text.Trim();
                (Folder, MainDocument, Page) = Create(parent, name, t);
                if (!Unattended.Active)
                {
                    AppSettings.Current.ProjectsFolder = parent;
                    AppSettings.Current.Save();
                }

                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Dialog.Fail(this, Lang.T("Proje oluşturulamadı"), ex);
            }
        }
    }
}
