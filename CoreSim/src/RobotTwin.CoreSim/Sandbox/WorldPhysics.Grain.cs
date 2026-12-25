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

        /// <summary>What an object is as a solid: its material, a print that is not solid as weak and as soft as its walls and its infill leave it.</summary>
        public static StructuralMaterial SolidOf(WorldObject o, string material) => StructuralMaterial.For(material).Filled(SolidShare(o, material));
    }
}
