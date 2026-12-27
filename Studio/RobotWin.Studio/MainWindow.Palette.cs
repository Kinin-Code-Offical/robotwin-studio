using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ command palette

        private readonly CommandPalette _palette = new CommandPalette();

        private void OnPalette(object sender, RoutedEventArgs e) => OpenPalette();

        public void OpenPalette()
        {
            if (_palette.IsOpen) _palette.Close();
            else _palette.Open(PaletteCommands, context: _current);
        }

        /// <summary>
        /// [ayar-arama] The settings in the palette: each category, and each card (asked for by name; its settings' words
        /// find it too). The settings page is built here the first time (a tenth of a second).
        /// </summary>
        private IEnumerable<PaletteCommand> SettingsCommands()
        {
            const string group = "Ayarlar";
            if (_pages["settings"] is not SettingsPage settings) yield break;
            foreach (string category in settings.Categories())
            {
                string name = category;
                yield return new PaletteCommand(group, Lang.T(name), () =>
                {
                    Navigate("settings");
                    settings.ShowCard(name, null);
                }) { Keywords = "settings preferences ayar tercih " + Lang.Searchable(name) };
            }

            foreach (var (category, card, title, text) in settings.Cards())
            {
                if (title == category) continue;   // the category's own command opens it
                string name = category;
                var shown = card;
                yield return new PaletteCommand(group, Lang.T(name) + " \u203a " + Lang.T(title), () =>
                {
                    Navigate("settings");
                    settings.ShowCard(name, shown);
                }) { Keywords = "settings ayar " + text + " " + Lang.Searchable(Lang.T(title)), OnlyWhenAsked = true };
            }
        }

        private IEnumerable<PaletteCommand> PaletteCommands()
        {
            const string go = "Git", file = "Dosya", view = "Görünüm", tab = "Sekmeler", sim = "Simülasyon";
            foreach (var c in WorkspaceCommands()) yield return c;   // [workspaces]
            for (int level = 1; level <= LearningLevelNames.Length; level++)   // [learning]
            {
                int n = level;
                yield return new PaletteCommand("Yardım", $"Öğrenme yolu · düzey {n}: {LearningLevelNames[n - 1]}", () => StartLearningGuide(n)) { Keywords = "learning path guide tutorial rehber öğren ders" };
            }
            foreach (var c in Shortcuts.All.Where(c => c.Id.StartsWith("page.", StringComparison.Ordinal)))
                if (c.Id is "page.home" or "page.library" || HasCircuit) yield return new PaletteCommand(go, c.Title, c.Action!, c.Keys);
            yield return new PaletteCommand(go, "Ayarlar", () => Navigate("settings"), "Ctrl+,");

            foreach (var c in SettingsCommands()) yield return c;   // [ayar-arama]

            yield return new PaletteCommand(file, "Yeni proje…", () => NewProject(), "Ctrl+N");
            yield return new PaletteCommand(file, "Proje aç…", () => OpenProjectFolder());
            yield return new PaletteCommand(file, "Projeye yeni devre ve kart ekle", () => AddToProject("project"));
            yield return new PaletteCommand(file, "Projeye yeni parça ekle", () => AddToProject("model"));
            yield return new PaletteCommand(file, "Projeye yeni dünya ekle", () => AddToProject("world"), "Ctrl+Shift+N");
            yield return new PaletteCommand(file, "Projeye içe aktar…", () => ImportIntoProject());
            yield return new PaletteCommand(file, "Aç…", () => OnOpen(this, new RoutedEventArgs()), "Ctrl+O");
            yield return new PaletteCommand(file, "Kaydet", () => OnSave(this, new RoutedEventArgs()), "Ctrl+S");
            yield return new PaletteCommand(file, "Farklı kaydet…", () => SaveAsCommand(), "Ctrl+Shift+S");
            yield return new PaletteCommand(file, "Simülasyon kaydını kaydet (.rwsim)", SaveRecording);
            yield return new PaletteCommand(file, "Yedek klasörünü aç", () => RevealInExplorer(BackupFolder, true));
            yield return new PaletteCommand(tab, "Sekmeyi kapat", () => CloseTab(W.ActiveDocument), "Ctrl+W");
            yield return new PaletteCommand(tab, "Diğer sekmeleri kapat", () => CloseOthers(W.ActiveDocument));
            yield return new PaletteCommand(tab, "Sonraki sekme", () => CycleTab(1), "Ctrl+Tab");
            foreach (var d in W.Documents.ToList())
            {
                var doc = d;
                yield return new PaletteCommand(tab, "Sekmeye geç: " + d.BaseTitle, () => W.Activate(doc), null, d.KindText);
            }

            yield return new PaletteCommand(view, "Bölünmüş görünüm aç/kapat", ToggleSplit, "Ctrl+\\");
            yield return new PaletteCommand(view, "Bu sayfayı ayrı pencereye al", () => Detach(_current));
            yield return new PaletteCommand(view, "Odak modu", () => SetFocusMode(!_focusMode));
            yield return new PaletteCommand(view, "Tam ekran", ToggleFullScreen, "F11");
            foreach (var c in HelpPaletteCommands()) yield return c;
            foreach (var (label, scale) in new[] { ("Arayüz ölçeği %90", 0.9), ("Arayüz ölçeği %100", 1.0), ("Arayüz ölçeği %125", 1.25) })
            {
                double sc = scale;
                yield return new PaletteCommand(view, label, () =>
                {
                    AppSettings.Current.UiScale = sc;
                    AppSettings.Current.UiScaleAuto = false;
                    AppSettings.Current.Save();
                });
            }

            yield return new PaletteCommand(sim, "Devre simülasyonunu başlat/duraklat", () =>
            {
                Navigate("schematic");
                if (W.Simulation.State == SimState.Running) W.Simulation.Pause();
                else if (W.Simulation.State == SimState.Paused) W.Simulation.Resume();
                else W.Simulation.Begin();
            }, "F5");
            yield return new PaletteCommand(sim, "Simülasyonu durdur", () => W.Simulation.Stop(), "Shift+F5");
            foreach (var (title, cmd, keys) in Pages.SchematicPage.PaletteEntries)
            {
                var c = cmd;
                yield return new PaletteCommand("Devre şeması", title, () =>
                {
                    Navigate("schematic");
                    _schematic.RunEditorCommand(c);
                }, keys) { Context = "schematic", Keywords = c == RobotWin.Studio.Editor.SchematicCommand.Erc ? "çalıştır denetle kontrol hata run check" : string.Empty };
            }

            // [secim-cubugu] what left the sheet's toolbar: in the palette, by name
            foreach (var (title, key, keywords, act) in new (string, string?, string, Action)[]
            {
                ("Seçimi döndür", "R", "rotate döndür çevir", () => _schematic.Canvas.RotateSelection()),
                ("Seçimi aynala", "X", "mirror ayna", () => _schematic.Canvas.MirrorSelection()),
                ("Seçimi çoğalt", "Ctrl+D", "duplicate kopya", () => _schematic.Canvas.DuplicateSelection()),
                ("Seçimi sil", "Del", "delete kaldır", () => _schematic.Canvas.DeleteSelection()),
                ("Şemayı sığdır", "F", "fit zoom ekran", () => _schematic.Canvas.FitToContent()),
                ("Multimetre uçlarını tak", null, "multimeter probe lead ölçü", () => _schematic.PlaceLeads()),
                ("Seçime sığdır", null, "fit selection zoom yakınlaştır", () => _schematic.Canvas.FitSelection()),
            })
            {
                var run = act;
                yield return new PaletteCommand("Devre şeması", title, () =>
                {
                    Navigate("schematic");
                    run();
                }, key) { Context = "schematic", Keywords = keywords };
            }

            // [palette] what the user means more than where a menu keeps it: cross-probing, checks, measuring
            yield return new PaletteCommand("Devre şeması", "Seçili parçayı PCB'de göster", () =>
            {
                if (_schematic.SelectedPart is { } part) ShowPartInPcb(part.RefDes);
            }, null, _schematic.SelectedPart?.RefDes)
            { Context = "schematic", Keywords = "bul çapraz cross probe show find", Ready = () => _current == "schematic" && _schematic.SelectedPart != null && W.Schematic.Board != null };
            yield return new PaletteCommand("PCB", "DRC çalıştır (tasarım kuralı denetimi)", () =>
            {
                Navigate("pcb");
                Dispatcher.BeginInvoke(new Action(_pcb.RunDrc), System.Windows.Threading.DispatcherPriority.Loaded);
            }) { Context = "pcb", Keywords = "denetle kontrol kural hata run check design rule", Ready = () => W.Schematic.Board != null };
            // [drc-policy] [board-stats] KiCad's Inspect menu
            yield return new PaletteCommand("PCB", "Sonraki DRC işareti", () => _pcb.NextMarker(), "F8")
            { Context = "pcb", Keywords = "next marker hata sorun git", Ready = () => _current == "pcb" };
            yield return new PaletteCommand("PCB", "DRC raporunu kaydet", () => _pcb.SaveDrcReport())
            { Context = "pcb", Keywords = "report rapor dışa aktar drc", Ready = () => _current == "pcb" };
            yield return new PaletteCommand("PCB", "Parça tablosu", () =>   // [parca-tablosu]
            {
                Navigate("pcb");
                Dispatcher.BeginInvoke(new Action(_pcb.ShowPartTable), System.Windows.Threading.DispatcherPriority.Loaded);
            }) { Context = "pcb", Keywords = "footprint assign cvpcb ayak izi atama ped tablo değer konum toplu düzenle value position bulk edit", Ready = () => W.Schematic.Board != null };
            yield return new PaletteCommand("PCB", "Çizdir (SVG / PDF)", () =>   // [plot] KiCad's Plot
            {
                Navigate("pcb");
                Dispatcher.BeginInvoke(new Action(_pcb.ShowPlotDialog), System.Windows.Threading.DispatcherPriority.Loaded);
            }) { Context = "pcb", Keywords = "plot print yazdır pdf svg katman çizim toner film çıktı", Ready = () => W.Schematic.Board != null };
            yield return new PaletteCommand("PCB", "Aralık çözümlemesi", () => _pcb.ShowClearanceResolution())   // [clearance-res] KiCad's Inspect
            { Context = "pcb", Keywords = "clearance resolution kural aralık boşluk sınıf iki öğe incele inspect", Ready = () => _current == "pcb" };
            // [araclar] what left the PCB's toolbar: in the palette, by name
            foreach (var (title, key, keywords, act) in new (string, string?, string, Action)[]
            {
                ("Seçimi döndür", "R", "rotate döndür çevir", () => _pcb.Canvas.RotateSelection()),
                ("Seçili parçaları öbür yüze çevir", "F", "flip alt üst yüz side", () => _pcb.Canvas.FlipSelection()),
                ("Seçili çizimleri aynala", null, "mirror ayna", () => _pcb.Canvas.MirrorSelection()),
                ("Seçimi kilitle / kilidi aç", "L", "lock kilit sabitle", () => _pcb.Canvas.ToggleLock()),
                ("Seçimi çoğalt", "Ctrl+D", "duplicate kopya", () => _pcb.Canvas.Duplicate()),
                ("Parçaları otomatik yerleştir", null, "place yerleşim auto", () => _pcb.RunAuto("Place")),
                ("Otomatik rota", null, "route yol çiz autoroute", () => _pcb.RunAuto("Route")),
                ("Dolguları doldur", "B", "zone fill bakır alan", () => _pcb.RunAuto("Fill")),
                ("Damla", null, "teardrop", () => _pcb.RunAuto("Teardrop")),
                ("Kart ayarları", null, "board setup kural sınıf katman", () => _pcb.OpenBoardSetup()),
                ("Izgarayı göster / gizle", null, "grid", () => _pcb.ToggleGrid()),
                ("Çizgileri 45°'ye kısıtla / serbest bırak", null, "angle 45 açı", () => _pcb.Toggle45()),
                ("Kartı sığdır", "Home", "fit zoom ekran", () => _pcb.Canvas.Fit()),
                ("Seçime sığdır", null, "fit selection zoom yakınlaştır", () => _pcb.Canvas.FitSelection()),
                ("Kartta bul", "Ctrl+F", "find ara parça değer hat yazı", () => _pcb.FindOnBoard()),
                ("Yeni kart", null, "kart board pcb ikinci ekle panel", () => _pcb.NewBoard()),
                ("Kartı yeniden adlandır", null, "kart board ad isim", () => _pcb.RenameBoard()),
                ("Kartı kaldır", null, "kart board sil", () => _pcb.RemoveBoard()),
                ("Kartlar arası demetler", null, "demet kablo harness konnektör", () => _pcb.ShowHarnesses()),
                ("Footprint düzenleyici", null, "footprint ayak izi ped düzenle editor", () => _pcb.OpenFootprintEditor()),
                ("Kartı modül parça yap", null, "module modül kütüphane parça", () => _pcb.SaveAsModule()),
                ("KiCad'e aktar", null, "kicad export dışa aktar", () => _pcb.ExportKiCad()),
                ("KiCad'den yerleşimi al", null, "kicad import içe aktar yerleşim yol", () => _pcb.ImportKiCadLayout()),
            })
            {
                var run = act;
                yield return new PaletteCommand("PCB", title, () =>
                {
                    Navigate("pcb");
                    run();
                }, key) { Context = "pcb", Keywords = keywords, Ready = () => W.Schematic.Board != null };
            }

            yield return new PaletteCommand("PCB", "Kart istatistikleri", () =>
            {
                Navigate("pcb");
                Dispatcher.BeginInvoke(new Action(_pcb.ShowStatistics), System.Windows.Threading.DispatcherPriority.Loaded);
            }) { Context = "pcb", Keywords = "statistics delik drill sayı ped via alan uzunluk incele inspect", Ready = () => W.Schematic.Board != null };
            yield return new PaletteCommand("Dünya", "Çakışma algıla", () =>   // [interference] SolidWorks' Interference Detection
            {
                Navigate("world");
                _world.CheckInterference();
            }) { Context = "world", Keywords = "interference çakışma iç içe girme hacim montaj collision overlap", Ready = () => W.ActiveWorld?.Objects.Count > 1 };
            yield return new PaletteCommand("Dünya", "Boşluk doğrula", () =>   // [clearance] SolidWorks' Clearance Verification
            {
                Navigate("world");
                _world.CheckClearance();
            }) { Context = "world", Keywords = "clearance boşluk mesafe yakın aralık tolerans montaj gap distance", Ready = () => W.ActiveWorld?.Objects.Count > 1 };
            yield return new PaletteCommand("Dünya", "Delik hizası", () =>   // [holes] SolidWorks' Hole Alignment
            {
                Navigate("world");
                _world.CheckHoleAlignment();
            }) { Context = "world", Keywords = "hole alignment delik hiza eksen kayık cıvata vida montaj misaligned bolt", Ready = () => W.ActiveWorld?.Objects.Count > 1 };
            yield return new PaletteCommand("Dünya", "Tolerans zinciri", () =>   // [tolerans-zinciri]
            {
                Navigate("world");
                _world.OpenTolerances();
            }) { Context = "world", Keywords = "tolerance stack-up chain tolerans yığılması ölçü zinciri boşluk aralık en kötü durum rss iso 2768 geçme", Ready = () => W.ActiveWorld?.Objects.Count > 1 };
            yield return new PaletteCommand("Dünya", "Patlatılmış görünüm", () =>   // [explode]
            {
                Navigate("world");
                _world.OpenExplode();
            }) { Context = "world", Keywords = "exploded view patlat ayır montaj sırası explode animation", Ready = () => W.ActiveWorld?.Objects.Count > 1 };
            // [b19-yogunluk] the part page's grouped commands
            foreach (var (title, key, keywords, act) in new (string, string?, string, Action)[]
            {
                ("Birleşim", null, "union boolean birleştir", () => _model.Combine(BooleanOp.Union)),
                ("Fark", null, "difference subtract boolean kes çıkar", () => _model.Combine(BooleanOp.Difference)),
                ("Kesişim", null, "intersect boolean ortak", () => _model.Combine(BooleanOp.Intersection)),
                ("Kesit görünümü", null, "section cut kesit", () => _model.Inspect("Section")),
                ("Analiz", null, "analysis draft curvature symmetry eğrilik simetri", () => _model.Inspect("Analysis")),
                ("Statik analiz", null, "static study fem stress gerilme", () => _model.Inspect("Study")),
                ("Katı görünüm", "Z", "solid shading", () => _model.Shade(Modeling.ShadingMode.Solid)),
                ("Tel kafes", "Shift+Z", "wireframe", () => _model.Shade(Modeling.ShadingMode.Wireframe)),
                ("X-ray (saydam)", "Alt+Z", "transparent see-through", () => _model.Shade(Modeling.ShadingMode.XRay)),
                ("Kenarlar", null, "edges tel kafes", () => _model.ToggleEdges()),
                ("İçe aktar…", null, "import stl obj step ply", () => _model.Import()),
                ("Dışa aktar…", null, "export stl obj step ply 3mf dxf pdf", () => _model.Export()),
                ("Teknik resim…", null, "technical drawing sheet section detail kesit ayrıntı pafta pdf svg dxf", () => _model.TechnicalDrawing()),
            })
            {
                var run = act;
                yield return new PaletteCommand("Parça", title, () =>
                {
                    Navigate("model");
                    run();
                }, key) { Context = "model", Keywords = keywords };
            }

            // [b19-yogunluk] what left the world's and the assembly's bars: in the palette, by name
            foreach (var (title, key, keywords, act) in new (string, string?, string, Action)[]
            {
                ("Kütle ve ağırlık merkezi", null, "mass centre kütle merkezi", () => _world.ToggleMass()),
                ("Döndürme adımı kadar çevir", "Ctrl+E", "rotate step döndür", () => _world.RotateByStep()),
                ("Tutamaç: pivotta / şeklin ortasında", null, "handle pivot center merkez", () => _world.SetHandleCentre(!_world.HandleCentre)),
                ("Tutamaç: parçanın eksenleri / dünyanınki", null, "handle axes local world yerel eksen", () => _world.SetHandleLocal(!_world.HandleLocal)),
                ("Sahne + Oyun görünümü", "G", "game view split oyun", () => _world.ToggleStudio()),
                ("Kaplamalar", "`", "overlays göster gizle ipucu küp", () => _world.OpenOverlays()),
                ("Kamera takibi", "Shift+F", "follow camera takip", () => _world.ToggleFollow()),
            })
            {
                var run = act;
                yield return new PaletteCommand("Dünya", title, () =>
                {
                    Navigate("world");
                    run();
                }, key) { Context = "world", Keywords = keywords, Ready = () => W.ActiveWorld != null };
            }

            yield return new PaletteCommand("Dünya", "Bağları denetle", () =>
            {
                Navigate("world");
                _world.CheckMates();
            }) { Context = "world", Keywords = "kontrol çelişki serbestlik mate check constraints", Ready = () => W.ActiveWorld?.Mates?.Count > 0 };
            foreach (var p in W.Schematic.Parts)
            {
                var def = W.Library.Find(p.PartId);
                if (def == null || def.Symbol is RobotTwin.CoreSim.Design.SymbolKind.Ground or RobotTwin.CoreSim.Design.SymbolKind.PowerRail) continue;
                string refDes = p.RefDes;
                yield return new PaletteCommand("Ölç", $"{refDes} akımını izle", () =>
                {
                    Navigate("schematic");
                    W.Simulation.AddCurrentProbe(refDes);
                    _schematic.ShowScope();
                    if (W.Simulation.State == SimState.Stopped) W.Status = $"{refDes} akımı osiloskopta; simülasyonu başlatın (F5)";
                }, null, def.Name)
                { Context = "schematic", OnlyWhenAsked = true, Keywords = "ölç osiloskop akım prob watch current probe monitor " + def.Name + " " + def.Category };
            }
            foreach (var t in Examples.WorldTemplates.All)
            {
                var template = t;
                yield return new PaletteCommand("Dünya şablonu", t.Title, () => NewWorld(template.Build()), null, t.Description);
            }

            foreach (var ex in Examples.ExampleProjects.All)
            {
                var example = ex;
                yield return new PaletteCommand("Örnek", ex.Title, () =>
                {
                    W.Load(example.Build(), null);
                    Navigate(example.Page);
                });
            }

            foreach (var path in RecentFiles.Load())
            {
                var p = path;
                yield return new PaletteCommand("Son dosya", Path.GetFileName(path), () => OpenFile(p), null, Path.GetDirectoryName(path));
            }

            foreach (var preset in W.Library.Presets)
            {
                var id = preset.Id;
                yield return new PaletteCommand("Parça ekle", preset.Name, () => PlacePart(id), null, preset.Category)
                {
                    Context = "schematic",
                    OnlyWhenAsked = true,
                    Keywords = "ekle yerleştir koy add place " + preset.Category
                };
            }
        }
    }
}
