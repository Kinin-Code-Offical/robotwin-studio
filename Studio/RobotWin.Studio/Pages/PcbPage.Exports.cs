using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using static RobotWin.Studio.Pcb.PcbForms;
using Track = RobotTwin.CoreSim.Pcb.Track;
using Path = System.IO.Path;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage
    {
        // ================================================================ exports and modules

        private string ProjectFileName()
        {
            string name = string.IsNullOrWhiteSpace(W.Schematic.Title) ? "robotwin" : W.Schematic.Title;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        private void OnExport(object sender, RoutedEventArgs e)
        {
            var board = Board;
            if (board.WithoutFootprint() is { Count: > 0 } bare)
            {
                // [b57-ayak-izi-projede]
                Dialog.Show(Owner!, "Ayak izi bulunamadı", string.Join("\n", bare.Take(12).Select(c => c.RefDes + ": " + c.FootprintId)) + (bare.Count > 12 ? "\n…" : string.Empty), "Tamam");
                Canvas.SetSelection(bare);
                return;
            }

            var unrouted = DesignRuleChecker.UnroutedNets(board);
            if (unrouted.Count > 0)
            {
                int answer = Dialog.Show(Owner!, "Rota tamamlanmamış",
                    $"{unrouted.Count} hatta bağlanmamış ped var. Dosyalar yine de üretilsin mi?", "Üret", "Vazgeç");
                if (answer != 0) return;
            }

            string name = ProjectFileName();
            var dlg = new SaveFileDialog
            {
                Title = RobotWin.Studio.Shell.Lang.T($"Üretim dosyalarını kaydet ({board.LayerCount} katman Gerber + delik + BOM + CPL)"),
                Filter = RobotWin.Studio.Shell.Lang.Filter("ZIP arşivi (*.zip)|*.zip"),
                FileName = name + "-gerber.zip"
            };
            if (dlg.ShowDialog(Owner) != true) return;
            try
            {
                GerberExporter.WriteZip(board, dlg.FileName, name.Replace(' ', '_'), Variants.FittingOf(W.Schematic, W.Library));   // [variants] its BOM and pick-and-place
                Canvas.Refresh();

                // [gerber-check] What was written, read back by an independent reader and laid over the board.
                GerberCheckReport report;
                var cursor = System.Windows.Input.Mouse.OverrideCursor;
                System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
                try { report = GerberCheck.Check(board, GerberCheck.ReadZip(dlg.FileName)); }
                finally { System.Windows.Input.Mouse.OverrideCursor = cursor; }
                W.Status = "Üretim dosyaları kaydedildi: " + Path.GetFileName(dlg.FileName) + " · " + report.Summary();
                if (!report.Ok)
                {
                    var lines = report.Layers.Where(l => !l.Ok)
                        .SelectMany(l => l.Differences.Take(5).Select(d => l.File + ": " + d).Concat(l.Warnings.Take(3).Select(w => l.File + ": " + w)))
                        .Concat(report.Drills.Where(d => !d.Ok).SelectMany(d => d.Problems.Take(5).Select(p => d.File + ": " + p)));
                    Dialog.Show(Owner!, "Üretim dosyaları kartla uyuşmuyor", string.Join("\n", lines), "Tamam");
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(Owner!, "Kaydedilemedi", ex);
            }
        }

        /// <summary>
        /// [kicad-in] Brings back a board worked on in KiCad: its placements (by reference designator), tracks, vias, zones and
        /// holes, after listing what changed. Footprints and the schematic stay this project's.
        /// </summary>
        private void OnImportKiCadLayout(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = RobotWin.Studio.Shell.Lang.T("KiCad kartından yerleşim ve yolları al"),
                Filter = RobotWin.Studio.Shell.Lang.Filter("KiCad kartı (*.kicad_pcb)|*.kicad_pcb"),
            };
            if (dlg.ShowDialog(Owner) != true) return;
            KiCadLayout layout;
            try
            {
                layout = KiCadBoardImport.Read(File.ReadAllText(dlg.FileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
            {
                Dialog.Fail(Owner!, "Okunamadı", ex);
                return;
            }

            var board = Board;
            var changes = BoardDiff.Compare(board, layout);
            if (changes.Count == 0 && layout.Warnings.Count == 0)
            {
                W.Status = "KiCad kartı bu kartla aynı: alınacak değişiklik yok.";
                return;
            }

            var lines = changes.Take(40).Select(c => (c.Applies ? "• " : "– ") + RobotWin.Studio.Shell.Lang.T(c.Text)).ToList();
            if (changes.Count > 40) lines.Add(RobotWin.Studio.Shell.Lang.T($"… ve {changes.Count - 40} değişiklik daha"));
            lines.AddRange(layout.Warnings.Select(w => "! " + RobotWin.Studio.Shell.Lang.T(w)));
            int applies = changes.Count(c => c.Applies);
            if (applies == 0)
            {
                Dialog.Show(Owner!, "KiCad'deki değişiklikler", string.Join("\n", lines), "Tamam");
                return;
            }

            int answer = Dialog.Show(Owner!, "KiCad'deki değişiklikler", string.Join("\n", lines), $"{applies} değişikliği al", "Vazgeç");
            if (answer != 0) return;
            Edit($"KiCad'den {applies} değişiklik alındı: {Path.GetFileName(dlg.FileName)}", () => BoardDiff.Apply(board, layout));
            UpdatePanel();
        }

        /// <summary>Whole project as a KiCad 8 project folder inside a zip (opens directly in KiCad).</summary>
        private void OnExportKiCad(object sender, RoutedEventArgs e)
        {
            var board = Board;
            string name = ProjectFileName().Replace(' ', '_');
            var dlg = new SaveFileDialog
            {
                Title = RobotWin.Studio.Shell.Lang.T("KiCad projesi olarak dışa aktar"),
                Filter = RobotWin.Studio.Shell.Lang.Filter("ZIP arşivi (*.zip)|*.zip"),
                FileName = name + "-kicad.zip"
            };
            if (dlg.ShowDialog(Owner) != true) return;
            try
            {
                KiCadExporter.WriteProjectZip(dlg.FileName, W.Schematic, W.Library, board, name);
                W.Status = "KiCad projesi kaydedildi: " + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                Dialog.Fail(Owner!, "Dışa aktarılamadı", ex);
            }
        }

        private void OnSaveAsModule(object sender, RoutedEventArgs e)
        {
            if (W.Schematic.Parts.Count == 0)
            {
                Dialog.Show(Owner!, "Boş tasarım", "Modül yapmak için önce bir devre ve kart tasarlayın.", "Tamam");
                return;
            }

            MainBoard();   // [cok-kart] a module is the design with its own board: the one on the screen may be another of the project's
            var dlg = new ModuleDialog(W.Schematic, W.Library) { Owner = Owner };
            if (dlg.ShowDialog() != true) return;
            try
            {
                string id = UserLibrary.MakeId(W.Library, dlg.ModuleName);
                var part = RobotTwin.CoreSim.Formats.CustomPart.FromDesign(W.Schematic, W.Library, id, dlg.ModuleName, dlg.SelectedPorts);
                part.Author = Environment.UserName;
                UserLibrary.Save(W.Library, part);
                W.Status = $"'{part.Name}' modülü kütüphaneye eklendi ({part.Module!.Ports.Count} pin)";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                Dialog.Fail(Owner!, "Modül kaydedilemedi", ex);
            }
        }
    }
}
