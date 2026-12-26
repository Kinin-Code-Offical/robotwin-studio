using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kumas-zar] A body with "cloth" set is a sheet of particles (Mechanics/Cloth.cs), not a rigid part: its box's two
    /// longer sides are the sheet, its thinnest its thickness. A fabric (cotton by default: 150 g/m², 5 kN/m along warp
    /// and weft, 50 N/m in shear, 10⁻⁴ N·m in bending) takes its stiffness per width as it is; any other material (paper,
    /// a thin metal or plastic sheet) takes E·t, G·t and E·t³/(12(1 − ν²)) from its own properties, creases past its
    /// plastic moment σy·t²/4 a unit width and hardens as the material does. "cloth.stretch", "cloth.shear" (N/m) and
    /// "cloth.bend" (N·m) override them; "cloth.cells" sets how many cells its longer side has (24 unless set). A static
    /// one is held along its −u edge; a joint to it holds the particles near its anchor (all of its −u edge with
    /// "cloth.pin" = "edge") on the other part, which they pull on.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string ClothKey = "cloth";

        private readonly Dictionary<string, ClothSheet> _cloths = new Dictionary<string, ClothSheet>(StringComparer.OrdinalIgnoreCase);
        private readonly List<(WorldObject Object, WorldBodyGeometry Geometry)> _clothPending = new List<(WorldObject, WorldBodyGeometry)>();
        private readonly Dictionary<string, string> _clothPins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether an object is a cloth or a sheet (its "cloth" parameter on).</summary>
        public static bool IsCloth(WorldObject o) =>
            o.Kind == WorldObjectKind.Body && o.Parameters.TryGetValue(ClothKey, out var v) && (v == "true" || v == "1" || v == "evet");

        /// <summary>A cloth's sheet now (its particles, triangles and readings), or null for anything else.</summary>
        public ClothSheet? ClothOf(string objectId) => _cloths.TryGetValue(objectId, out var c) ? c : null;

        /// <summary>The world's cloths.</summary>
        public IEnumerable<ClothSheet> Cloths => _cloths.Values;

        private void BuildCloths()
        {
            foreach (var (o, g) in _clothPending)
            {
                var size = g.Max - g.Min;
                // the sheet over its two longer sides, its thinnest the thickness
                int thin = size.X <= size.Y && size.X <= size.Z ? 0 : size.Y <= size.Z ? 1 : 2;
                int u = (thin + 1) % 3, v = (thin + 2) % 3;
                if (Of(size, u) < Of(size, v)) (u, v) = (v, u);
                double lu = Of(size, u), lv = Of(size, v), t = Math.Max(1e-5, Of(size, thin));
                int cells = (int)Math.Round(Within(o, "cloth.cells", 24));
                int nu = cells + 1, nv = Math.Max(2, (int)Math.Round(cells * lv / lu) + 1);
                var (sheet, yieldMoment, hardening) = SheetOf(o, t, lu * lv);
                var centre = (g.Min + g.Max) * 0.5;
                var q = o.Pose.Orientation;
                var origin = o.Pose.Position;
                Vec3 At(int i, int j)
                {
                    var local = centre + Axis(u) * (-lu / 2 + i * lu / (nu - 1)) + Axis(v) * (-lv / 2 + j * lv / (nv - 1));
                    return origin + q.Rotate(local);
                }

                var cloth = new ClothSheet(o.Id, nu, nv, lu, lv, t, sheet, At, MaterialOf(o).IsFabric ? "fabric" : Materials.Canonical(o.Material), yieldMoment, hardening,
                    o.Parameters.TryGetValue("cloth.seam", out var seam) && double.TryParse(seam, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sv) ? (int)Math.Round(sv * (nu - 1)) : -1)
                {
                    // [kumas-muhendislik] a fabric tears at its strip strength when given one; a film, paper or plastic sheet at its material's
                    Strength = MaterialOf(o).IsFabric ? Param(o, "cloth.strength", 0) : Param(o, "cloth.strength", MaterialOf(o).Structure().Ultimate * t),
                    SeamEfficiency = Param(o, "cloth.seam_efficiency", 0.8)
                };
                if (o.IsStatic)
                    for (int j = 0; j < nv; j++) cloth.Pin(cloth.Index(0, j), null);
                _cloths[o.Id] = cloth;
                if (o.Parameters.TryGetValue("cloth.pin", out var pin)) _clothPins[o.Id] = pin;
            }

            _clothPending.Clear();
        }

        /// <summary>A cloth's stiffness, its plastic moment a unit width and its hardening (H/E).</summary>
        private static (SheetStiffness Sheet, double Yield, double Hardening) SheetOf(WorldObject o, double t, double area)
        {
            double mass = o.MassKg is double m && m > 0 ? m : double.NaN;
            if (MaterialOf(o).IsFabric)
            {
                double areal = double.IsNaN(mass) ? 0.15 : mass / area;
                double stretch = Param(o, "cloth.stretch", 5000), bend = Param(o, "cloth.bend", 1e-4);
                return (new SheetStiffness(stretch, stretch, Param(o, "cloth.shear", 50), bend, bend, areal), 0, 0);
            }

            var mat = MaterialOf(o).Structure();
            double nu = Math.Max(0, Math.Min(0.49, mat.Nu));
            double e = mat.E, sheetAreal = double.IsNaN(mass) ? mat.Density * t : mass / area;
            double st = Param(o, "cloth.stretch", e * t), sh = Param(o, "cloth.shear", e / (2 * (1 + nu)) * t), bd = Param(o, "cloth.bend", e * t * t * t / (12 * (1 - nu * nu)));
            return (new SheetStiffness(st, st, sh, bd, bd, sheetAreal, nu), mat.Yield * t * t / 4, e > 0 ? mat.Hardening / e : 0);
        }

        /// <summary>
        /// A world joint to a cloth holds the cloth's particles near its anchor (its whole −u edge with "cloth.pin" =
        /// "edge") on the other part, or in the world. True when the joint was a cloth's.
        /// </summary>
        private bool ClothJoint(WorldJoint j)
        {
            bool aCloth = _cloths.TryGetValue(j.ObjectA, out var ca), bCloth = j.ObjectB != null && _cloths.TryGetValue(j.ObjectB, out _);
            if (!aCloth && !bCloth) return false;
            var cloth = aCloth ? ca! : _cloths[j.ObjectB!];
            string? otherId = aCloth ? j.ObjectB : j.ObjectA;
            SceneBody? holder = otherId != null && _items.TryGetValue(otherId, out var it) ? it.Body : null;
            var anchor = new Vec3(j.AnchorX, j.AnchorY, j.AnchorZ);
            bool edge = _clothPins.TryGetValue(cloth.Id, out var pin) && pin == "edge";
            if (edge)
            {
                for (int jj = 0; jj < cloth.Ny; jj++) cloth.Pin(cloth.Index(0, jj), holder);
                return true;
            }

            // the particles within a cell of the anchor, at least the nearest
            double reach = 0.75 * Math.Max(cloth.Dx, cloth.Dy), best = double.MaxValue;
            int nearest = 0, held = 0;
            for (int k = 0; k < cloth.Positions.Count; k++)
            {
                double d = (cloth.Positions[k] - anchor).Length;
                if (d < best)
                {
                    best = d;
                    nearest = k;
                }

                if (d <= reach)
                {
                    cloth.Pin(k, holder);
                    held++;
                }
            }

            if (held == 0) cloth.Pin(nearest, holder);
            return true;
        }

        /// <summary>[kumas-zar] Steps every cloth against where the bodies are now; what they push and pull acts in the next step.</summary>
        private void StepCloths(double dt)
        {
            if (!(dt > 0)) return;
            var sheets = _clothTurns.Sheets;
            sheets.Clear();
            foreach (var c in _cloths.Values) sheets.Add((c, c.Torn));
            if (sheets.Count > 1 && (SideBySide || RopesBeside)) StepApart(dt);   // Sandbox/WorldPhysics.ClothLanes.cs
            else
                foreach (var (c, _) in sheets) c.Step(Scene, dt);
            foreach (var (c, torn) in sheets)
                if (torn == 0 && c.Torn > 0)   // [kumas-muhendislik]
                    Scene.Report(new PhysicsEvent(Scene.Time, c.Id, PhysicsEventKind.BodyBroken, EventCodes.ClothTorn,
                        c.SeamTorn ? "kumaş dikişinden yırtıldı" : "kumaş yırtıldı", c.SeamTorn ? "the cloth tore at its seam" : "the cloth tore", c.Torn, true));
        }

        private static double Of(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
        private static Vec3 Axis(int axis) => axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
    }
}
