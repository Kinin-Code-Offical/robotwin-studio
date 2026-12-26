using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [katman-dayanimi] A part's strength by the way of its layers or its grain (docs/gelistirici/tasarim/katman-dayanimi.md). A print comes apart
    /// between its layers and a wood along its fibres at a part of what they bear along them. Which way they run is the object's own "grain"
    /// (x, y or z of its own axes); not given, it is the way anyone would make it: a print lies on its largest side, a wood is sawn along its length.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The object's own parameter: the axis its layers are stacked along or its fibres run along.</summary>
        public const string GrainKey = "grain";

        private readonly Dictionary<string, WeakPlanes?> _weakPlanes = new Dictionary<string, WeakPlanes?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The axis an object was given, of its own three; null where it goes by its shape.</summary>
        public static Vec3? GrainGiven(WorldObject o) => o.Parameters.TryGetValue(GrainKey, out var way) ? GrainNamed(way) : null;

        /// <summary>An axis by its name, or one askew by its three shares ("0.6,0,0.8": a designed part that stands turned in its model); null for neither.</summary>
        public static Vec3? GrainNamed(string? way)
        {
            switch (way?.Trim().ToLowerInvariant())
            {
                case "x": return Vec3.UnitX;
                case "y": return Vec3.UnitY;
                case "z": return Vec3.UnitZ;
                case null: return null;
            }

            var shares = way!.Split(',');
            var v = new double[3];
            if (shares.Length != 3) return null;
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(shares[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return null;
            var axis = new Vec3(v[0], v[1], v[2]);
            return axis.LengthSquared is > 1e-6 and < 1e12 ? axis.Normalized() : (Vec3?)null;
        }

        /// <summary>The axis for sides so long: the shortest for layers (the upright one of equals), the longest for fibres.</summary>
        public static Vec3 GrainFor(MaterialGrain grain, Vec3 sides)
        {
            const double equal = 1.02;
            if (grain == MaterialGrain.Fibres)
                return sides.X * equal >= Math.Max(sides.Y, sides.Z) ? Vec3.UnitX : sides.Y * equal >= sides.Z ? Vec3.UnitY : Vec3.UnitZ;
            return sides.Z <= equal * Math.Min(sides.X, sides.Y) ? Vec3.UnitZ : sides.Y <= equal * sides.X ? Vec3.UnitY : Vec3.UnitX;
        }

        /// <summary>The axis of its own three an object is weak across (layers) or strong along (fibres), its sides so long; null for a material as strong every way.</summary>
        public static Vec3? GrainOf(WorldObject o, Vec3 sides) =>
            StructuralMaterial.For(o.Material).Grain is var grain && grain == MaterialGrain.None ? (Vec3?)null : GrainGiven(o) ?? GrainFor(grain, sides);

        /// <summary>The axis as the parameter names it.</summary>
        public static string GrainName(Vec3 axis)
        {
            const double same = 0.9999;   // under a degree
            string Share(double v) => Math.Round(v, 4).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            return Math.Abs(axis.X) > same ? "x" : Math.Abs(axis.Y) > same ? "y" : Math.Abs(axis.Z) > same ? "z" : Share(axis.X) + "," + Share(axis.Y) + "," + Share(axis.Z);
        }

        /// <summary>A part's weak planes in its body's frame (a cylinder that lies has its own z along the object's x or y). Its pieces keep them.</summary>
        private WeakPlanes? WeakOf(Item it, StructuralMaterial m)
        {
            if (_weakPlanes.TryGetValue(it.Object.Id, out var known)) return known;
            return _weakPlanes[it.Object.Id] = GrainOf(it.Object, it.Sides) is { } axis
                ? WeakPlanes.Of(m, it.ShapeTurn.Conjugate.Rotate(axis))
                : null;
        }

        /// <summary>The same for what is solved of it after the run (its body's frame); null for one as strong every way.</summary>
        internal WeakPlanes? WeakPlanesOf(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.Object.Kind != WorldObjectKind.Board ? WeakOf(it, StructuralMaterial.For(it.Object.Material)) : null;

        /// <summary>How much of a print is solid, its walls and its infill together; 1 for anything else.</summary>
        internal static double SolidShare(WorldObject o, string material) =>
            o.Infill < 1 && MechatronicSystem.IsPrinted(material) ? MaterialDensity.Printed(1, o.Infill) : 1;

        /// <summary>[katman-esnek] A flexible body's own: its material as its infill leaves it, a fibrous one as stiff as its fibres are along this axis of it.</summary>
        private static StructuralMaterial FlexStuff(WorldObject o, Vec3 size, int axis)
        {
            var m = MaterialOf(o).Structure().Filled(SolidShare(o, o.Material ?? string.Empty));
            return m.Grain == MaterialGrain.Fibres && GrainOf(o, size) is { } way ? m.Lengthwise(way.Dot(Along(axis, 1))) : m;   // [lif-esnekligi]
        }

        /// <summary>
        /// [katman-esnek] A flexible body's weak planes in the frame of its sections (x along it, y its side A, z its side B); null for one as strong every way.
        /// </summary>
        private static WeakPlanes? FlexWeak(WorldObject o, Vec3 size, StructuralMaterial m, int axis) =>
            GrainOf(o, size) is { } way ? WeakPlanes.Of(m, new Vec3(way.Dot(Along(axis, 1)), way.Dot(Along((axis + 1) % 3, 1)), way.Dot(Along((axis + 2) % 3, 1)))) : null;

        /// <summary>
        /// [katman-esnek] How near a beam's section is to coming apart along its weak planes, at the fibre its bending pulls most and with torsion's shear at the
        /// middle of its long side and of its short one (0.743 of it for a thin section, as much for a square: Saint-Venant).
        /// </summary>
        private static double SplitOf(FlexInfo f, WeakPlanes w, double sigma, double tau, out Vec3 across)
        {
            double ultimate = f.Ultimate0 * (f.Yield0 > 0 ? f.Yield / f.Yield0 : 1);
            if (!w.Layers && Math.Abs(w.Axis.X) > 0.9999)
            {
                across = Vec3.UnitY;
                return tau / (w.Slides * ultimate);   // its fibres run along it: only torsion slides them
            }

            var s = f.Stress6 ??= new double[6];
            (s[0], s[1], s[2], s[4]) = (sigma, 0, 0, 0);
            double y, z, most = 0;
            across = Vec3.UnitX;
            if (f.Rod)
            {
                double l = Math.Sqrt(w.Axis.Y * w.Axis.Y + w.Axis.Z * w.Axis.Z);
                (y, z) = l > 1e-6 ? (w.Axis.Y / l, w.Axis.Z / l) : (1, 0);
                (s[3], s[5]) = (tau * y, tau * z);
                return w.At(s, 0, ultimate, out across);
            }

            double r = Math.Min(f.SideA, f.SideB) / Math.Max(f.SideA, f.SideB), less = 0.743 + 0.257 * r * r;
            for (int k = 0; k < 2; k++)
            {
                bool alongA = k == 0;
                double here = tau * (alongA == f.SideA >= f.SideB ? 1 : less);
                (s[3], s[5]) = alongA ? (here, 0.0) : (0.0, here);
                double v = w.At(s, 0, ultimate, out var q);
                if (v <= most) continue;
                (most, across) = (v, q);
            }

            return most;
        }

        /// <summary>What an object is as a solid: its material, a print that is not solid as weak and as soft as its walls and its infill leave it.</summary>
        public static StructuralMaterial SolidOf(WorldObject o, string material) => StructuralMaterial.For(material).Filled(SolidShare(o, material));
    }
}
