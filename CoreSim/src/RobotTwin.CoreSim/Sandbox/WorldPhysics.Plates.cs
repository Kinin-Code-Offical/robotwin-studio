using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>A box this thin against its shorter side is a plate to the air (2005a's thickest plate was 1/5).</summary>
        public const double PlateRatio = 0.25;

        /// <summary>
        /// [d20-1] A thin plate flying free (a sheet of paper, a card, a loose board: a rigid box, not a wing, joined to nothing)
        /// takes the falling-plate model (Mechanics/PlateAero.cs) in place of the generic drag: lift from its translation and its
        /// rotation, drag by its angle, its rotation damped, the air it carries, buoyancy. A plate joined into an assembly keeps
        /// the assembly's drag.
        /// </summary>
        private void BuildPlates()
        {
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                if (b != null && it.Flex != null && it.FlexInfo?.Plate is { } lattice) BuildSheet(it, lattice);
                if (b == null || b.IsStatic || b.Plate != null || it.Flex != null || it.Walls != null || it.Rotor != null || !b.HasDrag) continue;
                if (IsWing(it.Object) || IsLiquid(it.Object)) continue;
                if (Scene.Joints.Any(j => ReferenceEquals(j.A, b) || ReferenceEquals(j.B, b))) continue;
                var shape = b.EffectiveShape;
                if (shape == null || shape.Kind != ShapeKind.Box) continue;
                var s = shape.HalfExtents * 2;
                double[] d = { s.X, s.Y, s.Z };
                int n = d[0] <= d[1] && d[0] <= d[2] ? 0 : d[1] <= d[2] ? 1 : 2;
                double t = d[n], a = d[(n + 1) % 3], c = d[(n + 2) % 3];
                if (!(t > 0) || t > PlateRatio * Math.Min(a, c)) continue;
                b.Plate = new PlateAero(n, a, c, t) { Centre = shape.LocalCentre };
                // a sheet drawn thinner than its collision box (paper's 0.1 mm) displaces only its own volume
                var o = it.Object;
                double drawn = n == 0 ? o.SizeX : n == 1 ? o.SizeY : o.SizeZ;
                if (drawn > 0 && drawn < t) b.Plate.Volume = a * c * drawn;
            }
        }

        /// <summary>
        /// [d20-1] A flexible plate joined to nothing else (a sheet of paper made flexible) flies as one plate whose pieces bend
        /// (Mechanics/PlateSheet.cs): the whole sheet's air on its mean motion, each piece's flapping damped on its face.
        /// </summary>
        private void BuildSheet(Item it, FlexPlate lattice)
        {
            var root = it.Body!;
            var o = it.Object;
            if (root.IsStatic || o.IsStatic || root.Sheet != null || !root.HasDrag || IsWing(o) || IsLiquid(o) || it.Walls != null || it.Rotor != null) return;
            if (ClampRadius(FlexRadius(o), lattice.Lu) != 0) return;   // a curved panel is no flat plate: it keeps the generic drag
            var pieces = it.Flex!;
            var own = new System.Collections.Generic.HashSet<SceneBody>(pieces);
            if (Scene.Joints.Any(j => own.Contains(j.A) != (j.B != null && own.Contains(j.B)))) return;   // held by something else
            int n = lattice.AxisN;
            double Side(int axis) => axis == lattice.AxisU ? lattice.Lu : lattice.Lv;
            var plate = new PlateAero(n, Side((n + 1) % 3), Side((n + 2) % 3), lattice.Thickness) { Volume = lattice.Lu * lattice.Lv * lattice.Wall };
            var low = new int[lattice.Nv + 1];
            var high = new int[lattice.Nv + 1];
            for (int j = 0; j <= lattice.Nv; j++)
            {
                low[j] = lattice.Index(0, j);
                high[j] = lattice.Index(lattice.Nu, j);
            }

            Scene.Sheets.Add(new PlateSheet(plate, pieces, lattice.AxisU, n, low, high));
        }

        /// <summary>
        /// [d20-1] Whether a drawn body flies as a free plate (what <see cref="BuildPlates"/> decides from its built shape): a
        /// box body, not static, not a wing, a liquid or a flexible body, joined to nothing, its thickness at most
        /// <see cref="PlateRatio"/> of its shorter side. A part whose shape comes from its own model is known only to the physics.
        /// </summary>
        public static bool IsFreePlate(WorldDocument world, WorldObject o)
        {
            if (o.Kind != WorldObjectKind.Body || o.IsStatic || !string.Equals(o.Shape, "box", StringComparison.OrdinalIgnoreCase)) return false;
            if (IsWing(o) || IsLiquid(o)) return false;
            if (IsFlexible(o) && (FlexPlateFor(o, FlexSize(o)) is not { } lattice || ClampRadius(FlexRadius(o), lattice.Lu) != 0)) return false;   // a flexible strip is a beam, a curved panel no flat plate; a flat wide one a sheet
            if (world.Joints.Any(j => j.ObjectA == o.Id || j.ObjectB == o.Id)) return false;
            var d = new[] { o.SizeX, o.SizeY, o.SizeZ };
            Array.Sort(d);
            return d[0] > 0 && d[0] <= PlateRatio * d[1];
        }

        /// <summary>[d20-1] A body's falling-plate model, or null when it flies by the generic drag.</summary>
        public PlateAero? PlateOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Body?.Plate ?? it.Body?.Sheet?.Plate : null;
    }
}
