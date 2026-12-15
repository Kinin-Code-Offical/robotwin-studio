using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[d3-3] What a render's numerical uncertainty was measured against.</summary>
    public enum AccuracyCheck
    {
        /// <summary>The first seconds run again at half the time step.</summary>
        TimeStep,

        /// <summary>The first seconds run again with the solvers in the other order.</summary>
        StepOrder,

        /// <summary>A part's stress on a finer mesh.</summary>
        Mesh,

        /// <summary>The air's drag on a finer grid (grid convergence index).</summary>
        FlowGrid
    }

    /// <summary>[d3-3] How much a result moved when its check was run: within 2 %, within 10 %, more.</summary>
    public enum AccuracyVerdict
    {
        Independent,
        Slight,
        Sensitive
    }

    /// <summary>[d3-3] One check of a render: what moved, by how much, the verdict and what to do about it.</summary>
    public sealed class AccuracyItem
    {
        public AccuracyCheck Check { get; set; }

        /// <summary>The part, the channel or the flow it is about ("" for the run as a whole).</summary>
        public string Subject { get; set; } = string.Empty;

        /// <summary>The relative change (0.05 = 5 %).</summary>
        public double Share { get; set; }

        /// <summary>For the run's checks: the most a path moved (m), and the object.</summary>
        public double PositionM { get; set; } = double.NaN;

        public string? PositionObject { get; set; }

        /// <summary>[hf-render] The time step, or the part's mesh, was chosen for the result, and whether the result settled with it.</summary>
        public bool Chosen { get; set; }

        public bool Settled { get; set; } = true;

        public AccuracyVerdict Verdict => AccuracyReport.VerdictOf(Share);
    }

    /// <summary>
    /// [d3-3] A render's numerical uncertainty as a report: each check it ran (the time step halved, the solvers' order,
    /// a part's mesh refined, the flow's grid refined) with its relative change, a verdict on fixed bounds (2 % and 10 %,
    /// as the render's notes judged them) and the run's verdict, the worst of them. The bounds are where engineering
    /// practice puts them: a grid convergence index under a few per cent is a converged result, over ten is a mesh
    /// that decides the answer.
    /// </summary>
    public static class AccuracyReport
    {
        public const double Fine = 0.02, Coarse = 0.10;

        public static AccuracyVerdict VerdictOf(double share) =>
            !(share <= Coarse) ? AccuracyVerdict.Sensitive : share > Fine ? AccuracyVerdict.Slight : AccuracyVerdict.Independent;

        public static List<AccuracyItem> Of(AnalysisResult r)
        {
            var items = new List<AccuracyItem>();
            if (r.StepCheck is { } sc && double.IsFinite(sc.Share))
                items.Add(new AccuracyItem { Check = AccuracyCheck.TimeStep, Chosen = sc.Chosen, Settled = sc.Settled, Subject = (sc.Chosen || sc.LoadRelative > sc.WorstRelative ? sc.LoadObject : sc.WorstChannel) ?? string.Empty, Share = sc.Share, PositionM = sc.PositionM, PositionObject = sc.PositionObject });
            if (r.OrderCheck is { } oc && double.IsFinite(oc.WorstRelative))
                items.Add(new AccuracyItem { Check = AccuracyCheck.StepOrder, Subject = oc.WorstChannel ?? string.Empty, Share = oc.WorstRelative, PositionM = oc.PositionM, PositionObject = oc.PositionObject });
            foreach (var st in r.Stress.Where(x => double.IsFinite(x.MeshChange)))
                items.Add(new AccuracyItem { Check = AccuracyCheck.Mesh, Chosen = st.MeshChosen, Settled = st.MeshSettled, Subject = st.Name, Share = Math.Abs(st.MeshChange) });
            foreach (var flow in r.AeroFrames.Where(a => double.IsFinite(a.GridUncertainty)).GroupBy(a => a.Name))
                items.Add(new AccuracyItem { Check = AccuracyCheck.FlowGrid, Subject = flow.Key, Share = flow.Max(a => Math.Abs(a.GridUncertainty)) });
            return items;
        }

        /// <summary>The run's verdict: its worst check's; null when it ran none.</summary>
        public static AccuracyVerdict? Overall(IReadOnlyCollection<AccuracyItem> items) =>
            items.Count == 0 ? (AccuracyVerdict?)null : items.Max(i => i.Verdict);
    }
}
