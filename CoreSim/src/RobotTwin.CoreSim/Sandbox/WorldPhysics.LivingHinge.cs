using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [canli-mentese] One living hinge of a part: a thin band of its own material between two of its rigid pieces, and
    /// what the band is going through now.
    /// </summary>
    public sealed class LivingHinge
    {
        internal const int Layers = 40;

        internal LivingHinge(SceneJoint joint, double at, double thickness, double length, double width, StructuralMaterial material)
        {
            Joint = joint;
            At = at;
            Thickness = thickness;
            Length = length;
            Width = width;
            Material = material;
            Stiffness = material.E * width * thickness * thickness * thickness / (12 * length);
            Dy = thickness / Layers;
            Y = new double[Layers];
            for (int i = 0; i < Layers; i++) Y[i] = -thickness / 2 + (i + 0.5) * Dy;
            Plastic = new double[Layers];
            Counter = new StrainCycles(material);
        }

        /// <summary>The joint the band is: its angle is how far the band is folded.</summary>
        public SceneJoint Joint { get; }

        /// <summary>Where the band is along the part's longest side, from its middle (m); NaN for a model's region (not at a cut along an axis).</summary>
        public double At { get; }

        public double Thickness { get; }

        /// <summary>The band's length along the part (m): what it bends over.</summary>
        public double Length { get; }

        /// <summary>Its width across the part (m).</summary>
        public double Width { get; }

        public StructuralMaterial Material { get; }

        /// <summary>Its bending stiffness while elastic, E·w·t³/(12·L) (N·m/rad).</summary>
        public double Stiffness { get; }

        /// <summary>How far it is folded (rad): positive toward the face it is flush with.</summary>
        public double Angle { get; internal set; }

        /// <summary>The bending moment it carries (N·m).</summary>
        public double Moment { get; internal set; }

        /// <summary>Its outer layers' strain now, t·θ/(2·L), with the fold's sign.</summary>
        public double Strain { get; internal set; }

        /// <summary>The largest outer strain it has seen.</summary>
        public double PeakStrain { get; internal set; }

        /// <summary>It has yielded: it keeps a set.</summary>
        public bool Yielded { get; internal set; }

        /// <summary>Where it would rest with no load (rad): its set, once it has yielded.</summary>
        public double SetAngle { get; internal set; }

        /// <summary>Folds counted so far (rainflow cycles of its outer strain).</summary>
        public double Cycles => Counter.Cycles;

        /// <summary>Miner's sum of its fatigue so far: it cracks through at one.</summary>
        public double Damage => Counter.Damage;

        /// <summary>How many folds as deep as its deepest so far (from flat and back) it lasts, on its material's strain-life.</summary>
        public double Life => Fatigue.StrainLife(Material, PeakStrain / 2);

        public bool Broken { get; internal set; }

        /// <summary>"tore" (stretched past its elongation at break) or "fatigue" (cracked through); null while whole.</summary>
        public string? BrokenBy { get; internal set; }

        internal readonly double[] Y, Plastic;
        internal readonly double Dy;
        internal readonly StrainCycles Counter;
    }

    /// <summary>
    /// [canli-mentese] A living hinge: a thin band of a part's own material between stiffer pieces of it (a box and its lid,
    /// a clip, a tray that folds up), moulded or printed in one. Parameters of a box part: "hinge.at" where each band is along
    /// the part's longest side, from its middle (m; several separated by ";"), "hinge.thickness" the band's thickness t
    /// (0.4 mm), "hinge.length" its length along the part L (1.5 mm), "hinge.face" the face across the part's thin side it
    /// is flush with (+1 the upper, −1 the lower, 0 the middle), "hinge.damping" its damping ratio (0.02).
    /// The part is cut there into rigid pieces. Each band is a pivot at its middle (a short flexure bends about its centre:
    /// Howell's pseudo-rigid-body model) whose moment is the band's own, at the curvature θ/L, over its thickness in
    /// 40 layers, each elastic and then yielding at the material's yield stress: E·w·t³/(12·L) while elastic, at most the
    /// fully plastic σy·w·t²/4, and the bend it yielded to kept (a polypropylene hinge folded once rests short of where it
    /// was folded by M/k). The pieces collide with each other: a lid closes on its box, and folded the other way the
    /// groove's sides meet.
    /// Its outer layers' strain ε = t·θ/(2·L) is counted into cycles (rainflow) and each cycle's damage taken from the
    /// material's strain-life (Coffin–Manson and Basquin, Analysis/Fem/Fatigue.cs) and summed (Miner): the band cracks
    /// through when the sum reaches one, and tears at once when ε passes the material's elongation at break (a PLA hinge
    /// 0.4 mm thick and 1.5 mm long folded past 26°).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string HingeAtKey = "hinge.at", HingeThicknessKey = "hinge.thickness", HingeLengthKey = "hinge.length", HingeFaceKey = "hinge.face", HingeDampingKey = "hinge.damping";

        /// <summary>[canli-mentese] Whether the part has living hinges (a box with "hinge.at", not made flexible as a whole).</summary>
        public static bool IsHinged(WorldObject o) => HingeCuts(o).Length > 0;

        /// <summary>[canli-mentese] Where the part's bands are along its longest side (m from its middle), in order; empty when it has none.</summary>
        public static double[] HingeCuts(WorldObject o)
        {
            if (o.Kind != WorldObjectKind.Body || !string.Equals(o.Shape, "box", StringComparison.OrdinalIgnoreCase) || !o.Parameters.TryGetValue(HingeAtKey, out var text)
                || string.IsNullOrWhiteSpace(text) || IsFlexible(o) || IsShell(o) || IsLiquid(o) || IsWing(o)) return Array.Empty<double>();
            var size = FlexSize(o);
            int axis = LongestAxis(size);
            double length = Get(size, axis), band = HingeLength(o, size);
            var cuts = new List<double>();
            foreach (var part in text.Split(new[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double at) || !(Math.Abs(at) < length / 2 - band)) continue;
                if (cuts.All(c => Math.Abs(c - at) > 2 * band)) cuts.Add(at);   // each piece at least a band long besides its bands
            }

            cuts.Sort();
            return cuts.ToArray();
        }

        /// <summary>
        /// [canli-mentese] A band as the physics takes it, for the inspector and the API: its thickness and its length along
        /// the part (m, as clamped to the part), its width across it (m), its elastic stiffness E·w·t³/(12·L) (N·m/rad), and the
        /// folds (rad) at which its outer layers (ε = t·θ/(2·L)) reach the yield strain σy/E and the elongation at break.
        /// </summary>
        public static (double Thickness, double Length, double Width, double Stiffness, double YieldFold, double TearFold) HingeBand(WorldObject o)
        {
            var size = FlexSize(o);
            int axis = LongestAxis(size);
            double t = HingeThickness(o, size), l = HingeLength(o, size), w = Get(size, HingeSides(size, axis).Wide);
            var m = StructuralMaterial.For(PhysicsMaterialOf(o));
            return (t, l, w, m.E * w * t * t * t / (12 * l), 2 * l * (m.Yield / m.E) / t, 2 * l * m.Elongation / t);
        }

        private static int LongestAxis(Vec3 size) => size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;

        private static double Get(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>The part's thin side (the band's thickness lies across it) and the side the hinge line runs along.</summary>
        private static (int Thin, int Wide) HingeSides(Vec3 size, int axis)
        {
            int a = (axis + 1) % 3, b = (axis + 2) % 3;
            return Get(size, a) <= Get(size, b) ? (a, b) : (b, a);
        }

        private static double HingeLength(WorldObject o, Vec3 size) =>
            Math.Max(1e-5, Math.Min(Get(size, LongestAxis(size)) / 4, Param(o, HingeLengthKey, 0.0015)));

        private static double HingeThickness(WorldObject o, Vec3 size) =>
            Math.Max(1e-5, Math.Min(Get(size, HingeSides(size, LongestAxis(size)).Thin), Param(o, HingeThicknessKey, 0.0004)));

        private static int HingeFace(WorldObject o) => Math.Sign(Param(o, HingeFaceKey, 1));

        /// <summary>
        /// The pieces along the longest side: each one's drawn span (meeting at the bands' middles) and its solid's span (short
        /// of each band by half its length, so neighbours do not touch until the band is folded).
        /// </summary>
        private static (int Axis, double[] Start, double[] End, double[] SolidStart, double[] SolidEnd) HingeLayout(WorldObject o, Vec3 size)
        {
            var cuts = HingeCuts(o);
            int axis = LongestAxis(size);
            double length = Get(size, axis), half = HingeLength(o, size) / 2;
            int n = cuts.Length + 1;
            double[] start = new double[n], end = new double[n], solidStart = new double[n], solidEnd = new double[n];
            for (int i = 0; i < n; i++)
            {
                start[i] = i == 0 ? -length / 2 : cuts[i - 1];
                end[i] = i == n - 1 ? length / 2 : cuts[i];
                solidStart[i] = start[i] + (i == 0 ? 0 : half);
                solidEnd[i] = end[i] - (i == n - 1 ? 0 : half);
            }

            return (axis, start, end, solidStart, solidEnd);
        }

        /// <summary>[canli-mentese] Each piece's size in the part's frame, in the order of <see cref="FlexPieces"/> (for drawing it folded).</summary>
        private static List<Vec3> HingePieceSizes(WorldObject o)
        {
            var size = FlexSize(o);
            var (axis, start, end, _, _) = HingeLayout(o, size);
            var list = new List<Vec3>(start.Length);
            for (int i = 0; i < start.Length; i++) list.Add(WithLength(size, axis, end[i] - start[i]));
            return list;
        }

        /// <summary>Each piece's share of the part's mass: its solid and half of each band beside it.</summary>
        private static double[] HingeShares(WorldObject o, Vec3 size)
        {
            var (axis, _, _, solidStart, solidEnd) = HingeLayout(o, size);
            var (thin, _) = HingeSides(size, axis);
            double t = HingeThickness(o, size), full = Get(size, thin), half = HingeLength(o, size) / 2;
            int n = solidStart.Length;
            var share = new double[n];
            for (int i = 0; i < n; i++) share[i] = (solidEnd[i] - solidStart[i]) * full + ((i > 0 ? 1 : 0) + (i < n - 1 ? 1 : 0)) * half * t;
            double sum = share.Sum();
            for (int i = 0; i < n; i++) share[i] /= sum;
            return share;
        }

        /// <summary>[canli-mentese] The first piece (the part's own body, at the −axis end); the rest follow in <see cref="AddHingePieces"/>.</summary>
        private SceneBody HingeRoot(WorldObject o, Vec3 size, Vec3 centre, double mass, string material, Item it)
        {
            var (axis, _, _, solidStart, solidEnd) = HingeLayout(o, size);
            it.Centre = centre + Along(axis, (solidStart[0] + solidEnd[0]) / 2);
            return SceneBody.Box(o.Id, WithLength(size, axis, solidEnd[0] - solidStart[0]), mass * HingeShares(o, size)[0], default, material);
        }

        private void AddHingePieces(Item it, Vec3 size, double mass, string material)
        {
            var o = it.Object;
            var (axis, start, end, solidStart, solidEnd) = HingeLayout(o, size);
            var (thin, wide) = HingeSides(size, axis);
            var cuts = HingeCuts(o);
            var shares = HingeShares(o, size);
            double t = HingeThickness(o, size), band = HingeLength(o, size), full = Get(size, thin), width = Get(size, wide);
            int face = HingeFace(o);
            double zeta = Math.Max(0, Math.Min(1, Param(o, HingeDampingKey, 0.02)));
            var mat = StructuralMaterial.For(PhysicsMaterialOf(o));
            var centre = it.Centre - Along(axis, (solidStart[0] + solidEnd[0]) / 2);
            var q = SaneTurn(o);
            var place = SanePlace(o);
            var root = it.Body;
            int n = start.Length;
            it.Flex = new List<SceneBody> { root };
            it.FlexLengths = new double[n];
            it.FlexOffsets = new double[n];
            it.FlexAxis = axis;
            it.Hinges = new List<LivingHinge>();
            for (int i = 0; i < n; i++)
            {
                it.FlexLengths[i] = end[i] - start[i];
                it.FlexOffsets[i] = (start[i] + end[i]) / 2 - (solidStart[i] + solidEnd[i]) / 2;   // the drawn piece's middle from its solid's
            }

            // folding toward the face the band is flush with turns the next piece about long × thin (or the other way round)
            var fold = face >= 0 ? Along(axis, 1).Cross(Along(thin, 1)) : Along(thin, 1).Cross(Along(axis, 1));
            var previous = root;
            for (int i = 1; i < n; i++)
            {
                double solid = solidEnd[i] - solidStart[i];
                var piece = SceneBody.Box(o.Id + ":menteşe" + i, WithLength(size, axis, solid), Math.Max(1e-6, mass * shares[i]), default, material);
                piece.Orientation = root.Orientation;
                piece.Position = place + q.Rotate(centre + Along(axis, (solidStart[i] + solidEnd[i]) / 2));
                piece.IsStatic = false;   // only the first piece of a fixed part is held
                piece.Tag = o;
                piece.LinearDamping = root.LinearDamping;
                piece.AngularDamping = root.AngularDamping;
                Scene.AddBody(piece);

                // the band's middle: at the cut, across the thin side where the band lies
                double cut = cuts[i - 1];
                var anchor = place + q.Rotate(centre + Along(axis, cut) + Along(thin, face * (full - t) / 2));
                var joint = Scene.AddJoint(JointKind.Hinge, previous, piece, anchor, q.Rotate(fold), o.Id + ":menteşe" + i);
                joint.HardPoint = true;   // the band's material: it bends, it does not open
                joint.CollideConnected = true;   // the pieces meet when it folds far enough
                var hinge = new LivingHinge(joint, cut, t, band, width, mat);
                joint.SpringStiffness = hinge.Stiffness;

                // the band's own damping at the pieces' swing about it (each piece's inertia about the hinge line)
                double Swing(SceneBody b, double from, double to)
                {
                    double d = (from + to) / 2 - cut, l = to - from;
                    return b.Mass * (d * d + (l * l + full * full) / 12);
                }

                double omega = Math.Sqrt(hinge.Stiffness * (1 / Swing(previous, solidStart[i - 1], solidEnd[i - 1]) + 1 / Swing(piece, solidStart[i], solidEnd[i])));
                joint.SpringDamping = 2 * zeta * hinge.Stiffness / Math.Max(1e-9, omega);
                NoteFlexOmega(it, omega, 2e-5);
                it.Hinges.Add(hinge);
                it.Flex.Add(piece);
                previous = piece;
            }
        }

        /// <summary>[canli-mentese] A part's living hinges now, from its −axis end; null when it has none.</summary>
        public IReadOnlyList<LivingHinge>? LivingHingesOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Hinges : null;

        /// <summary>
        /// [canli-mentese] After each step: every band's moment from its layers at the angle it is folded to, set as the joint's
        /// spring for the next (its tangent stiffness about the moment now, solved implicitly), its strain counted, and a band
        /// stretched past its elongation or fatigued through let go.
        /// </summary>
        private void StepHinges()
        {
            foreach (var it in _items.Values)
            {
                if (it.Hinges == null) continue;
                double factorE = 1, factorY = 1;
                if (_thermal.TryGetValue(it.Object.Id, out var heat))
                {
                    var m = it.Hinges[0].Material;
                    factorE = Math.Max(1e-3, m.ModulusFactor(heat.T));
                    factorY = Math.Max(1e-3, m.YieldFactor(heat.T));
                }

                foreach (var h in it.Hinges)
                    if (!h.Broken) Bend(it.Object, h, factorE, factorY);
            }
        }

        private void Bend(WorldObject o, LivingHinge h, double factorE, double factorY)
        {
            var j = h.Joint;
            var m = h.Material;
            double e = m.E * factorE, sy = m.Yield * factorY;
            double theta = j.Angle, kappa = theta / h.Length;
            double moment = 0, tangent = 0;
            bool yielded = false;
            for (int i = 0; i < LivingHinge.Layers; i++)
            {
                double y = h.Y[i], strain = kappa * y, s = e * (strain - h.Plastic[i]);
                if (s > sy)
                {
                    h.Plastic[i] = strain - sy / e;
                    s = sy;
                    yielded = true;
                }
                else if (s < -sy)
                {
                    h.Plastic[i] = strain + sy / e;
                    s = -sy;
                    yielded = true;
                }
                else tangent += e * y * y;

                moment += s * y;
            }

            moment *= h.Width * h.Dy;
            tangent *= h.Width * h.Dy / h.Length;
            double elastic = h.Stiffness * factorE;
            // the next step's spring: the moment now and its tangent about it (a band yielded through still has its middle)
            double k = Math.Max(tangent, 1e-3 * elastic);
            j.SpringStiffness = k;
            j.SpringRest = theta - moment / k;
            h.Angle = theta;
            h.Moment = moment;
            h.SetAngle = theta - moment / elastic;
            h.Yielded |= yielded;
            double outer = theta * h.Thickness / (2 * h.Length);
            h.Strain = outer;
            h.PeakStrain = Math.Max(h.PeakStrain, Math.Abs(outer));
            h.Counter.Add(outer);

            if (Math.Abs(outer) >= m.Elongation)
            {
                Let(h, "tore");
                Scene.Report(new PhysicsEvent(Scene.Time, o.Id, PhysicsEventKind.JointBroken, EventCodes.LivingHingeTorn,
                    $"{o.Name}: canlı menteşe yırtıldı: dış lifi %{Math.Abs(outer) * 100:0} uzadı ({m.Name} %{m.Elongation * 100:0} uzayınca kopar), {Math.Abs(theta) * 180 / Math.PI:0}° katlanınca",
                    Invariant($"{o.Name}: the living hinge tore: its outer layer stretched {Math.Abs(outer) * 100:0} % ({m.Name} breaks at {m.Elongation * 100:0} %), folded {Math.Abs(theta) * 180 / Math.PI:0}°"),
                    Math.Abs(outer), true));
            }
            else if (h.Damage >= 1)
            {
                Let(h, "fatigue");
                Scene.Report(new PhysicsEvent(Scene.Time, o.Id, PhysicsEventKind.JointBroken, EventCodes.LivingHingeCracked,
                    $"{o.Name}: canlı menteşe yorulup çatladı: {h.Cycles:0.#} katlanmada",
                    Invariant($"{o.Name}: the living hinge cracked through by fatigue after {h.Cycles:0.#} folds"),
                    h.Cycles, true));
            }
        }

        private static void Let(LivingHinge h, string by)
        {
            h.Broken = true;
            h.BrokenBy = by;
            h.Joint.Broken = true;   // the pieces come apart (and collide as any two parts do)
        }
    }
}
