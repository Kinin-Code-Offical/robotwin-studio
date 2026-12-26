using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yapisma] What glue, tape and solder hold: the faces of the two parts that really meet, cut into cells (<see cref="BondPatch"/>), each as
    /// strong as the glue or as the weaker of the two parts under it. The joint keeps the parts together; what it takes for that, its force and
    /// its moment, is what the glue has to bear.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const double GlueReach = 3e-3;     // m: parts drawn this far apart are still taken for touching
        private const double GlueSmooth = 1e-3;    // s: as a joint's own load is read
        private const double GlueBlow = 0.01;      // s: a load that lasts longer is no blow
        private const double GlueOwn = 1e15;       // N: the joint's own limit, out of the way of the glue's (and no weld, whose load nobody reads)

        private double _glueHeat;   // J: the contacts' heat as the last step left it

        private sealed class GluedFace
        {
            public BondPatch Patch = null!;
            public SceneBody Child = null!, Parent = null!;
            public Vec3 Force, Moment;   // smoothed, on the held part by the joint (its frame, about the patch's middle)
            public Vec3 Calm, CalmMoment;            // what stays of it
            public Vec3 Blow, BlowMoment;            // N·s: what came over that lately
            public double Lost;                      // J: what the contacts took out of the motion meanwhile
            public bool Told, Weighed;
        }

        /// <summary>
        /// [yapisma] A glued joint as it is now: the face the two parts share (m²), what it bears pulled straight off (N), how near its hardest bit is to
        /// giving, and the share of the face that has parted. Null where no glue holds it, or the two do not meet.
        /// </summary>
        public (double Area, double Straight, double Used, double Open)? GlueState(string jointId)
        {
            foreach (var f in _fastened)
                if (f.Face is { Patch: var patch } && f.Joint.Id == jointId)
                    return (patch.Area / Fastening.Coverage, patch.Straight * f.Soft, patch.Used, f.Joint.Broken ? 1 : patch.Open);
            return null;
        }

        /// <summary>[yapisma] What parting has taken of a glued joint's face so far (J).</summary>
        internal double GlueSpent(string jointId) => _fastened.FirstOrDefault(f => f.Joint.Id == jointId)?.Face?.Patch.Spent ?? 0;

        /// <summary>[yapisma] The same of a joint in a document, before anything runs: from its two parts alone.</summary>
        public static (double Area, double Straight)? GlueBetween(WorldDocument world, WorldJoint joint, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            if (joint.Kind != WorldJointKind.Fixed || !Fastening.For(joint.Fastening).Sticks || joint.ObjectB == null || world.Find(joint.ObjectA) is not { } a || world.Find(joint.ObjectB) is not { } b) return null;
            var alone = new WorldDocument { Materials = world.Materials };
            alone.Objects.Add(a);
            alone.Objects.Add(b);
            alone.Joints.Add(joint);
            return Build(alone, geometry, null, new LiquidQuality { Particles = 0 }).GlueState(joint.Id) is { } s ? (s.Area, s.Straight) : ((double, double)?)null;
        }

        /// <summary>Finds the faces that meet and what they bear; false when none do (parts drawn apart keep the plain rule).</summary>
        private bool Glue(Fastened f)
        {
            if (f.Joint.ParentBody is not { } parent) return false;
            var patch = PatchBetween(f, f.Joint.ChildBody, parent, null);
            if (patch == null) return false;
            f.Face = new GluedFace { Patch = patch, Child = f.Joint.ChildBody, Parent = parent };
            f.Force = GlueOwn;
            return true;
        }

        private BondPatch? PatchBetween(Fastened f, SceneBody child, SceneBody parent, GluedFace? before)
        {
            var cells = new List<BondPatch.Cell>();
            foreach (var m in MeetingFaces(child, parent, f.Spec.Fills)) cells.Add(CellOf(f, child, parent, m.At, m.Normal, m.Area));
            if (cells.Count < 3) return null;
            // what the parts give behind the glue: each as deep as it is there, but no deeper than a load on such a face reaches
            double side = Math.Sqrt(cells.Sum(c => c.Area) / Fastening.Coverage), g = f.Spec.Young / (2 * (1 + f.Spec.Poisson));
            StructuralMaterial? own = SolidUnder(child), its = SolidUnder(parent);
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                double open = f.Spec.Layer / f.Spec.Young, slide = f.Spec.Layer / g;
                Give(own, child, c.Normal);
                Give(its, parent, parent.Orientation.InverseRotate(child.Orientation.Rotate(c.Normal)));
                (c.Stiff, c.SlideStiff) = (1 / open, 1 / slide);
                if (before != null) c.Lost = LostNear(before, child.ToWorld(c.At));
                cells[i] = c;

                void Give(StructuralMaterial? m, SceneBody body, Vec3 way)
                {
                    if (m == null || !(m.E > 0)) return;
                    double deep = Math.Min(Deep(body, way), 0.95 * side * (1 - m.Nu * m.Nu));
                    if (m.Grain != MaterialGrain.None && ItemOfBody(body) is { } it && WeakOf(it, m) is { } weak) m = m.Lengthwise(way.Dot(weak.Axis));
                    open += deep / m.E;
                    slide += deep * 2 * (1 + m.Nu) / (3 * m.E);   // (sheared from its glued face to none at the other)
                }
            }

            var patch = new BondPatch(cells);
            return patch.Holds ? patch : null;
        }

        /// <summary>A body's extent along a direction of its own.</summary>
        private static double Deep(SceneBody body, Vec3 way)
        {
            if (body.EffectiveShape is not { } shape) return 0;
            var s = shape.WorldBounds(Vec3.Zero, Quat.Identity).Size;
            return Math.Min(Reach(s.X, way.X), Math.Min(Reach(s.Y, way.Y), Reach(s.Z, way.Z)));

            static double Reach(double side, double c) => Math.Abs(c) > 1e-9 ? side / Math.Abs(c) : double.PositiveInfinity;
        }

        /// <summary>What a body is made of, as a solid; null where that is not known (a board is its laminate).</summary>
        private StructuralMaterial? SolidUnder(SceneBody body)
        {
            string? material = body.Material;
            if (ItemOfBody(body) is { } it)
            {
                material = it.Object.Kind == WorldObjectKind.Board ? "FR4" : it.Object.Material;
                if (StructuralMaterial.IsKnown(material)) return SolidOf(it.Object, material);
            }

            return StructuralMaterial.IsKnown(material) ? StructuralMaterial.For(material) : null;
        }

        /// <summary>One bit of glue: as strong as itself, or as what it sticks to where that gives first (foam, the layers of a print, wood across its grain).</summary>
        private BondPatch.Cell CellOf(Fastened f, SceneBody child, SceneBody parent, Vec3 at, Vec3 normal, double area)
        {
            var c = new BondPatch.Cell
            {
                At = at, Normal = normal, Area = area * Fastening.Coverage,
                Pull = f.Spec.Pull, Slide = f.Spec.Strength, OpenEnergy = f.Spec.OpenEnergy, SlideEnergy = f.Spec.SlideEnergy
            };
            Under(ref c, child, normal);
            Under(ref c, parent, parent.Orientation.InverseRotate(child.Orientation.Rotate(normal)));
            return c;
        }

        private void Under(ref BondPatch.Cell c, SceneBody body, Vec3 n)
        {
            if (SolidUnder(body) is not { } m || !(m.Ultimate > 0)) return;
            double pull = m.Ultimate, slide = m.Ultimate / Math.Sqrt(3);
            if (ItemOfBody(body) is { } it && it.Object.Kind != WorldObjectKind.Board && WeakOf(it, m) is { } weak)
            {
                var t = (Math.Abs(n.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(n).Normalized();
                double opened = weak.At(Stress(n, n, 0.5), 0, m.Ultimate, out _);
                double slid = Math.Max(weak.At(Stress(n, t, 1), 0, m.Ultimate, out _), weak.At(Stress(n, n.Cross(t), 1), 0, m.Ultimate, out _));
                if (opened * pull > 1)
                {
                    pull = 1 / opened;
                    if (pull < c.Pull) c.OpenEnergy = Math.Min(c.OpenEnergy, weak.Energy);
                }

                if (slid * slide > 1)
                {
                    slide = 1 / slid;
                    if (slide < c.Slide) c.SlideEnergy = Math.Min(c.SlideEnergy, 2 * weak.Energy);
                }
            }

            (c.Pull, c.Slide) = (Math.Min(c.Pull, pull), Math.Min(c.Slide, slide));

            // s (n⊗t + t⊗n), as xx yy zz xy yz zx
            static double[] Stress(Vec3 n, Vec3 t, double s) => new[]
            {
                2 * s * n.X * t.X, 2 * s * n.Y * t.Y, 2 * s * n.Z * t.Z,
                s * (n.X * t.Y + n.Y * t.X), s * (n.Y * t.Z + n.Z * t.Y), s * (n.Z * t.X + n.X * t.Z)
            };
        }

        /// <summary>
        /// Where the two parts' faces meet, seen from the held part's six sides: a grid of points over what the two have in common, each with the
        /// held part's face there and the holder's within what the glue fills. The points lie as Gauss's do, so a rectangle's area and its
        /// resistance to a moment come out exact. A face belongs to the side it looks to most.
        /// </summary>
        private static List<(Vec3 At, Vec3 Normal, double Area, Vec3 Corner, Vec3 Wide, Vec3 Tall)> MeetingFaces(SceneBody child, SceneBody parent, double fills)
        {
            var found = new List<(Vec3 At, Vec3 Normal, double Area, Vec3 Corner, Vec3 Wide, Vec3 Tall, double Gap)>();
            var none = new List<(Vec3, Vec3, double, Vec3, Vec3, Vec3)>();
            if (child.EffectiveShape is not { } own || parent.EffectiveShape is not { } its) return none;
            var toParent = (parent.Orientation.Conjugate * child.Orientation).Normalized();
            Vec3 shift = parent.Orientation.InverseRotate(child.Position - parent.Position);
            var a = own.WorldBounds(Vec3.Zero, Quat.Identity);
            var b = its.WorldBounds(child.Orientation.InverseRotate(parent.Position - child.Position), toParent.Conjugate);
            if (a.IsEmpty || b.IsEmpty) return none;
            Vec3 low = Vec3.Max(a.Min, b.Min), high = Vec3.Min(a.Max, b.Max);
            for (int side = 0; side < 6; side++)
            {
                int n = side / 2, u = (n + 1) % 3, v = (n + 2) % 3;
                double sign = side % 2 == 0 ? 1 : -1;   // the way out of the held part
                double wide = Of(high, u) - Of(low, u), tall = Of(high, v) - Of(low, v), depth = Of(a.Max, n) - Of(a.Min, n), sunk = Of(high, n) - Of(low, n);
                if (!(wide > 1e-6 && tall > 1e-6) || sunk < -GlueReach) continue;
                double into = sunk > 0 && sunk < 0.25 * depth ? sunk + 1e-3 : Math.Min(1e-3, 0.5 * depth);   // parts set into each other a little
                Vec3 way = Along(n, -sign);
                double start = (sign > 0 ? Of(a.Max, n) : Of(a.Min, n)) + sign * 1e-3;
                for (int i = 0; i < GaussAt.Length; i++)
                    for (int k = 0; k < GaussAt.Length; k++)
                    {
                        var from = Along(n, start) + Along(u, Of(low, u) + wide * GaussAt[i]) + Along(v, Of(low, v) + tall * GaussAt[k]);
                        if (!child.RaycastSolid(own, from, way, depth + 2e-3, out double t, out var outward) || Of(outward, n) * sign < 0.57) continue;
                        if (Math.Abs(Of(outward, u)) > Math.Abs(Of(outward, n)) || Math.Abs(Of(outward, v)) > Math.Abs(Of(outward, n))) continue;
                        var face = from + way * t;
                        var look = face + way * into;
                        if (!parent.RaycastSolid(its, shift + toParent.Rotate(look), toParent.Rotate(Along(n, sign)), into + GlueReach, out double to, out var back) || to <= 0) continue;
                        if (toParent.Conjugate.Rotate(back).Dot(outward) > -0.7) continue;
                        // (each point stands for a stretch as long as its share, end to end)
                        var corner = Along(u, wide * (GaussFrom[i] - GaussAt[i])) + Along(v, tall * (GaussFrom[k] - GaussAt[k]));
                        found.Add((face, -outward, wide * tall * GaussShare[i] * GaussShare[k] / Math.Abs(Of(outward, n)), corner, Along(u, wide * GaussShare[i]), Along(v, tall * GaussShare[k]), to - into));
                    }
            }

            if (found.Count == 0) return none;
            double near = Math.Max(0, found.Min(x => x.Gap)) + fills;   // drawn a little apart: from where they are nearest
            return found.Where(x => x.Gap <= near).Select(x => (x.At, x.Normal, x.Area, x.Corner, x.Wide, x.Tall)).ToList();

            static double Of(Vec3 x, int axis) => axis == 0 ? x.X : axis == 1 ? x.Y : x.Z;
        }

        // Gauss–Legendre, twelve points on 0…1
        private static readonly double[] GaussAt = new double[12], GaussShare = GaussPoints(GaussAt), GaussFrom = GaussStarts();

        /// <summary>Where each point's stretch begins, its share long: the points come from the far end back.</summary>
        private static double[] GaussStarts()
        {
            var from = new double[GaussAt.Length];
            foreach (int i in Enumerable.Range(0, from.Length)) from[i] = Enumerable.Range(0, from.Length).Where(k => GaussAt[k] < GaussAt[i]).Sum(k => GaussShare[k]);
            return from;
        }

        private static double[] GaussPoints(double[] at)
        {
            int n = at.Length;
            var share = new double[n];
            for (int i = 0; i < n; i++)
            {
                double x = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5)), slope = 1;
                for (int turn = 0; turn < 50; turn++)
                {
                    double p = 1, q = 0;
                    for (int k = 1; k <= n; k++) (p, q) = (((2 * k - 1) * x * p - (k - 1) * q) / k, p);
                    slope = n * (x * p - q) / (x * x - 1);
                    double step = p / slope;
                    x -= step;
                    if (Math.Abs(step) < 1e-15) break;
                }

                (at[i], share[i]) = ((1 - x) / 2, 1 / ((1 - x * x) * slope * slope));
            }

            return share;
        }

        private static double LostNear(GluedFace before, Vec3 at)
        {
            double best = double.PositiveInfinity, lost = 0;
            foreach (var c in before.Patch.Cells)
            {
                double d = (before.Child.ToWorld(c.At) - at).LengthSquared;
                if (d < best) (best, lost) = (d, c.Lost);
            }

            return lost;
        }

        private Dictionary<SceneBody, List<SceneJoint>> FixedTo()
        {
            var to = new Dictionary<SceneBody, List<SceneJoint>>();
            foreach (var j in Scene.Joints)
            {
                if (j.Kind != JointKind.Fixed || j.Broken || !j.Enabled || j.ParentBody is not { } parent) continue;
                foreach (var b in new[] { j.ChildBody, parent })
                {
                    if (!to.TryGetValue(b, out var list)) to[b] = list = new List<SceneJoint>();
                    list.Add(j);
                }
            }

            return to;
        }

        /// <summary>
        /// What has to be moved to take one side of a glued face away from the other: the part and all that is fixed to it, in the frame of the held part; nothing
        /// (0) where that does not move. Where the two sides hold together some other way too, the part alone.
        /// </summary>
        private static (double Mass, Mat3 Turns, Vec3 Centre) WeightOn(SceneBody side, SceneJoint glue, Dictionary<SceneBody, List<SceneJoint>> joined, SceneBody frame)
        {
            var all = new List<SceneBody> { side };
            var seen = new HashSet<SceneBody> { side };
            var over = ReferenceEquals(side, glue.ChildBody) ? glue.ParentBody : glue.ChildBody;
            for (int i = 0; i < all.Count; i++)
            {
                if (!joined.TryGetValue(all[i], out var joints)) continue;
                foreach (var j in joints)
                {
                    if (ReferenceEquals(j, glue)) continue;
                    var next = ReferenceEquals(j.ChildBody, all[i]) ? j.ParentBody! : j.ChildBody;
                    if (seen.Add(next)) all.Add(next);
                }
            }

            if (over != null && seen.Contains(over)) all = new List<SceneBody> { side };
            if (all.Any(b => b.IsStatic || b.IsKinematic || !(b.Mass > 0))) return default;
            double mass = all.Sum(b => b.Mass);
            var centre = all.Aggregate(Vec3.Zero, (s, b) => s + b.Position * (b.Mass / mass));
            var turns = Mat3.Zero;
            foreach (var b in all)
            {
                Vec3 d = b.Position - centre;
                turns += b.InverseInertiaWorld().Inverse() + (Mat3.Identity * d.LengthSquared - Mat3.Outer(d, d)) * b.Mass;
            }

            Quat back = frame.Orientation.Conjugate;
            return (mass, turns.Inverse().Rotated(back), frame.Orientation.InverseRotate(centre - frame.Position));
        }

        /// <summary>After the bodies' step: what each glued joint took to keep its parts together is what its glue bears.</summary>
        private void StepGlue(double dt)
        {
            Dictionary<SceneBody, List<SceneJoint>>? joined = null;
            double heat = Scene.ContactHeatTotal, lost = Scene.ContactHeatShare != null ? Math.Max(0, heat - _glueHeat) : double.PositiveInfinity;
            _glueHeat = heat;
            foreach (var f in _fastened)
            {
                if (f.Face is not { } face || f.Gone || f.Joint.Broken || !f.Joint.Enabled) continue;
                var (child, parent) = (f.Joint.ChildBody, f.Joint.ParentBody);
                if (parent == null) continue;
                if (!ReferenceEquals(child, face.Child) || !ReferenceEquals(parent, face.Parent))
                {
                    // [canli-hasar] one of them broke: the piece left at the joint has its own share of the face, as worn as it was
                    if (PatchBetween(f, child, parent, face) is not { } cut)
                    {
                        f.Face = null;
                        f.Force = face.Patch.Strongest;
                        f.Joint.BreakForce = Math.Max(1e-3, f.Force * f.Soft);
                        continue;
                    }

                    (face.Patch, face.Child, face.Parent, face.Weighed) = (cut, child, parent, false);
                }

                if (Scene.IsSleeping(child) && (parent.IsStatic || Scene.IsSleeping(parent))) continue;
                var patch = face.Patch;
                Vec3 force = f.Joint.ReactionForce, moment = f.Joint.ReactionTorque + (f.Joint.WorldAnchor - child.ToWorld(patch.Middle)).Cross(force);
                (force, moment) = (child.Orientation.InverseRotate(force), child.Orientation.InverseRotate(moment));
                double a = dt / (GlueSmooth + dt);
                if (!face.Weighed)
                {
                    if (face.Force.LengthSquared == 0) (a, face.Calm, face.CalmMoment) = (1, force, moment);   // what hangs on it from the start does not come on it bit by bit
                    face.Weighed = true;
                    joined ??= FixedTo();
                    patch.Between(WeightOn(child, f.Joint, joined, child), WeightOn(parent, f.Joint, joined, child));
                }

                // The ground that a part strikes goes on holding it: the blow sends the two from each other no faster than by the energy the contacts take out of the motion
                // with it, so they are as much heavier against each other as its impulse would bring more than that to two free ones.
                double fade = Math.Exp(-dt / GlueBlow), calm = 1 - fade;
                face.Calm += (force - face.Calm) * calm;
                face.CalmMoment += (moment - face.CalmMoment) * calm;
                face.Blow = face.Blow * fade + (force - face.Calm) * dt;
                face.BlowMoment = face.BlowMoment * fade + (moment - face.CalmMoment) * dt;
                face.Lost = face.Lost * fade * fade + lost;
                double brings = patch.Brings(face.Blow, face.BlowMoment), over = face.Lost + patch.Brings(face.Calm * GlueSmooth, face.CalmMoment * GlueSmooth);
                double heavier = brings > over ? Math.Min(1e6, brings / Math.Max(1e-300, over)) : 1;   // (a load that stays needs nobody's leave)
                face.Force += (force - face.Force) * a;
                face.Moment += (moment - face.Moment) * a;
                bool holds = patch.Carry(-face.Force, -face.Moment, f.Soft, dt, heavier, out bool moving);
                double load = face.Force.Length;
                if (!holds)
                {
                    f.Joint.Broken = true;
                    string how = patch.Began switch { BondPatch.Parting.Slid => "kayarak ayrıldı", BondPatch.Parting.Peeled => "kenarından soyuldu", _ => "çekilerek ayrıldı" };
                    string en = patch.Began switch { BondPatch.Parting.Slid => "slid off", BondPatch.Parting.Peeled => "peeled off from an edge", _ => "was pulled off" };
                    Scene.Report(new PhysicsEvent(Scene.Time, f.A, PhysicsEventKind.JointBroken, EventCodes.BondParted, $"{f.Spec.Name} {how} ({load:0.#} N, {face.Moment.Length:0.###} N·m)",
                        Invariant($"{EventCodes.En(f.Spec.Name)} {en} ({load:0.#} N, {face.Moment.Length:0.###} N·m)"), load, true));
                    Scene.Wake(child);
                    Scene.Wake(parent);
                    continue;
                }

                if (moving)
                {
                    Scene.Wake(child);   // it goes on giving under a load that stays
                    Scene.Wake(parent);
                }

                if (!face.Told && patch.Open > 0)
                {
                    face.Told = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, f.A, PhysicsEventKind.Impact, EventCodes.BondOpening, $"{f.Spec.Name}: kenarından açılmaya başladı (%{patch.Open * 100:0.#}, {load:0.#} N)",
                        Invariant($"{EventCodes.En(f.Spec.Name)}: began to open at an edge ({patch.Open * 100:0.#} %, {load:0.#} N)"), load, false));
                }
            }
        }
    }
}
