using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[clearance] Two parts nearer each other than the asked clearance: the gap and its two ends.</summary>
    public sealed class ClearancePair
    {
        public string A { get; internal set; } = string.Empty;
        public string B { get; internal set; } = string.Empty;

        /// <summary>The smallest gap between them (mm); 0 when they touch or overlap.</summary>
        public double GapMm { get; internal set; }

        /// <summary>The nearest point of A and of B (world metres): where to look.</summary>
        public Vec3 PointA { get; internal set; }

        public Vec3 PointB { get; internal set; }

        /// <summary>They share space (an interference, not just a small gap).</summary>
        public bool Overlapping { get; internal set; }

        /// <summary>Joined by a joint.</summary>
        public bool Joined { get; internal set; }
    }

    /// <summary>[clearance] What SolidWorks' Clearance Verification asks.</summary>
    public sealed class ClearanceOptions
    {
        /// <summary>The smallest acceptable gap (mm): pairs nearer than this are reported.</summary>
        public double MinimumMm { get; set; } = 1;

        /// <summary>Only these objects (by id) against everything; null: every pair.</summary>
        public ICollection<string>? Only { get; set; }

        /// <summary>Pairs that overlap are reported too (as gap 0); off leaves them to the interference check.</summary>
        public bool IncludeOverlapping { get; set; } = true;

        /// <summary>Pairs joined by a joint are checked too.</summary>
        public bool IncludeJoined { get; set; }

        /// <summary>Where a part stands now; null, or null for a part: where the document places it.</summary>
        public Func<WorldObject, (Vec3 Position, Quat Orientation)?>? At { get; set; }
    }

    /// <summary>
    /// [clearance] SolidWorks' Clearance Verification for an assembly or world: every pair of parts closer than a
    /// minimum gap (a wire's bend radius, a fan's breathing room, a tolerance stack), with the gap and its two nearest
    /// points. [gercek-yuzey] Each part is its own surface in its pose (as <see cref="Interference"/>), so a shaft in its hole
    /// has the gap its two radii leave; pairs whose boxes are farther apart than the minimum are skipped.
    /// </summary>
    public static class Clearance
    {
        public static List<ClearancePair> Find(WorldDocument world, IWorldGeometry geometry, ClearanceOptions? options = null)
        {
            options ??= new ClearanceOptions();
            var solids = PartSolid.AllOf(world, geometry, options.At);
            var joined = Interference.JoinedPairs(world);
            var meant = Interference.MeantPairs(world);
            double min = Math.Max(0, options.MinimumMm) / 1000;
            var result = PartSolid.OfPairs(solids, options.Only, min, (a, b) => joined.Contains((a, b)) || meant.Contains((a, b)), options.IncludeJoined, (a, b, tied) =>
            {
                if (PartSolid.Between(a, b, 5e-4) is { } shared)
                    return options.IncludeOverlapping
                        ? new ClearancePair { A = a.Id, B = b.Id, PointA = shared.Centre, PointB = shared.Centre, Overlapping = true, Joined = tied }
                        : null;
                return PartSolid.Gap(a, b, min) is { } gap
                    ? new ClearancePair { A = a.Id, B = b.Id, GapMm = gap.Distance * 1000, PointA = gap.OnA, PointB = gap.OnB, Joined = tied }
                    : null;
            });
            return result.OrderBy(r => r.GapMm).ToList();
        }
    }
}
