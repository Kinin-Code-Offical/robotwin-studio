using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [fem-yukler] The loads the last renders recorded on their parts, kept after their windows close, so the Part page can put
    /// them on the part they were recorded on (its study's "From simulation" load).
    /// </summary>
    internal static class RecordedLoads
    {
        private const int Most = 24;

        public sealed record Entry(AnalysisResult Run, string ObjectId, string Name, double From, double To, WorldBodyGeometry Shape);

        private static readonly List<(AnalysisResult Of, Entry Entry)> _kept = new List<(AnalysisResult, Entry)>();

        /// <summary>Keeps a render's loads; the same render shown again is not kept twice.</summary>
        public static void Keep(AnalysisResult run, WorldDocument world, IWorldGeometry geometry)
        {
            if (run.Loads.Count == 0 || _kept.Any(k => ReferenceEquals(k.Entry.Run.Loads.Values.FirstOrDefault(), run.Loads.Values.First()))) return;
            var slim = StudyWorldLoad.Kept(run);
            foreach (var (id, name) in StudyWorldLoad.Parts(run))
                if (world.Find(id) is { } o) _kept.Insert(0, (slim, new Entry(slim, id, name, run.Loads[id][0].Time, run.Loads[id][^1].Time, geometry.GeometryOf(o))));
            if (_kept.Count > Most) _kept.RemoveRange(Most, _kept.Count - Most);
        }

        /// <summary>The recorded loads of a part with this model part's shape, the latest first, and where its origin lies there.</summary>
        public static List<(Entry Entry, Vec3 Origin)> For(PolyMesh part) =>
            _kept.Select(k => (k.Entry, Origin: StudyWorldLoad.Origin(k.Entry.Shape, part))).Where(x => x.Origin != null).Select(x => (x.Entry, x.Origin!.Value)).ToList();
    }
}
