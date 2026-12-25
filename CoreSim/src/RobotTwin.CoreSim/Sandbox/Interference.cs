using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[interference] Two parts that occupy the same space: how much, and where.</summary>
    public sealed class InterferencePair
    {
        public string A { get; internal set; } = string.Empty;
        public string B { get; internal set; } = string.Empty;

        /// <summary>Overlap volume (mm³); 0 for parts that only touch (when touching counts).</summary>
        public double VolumeMm3 { get; internal set; }

        /// <summary>[montaj-ortami] Overlap volume (m³).</summary>
        public double VolumeM3 => VolumeMm3 * 1e-9;

        /// <summary>[gercek-yuzey] How deep the parts are in each other, across the overlap's thinnest way (mm).</summary>
        public double DepthMm { get; internal set; }

        /// <summary>Middle of the overlap, world metres.</summary>
        public Vec3 Center { get; internal set; }

        /// <summary>[montaj-ortami] The box (world, m) the overlap lies in.</summary>
        public Vec3 Min { get; internal set; }

        public Vec3 Max { get; internal set; }

        /// <summary>Joined by a joint (a horn on its servo, a wheel on its motor): often meant to overlap.</summary>
        public bool Joined { get; internal set; }
    }

    /// <summary>[interference] What SolidWorks' Interference Detection asks.</summary>
    public sealed class InterferenceOptions
    {
        /// <summary>Only these objects (by id) against everything; null: every pair.</summary>
        public ICollection<string>? Only { get; set; }

        /// <summary>Parts that only touch count too (SolidWorks' "treat coincidence as interference").</summary>
        public bool TouchingCounts { get; set; }

        /// <summary>Pairs joined by a joint are checked too (off: a horn on its servo is not news).</summary>
        public bool IncludeJoined { get; set; }

        /// <summary>How far apart (mm) the parts are looked through for an overlap; what is found is measured closer.</summary>
        public double ResolutionMm { get; set; } = 0.5;

        /// <summary>Where a part stands now; null, or null for a part: where the document places it.</summary>
        public Func<WorldObject, (Vec3 Position, Quat Orientation)?>? At { get; set; }
    }

    /// <summary>
    /// [interference] SolidWorks' Interference Detection for an assembly or world: every pair of parts whose solids
    /// overlap, with the overlap volume and where it is. [gercek-yuzey] Each part is its own surface in its pose (a hole is
    /// open, a hollow box is hollow); two faces only touching share nothing.
    /// </summary>
    public static class Interference
    {
        public static List<InterferencePair> Find(WorldDocument world, IWorldGeometry geometry, InterferenceOptions? options = null)
        {
            options ??= new InterferenceOptions();
            var solids = PartSolid.AllOf(world, geometry, options.At);
            var joined = JoinedPairs(world);
            var meant = MeantPairs(world);
            double step = Math.Max(1e-5, options.ResolutionMm / 1000);
            var result = PartSolid.OfPairs(solids, options.Only, TouchM, (a, b) => joined.Contains((a, b)) || meant.Contains((a, b)), options.IncludeJoined, (a, b, tied) =>
            {
                if (PartSolid.Between(a, b, step) is { } shared)
                    return new InterferencePair
                    {
                        A = a.Id, B = b.Id, VolumeMm3 = shared.Volume * 1e9, DepthMm = shared.Depth * 1000, Joined = tied,
                        Center = shared.Centre, Min = shared.Min, Max = shared.Max
                    };
                if (options.TouchingCounts && PartSolid.Gap(a, b, TouchM) is { } touch)
                    return new InterferencePair
                    {
                        A = a.Id, B = b.Id, Joined = tied, Center = (touch.OnA + touch.OnB) / 2,
                        Min = Vec3.Min(touch.OnA, touch.OnB), Max = Vec3.Max(touch.OnA, touch.OnB)
                    };
                return null;
            });
            return result.OrderByDescending(r => r.VolumeMm3).ToList();
        }

        /// <summary>Surfaces nearer than this touch (m).</summary>
        private const double TouchM = 1e-5;

        /// <summary>
        /// The pairs that run in one another on purpose, both ways round: a shaft a mate marks as pressed into its hole
        /// (<see cref="WorldMate.PressFit"/>), two gears in mesh, a pinion and its rack, a screw in its nut.
        /// </summary>
        internal static HashSet<(string, string)> MeantPairs(WorldDocument world)
        {
            var meant = new HashSet<(string, string)>();
            void Pair(string? a, string? b)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return;
                meant.Add((a!, b!));
                meant.Add((b!, a!));
            }

            foreach (var m in world.Mates ?? new List<WorldMate>())
                if (m.PressFit) Pair(m.A.Object, m.B.Object);
            foreach (var c in world.Couplings ?? new List<WorldCoupling>())
                if (c.Kind != WorldCoupling.Belt) Pair(c.PulleyA, c.PulleyB);
            return meant;
        }

        /// <summary>
        /// The pairs a joint ties together, both ways round; and [assembly-check] every two parts welded into one rigid
        /// body by fixed joints between their main bodies (a ball caster and its post, both fixed to the plate, move as one
        /// solid in the physics: a ball sunk into its housing is how it is built, not a clash). A fixed joint on a moving
        /// port (a wheel on a motor's shaft) does not weld its part to the rest: that one turns, its rubbing is news.
        /// </summary>
        internal static HashSet<(string, string)> JoinedPairs(WorldDocument world)
        {
            var joined = new HashSet<(string, string)>();
            var parent = new Dictionary<string, string>(StringComparer.Ordinal);
            string Root(string x)
            {
                while (parent.TryGetValue(x, out var p) && p != x) x = parent[x] = parent.TryGetValue(p, out var pp) ? pp : p;
                return x;
            }

            foreach (var j in world.Joints)
            {
                if (j.ObjectB == null) continue;   // fixed to the world: no second part
                joined.Add((j.ObjectA, j.ObjectB));
                joined.Add((j.ObjectB, j.ObjectA));
                if (j.Kind != WorldJointKind.Fixed || !string.IsNullOrEmpty(j.PortA) || !string.IsNullOrEmpty(j.PortB)) continue;
                foreach (var id in new[] { j.ObjectA, j.ObjectB })
                    if (!parent.ContainsKey(id)) parent[id] = id;
                string ra = Root(j.ObjectA), rb = Root(j.ObjectB);
                if (ra != rb) parent[ra] = rb;
            }

            foreach (var group in parent.Keys.GroupBy(Root))
            {
                var members = group.ToList();
                for (int i = 0; i < members.Count; i++)
                for (int k = i + 1; k < members.Count; k++)
                {
                    joined.Add((members[i], members[k]));
                    joined.Add((members[k], members[i]));
                }
            }

            return joined;
        }
    }
}
