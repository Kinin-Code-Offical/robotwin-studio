using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-manyetik] Magnets and coils pull steel. A permanent magnet is any part with "magnet" = its grade (N35 … N52,
    /// ferrite): magnetised along its own Z axis, both faces pull (<see cref="Magnetics.MagnetPull"/>, its radius from its
    /// face's area, its length its height). A linear solenoid and a holding electromagnet pull with their coil's current
    /// (a copper resistance in the circuit) × turns through their magnetic circuit (<see cref="Magnetics.CoilCircuit"/>),
    /// from their +Z face only. What is pulled is every steel part in front of a pulling face: along the face's axis, at
    /// the steel's nearest point, as strongly as its gap says and less as the steel sits off the pole; the magnet or the
    /// coil is pulled back as much (a free magnet jumps to the steel). [dr-miknatis-kutup] Two magnets meet by their poles
    /// (<see cref="StepMagnetPairs"/>); the coil's inductance and the plunger's back-EMF are the induction's
    /// (Sandbox/WorldPhysics.Induction.cs).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string MagnetKey = "magnet";

        private sealed class MagnetSource
        {
            public Item Item = null!;
            public bool Permanent;
            public double Br, Radius, Length;
            public Resistor? Coil;
            public double Turns;
            public Magnetics.CoilCircuit? Circuit;

            /// <summary>[em-alan] Its field's cylinder: a magnet's own; a coil's winding across its body and along its height.</summary>
            public double FieldRadius, FieldHalf;

            /// <summary>The pull this step (N) and its gap (m), the strongest target's: for the API and the tests.</summary>
            public double LastPull, LastGap = double.PositiveInfinity;
        }

        private List<MagnetSource>? _magnets;
        private List<Item>? _steel;

        private void BuildMagnets(WorldDocument world)
        {
            _magnets = null;
            _steel = null;
            _sensingEnv = world.Environment.Sensing;
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (it.Body == null) continue;
                if (string.Equals(MaterialOf(o).Surface, "steel", StringComparison.Ordinal) || o.Parameters.ContainsKey(MagnetKey)) (_steel ??= new List<Item>()).Add(it);
                var (hx, hy, hz) = LocalHalfSizes(it);
                // a round part's own radius; a block's face as a disc of its area
                double faceRadius = it.Body.Shape.Kind == ShapeKind.Cylinder ? it.Body.Shape.Radius : Math.Sqrt(4 * hx * hy / Math.PI);
                if (o.Parameters.TryGetValue(MagnetKey, out var grade))
                {
                    (_magnets ??= new List<MagnetSource>()).Add(new MagnetSource
                    {
                        // its grade's remanence, or "magnet.br" (T) measured (from its face's field: Br = 2·B·√(L² + R²)/L)
                        Item = it, Permanent = true, Br = Read(ParamsOf(o), "magnet.br", Magnetics.Remanence(grade)), Radius = faceRadius, Length = 2 * hz,
                        FieldRadius = faceRadius, FieldHalf = hz
                    });
                    continue;
                }

                bool solenoid = string.Equals(o.PartId, "solenoid", StringComparison.OrdinalIgnoreCase);
                bool holding = string.Equals(o.PartId, "electromagnet", StringComparison.OrdinalIgnoreCase);
                if (string.Equals(o.PartId, "coil", StringComparison.OrdinalIgnoreCase))
                {
                    // [em-induksiyon] an air-core winding: a field source and a coil the world induces in, no iron to pull steel
                    if (_circuit?.ComponentRef(o.Id) is not { } cr) continue;
                    var winding = _circuit.Compiled.DevicesOf(cr).OfType<Resistor>().FirstOrDefault();
                    if (winding == null) continue;
                    var cp = ParamsOf(o);
                    (_magnets ??= new List<MagnetSource>()).Add(new MagnetSource
                    {
                        Item = it, Coil = winding, Turns = Math.Max(1, Read(cp, "turns", 500)),
                        FieldRadius = Math.Max(5e-4, Read(cp, "diameter", 20) / 2000), FieldHalf = Math.Max(5e-4, Read(cp, "length", 20) / 2000)
                    });
                    continue;
                }

                if (!solenoid && !holding) continue;
                if (_circuit?.ComponentRef(o.Id) is not { } r) continue;
                var coil = _circuit.Compiled.DevicesOf(r).OfType<Resistor>().FirstOrDefault();
                if (coil == null) continue;
                var p = ParamsOf(o);
                double turns = Math.Max(1, Read(p, "turns", solenoid ? 1632 : 800));
                Magnetics.CoilCircuit c;
                if (solenoid)
                {
                    double pole = Math.Max(1e-4, Read(p, "pole", 9.0) / 1000);
                    c = Magnetics.CoilCircuit.LedexB12();
                    c.PoleArea = Math.PI * pole * pole / 4;
                }
                else
                {
                    double i = Math.Max(1e-3, Read(p, "current", 0.17));
                    c = Magnetics.CoilCircuit.Holding(Math.Max(0.005, Read(p, "diameter", 20) / 1000), i * turns, Math.Max(0.1, Read(p, "hold", 25)));
                }

                // [em-alan] its winding's mean radius: halfway between the pole and the body's side
                double side = faceRadius, poleRadius = Math.Sqrt(c.PoleArea / Math.PI);
                (_magnets ??= new List<MagnetSource>()).Add(new MagnetSource
                {
                    Item = it, Coil = coil, Turns = turns, Circuit = c, Radius = poleRadius, FieldRadius = Math.Max(poleRadius, 0.5 * (poleRadius + side)), FieldHalf = hz
                });
            }

            _fieldSources = _magnets;   // [em-alan] every magnet and coil is in the field, steel or none
            if (_magnets == null || _steel == null) _magnets = null;
        }

        /// <summary>The part's half sizes along its own axes (m), from its body's points.</summary>
        private (double, double, double) LocalHalfSizes(Item it)
        {
            var pts = WorldPoints(it.Body);
            if (PoseOf(it.Object.Id) is not { } pose || pts.Count == 0) return (0.005, 0.005, 0.005);
            double hx = 0, hy = 0, hz = 0;
            foreach (var q in pts)
            {
                var l = pose.Orientation.InverseRotate(q - it.Body.Position);
                hx = Math.Max(hx, Math.Abs(l.X));
                hy = Math.Max(hy, Math.Abs(l.Y));
                hz = Math.Max(hz, Math.Abs(l.Z));
            }

            return (Math.Max(1e-4, hx), Math.Max(1e-4, hy), Math.Max(1e-4, hz));
        }

        /// <summary>A body's outline as world points: a box's corners, a round shape's rings, a hull's vertices.</summary>
        private static List<Vec3> WorldPoints(SceneBody b)
        {
            var s = b.Shape;
            var local = new List<Vec3>();
            switch (s.Kind)
            {
                case ShapeKind.Box:
                    var h = s.HalfExtents;
                    for (int i = 0; i < 8; i++) local.Add(new Vec3((i & 1) != 0 ? h.X : -h.X, (i & 2) != 0 ? h.Y : -h.Y, (i & 4) != 0 ? h.Z : -h.Z));
                    break;
                case ShapeKind.Sphere:
                    for (int i = 0; i < 6; i++)
                        for (int j = 0; j < 12; j++)
                        {
                            double th = Math.PI * (i + 0.5) / 6, ph = 2 * Math.PI * j / 12;
                            local.Add(new Vec3(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), Math.Cos(th)) * s.Radius);
                        }

                    local.Add(new Vec3(0, 0, s.Radius));
                    local.Add(new Vec3(0, 0, -s.Radius));
                    break;
                case ShapeKind.Cylinder:
                    for (int j = 0; j < 16; j++)
                    {
                        double ph = 2 * Math.PI * j / 16;
                        local.Add(new Vec3(s.Radius * Math.Cos(ph), s.Radius * Math.Sin(ph), s.HalfHeight));
                        local.Add(new Vec3(s.Radius * Math.Cos(ph), s.Radius * Math.Sin(ph), -s.HalfHeight));
                    }

                    break;
                case ShapeKind.Mesh:
                    break;
                default:
                    local.AddRange(s.Vertices);
                    break;
            }

            var world = new List<Vec3>(local.Count);
            foreach (var p in local) world.Add(b.Position + b.Orientation.Rotate(p));
            return world;
        }

        /// <summary>The magnets (<paramref name="coils"/> false) or the coils pull the steel in front of their faces.</summary>
        private void StepMagnets(bool coils)
        {
            if (_magnets == null || _steel == null) return;
            foreach (var m in _magnets)
            {
                if (m.Permanent == coils) continue;
                m.LastPull = 0;
                m.LastGap = double.PositiveInfinity;
                double ampereTurns = coils ? Math.Abs(m.Coil!.Current) * m.Turns : 0;
                if (coils && (ampereTurns < 1e-6 || m.Circuit == null)) continue;   // an air coil has no iron to pull steel with
                var src = m.Item.Body;
                if (PoseOf(m.Item.Object.Id) is not { } pose) continue;
                var axis = pose.Orientation.Rotate(new Vec3(0, 0, 1));
                var outline = WorldPoints(src);
                double hz = 0;
                foreach (var q in outline) hz = Math.Max(hz, Math.Abs((q - src.Position).Dot(axis)));
                double reach = 12 * Math.Max(m.Radius, 0.003) + (m.Permanent ? m.Length : 0);
                int faces = m.Permanent ? 2 : 1;
                for (int f = 0; f < faces; f++)
                {
                    var n = f == 0 ? axis : -axis;
                    var centre = src.Position + n * hz;
                    var disk = new List<Vec3>(17) { centre };
                    var u = Perpendicular(n);
                    var v = n.Cross(u);
                    for (int k = 0; k < 16; k++)
                    {
                        double a = 2 * Math.PI * k / 16;
                        disk.Add(centre + (u * Math.Cos(a) + v * Math.Sin(a)) * m.Radius);
                    }

                    foreach (var t in _steel)
                    {
                        if (ReferenceEquals(t, m.Item) || t.Body.IsStatic && src.IsStatic) continue;
                        if (m.Permanent && t.Object.Parameters.ContainsKey(MagnetKey)) continue;   // [dr-miknatis-kutup] by their poles
                        var tb = t.Body;
                        if ((tb.Position - centre).Length - tb.Shape.BoundingRadius > reach) continue;
                        var pts = WorldPoints(tb);
                        if (pts.Count == 0) continue;
                        var gap = ConvexDistance.Between(disk, pts);
                        var rel = gap.OnB - centre;
                        double ahead = rel.Dot(n);
                        if (ahead < -0.5 * hz) continue;   // behind this face: the other face's
                        double off = (rel - n * ahead).Length;
                        double share = off <= m.Radius ? 1 : Math.Exp(-Math.Pow((off - m.Radius) / m.Radius, 2));
                        double g = Math.Max(0, gap.Distance);
                        double pull = (m.Permanent ? Magnetics.MagnetPull(m.Br, m.Radius, m.Length, g) : m.Circuit!.Pull(ampereTurns, g)) * share;
                        if (!(pull > 1e-9)) continue;
                        // A step never carries the steel past the face: a light part snapping in reaches metres a second and
                        // went through the magnet within one step. The pull is held to what closes the gap (and a hair more,
                        // so a part at rest on the face is still held far above its weight) in this step.
                        double closing = Math.Max(0, -(tb.PointVelocity(gap.OnB) - src.PointVelocity(gap.OnA)).Dot(n));
                        double mass = src.IsStatic ? tb.Mass : tb.IsStatic ? src.Mass : tb.Mass * src.Mass / Math.Max(1e-12, tb.Mass + src.Mass);
                        double room = g + 2e-4 - closing * Step;
                        pull = Math.Min(pull, Math.Max(0, 2 * mass * room / (Step * Step)));
                        if (!(pull > 1e-9)) continue;
                        // [cift-itis] at the step's start; the magnet takes it back along the same line, through the steel's
                        // point (steel drawn in from the side twists it), so the pair gets no moment of its own
                        Scene.PushAtOnce(tb, -n * pull, (gap.OnB - tb.Position).Cross(-n * pull), coils ? "bobin" : "mıknatıs", g < TouchingGap && (src.IsStatic || tb.IsStatic));
                        Scene.PushAtOnce(src, n * pull, (gap.OnB - src.Position).Cross(n * pull), coils ? "bobin" : "mıknatıs", g < TouchingGap && (src.IsStatic || tb.IsStatic));
                        Act(m.Item.Object.Id, t.Object.Id, InteractionKind.Magnet, m.Permanent ? PhysicsOperator.Magnets : PhysicsOperator.Coils, pull);   // [hf-cizge]
                        if (pull > m.LastPull)
                        {
                            m.LastPull = pull;
                            m.LastGap = g;
                        }
                    }
                }
            }
        }

        /// <summary>Magnets farther apart than this many times their larger size do not push each other (10⁻⁶ of their touching force).</summary>
        private const double MagnetPairReach = 40;

        /// <summary>[cift-itis] Closer than this (m) a part drawn to a fixed one is held by their contact, its pull spread through the step.</summary>
        private const double TouchingGap = 1e-4;

        /// <summary>
        /// [dr-miknatis-kutup] The magnets push and pull each other by their poles: each one's magnetisation in the other's
        /// exact field (Mechanics/MagneticField.MagnetOnMagnet), alike poles repelling, unlike attracting, each turned towards
        /// the other's field, and each taking back what it gives (the force, and the torque with the force's moment). Two
        /// magnets met as a magnet and steel do, always attracting. As steel is, a magnet snapping to another is held to
        /// what closes their gap in the step.
        /// </summary>
        private void StepMagnetPairs()
        {
            if (_fieldSources == null) return;
            for (int i = 0; i < _fieldSources.Count; i++)
            {
                var a = _fieldSources[i];
                if (!a.Permanent || Frame(a) is not { } fa) continue;
                for (int j = i + 1; j < _fieldSources.Count; j++)
                {
                    var b = _fieldSources[j];
                    if (!b.Permanent || Frame(b) is not { } fb) continue;
                    var ab = a.Item.Body;
                    var bb = b.Item.Body;
                    if (ab.IsStatic && bb.IsStatic || ReferenceEquals(ab, bb)) continue;
                    var apart = fb.Centre - fa.Centre;
                    double size = 2 * Math.Max(Math.Max(a.FieldRadius, a.FieldHalf), Math.Max(b.FieldRadius, b.FieldHalf));
                    if (apart.Length > MagnetPairReach * size) continue;
                    var (f, t) = MagneticField.MagnetOnMagnet(fa.Centre, fa.Axis, a.FieldRadius, a.FieldHalf, a.Br, fb.Centre, fb.Axis, b.FieldRadius, b.FieldHalf, b.Br);
                    if (!(double.IsFinite(f.X) && double.IsFinite(f.Y) && double.IsFinite(f.Z) && double.IsFinite(t.X) && double.IsFinite(t.Y) && double.IsFinite(t.Z))) continue;

                    // the pull across their gap held to what closes it in this step (and a hair more)
                    var pa = WorldPoints(ab);
                    var pb = WorldPoints(bb);
                    double between = double.PositiveInfinity;
                    if (pa.Count > 0 && pb.Count > 0)
                    {
                        var gap = ConvexDistance.Between(pa, pb);
                        between = gap.Distance;
                        var across = gap.OnB - gap.OnA;
                        var n = across.Length > 1e-12 ? across / across.Length : apart.Normalized();
                        double pull = -f.Dot(n);
                        if (pull > 0)
                        {
                            // [dr-miknatis-kutup] parting, the room grows: a pull held to the gap as they parted let a pair
                            // that had snapped together fly apart, as fast as it met
                            double closing = -(bb.PointVelocity(gap.OnB) - ab.PointVelocity(gap.OnA)).Dot(n);
                            double mass = ab.IsStatic ? bb.Mass : bb.IsStatic ? ab.Mass : ab.Mass * bb.Mass / Math.Max(1e-12, ab.Mass + bb.Mass);
                            double room = Math.Max(0, gap.Distance) + 2e-4 - closing * Step;
                            double most = Math.Max(0, 2 * mass * room / (Step * Step));
                            if (pull > most) f += n * (pull - most);
                        }
                    }

                    var ta = -t - apart.Cross(f);
                    // [miknatis-momentum] a twist is held to what its body turns by; then the force and both twists in the same
                    // share, so with the force's moment they still come to nothing (held one by one, the pair turned itself:
                    // a free pair's angular momentum went by up to half of what each of them turned)
                    double Share(SceneBody body, Vec3 twist, Vec3 axis, Vec3 field) =>
                        body.IsStatic || twist.LengthSquared == 0 ? 1 : HeldTurn(body, twist, axis, field).Length / twist.Length;
                    double share = Math.Min(
                        Share(bb, t, fb.Axis, MagneticField.Solenoid(fa.Centre, fa.Axis, a.FieldRadius, a.FieldHalf, a.Br / MagneticField.Mu0, fb.Centre)),
                        Share(ab, ta, fa.Axis, MagneticField.Solenoid(fb.Centre, fb.Axis, b.FieldRadius, b.FieldHalf, b.Br / MagneticField.Mu0, fa.Centre)));
                    f *= share;
                    t *= share;
                    ta *= share;
                    Act(a.Item.Object.Id, b.Item.Object.Id, InteractionKind.Magnet, PhysicsOperator.MagnetPairs, f.Length);   // [hf-cizge]
                    Scene.PushAtOnce(bb, f, t, "mıknatıs", between < TouchingGap && (ab.IsStatic || bb.IsStatic));   // [cift-itis]
                    Scene.PushAtOnce(ab, -f, ta, "mıknatıs", between < TouchingGap && (ab.IsStatic || bb.IsStatic));
                }
            }
        }

        /// <summary>
        /// [dr-miknatis-kutup] A magnet's twist held to what turns it, in the step, as far as it is off the other's field (and
        /// a hair more), as a pull is held to its gap: two small magnets touching swing about their line-up a few thousand
        /// times a second, faster than the step can follow, and the twist taken whole each step threw them about.
        /// </summary>
        private Vec3 HeldTurn(SceneBody body, Vec3 torque, Vec3 axis, Vec3 field)
        {
            double size = torque.Length, strength = field.Length;
            if (!(size > 0) || !(strength > 0)) return torque;
            var e = torque / size;
            double give = e.Dot(body.InverseInertiaWorld() * e);
            if (!(give > 0)) return torque;
            double off = Math.Acos(Math.Max(-1, Math.Min(1, axis.Dot(field / strength))));
            double room = off + 0.01 - body.AngularVelocity.Dot(e) * Step;
            double most = Math.Max(0, room / (give * Step * Step));   // [cift-itis] given at once, it turns the body τ·g·Δt² in the step
            return size > most ? torque * (most / size) : torque;
        }

        private static Vec3 Perpendicular(Vec3 n)
        {
            var a = Math.Abs(n.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
            var u = a - n * a.Dot(n);
            return u * (1 / Math.Max(1e-12, u.Length));
        }

        /// <summary>[cf-manyetik] A magnet's or a coil's strongest pull now (N) and its gap (m); null when the part pulls nothing.</summary>
        public (double Pull, double Gap)? MagneticPull(string objectId)
        {
            var m = _magnets?.FirstOrDefault(x => string.Equals(x.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase));
            return m == null ? null : (m.LastPull, m.LastGap);
        }
    }
}
