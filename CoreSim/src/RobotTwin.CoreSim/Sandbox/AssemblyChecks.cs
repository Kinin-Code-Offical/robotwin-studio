using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [montaj-ortami] Parts inside each other, by their real geometry (their triangle meshes where the app gives them,
    /// their solids otherwise). A pair a mate marks as a press fit on purpose (<see cref="WorldMate.PressFit"/>) is left out.
    /// </summary>
    public static class AssemblyInterference
    {
        public static List<InterferencePair> Find(WorldDocument w, AssemblyGeometry geometry)
        {
            // [montaj-ortami] contract first: the body follows
            return new List<InterferencePair>();
        }
    }

    /// <summary>[montaj-ortami] How a shaft sits in its hole.</summary>
    public enum FitKind
    {
        /// <summary>The shaft is smaller than the hole: it turns and slides (the gap is <see cref="FitResult.AmountM"/>).</summary>
        Clearance,

        /// <summary>Within the two diameters' tolerance of each other: either way.</summary>
        Transition,

        /// <summary>The shaft is bigger than the hole: it has to be pressed in (the overlap is <see cref="FitResult.AmountM"/>).</summary>
        Interference
    }

    /// <summary>[montaj-ortami] A concentric mate's shaft and hole: the fit, its amount, the diameters, and whether it goes through.</summary>
    public sealed class FitResult
    {
        public FitKind Kind { get; init; }

        /// <summary>The diametral gap (clearance) or overlap (interference), m.</summary>
        public double AmountM { get; init; }

        public double ShaftDiameterM { get; init; }
        public double HoleDiameterM { get; init; }

        /// <summary>The shaft can go as deep as the mates seat it (the hole is open or deep enough and wide enough).</summary>
        public bool ThroughOk { get; init; }

        /// <summary>Why not (Turkish), or what was not found; null when it fits through.</summary>
        public string? Reason { get; init; }

        public string? ReasonEnglish { get; init; }

        /// <summary>No shaft and hole could be read from the two parts.</summary>
        public bool Unknown { get; init; }
    }

    /// <summary>[montaj-ortami] The shaft and hole a concentric mate names, read from their parts' geometry.</summary>
    public static class AssemblyFit
    {
        public static FitResult Of(WorldDocument w, WorldMate concentric, AssemblyGeometry? geometry = null)
        {
            // [montaj-ortami] contract first: the body follows
            return new FitResult { Unknown = true, Reason = "mil ve delik henüz okunmuyor", ReasonEnglish = "shaft and hole not read yet" };
        }
    }

    /// <summary>[montaj-ortami] An assembly's mass, centre of mass and inertia (about its centre of mass, world axes).</summary>
    public sealed class MassResult
    {
        public double MassKg { get; init; }
        public Vec3 CentreOfMass { get; init; }
        public Mat3 Inertia { get; init; }

        /// <summary>Objects whose mass was assumed (no mass given and none in the part library).</summary>
        public List<string> Assumed { get; } = new List<string>();
    }

    /// <summary>
    /// [montaj-ortami] An assembly's mass properties: each part's mass at its solid's middle, its inertia as a solid box of
    /// its bounds (a part's real inertia where its geometry gives it), moved to the whole's centre of mass (parallel axes).
    /// </summary>
    public static class AssemblyMass
    {
        public static MassResult Of(WorldDocument w, Func<WorldObject, WorldBodyGeometry>? geometry = null)
        {
            geometry ??= new ApproximateGeometry(w, PartLibrary.Default).GeometryOf;
            var parts = new List<(double M, Vec3 C, Mat3 I)>();
            var assumed = new List<string>();
            foreach (var o in w.Objects)
            {
                if (WorldBuilding.IsProp(o)) continue;
                var g = geometry(o);
                double m = o.MassKg is > 0 and var given ? given : g.MassKg;
                if (!(m > 0)) continue;
                if (!(o.MassKg > 0) && g.Assumed) assumed.Add(o.Id);
                var size = g.Max - g.Min;
                var q = o.Pose.Orientation;
                var c = o.Pose.Position + q.Rotate((g.Min + g.Max) * 0.5);
                var local = new Vec3(m * (size.Y * size.Y + size.Z * size.Z) / 12, m * (size.X * size.X + size.Z * size.Z) / 12, m * (size.X * size.X + size.Y * size.Y) / 12);
                parts.Add((m, c, Mat3.RotatedDiagonal(q, local)));
            }

            double total = parts.Sum(p => p.M);
            if (!(total > 0)) return new MassResult();
            var com = parts.Aggregate(Vec3.Zero, (s, p) => s + p.C * p.M) / total;
            var inertia = Mat3.Zero;
            foreach (var (m, c, i) in parts)
            {
                var d = c - com;
                inertia = inertia + i + (Mat3.Identity * d.Dot(d) - Mat3.Outer(d, d)) * m;
            }

            var result = new MassResult { MassKg = total, CentreOfMass = com, Inertia = inertia };
            result.Assumed.AddRange(assumed);
            return result;
        }
    }

    /// <summary>
    /// [montaj-ortami] An assembly's mates as the physics' joints when it is put into a world: what a part's mates leave it
    /// (nothing: a fixed joint; one turning: a hinge; one sliding: a slider). Gear and motor or servo-horn mates follow
    /// with their mate kinds.
    /// </summary>
    public static class MatesToJoints
    {
        /// <param name="notes">Why a part got no joint (Turkish), when asked.</param>
        public static List<WorldJoint> Convert(WorldDocument montaj, List<string>? notes = null)
        {
            var joints = new List<WorldJoint>();
            var mated = new HashSet<string>((montaj.Mates ?? new List<WorldMate>()).SelectMany(m => m.Features.Select(f => f.Object)), StringComparer.Ordinal);
            foreach (var o in montaj.Objects)
            {
                if (!mated.Contains(o.Id) || o.IsStatic) continue;
                if (montaj.Joints.Any(j => j.ObjectA == o.Id || j.ObjectB == o.Id)) continue;   // joined already
                var (joint, why) = WorldMates.JointFor(montaj, o.Id);
                if (joint != null) joints.Add(joint);
                else if (why != null) notes?.Add($"{o.Name}: {why}");
            }

            return joints;
        }
    }
}
