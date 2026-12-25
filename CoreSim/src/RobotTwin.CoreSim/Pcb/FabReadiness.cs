using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>[fab-ready] How a check of the board's readiness came out; NotChecked says plainly that it was not done.</summary>
    public enum ReadinessState
    {
        Pass,
        Warning,
        Fail,
        NotChecked
    }

    /// <summary>[fab-ready] One line of the readiness screen: what was checked, how it came out and the figures behind it.</summary>
    public sealed record ReadinessItem(string Name, ReadinessState State, string Detail);

    /// <summary>
    /// [fab-ready] The manufacturing readiness screen (D3): before the files go to the fab, every check the board has in one
    /// list, each with its outcome: the outline and size, the design rules, every net connected, the pours up to date, the
    /// fab's and the test's concerns (DFM/DFT), the drills, the Gerber and drill files read back by the independent reader
    /// and laid over the board, the BOM and the pick-and-place. What is not checked here is listed as such, not left out.
    /// </summary>
    public static class FabReadiness
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<ReadinessItem> Check(BoardDocument board, string projectName = "robotwin", Design.Fitting? fitting = null)
        {
            var items = new List<ReadinessItem>();
            var stats = BoardStatistics.Of(board);

            // the outline and its size
            bool outline = stats.Area > 0;
            items.Add(new ReadinessItem("Kart kenarı ve ölçüler",
                !outline ? ReadinessState.Fail : stats.Width > 500 || stats.Height > 500 ? ReadinessState.Warning : ReadinessState.Pass,
                outline
                    ? string.Format(Inv, "{0:0.##} × {1:0.##} mm, {2} bakır katman, {3:0.##} mm kalınlık", stats.Width, stats.Height, stats.CopperLayers, stats.Thickness)
                      + (stats.Width > 500 || stats.Height > 500 ? " · çoğu üreticinin 500 mm sınırını aşıyor" : string.Empty)
                    : "Kart kenarı kapalı değil: üretici kartın biçimini bilemez"));

            // [yigin] whether the layers fit into the board's thickness
            double thinnest = board.Stackup.MinimumThickness(board.Rules.CopperThicknessUm);
            items.Add(new ReadinessItem("Katman dizilimi", board.Stackup.Thickness < thinnest - 1e-9 ? ReadinessState.Fail : ReadinessState.Pass,
                board.Stackup.Thickness < thinnest - 1e-9
                    ? string.Format(Inv, "{0} katman {1:0.##} mm kalınlığa sığmıyor: yığın en az {2:0.00} mm", board.LayerCount, board.Stackup.Thickness, thinnest)
                    : string.Format(Inv, "{0} katman {1:0.##} mm kalınlığa sığıyor (yığın en az {2:0.00} mm)", board.LayerCount, board.Stackup.Thickness, thinnest)));

            // the design rules (what is not a connection: that has its own line)
            var drc = DesignRuleChecker.Check(board);
            static bool Asked(DrcViolation v) => DrcRuleCatalog.CategoryOf(v.Rule) != DrcRuleCatalog.Unconnected && v.Rule is not ("Dolgu güncel değil" or "Dolgu yapılmamış" or "Katman dizilimi");
            var all = drc.Where(Asked).ToList();
            var rules = DrcPolicy.Apply(board, all).Shown;   // [kart-api] with the board's own severities; what was accepted is no fault, but it is said
            int errors = rules.Count(v => v.Severity == DrcSeverity.Error), warnings = rules.Count - errors, waved = all.Count - rules.Count;
            bool gravely = waved > 0 && all.Count(v => v.Severity == DrcSeverity.Error) > errors;
            items.Add(new ReadinessItem("Tasarım kuralları (DRC)",
                errors > 0 ? ReadinessState.Fail : warnings > 0 || gravely ? ReadinessState.Warning : ReadinessState.Pass,
                (errors + warnings == 0 ? "Kural ihlali yok" : $"{errors} hata, {warnings} uyarı" + Firsts(rules)) + Waved(waved)));

            // every net connected
            var unrouted = DesignRuleChecker.UnroutedNets(board).Select(u => u.Net).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool known = unrouted.Count > 0 && DrcPolicy.Apply(board, drc.Where(v => v.Rule == "Bağlanmamış")).Shown.Count == 0;   // left open on purpose: joined off the board, say
            items.Add(new ReadinessItem("Bağlantı bütünlüğü",
                unrouted.Count == 0 ? ReadinessState.Pass : known ? ReadinessState.Warning : ReadinessState.Fail,
                unrouted.Count == 0 ? $"{stats.Nets} hattın hepsi bakırla bağlı"
                    : $"{unrouted.Count} hat bağlanmamış: " + string.Join(", ", unrouted.Take(5)) + (unrouted.Count > 5 ? " …" : string.Empty) + (known ? " · kabul edilmiş" : string.Empty)));

            // the pours
            int stale = drc.Count(v => v.Rule is "Dolgu güncel değil" or "Dolgu yapılmamış");
            items.Add(new ReadinessItem("Bakır dolgular",
                stale > 0 ? ReadinessState.Warning : ReadinessState.Pass,
                board.Zones.Count == 0 ? "Kartta dolgu yok" : stale > 0 ? $"{stale} dolgu son değişiklikten önce yapılmış ya da hiç yapılmamış: yeniden doldurun" : $"{board.Zones.Count} dolgu güncel"));

            // the fab's and the test's concerns
            var dfm = DfmChecker.Check(board);
            var concerns = DrcPolicy.Apply(board, dfm.Issues);
            items.Add(new ReadinessItem("Üretim ve test (DFM/DFT)",
                concerns.Errors > 0 ? ReadinessState.Fail : concerns.Warnings > 0 ? ReadinessState.Warning : ReadinessState.Pass,
                (concerns.Shown.Count == 0 ? "Uyarı yok" : $"{concerns.Shown.Count} uyarı" + Firsts(concerns.Shown)) + Waved(dfm.Issues.Count - concerns.Shown.Count) + string.Format(Inv, " · test erişimi %{0:0}", dfm.Coverage * 100)));

            // the drills
            var drills = stats.Drills;
            double smallest = drills.Count == 0 ? 0 : drills.Min(d => d.Diameter);
            int sizes = drills.Select(d => Math.Round(d.Diameter, 3)).Distinct().Count();
            var drillState = drills.Count == 0 ? ReadinessState.Pass
                : smallest < board.Rules.MinDrill - 1e-9 ? ReadinessState.Fail
                : sizes > 8 ? ReadinessState.Warning : ReadinessState.Pass;
            items.Add(new ReadinessItem("Delikler", drillState,
                drills.Count == 0 ? "Delik yok"
                    : string.Format(Inv, "{0} delik, {1} çap, en küçüğü {2:0.###} mm (kural {3:0.###} mm)", stats.Holes, sizes, smallest, board.Rules.MinDrill)
                      + (sizes > 8 ? " · çok çap: üretici ek ücret alabilir" : string.Empty)));

            // the files themselves, read back by the independent reader
            try
            {
                var files = GerberExporter.Generate(board, projectName, fitting);
                var report = GerberCheck.Check(board, files);
                items.Add(new ReadinessItem("Gerber ve delik dosyaları", report.Ok ? ReadinessState.Pass : ReadinessState.Fail, report.Summary()));
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is FormatException)
            {
                items.Add(new ReadinessItem("Gerber ve delik dosyaları", ReadinessState.Fail, "Dosyalar üretilemedi: " + Told.Of(ex).Turkish));
            }

            // the BOM and the pick-and-place
            var fitted = board.Components.Where(c => fitting == null || !fitting.NotFitted.Contains(c.RefDes)).ToList();   // [varyant-her-yerde]
            var noValue = fitted.Where(c => string.IsNullOrWhiteSpace(c.Value)).Select(c => c.RefDes).ToList();
            var noFootprint = fitted.Where(c => FootprintLibrary.Get(c.FootprintId) == null).Select(c => c.RefDes).ToList();   // [ayak-izi] none chosen, or one not known here
            int bomLines = Math.Max(0, GerberExporter.Bom(board, fitting).Split('\n').Count(l => l.Trim().Length > 0) - 1);
            items.Add(new ReadinessItem("Malzeme listesi (BOM)",
                noFootprint.Count > 0 ? ReadinessState.Fail : noValue.Count > 0 ? ReadinessState.Warning : ReadinessState.Pass,
                $"{fitted.Count} parça, {bomLines} satır"
                + (noFootprint.Count > 0 ? " · kılıfı olmayan: " + string.Join(", ", noFootprint.Take(5)) : string.Empty)
                + (noValue.Count > 0 ? " · değeri yazılmamış: " + string.Join(", ", noValue.Take(5)) : string.Empty)));
            items.Add(new ReadinessItem("Dizgi dosyası (CPL)", ReadinessState.Pass,
                $"{stats.PartsSmd} SMD, {stats.PartsThroughHole} delikli parça; üstte {stats.PartsTop}, altta {stats.PartsBottom}"
                + (stats.PartsSmd == 0 ? " · SMD yok: dizgi makinesi gerekmez" : string.Empty)));

            // what this screen does not check: said, not left out
            items.Add(Impedance.Readiness(board));   // [impedance] from the stackup
            items.Add(FabRules.Readiness(board));   // [fab-rules] the chosen fab's published limits
            items.Add(new ReadinessItem("Panelleme", ReadinessState.NotChecked, "Panel (V-kesim, kırma tırnakları) hazırlanmadı: üretici kartı tek parça alır"));
            return items;
        }

        /// <summary>"7 tamam · 1 uyarı · 1 sorun · 3 denetlenmedi".</summary>
        public static string Summary(IReadOnlyCollection<ReadinessItem> items)
        {
            int pass = items.Count(i => i.State == ReadinessState.Pass), warn = items.Count(i => i.State == ReadinessState.Warning);
            int fail = items.Count(i => i.State == ReadinessState.Fail), none = items.Count(i => i.State == ReadinessState.NotChecked);
            return $"{pass} tamam · {warn} uyarı · {fail} sorun · {none} denetlenmedi";
        }

        /// <summary>Whether the files may go: nothing failed.</summary>
        public static bool Ready(IEnumerable<ReadinessItem> items) => items.All(i => i.State != ReadinessState.Fail);

        /// <summary>[kart-api] How many markers were accepted, or are of rules set not to be checked.</summary>
        private static string Waved(int n) => n == 0 ? string.Empty : $" · {n} işaret kabul edilmiş ya da denetlenmiyor";

        private static string Firsts(IEnumerable<DrcViolation> list)
        {
            var rules = list.GroupBy(v => v.Rule).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} ×{g.Count()}").ToList();
            return rules.Count == 0 ? string.Empty : " (" + string.Join(", ", rules) + ")";
        }
    }
}
