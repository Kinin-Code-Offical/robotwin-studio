using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [r-cesit-2] Each body's hardest impact since it was last read, kept step by step while a recording wants it: a hit
    /// shorter than the recording's sample (a dropped part's bounce lasts a fraction of a millisecond, the render samples
    /// every 2 ms) still shows, with where it happened.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<SceneBody, (double Force, Vec3 Point)> _impactPeaks = new Dictionary<SceneBody, (double, Vec3)>();

        /// <summary>Keep each body's hardest impact between reads (off: nothing kept, nothing spent).</summary>
        public bool KeepImpacts { get; set; }

        private void KeepImpactPeaks()
        {
            foreach (var b in Scene.Bodies)
                if (b.PeakImpactForce > 0 && (!_impactPeaks.TryGetValue(b, out var kept) || b.PeakImpactForce > kept.Force))
                    _impactPeaks[b] = (b.PeakImpactForce, b.PeakImpactPoint);
        }

        /// <summary>Appends each body's hardest impact since the last call (its id, the force, where) and forgets them.</summary>
        public void TakeImpactPeaks(List<(string BodyId, double Force, Vec3 Point)> into)
        {
            foreach (var kv in _impactPeaks) into.Add((kv.Key.Id, kv.Value.Force, kv.Value.Point));
            _impactPeaks.Clear();
        }
    }
}
