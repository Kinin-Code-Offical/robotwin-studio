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
        // ================================================================ parts: delete, duplicate, footprint picker, help

        /// <summary>Deleting a footprint removes its part from the schematic too (the board is synchronised from it).</summary>
        private void DeleteParts(List<BoardComponent> parts)
        {
            var board = Board;
            var names = parts.Select(c => c.RefDes).ToList();
            string said = names.Count == 1 ? $"{names[0]} silindi (şemadan da)" : $"{names.Count} parça silindi (şemadan da)";
            Edit(said, () =>
            {
                W.Schematic.Parts.RemoveAll(p => names.Contains(p.RefDes, StringComparer.OrdinalIgnoreCase));
                BoardDocument.Synchronize(W.Schematic, W.Library, board);
            });
            W.OfferUndo(said);   // [ui-geri-al] the circuit and the board back together
            Canvas.Select(null);
        }

        /// <summary>Copies of parts: new schematic parts with the same model and parameters, synchronised onto the board.</summary>
        private IReadOnlyList<BoardComponent> DuplicateParts(IReadOnlyList<BoardComponent> sources)
        {
            var board = Board;
            var created = new List<string>();
            foreach (var src in sources)
            {
                var part = W.Schematic.FindPart(src.RefDes);
                if (part == null) continue;
                var copy = W.Schematic.AddPart(W.Library, part.PresetId ?? part.PartId, new GridPoint(part.Position.X + 4, part.Position.Y + 4), part.Rotation);
                foreach (var kv in part.Parameters) copy.Parameters[kv.Key] = kv.Value;
                copy.Mirror = part.Mirror;
                created.Add(copy.RefDes);
            }

            if (created.Count == 0) return Array.Empty<BoardComponent>();
            BoardDocument.Synchronize(W.Schematic, W.Library, board);
            return created.Select(r => board.Find(r)).Where(c => c != null).Select(c => c!).ToList();
        }

        /// <param name="also">The parts picked with it: those the footprint has a pad for every pin of get it too.</param>
        private void PickFootprint(BoardComponent comp, IReadOnlyList<BoardComponent>? also = null)
        {
            var part = W.Schematic.FindPart(comp.RefDes);
            var def = part != null ? W.Library.Find(part.PartId) : null;
            var required = new List<string>();
            if (part != null && def != null)
            {
                var parameters = W.Schematic.ResolveParameters(W.Library, part);
                required = def.Pins.Select(p => def.ResolvePad(p, parameters)).Distinct().ToList();
            }

            var id = PcbDialogs.PickFootprint(Owner, comp.FootprintId, required);
            if (id != null && !string.Equals(id, comp.FootprintId, StringComparison.OrdinalIgnoreCase)) AssignFootprint(comp, id, also);
        }

        private void OnHelpClose(object sender, MouseButtonEventArgs e) => HelpOverlay.Visibility = Visibility.Collapsed;

        private void ToggleHelp()
        {
            if (HelpOverlay.Visibility == Visibility.Visible)
            {
                HelpOverlay.Visibility = Visibility.Collapsed;
                return;
            }

            if (HelpColumns.Children.Count == 0)
            {
                var groups = new (string Title, (string Key, string Text)[] Rows)[]
                {
                    ("Seçim ve düzen", new[]
                    {
                        ("Tık / Shift+tık", "seç / seçime ekle-çıkar"), ("Sürükle (boşta)", "kutu seçimi: sağa = içindekiler, sola = değenler"), ("Ctrl+A", "tümünü seç"),
                        ("M", "taşı (yollar yerinde kalır)"), ("G", "sürükle (yol uçları gelir)"), ("D", "yol parçasını açıyı koruyarak sürükle"),
                        ("Oklar / Shift+oklar", "1 / 10 ızgara kaydır"), ("R / Shift+R", "döndür"), ("F", "alt/üst yüze çevir (seçim yoksa sığdır)"),
                        ("L", "kilitle / aç"), ("E", "özellikler"), ("Del / Geri", "seçimi sil (parça şemadan da silinir)"), ("U", "tüm yolu seç"),
                        ("W / Shift+W", "yol genişliği: sonraki / önceki"), ("Ctrl+C / X / V / D", "kopyala / kes / yapıştır / çoğalt"), ("Ctrl+Z / Ctrl+Y", "geri al / yinele")
                    }),
                    ("Yol çizme (X)", new[]
                    {
                        ("X", "yol aracı"), ("Tık", "noktayı sabitle; ped/yol/via üstünde bitir"), ("V", "via koy ve katman değiştir"), ("PgUp / PgDn", "via ile üst / alt katmana"),
                        ("/", "açı yönü (önce çapraz / önce düz)"), ("Boşluk", "45° / 90° mod"), ("W / Shift+W", "genişlik"), ("Geri", "son parçayı geri al"),
                        ("Enter / çift tık", "bitir"), ("Esc", "iptal · sağ tık: rota menüsü")
                    }),
                    ("Görünüm ve katmanlar", new[]
                    {
                        ("Home (veya F)", "sığdır"), ("+ / − / tekerlek", "yakınlaştır / uzaklaştır"), ("Orta tuş, sağ sürükle", "kaydır"), ("PgUp / PgDn", "etkin katman"),
                        ("V", "üst / alt katman"), ("H", "yalnızca etkin katman / hepsi"), ("`", "imleçteki hattı vurgula"), ("B / Ctrl+B", "dolguları doldur / boşalt")
                    }),
                    ("Araçlar", new[]
                    {
                        ("Z", "dolgu alanı çiz"), ("T", "serigrafi yazısı"), ("Ctrl+Shift+M", "ölç"), ("Ctrl+Shift+H", "ölçü çizgisi"), ("F8 / Shift+F8", "sonraki / önceki DRC işareti"), ("Sol çubuk", "kart kenarı, montaj deliği"),
                        ("Sağ tık", "bağlam menüsü (parça, yol, via, dolgu, boş alan)"), ("?", "bu liste")
                    })
                };
                foreach (var (title, rows) in groups)
                {
                    var col = new StackPanel { Width = 400, Margin = new Thickness(0, 0, 24, 14) };
                    col.Children.Add(new TextBlock { Text = title, Style = S("Text.Overline"), Margin = new Thickness(0, 0, 0, 6) });
                    foreach (var (key, text) in rows)
                    {
                        var row = new Grid { Margin = new Thickness(0, 0, 0, 3) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                        row.ColumnDefinitions.Add(new ColumnDefinition());
                        row.Children.Add(new TextBlock { Text = key, Style = S("Text.Mono"), Foreground = B("B.Text"), FontSize = 12 });
                        var t = new TextBlock { Text = text, Style = S("Text.Body"), FontSize = 12 };
                        Grid.SetColumn(t, 1);
                        row.Children.Add(t);
                        col.Children.Add(row);
                    }

                    HelpColumns.Children.Add(col);
                }
            }

            HelpOverlay.Visibility = Visibility.Visible;
        }
    }
}
