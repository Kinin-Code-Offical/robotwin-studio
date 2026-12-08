using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio
{
    /// <summary>
    /// The menu bar in the title bar (Dosya · Düzen · Görünüm · Simülasyon · Pencere · Yardım).
    /// Alt or F10 focuses it, Alt+letter opens a menu; dynamic submenus (recent files, tabs,
    /// templates) are rebuilt every time they open so they never go stale.
    /// </summary>
    public partial class MainWindow
    {
        private Menu? _menuBar;

        private void BuildMenuBar()
        {
            var bar = new Menu { Style = (Style)FindResource("MenuBar"), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(bar, true);
            bar.Items.Add(TopMenu("_Dosya", FileMenu));
            bar.Items.Add(TopMenu("_Düzen", EditMenu));
            bar.Items.Add(TopMenu("_Görünüm", ViewMenu));
            bar.Items.Add(TopMenu("_Simülasyon", SimulationMenu));
            bar.Items.Add(TopMenu("_Pencere", WindowMenu));
            bar.Items.Add(TopMenu("_Yardım", HelpMenu));
            MenuHost.Child = bar;
            _menuBar = bar;
            Bind(Key.F10, ModifierKeys.None, () =>
            {
                if (bar.Items[0] is MenuItem first)
                {
                    first.Focus();
                    first.IsSubmenuOpen = true;
                }
            });
        }

        private MenuItem TopMenu(string header, Action<MenuItem> fill)
        {
            var top = new MenuItem { Header = header, Style = (Style)FindResource("MenuBar.Top") };
            top.Items.Add(new MenuItem { Header = "…" });   // placeholder so the item is a submenu header
            top.SubmenuOpened += (_, e) =>
            {
                if (e.OriginalSource != top) return;
                top.Items.Clear();
                fill(top);
            };
            return top;
        }

        private static MenuItem Item(string header, string? keys, Action action, bool enabled = true)
        {
            var m = new MenuItem { Header = header, InputGestureText = keys ?? string.Empty, IsEnabled = enabled };
            m.Click += (_, _) => action();
            return m;
        }

        private static MenuItem Check(string header, string? keys, bool on, Action<bool> set)
        {
            var m = new MenuItem { Header = header, InputGestureText = keys ?? string.Empty, IsCheckable = true, IsChecked = on };
            m.Click += (_, _) => set(m.IsChecked);
            return m;
        }

        private static MenuItem Sub(string header) => new MenuItem { Header = header };

        // ------------------------------------------------------------------ Dosya

        private void FileMenu(MenuItem m)
        {
            m.Items.Add(Item("Yeni proje…", "Ctrl+N", () => NewProject()));
            m.Items.Add(Item("Proje aç…", null, () => OpenProjectFolder()));
            m.Items.Add(Item("Projeye yeni devre ve kart ekle", null, () => AddToProject("project")));
            m.Items.Add(Item("Projeye yeni parça ekle", null, () => AddToProject("model")));
            m.Items.Add(Item("Projeye yeni dünya ekle", "Ctrl+Shift+N", () => AddToProject("world")));
            m.Items.Add(Item("Projeye içe aktar…", null, () => ImportIntoProject()));
            m.Items.Add(Item("Yeni 3D model", null, () => W.AddPart(null)));   // [parca-sekme] a new part in a tab of its own
            var templates = Sub("Dünya şablonundan");
            MenuItem TemplateItem(Examples.WorldTemplate t)
            {
                var it = Item(t.Title, null, () => NewWorld(t.Build()));
                it.ToolTip = t.Description;
                return it;
            }

            // grouped by what they are about (48 in one list was too long to read); the empty workshop first, alone
            var all = Examples.WorldTemplates.All;
            var placed = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal) { "empty" };
            if (Examples.WorldTemplates.Find("empty") is { } empty) templates.Items.Add(TemplateItem(empty));
            foreach (var (name, ids) in Examples.WorldTemplates.Groups)
            {
                var group = Sub(name);
                foreach (var id in ids)
                    if (Examples.WorldTemplates.Find(id) is { } t && placed.Add(id)) group.Items.Add(TemplateItem(t));
                if (group.Items.Count > 0) templates.Items.Add(group);
            }

            var rest = Sub("Diğer");
            foreach (var t in all)
                if (placed.Add(t.Id)) rest.Items.Add(TemplateItem(t));
            if (rest.Items.Count > 0) templates.Items.Add(rest);

            m.Items.Add(templates);
            var examples = Sub("Devre örneğinden");
            foreach (var ex in Examples.ExampleProjects.All)
            {
                var x = ex;
                examples.Items.Add(Item(x.Title, null, () =>
                {
                    W.Load(x.Build(), null);
                    Navigate(x.Page);
                }));
            }

            m.Items.Add(examples);
            m.Items.Add(new Separator());
            m.Items.Add(Item("_Aç…", "Ctrl+O", () => OnOpen(this, new RoutedEventArgs())));
            var recent = Sub("Son açılanlar");
            var files = RecentFiles.Load().ToList();
            // four "Dünya.rwworld" told nothing apart: a name met twice goes with its folder (the project's)
            var twice = new System.Collections.Generic.HashSet<string>(files.GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var path in files)
            {
                var p = path;
                string name = Path.GetFileName(path);
                string? folder = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
                if (twice.Contains(name) && !string.IsNullOrEmpty(folder)) name = folder + " › " + name;
                var it = Item(name.Replace("_", "__"), null, () => OpenFile(p));
                it.ToolTip = path;
                recent.Items.Add(it);
            }

            if (files.Count == 0) recent.Items.Add(Item("(boş)", null, () => { }, false));
            else
            {
                recent.Items.Add(new Separator());
                recent.Items.Add(Item("Listeyi temizle", null, () => RecentFiles.Clear()));
            }

            m.Items.Add(recent);
            m.Items.Add(new Separator());
            m.Items.Add(Item("_Kaydet", "Ctrl+S", () => OnSave(this, new RoutedEventArgs())));
            m.Items.Add(Item("Farklı kaydet…", "Ctrl+Shift+S", () => SaveAsCommand()));
            m.Items.Add(Item("Simülasyon kaydını kaydet (.rwsim)…", null, SaveRecording));
            m.Items.Add(Item("Kartı çizdir (SVG / PDF)…", null, () =>   // [plot] KiCad's File ▸ Plot
            {
                Navigate("pcb");
                Dispatcher.BeginInvoke(new Action(_pcb.ShowPlotDialog), System.Windows.Threading.DispatcherPriority.Loaded);
            }, W.Schematic.Board != null));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Projeyi denetle…", null, () => CheckProject(quiet: false)));   // [integrity] what this computer lacks for it
            m.Items.Add(Item("Proje haritası…", null, ShowProjectMap));   // [l11] the folder's documents and what uses what
            m.Items.Add(Item("Önceki sürümler…", null, ShowVersions));   // [versions] autosaves and the versions before each save
            m.Items.Add(Item("Otomatik yedekler klasörü", null, () => RevealInExplorer(BackupFolder, true)));
            m.Items.Add(Item("Dosya türlerini bu uygulamayla ilişkilendir", null, () =>
            {
                try
                {
                    FileAssociations.Register();
                    W.Status = "Dosya türleri kaydedildi";
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
                {
                    W.Fail("Dosya türleri kaydedilemedi: " + ex.Message);
                }
            }));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Ç_ıkış", "Alt+F4", Close));
        }

        // ------------------------------------------------------------------ Düzen

        private void EditMenu(MenuItem m)
        {
            // [u13] what each would do, in the change's own words
            if (W.ActiveDocument.Kind == DocumentKind.Part)
            {
                // [parca-sekme] the part's own undo (it undid the circuit behind it)
                m.Items.Add(Item("_Geri al", "Ctrl+Z", () => _model.Editor.Undo(), _model.Editor.CanUndo));
                m.Items.Add(Item("_Yinele", "Ctrl+Y", () => _model.Editor.Redo(), _model.Editor.CanRedo));
            }
            else
            {
                m.Items.Add(Item(W.UndoLabel is { } undo ? "_Geri al: " + undo : "_Geri al", "Ctrl+Z", () => W.Undo(), W.CanUndo));
                m.Items.Add(Item(W.RedoLabel is { } redo ? "_Yinele: " + redo : "_Yinele", "Ctrl+Y", () => W.Redo(), W.CanRedo));
            }

            m.Items.Add(new Separator());
            m.Items.Add(Item("Komut paleti: her şeyi ara…", "Ctrl+K", OpenPalette));
            m.Items.Add(Item("Parça ekle…", null, OpenPalette));
            m.Items.Add(new Separator());
            m.Items.Add(Item("_Ayarlar", "Ctrl+,", () => Navigate("settings")));
        }

        // ------------------------------------------------------------------ Görünüm

        private void ViewMenu(MenuItem m)
        {
            var pages = new (string Key, string Title, string Keys)[]
            {
                ("home", "Başlangıç", "Ctrl+0"), ("schematic", "Devre", "Ctrl+1"), ("pcb", "PCB", "Ctrl+2"), ("code", "Kod", "Ctrl+3"),
                ("model", "Parça (modelle)", "Ctrl+4"), ("assembly", "Montaj", "Ctrl+5"), ("world", "Dünya", "Ctrl+6"), ("library", "Kütüphane", "Ctrl+7")
            };
            foreach (var (key, title, keys) in pages)
            {
                var k = key;
                var it = Item(title, keys, () => NavigateStage(k));
                it.IsCheckable = true;
                it.IsChecked = _current == key;
                m.Items.Add(it);
            }

            m.Items.Add(new Separator());
            m.Items.Add(Check("Proje gezgini", "Ctrl+B", ExplorerHost.Visibility == Visibility.Visible, v => SetExplorerShown(v)));   // [l11]
            m.Items.Add(Check("Durum çubuğu", null, StatusBar.Visibility == Visibility.Visible, v =>
            {
                StatusRow.Height = new GridLength(v ? 26 : 0);
                StatusBar.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            }));
            var scale = Sub("Arayüz ölçeği");
            var auto = Item("Otomatik (ekrana oranlı)", null, () =>
            {
                AppSettings.Current.UiScaleAuto = true;   // [uiscale]
                AppSettings.Current.Save();
                ApplyUiScale(AppSettings.Current.UiScale);
            });
            auto.IsCheckable = true;
            auto.IsChecked = AppSettings.Current.UiScaleAuto;
            scale.Items.Add(auto);
            foreach (var (label, value) in new[] { ("%75", 0.75), ("%90", 0.9), ("%100", 1.0), ("%110", 1.1), ("%125", 1.25), ("%150", 1.5) })
            {
                double v = value;
                var it = Item(label, null, () =>
                {
                    AppSettings.Current.UiScale = v;
                    AppSettings.Current.UiScaleAuto = false;
                    AppSettings.Current.Save();
                    ApplyUiScale(v);
                });
                it.IsCheckable = true;
                it.IsChecked = !AppSettings.Current.UiScaleAuto && Math.Abs(AppSettings.Current.UiScale - v) < 1e-3;
                scale.Items.Add(it);
            }

            m.Items.Add(scale);
            m.Items.Add(new Separator());
            m.Items.Add(Check("Performans göstergesi (FPS)", "Ctrl+Shift+F", _perf.Visibility == Visibility.Visible, ShowPerf));
            m.Items.Add(Check("Isı kamerası (dünya)", null, _world.ThermalView, v => _world.SetThermalView(v)));   // [thermal]
            m.Items.Add(Check("Çarpışma şekilleri (dünya)", null, _world.CollisionView, v => _world.SetCollisionView(v)));   // [hull]
            var panels = new MenuItem { Header = "Dünya panelleri" };   // [dock] where the palette, inspector and bottom tabs sit
            _world.FillLayoutMenu(panels);
            m.Items.Add(panels);
            var circuitPanels = new MenuItem { Header = "Devre panelleri" };   // [dock] oscilloscope, multimeter, serial monitor … tabs
            _schematic.FillLayoutMenu(circuitPanels);
            m.Items.Add(circuitPanels);
            m.Items.Add(new Separator());
            m.Items.Add(Check("Sol şerit", "Ctrl+Shift+B", !AppSettings.Current.NavHidden, v => SetRailHidden(!v)));   // [rail]
            m.Items.Add(Check("Odak modu", null, _focusMode, v => SetFocusMode(v)));
            m.Items.Add(Check("Tam ekran", "F11", _fullScreen, _ => ToggleFullScreen()));
        }

        // ------------------------------------------------------------------ Simülasyon

        private void SimulationMenu(MenuItem m)
        {
            var s = W.Simulation.State;
            m.Items.Add(Item(s == SimState.Running ? "Devreyi duraklat" : s == SimState.Paused ? "Devreye devam et" : "Devreyi simüle et", "F5", () =>
            {
                Navigate("schematic");
                if (W.Simulation.State == SimState.Running) W.Simulation.Pause();
                else if (W.Simulation.State == SimState.Paused) W.Simulation.Resume();
                else W.Simulation.Start();
            }));
            m.Items.Add(Item("Devre simülasyonunu durdur", "Shift+F5", () => W.Simulation.Stop(), s != SimState.Stopped));
            var variants = Sub("Tasarım alternatifi");   // [variants]
            var sch = W.Schematic;
            variants.Items.Add(Check("Çizildiği gibi", null, string.IsNullOrEmpty(sch.ActiveVariant), _ => _schematic.SelectVariant(null)));
            foreach (var v in sch.Variants)
            {
                string name = v.Name;
                variants.Items.Add(Check(name, null, string.Equals(sch.ActiveVariant, name, StringComparison.OrdinalIgnoreCase), _ => _schematic.SelectVariant(name)));
            }

            variants.Items.Add(new Separator());
            variants.Items.Add(Item("Alternatifler…", null, () =>
            {
                Navigate("schematic");
                _schematic.ShowVariants();
            }));
            m.Items.Add(variants);
            m.Items.Add(new Separator());
            bool world = W.ActiveWorld != null || W.Documents.Any(d => d.Kind == DocumentKind.World);
            var (ws, _) = _world.SimulationState;
            m.Items.Add(Item(ws == SimState.Running ? "Dünyayı duraklat" : ws == SimState.Paused ? "Dünyaya devam et" : "Dünyayı çalıştır", null, () =>
            {
                Navigate("world");
                _world.ToggleRun();
            }, world));
            m.Items.Add(Item("Dünyayı durdur", null, () => _world.StopSimulation(), ws != SimState.Stopped));
            m.Items.Add(Item("Render: tam fizik, gerilme, akış, ısı…", "Ctrl+F5", () =>
            {
                Navigate("world");
                _world.OpenAnalysis();
            }, world));
            m.Items.Add(Item("Deney: parametre taraması…", null, () =>   // [experiment]
            {
                Navigate("world");
                _world.OpenExperiment();
            }, world));
            // the on-screen gamepad (mouse and keyboard) without finding the gamepad object's panel first
            m.Items.Add(Item("Sanal kumanda", null, () => RobotWin.Studio.Input.VirtualGamepadWindow.ShowPad(this)));
            m.Items.Add(new Separator());
            var cfg = AppSettings.Current;
            m.Items.Add(Check("Parça hasarı (yanma, sigorta)", null, cfg.EnableDamage, v => { cfg.EnableDamage = v; cfg.Save(); }));
            m.Items.Add(Check("Arıza olunca duraklat", null, cfg.PauseOnFailure, v => { cfg.PauseOnFailure = v; cfg.Save(); }));
            m.Items.Add(Check("Simülasyon sesleri", null, cfg.Sound, v => { cfg.Sound = v; cfg.Save(); }));
            m.Items.Add(Check("Parçacık efektleri", null, cfg.Effects, v => { cfg.Effects = v; cfg.Save(); }));
        }

        // ------------------------------------------------------------------ Pencere

        private void WindowMenu(MenuItem m)
        {
            m.Items.Add(Item("Simge durumuna küçült", "Win+↓", () => WindowState = WindowState.Minimized));
            m.Items.Add(Item(WindowState == WindowState.Maximized ? "Önceki boyuta getir" : "Ekranı kapla", "Win+↑", () =>
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            m.Items.Add(Item("Pencereyi ortala", null, CenterWindow));
            m.Items.Add(Item("Varsayılan boyuta getir", null, () =>
            {
                WindowState = WindowState.Normal;
                Width = 1480;
                Height = 900;
                CenterWindow();
            }));
            m.Items.Add(Check("Her zaman üstte", null, Topmost, v => Topmost = v));
            m.Items.Add(Item("Sistem menüsü", "Alt+Boşluk", () => _behavior?.ShowSystemMenu(new Point(8, 36))));
            m.Items.Add(new Separator());
            var workspaces = Sub("Çalışma alanı");   // [workspaces]
            FillWorkspaceMenu(workspaces);
            m.Items.Add(workspaces);
            m.Items.Add(Item("Bölünmüş görünüm aç / kapat", "Ctrl+\\", ToggleSplit));
            m.Items.Add(Item("Bu sayfayı ayrı pencereye al", null, () => Detach(_current)));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Sonraki sekme", "Ctrl+Tab", () => CycleTab(1)));
            m.Items.Add(Item("Önceki sekme", "Ctrl+Shift+Tab", () => CycleTab(-1)));
            m.Items.Add(Item("Sekmeyi kapat", "Ctrl+W", () => CloseTab(W.ActiveDocument)));
            m.Items.Add(Item("Diğer sekmeleri kapat", null, () => CloseOthers(W.ActiveDocument), W.Documents.Count > 1));
            m.Items.Add(new Separator());
            int n = 0;
            foreach (var d in W.Documents.ToList())
            {
                var doc = d;
                n++;
                var it = Item((n <= 9 ? "_" + n + "  " : string.Empty) + d.Title, d.KindText, () => W.Activate(doc));
                it.IsCheckable = true;
                it.IsChecked = d.IsActive;
                m.Items.Add(it);
            }
        }

        private void CenterWindow()
        {
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - Width) / 2;
            Top = area.Top + (area.Height - Height) / 2;
        }

        // ------------------------------------------------------------------ Yardım

        private const string RepoUrl = "https://github.com/Kinin-Code-Offical/robotwin-studio";

        private void HelpMenu(MenuItem m)
        {
            m.Items.Add(Item("İlk proje rehberi", null, StartGuide));   // [guide]
            // [learning] the learning path's five levels, each a guide on the same card
            var path = new MenuItem { Header = "Öğrenme yolu" };
            for (int level = 1; level <= LearningLevelNames.Length; level++)
            {
                int n = level;
                path.Items.Add(Item($"Düzey {n}: {LearningLevelNames[n - 1]}", null, () => StartLearningGuide(n)));
            }

            m.Items.Add(path);
            m.Items.Add(Item("_Yardım ve belgeler", "F1", () => ShowHelp(null)));
            m.Items.Add(Item("Çevrimiçi belgeler (web sitesi)", null, () => OpenUrl(Help.HelpLibrary.DocsSite)));
            m.Items.Add(Item("Klavye kısayolları", null, () => ShowHelp("shortcuts")));
            m.Items.Add(Item("Komut paleti", "Ctrl+K", OpenPalette));
            m.Items.Add(Item("Haberler", null, () => ShowHelp("news")));
            m.Items.Add(Item("Başlangıç sayfası", "Ctrl+0", () => Navigate("home")));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Güncellemeleri denetle…", null, CheckForUpdates));
            m.Items.Add(Item("Eski sürümler…", null, () => ShowHelp("versions")));
            m.Items.Add(new Separator());
            m.Items.Add(Item("GitHub sayfası", null, () => OpenUrl(RepoUrl)));
            m.Items.Add(Item("Sorun bildir…", null, () => OpenUrl(RepoUrl + "/issues/new")));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Hakkında", null, () => ShowHelp("about")));
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

    }
}
