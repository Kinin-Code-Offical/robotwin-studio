using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[canli-kirilma] What a material gives before it parts, as a section's check needs it.</summary>
    public readonly struct PartingStrength
    {
        public PartingStrength(double ultimate, double elongation, double stiffness, double toughness, WeakPlanes? weak = null, double crushes = 0)
        {
            Ultimate = ultimate;
            Elongation = elongation;
            Stiffness = stiffness;
            Toughness = toughness;
            Weak = weak;
            Crushes = crushes;
        }

        /// <summary>[gevrek-olcut] What it bears pressed, where it breaks without flowing (Pa); 0: not known, only what pulls parts it.</summary>
        public double Crushes { get; }

        /// <summary>[katman-dayanimi] The planes it comes apart along before that; null: it is as strong every way.</summary>
        public WeakPlanes? Weak { get; }

        /// <summary>The least it bears any way (Pa).</summary>
        public double Least => Ultimate * (Weak?.Least ?? 1);

        /// <summary>The stress it parts at in tension (Pa), its strain there, its Young's modulus (Pa) and its fracture toughness K_Ic (Pa·√m; NaN: not known).</summary>
        public double Ultimate { get; }

        public double Elongation { get; }
        public double Stiffness { get; }
        public double Toughness { get; }

        /// <summary>It parts without flowing: under a twentieth of strain.</summary>
        public bool Brittle => Elongation < 0.05;

        internal PartingStrength With(WeakPlanes? weak) => new PartingStrength(Ultimate, Elongation, Stiffness, Toughness, weak, Crushes);
    }

    /// <summary>
    /// [yarim-catlak] A crack that stopped in a section: the way to the edge it came from (in the plane, the body's frame), the section's depth along it (m),
    /// how much of that it has gone, what a square metre more takes (J/m²), and the stiffness beside it (Pa); between two layers or along the grain, or not.
    /// </summary>
    internal sealed class SectionCrack
    {
        public SectionCrack(Vec3 side, double depth, double share, double parts, double stiffness, double opens, double slips, bool split) =>
            (Side, Depth, Share, Parts, Stiffness, Opens, Slips, Split) = (side, depth, share, parts, stiffness, opens, slips, split);

        public Vec3 Side { get; }
        public double Depth { get; }
        public double Share { get; }
        public double Parts { get; }
        public double Stiffness { get; }
        public double Opens { get; }
        public double Slips { get; }
        public bool Split { get; }

        /// <summary>How much of the depth one from the other side has gone: a pull opens both.</summary>
        public double Beyond { get; set; }

        /// <summary>The most a stress of 1 Pa makes of it, whichever way that loads it: a quick look has to know it.</summary>
        public double Most => Math.Max(Used(1, 0, 0), Math.Max(Used(0, 1, 0), Used(0, 0, 1)));

        /// <summary>1: it goes on under these stresses (Pa).</summary>
        public double Used(double bends, double pulls, double slides) => EdgeCrack.Used(Share, Depth, bends, pulls, slides, Stiffness, Parts, Opens, Slips, Beyond);
    }

    /// <summary>
    /// [canli-kirilma] One plane section of a solid, in its body's frame: where it is, how large and how stiff against bending and
    /// twist, and the part of the body beyond it (towards +normal), whose inertia is not carried through it.
    /// </summary>
    public sealed class SolidSection
    {
        public Vec3 Centre { get; internal set; }
        public Vec3 Normal { get; internal set; }

        /// <summary>The section's two directions, its area (m²), its second moments about them through its centroid (m⁴).</summary>
        public Vec3 U { get; internal set; }

        public Vec3 V { get; internal set; }
        public double Area { get; internal set; }

        /// <summary>[kirik-yuzey] How long its outline is, its hollows' with it (m).</summary>
        public double Around { get; internal set; }
        public double Iuu { get; internal set; }
        public double Ivv { get; internal set; }
        public double Iuv { get; internal set; }

        /// <summary>Its plastic moduli about U and V, ∫|v|dA and ∫|u|dA from the centroid (m³), and its torsion constant and modulus (m⁴, m³).</summary>
        public double Zu { get; internal set; }

        public double Zv { get; internal set; }
        public double Twist { get; internal set; }
        public double TwistModulus { get; internal set; }

        /// <summary>
        /// [canli-hasar] Its plastic modulus about any direction across it (m³): what a moment about that line is over the stress the whole section
        /// flows at. The line it bends about then is another one unless it is a principal axis: a thin strip pushed a little askew still bends about
        /// its length's weak way, and is no stronger for it.
        /// </summary>
        public double PlasticAbout(double u, double v)
        {
            double size = Math.Sqrt(u * u + v * v);
            if (Plastic.Length == 0 || !(size > 0)) return 0;
            (u, v) = (u / size, v / size);
            double least = double.PositiveInfinity;
            for (int i = 0; i < Plastic.Length; i++)
            {
                var (pu, pv) = Plastic[i];
                var (qu, qv) = Plastic[(i + 1) % Plastic.Length];
                double before = u * pv - v * pu, after = u * qv - v * qu;
                if (before > 0 == after > 0 && before != 0) continue;
                double t = before == after ? 0 : before / (before - after), along = u * (pu + (qu - pu) * t) + v * (pv + (qv - pv) * t);
                if (along > 0) least = Math.Min(least, along);
            }

            return double.IsInfinity(least) ? 0 : least;
        }

        /// <summary>The moment (about U and V, over the stress) of the section flowing about each line through its middle, every 7.5° round from a principal axis.</summary>
        internal (double U, double V)[] Plastic
        {
            get => _plastic ??= Flow?.Invoke() ?? Array.Empty<(double, double)>();
            set => _plastic = value;
        }

        private (double U, double V)[]? _plastic;

        /// <summary>Works the line out when it is first asked for: what breaks before it flows never does, and it took half of a plate's sections' time.</summary>
        internal Func<(double U, double V)[]>? Flow { get; set; }

        /// <summary>[canli-hasar] What the section stands against a moment about one direction of it (a unit vector, body frame): a bend, or a twist along its normal.</summary>
        internal (SectionYield Yield, Vec3 Turns) YieldAbout(Vec3 about, bool twist, Analysis.Fem.StructuralMaterial m)
        {
            double flow = m.Yield, left = Math.Max(1e-4, Math.Min(0.5, m.Hardening / m.E));
            if (twist)
            {
                double shear = flow / Math.Sqrt(3);
                return (new SectionYield(TwistModulus * shear, 1.333 * TwistModulus * shear, m.ShearModulus * Twist, left * m.E / 3 / m.ShearModulus), Normal);
            }

            double mu = about.Dot(U), mv = about.Dot(V), det = Iuu * Ivv - Iuv * Iuv, a = (mu * Ivv + mv * Iuv) / det, b = (mv * Iuu + mu * Iuv) / det;
            double bends = Math.Sqrt(a * a + b * b), modulus = 1 / Outline.Max(p => Math.Abs(a * p.V - b * p.U));
            return (new SectionYield(modulus * flow, Math.Max(1.02 * modulus, PlasticAbout(mu, mv)) * flow, m.E / bends, left), ((U * a + V * b) / bends).Normalized());
        }

        /// <summary>The outline's points from the centroid, along U and V.</summary>
        public (double U, double V)[] Outline { get; internal set; } = Array.Empty<(double, double)>();

        /// <summary>The mass beyond the section (kg), its middle, and its inertia about it (body frame).</summary>
        public double Mass { get; internal set; }

        public Vec3 MassCentre { get; internal set; }
        public Mat3 Inertia { get; internal set; }

        /// <summary>[kart-agirlik] What rides on the solid beyond the section, a board's parts, moves with it.</summary>
        internal SolidSection With(IReadOnlyList<MassProperties>? riders)
        {
            if (riders == null) return this;
            double at = Centre.Dot(Normal), mass = Mass;
            var first = MassCentre * Mass;
            foreach (var r in riders)
                if (r.CenterOfMass.Dot(Normal) >= at) (mass, first) = (mass + r.Mass, first + r.CenterOfMass * r.Mass);
            if (!(mass > Mass)) return this;
            var middle = first / mass;
            Mat3 Far(double m, Vec3 d) => (Mat3.Identity * d.LengthSquared - Mat3.Outer(d, d)) * m;
            var inertia = Inertia + Far(Mass, MassCentre - middle);
            foreach (var r in riders)
                if (r.CenterOfMass.Dot(Normal) >= at) inertia += r.Inertia + Far(r.Mass, r.CenterOfMass - middle);
            (Mass, MassCentre, Inertia) = (mass, middle, inertia);
            return this;
        }

        /// <summary>What a section carries at a moment: the force and the moment at its centroid the far side pulls the near side with, and how much of its strength that is.</summary>
        public readonly struct Load
        {
            public Load(Vec3 force, Vec3 moment, double used, double tension, Vec3 splits = default)
            {
                Force = force;
                Moment = moment;
                Used = used;
                Tension = tension;
                Splits = splits;
            }

            public Vec3 Force { get; }
            public Vec3 Moment { get; }

            /// <summary>1: it parts.</summary>
            public double Used { get; }

            /// <summary>The largest principal tension at its outline by the elastic section (Pa); what presses it there where a brittle one is crushed.</summary>
            public double Tension { get; }

            /// <summary>[katman-dayanimi] The normal of the weak plane that gives first, between two layers or along the grain; zero where the material itself does.</summary>
            public Vec3 Splits { get; }

            public bool Split => Splits.LengthSquared > 0;
        }

        /// <summary>
        /// The share of its strength a force and a moment (at its centroid, body frame) take. A brittle one parts where its largest
        /// principal tension reaches the material's strength; a ductile one once the whole section flows at it, N/N_u + M/M_u with
        /// the shear and the twist beside them in squares.
        /// </summary>
        public Load Of(Vec3 force, Vec3 moment, in PartingStrength m)
        {
            var load = Sound(force, moment, m);
            if (Cracks == null) return load;
            foreach (var c in Cracks)   // [yarim-catlak]
            {
                if (c.Split && m.Weak == null) continue;
                var (bends, pulls, slides) = Across(c.Side, c.Depth, force, moment);
                double used = c.Used(bends, pulls, slides);
                if (used > load.Used) load = new Load(force, moment, used, load.Tension, c.Split ? Normal : default);
            }

            return load;
        }

        /// <summary>[yarim-catlak] The cracks that stopped in it; null: it is whole.</summary>
        internal IReadOnlyList<SectionCrack>? Cracks { get; set; }

        /// <summary>[yarim-catlak] The way (in its plane) its stress grows, to the edge a crack would open from; null where nothing pulls it.</summary>
        internal Vec3? Opens(Vec3 force, Vec3 moment)
        {
            var (a, b) = Slope(moment);
            double n = force.Dot(Normal) / Area, size = Math.Sqrt(a * a + b * b), most = double.NegativeInfinity;
            foreach (var (u, v) in Outline) most = Math.Max(most, n + a * v - b * u);
            if (!(most > 0)) return null;
            if (size * Math.Sqrt(Area) > 1e-3 * most) return (U * -b + V * a) * (1 / size);
            return Outline.Max(p => Math.Abs(p.U)) < Outline.Max(p => Math.Abs(p.V)) ? U : V;   // (pulled straight: from its long side, through its thin way)
        }

        /// <summary>[yarim-catlak] How far it reaches along a way in its plane (m).</summary>
        internal double DepthAlong(Vec3 way)
        {
            double c = way.Dot(U), d = way.Dot(V);
            return Outline.Max(p => p.U * c + p.V * d) - Outline.Min(p => p.U * c + p.V * d);
        }

        /// <summary>[yarim-catlak] Where its edge on a side is along that way, from the frame's origin (m).</summary>
        internal double EdgeAlong(Vec3 side)
        {
            double c = side.Dot(U), d = side.Dot(V);
            return Centre.Dot(side) + Outline.Max(p => p.U * c + p.V * d);
        }

        /// <summary>[yarim-catlak] The edge's bending stress on a side, the pull and the slide over the section (Pa), as a rectangle as deep as it is has them.</summary>
        internal (double Bends, double Pulls, double Slides) Across(Vec3 side, double depth, Vec3 force, Vec3 moment)
        {
            var (a, b) = Slope(moment);
            double n = force.Dot(Normal), twist = TwistModulus > 0 ? moment.Dot(Normal) / TwistModulus : 0, slide = (force - Normal * n).Length / Area;
            return ((a * side.Dot(V) - b * side.Dot(U)) * depth / 2, n / Area, Math.Sqrt(slide * slide + twist * twist));
        }

        private (double A, double B) Slope(Vec3 moment)
        {
            double mu = moment.Dot(U), mv = moment.Dot(V), det = Iuu * Ivv - Iuv * Iuv;
            return det > 0 ? ((mu * Ivv + mv * Iuv) / det, (mv * Iuu + mu * Iuv) / det) : (0, 0);
        }

        /// <summary>[yarim-catlak] Its outline within a depth from the edge on a side, in the body's frame.</summary>
        internal List<(Vec3 From, Vec3 To, Vec3 Out)> EdgeWithin(Vec3 side, double depth)
        {
            var lines = new List<(Vec3, Vec3, Vec3)>();
            double c = side.Dot(U), d = side.Dot(V), end = Outline.Max(p => p.U * c + p.V * d) - depth;
            foreach (var (p, q) in Edges)
            {
                double a = p.U * c + p.V * d - end, b = q.U * c + q.V * d - end;
                if (a <= 0 && b <= 0) continue;
                Vec3 P(double t) => Centre + U * (p.U + (q.U - p.U) * t) + V * (p.V + (q.V - p.V) * t);
                Vec3 from = P(a >= 0 ? 0 : a / (a - b)), to = P(b >= 0 ? 1 : a / (a - b)), way = (to - from).Cross(Normal);
                if (way.LengthSquared > 0) lines.Add((from, to, way.Normalized() * Math.Sign(way.Dot((from + to) / 2 - Centre))));
            }

            return lines;
        }

        /// <summary>[yarim-catlak] The outline's edges from the centroid, along U and V.</summary>
        internal ((double U, double V) P, (double U, double V) Q)[] Edges { get; set; } = Array.Empty<((double, double), (double, double))>();

        private Load Sound(Vec3 force, Vec3 moment, in PartingStrength m)
        {
            var whole = Whole(force, moment, m);
            if (m.Weak == null) return whole;
            var (used, across) = Along(force, moment, m);
            return used > whole.Used ? new Load(force, moment, used, whole.Tension, across) : whole;
        }

        /// <summary>
        /// [katman-dayanimi] How near its weak planes are to giving, and which one: the stress the section carries, σ across it and τ in it,
        /// pulls such a plane open and slides it, (σ/Z)² + (τ/S)² = 1. The outline bends and twists; on the middle line the force across slides most.
        /// </summary>
        private (double Used, Vec3 Across) Along(Vec3 force, Vec3 moment, in PartingStrength m)
        {
            var weak = m.Weak!;
            double n = force.Dot(Normal), mu = moment.Dot(U), mv = moment.Dot(V), twist = TwistModulus > 0 ? Math.Abs(moment.Dot(Normal)) / TwistModulus : 0;
            var slide = (force - Normal * n) * (1.5 / Area);
            double det = Iuu * Ivv - Iuv * Iuv, most = 0;
            double a = det > 0 ? (mu * Ivv + mv * Iuv) / det : 0, b = det > 0 ? (mv * Iuu + mu * Iuv) / det : 0;
            foreach (var (u, v) in Outline) most = Math.Max(most, n / Area + a * v - b * u);
            double open = weak.Opens * m.Ultimate, along = weak.Slides * m.Ultimate, used = 0;
            var at = Vec3.Zero;

            void Try(Vec3 q)
            {
                if (q.LengthSquared < 0.5) return;
                double c = Normal.Dot(q);
                var into = q - Normal * c;   // the plane's own way within the section
                double turned = twist * Math.Max(Math.Abs(c), into.Length * Narrow(into));
                double Share(double pull, Vec3 slides, double twists)
                {
                    // S·q of S = σ·n⊗n + τ·(n⊗t + t⊗n)
                    var on = Normal * (pull * c + slides.Dot(q)) + slides * c;
                    double opens = on.Dot(q), slid = (on - q * opens).Length + twists;
                    opens = Math.Max(0, opens) / open;
                    return Math.Sqrt(opens * opens + slid * slid / (along * along));
                }

                double share = Math.Max(Share(most, Vec3.Zero, turned), Share(n / Area, slide, turned)) / weak.Left(q, Normal);
                if (share <= used) return;
                used = share;
                at = q;
            }

            Try(weak.Opened(Normal));
            if (!weak.Layers)
            {
                // a force across the fibres slides them along one another
                foreach (var way in new[] { slide, U * twist, V * twist })
                    if ((way - weak.Axis * way.Dot(weak.Axis)) is { LengthSquared: > 0 } across) Try(across.Normalized());
            }

            return (used, at);
        }

        /// <summary>A twist's stress on the side of the outline that faces a way, against its largest: 1 on a square's, 0.743 on a thin strip's narrow side.</summary>
        private double Narrow(Vec3 way)
        {
            if (!(way.LengthSquared > 1e-12)) return 0;
            double c = way.Dot(U), d = way.Dot(V), l = Math.Sqrt(c * c + d * d);
            (c, d) = (c / l, d / l);
            double here = 0, beside = 0;
            foreach (var (u, v) in Outline) (here, beside) = (Math.Max(here, Math.Abs(u * c + v * d)), Math.Max(beside, Math.Abs(v * c - u * d)));
            double thin = beside > 0 ? Math.Min(1, here / beside) : 1;
            return 0.743 + 0.257 * thin * thin;
        }

        private Load Whole(Vec3 force, Vec3 moment, in PartingStrength m)
        {
            double n = force.Dot(Normal), mu = moment.Dot(U), mv = moment.Dot(V), twist = Math.Abs(moment.Dot(Normal));
            var across = force - Normal * n;
            double shear = 1.5 * across.Length / Area + (TwistModulus > 0 ? twist / TwistModulus : 0);

            // σ = N/A + (the plane of bending on the section's own axes, skew ones too)
            double det = Iuu * Ivv - Iuv * Iuv, most = double.NegativeInfinity;
            double a = det > 0 ? (mu * Ivv + mv * Iuv) / det : 0, b = det > 0 ? (mv * Iuu + mu * Iuv) / det : 0, least = double.PositiveInfinity;
            foreach (var (u, v) in Outline)
            {
                double at = n / Area + a * v - b * u;
                (most, least) = (Math.Max(most, at), Math.Min(least, at));
            }

            double tension = most / 2 + Math.Sqrt(most * most / 4 + shear * shear);
            if (m.Brittle && m.Crushes > 0)
            {
                // [gevrek-olcut] the edge it is pulled at the most, and the one it is pressed at the most
                var bears = new BrittleStrength(m.Ultimate, m.Crushes);
                double pulled = bears.Beside(most, shear), pressed = bears.Beside(least, shear);
                return new Load(force, moment, Math.Max(pulled, pressed), pulled > pressed || least > 0 ? tension : Math.Sqrt(least * least / 4 + shear * shear) - least / 2);
            }

            if (m.Brittle) return new Load(force, moment, tension / m.Ultimate, tension);

            double flow = m.Ultimate, yieldShear = flow / Math.Sqrt(3);
            double bend = Math.Sqrt(mu * mu + mv * mv), round = PlasticAbout(mu, mv);
            double plain = Math.Abs(n) / (Area * flow) + (bend > 0 && round > 0 ? bend / (round * flow) : 0);
            // (a section twisted wholly plastic carries 4/3 of its elastic torque, a round one's share)
            double slid = across.Length / (Area * yieldShear), turned = TwistModulus > 0 ? twist / (1.333 * TwistModulus * yieldShear) : 0;
            return new Load(force, moment, Math.Sqrt(plain * plain + slid * slid + turned * turned), tension);
        }

        /// <summary>The energy parting it takes (J): the crack's G_c·A, or the plastic flow of a hinge as deep as half the section.</summary>
        public double Work(in PartingStrength m, bool split = false)
        {
            if (split && m.Weak != null) return m.Weak.Energy * Area;
            if (m.Brittle)
            {
                double gc = m.Toughness > 0 && m.Stiffness > 0 ? m.Toughness * m.Toughness / m.Stiffness : 100;   // (J/m²; a glass's is 10, a hard plastic's 300)
                return gc * Area;
            }

            double deep = Outline.Length == 0 ? Math.Sqrt(Area) : 2 * Math.Min(Outline.Max(p => Math.Abs(p.U)), Outline.Max(p => Math.Abs(p.V)));
            return 0.5 * m.Ultimate * m.Elongation * Area * deep / 2;
        }
    }

    /// <summary>
    /// [canli-kirilma] A rigid solid's sections along its three principal axes and what each carries under the loads on it. The far
    /// side's loads less its own mass times its acceleration are what passes through a section: for a rigid body that is the
    /// balance itself, no elements solved.
    /// </summary>
    public sealed class SolidSections
    {
        /// <summary>How many sections along each axis.</summary>
        public const int PerAxis = 16;

        public IReadOnlyList<SolidSection> Sections { get; private set; } = Array.Empty<SolidSection>();

        /// <summary>The least strength against a push and against a moment of any section, for a quick look at a load (per Pa of strength: m², m³).</summary>
        public double LeastArea { get; private set; }

        public double LeastModulus { get; private set; }

        /// <summary>The farthest point of the solid from its middle (m).</summary>
        public double Reach { get; private set; }

        /// <summary>
        /// The sections of a closed mesh in its body's frame (the origin its centre of mass), <paramref name="axes"/> its principal
        /// axes, <paramref name="mass"/> its mass and that of what rides on it (<paramref name="riders"/>). Null when the mesh has no inside.
        /// </summary>
        public static SolidSections? Of(MeshModel mesh, Quat axes, double mass, IReadOnlyList<MassProperties>? riders = null)
        {
            var sections = new List<SolidSection>();
            double volume = 0;
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3) volume += mesh.Vertices[mesh.Indices[t]].Dot(mesh.Vertices[mesh.Indices[t + 1]].Cross(mesh.Vertices[mesh.Indices[t + 2]])) / 6;
            volume = Math.Abs(volume);
            if (!(volume > 0)) return null;
            double density = (mass - (riders?.Sum(r => r.Mass) ?? 0)) / volume;
            foreach (var axis in new[] { axes.Rotate(Vec3.UnitX), axes.Rotate(Vec3.UnitY), axes.Rotate(Vec3.UnitZ) })
            {
                if (Span(mesh, axis, density) is not { } span) continue;
                var (lo, hi, first, last) = span;
                for (int k = 0; k < PerAxis; k++)
                {
                    double at = first + (last - first) * k / (PerAxis - 1);
                    if (At(mesh, axis, at, density) is { } s && Math.Min(at - lo, hi - at) >= 0.999 * Thin(s)) sections.Add(s.With(riders));
                }
            }

            if (sections.Count == 0) return null;
            return new SolidSections
            {
                Sections = sections,
                LeastArea = sections.Min(s => s.Area),
                LeastModulus = sections.Min(s => Math.Min(s.Zu, s.Zv)) / 1.5,
                Reach = mesh.Vertices.Max(v => v.Length)
            };
        }

        /// <summary>Half a section's thinner side.</summary>
        internal static double Thin(SolidSection s) => Math.Min(s.Outline.Max(p => Math.Abs(p.U)), s.Outline.Max(p => Math.Abs(p.V)));

        /// <summary>
        /// Where the solid begins and ends along an axis, and where its first and its last section stand. Plane sections stay plane, and
        /// the stress is the nominal one, only where the solid goes on past the section at least half as far as the section is thin
        /// (Saint-Venant): a stub shorter than that is crushed, not bent in two. They stand there when a twenty-fifth of the way is nearer
        /// the end. It is also where breaking stops: a splinter as short as it is thick has no section left to part at.
        /// </summary>
        internal static (double Lo, double Hi, double First, double Last)? Span(MeshModel mesh, Vec3 axis, double density)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var v in mesh.Vertices)
            {
                double d = v.Dot(axis);
                lo = Math.Min(lo, d);
                hi = Math.Max(hi, d);
            }

            if (!(hi - lo > 1e-6)) return null;
            double first = lo + 0.04 * (hi - lo), last = hi - 0.04 * (hi - lo);
            if (At(mesh, axis, first, density) is { } near) first = Math.Max(first, lo + Thin(near));
            if (At(mesh, axis, last, density) is { } far) last = Math.Min(last, hi - Thin(far));
            return last > first ? (lo, hi, first, last) : ((double, double, double, double)?)null;
        }

        /// <summary>One section at a distance along an axis: the outline's loops (holes turn the other way and take themselves out), and the solid beyond it.</summary>
        internal static SolidSection? At(MeshModel mesh, Vec3 axis, double at, double density)
        {
            var u = axis.AnyPerpendicular().Normalized();
            var v = axis.Cross(u);
            double area = 0, su = 0, sv = 0, suu = 0, svv = 0, suv = 0;
            double vol = 0;
            var first = Vec3.Zero;
            double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
            var cuts = new List<((double U, double V) P, (double U, double V) Q)>();
            var corner = new Vec3[3];
            var far = new double[3];

            // the solid beyond as signed tetrahedra from the plane's own foot: the cut face adds nothing to them
            var foot = axis * at;
            void Tetra(Vec3 a, Vec3 b, Vec3 c)
            {
                a -= foot;
                b -= foot;
                c -= foot;
                double six = a.Dot(b.Cross(c));
                vol += six / 6;
                first += (a + b + c) * (six / 24);
                double Q(double p0, double p1, double p2, double q0, double q1, double q2) => six / 120 * (2 * (p0 * q0 + p1 * q1 + p2 * q2) + p0 * q1 + p1 * q0 + p0 * q2 + p2 * q0 + p1 * q2 + p2 * q1);
                xx += Q(a.X, b.X, c.X, a.X, b.X, c.X);
                yy += Q(a.Y, b.Y, c.Y, a.Y, b.Y, c.Y);
                zz += Q(a.Z, b.Z, c.Z, a.Z, b.Z, c.Z);
                xy += Q(a.X, b.X, c.X, a.Y, b.Y, c.Y);
                xz += Q(a.X, b.X, c.X, a.Z, b.Z, c.Z);
                yz += Q(a.Y, b.Y, c.Y, a.Z, b.Z, c.Z);
            }

            var kept = new List<Vec3>(4);
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                for (int i = 0; i < 3; i++)
                {
                    corner[i] = mesh.Vertices[mesh.Indices[t + i]];
                    far[i] = corner[i].Dot(axis) - at;
                    if (far[i] == 0) far[i] = 1e-15;   // (a corner on the plane is on one side of it)
                }

                kept.Clear();
                Vec3? leave = null, enter = null;
                for (int i = 0; i < 3; i++)
                {
                    int j = (i + 1) % 3;
                    if (far[i] > 0) kept.Add(corner[i]);
                    if (far[i] > 0 == far[j] > 0) continue;
                    var p = corner[i] + (corner[j] - corner[i]) * (far[i] / (far[i] - far[j]));
                    kept.Add(p);
                    if (far[i] > 0) leave = p;
                    else enter = p;
                }

                for (int i = 1; i + 1 < kept.Count; i++) Tetra(kept[0], kept[i], kept[i + 1]);
                // the far side's border runs from where a triangle enters it to where it leaves; the cut face that closes it, the
                // section seen from the near side, turns the other way
                if (leave is { } l && enter is { } e) cuts.Add(((l.Dot(u), l.Dot(v)), (e.Dot(u), e.Dot(v))));
            }

            foreach (var (p, q) in cuts)
            {
                double c = p.U * q.V - q.U * p.V;
                area += c / 2;
                su += (p.U + q.U) * c / 6;
                sv += (p.V + q.V) * c / 6;
                suu += (p.U * p.U + p.U * q.U + q.U * q.U) * c / 12;
                svv += (p.V * p.V + p.V * q.V + q.V * q.V) * c / 12;
                suv += (p.U * q.V + 2 * p.U * p.V + 2 * q.U * q.V + q.U * p.V) * c / 24;
            }

            double sign = Math.Sign(area);
            (area, su, sv, suu, svv, suv) = (area * sign, su * sign, sv * sign, suu * sign, svv * sign, suv * sign);
            if (!(area > 1e-12) || !(Math.Abs(vol) > 0)) return null;
            double cu = su / area, cv = sv / area;
            var s = new SolidSection
            {
                Normal = axis, U = u, V = v, Area = area, Centre = foot + u * cu + v * cv,
                Iuu = svv - area * cv * cv, Ivv = suu - area * cu * cu, Iuv = suv - area * cu * cv,
                Around = cuts.Sum(x => Math.Sqrt((x.Q.U - x.P.U) * (x.Q.U - x.P.U) + (x.Q.V - x.P.V) * (x.Q.V - x.P.V))),
                Outline = cuts.Select(x => (x.P.U - cu, x.P.V - cv)).Distinct().ToArray(),
                Edges = cuts.Select(x => ((x.P.U - cu, x.P.V - cv), (x.Q.U - cu, x.Q.V - cv))).ToArray()
            };

            // ∫|v| and ∫|u| from the centroid: each edge's strip to the axis, cut where it crosses it
            double Plastic(Func<(double U, double V), double> up, Func<(double U, double V), double> along)
            {
                double sum = 0;
                foreach (var (p0, q0) in cuts)
                {
                    double y0 = up((p0.U - cu, p0.V - cv)), y1 = up((q0.U - cu, q0.V - cv)), x0 = along((p0.U - cu, p0.V - cv)), x1 = along((q0.U - cu, q0.V - cv));
                    void Strip(double ya, double yb, double xa, double xb) => sum += (xb - xa) * Math.Sign(ya + yb) * (ya * ya + ya * yb + yb * yb) / 6;   // ∫ y²/2 dx, signed by its side
                    if (y0 * y1 < 0)
                    {
                        double f = y0 / (y0 - y1), xm = x0 + (x1 - x0) * f;
                        Strip(y0, 0, x0, xm);
                        Strip(0, y1, xm, x1);
                    }
                    else Strip(y0, y1, x0, x1);
                }

                return Math.Abs(sum);
            }

            s.Zu = Plastic(p => p.V, p => p.U);
            s.Zv = Plastic(p => p.U, p => p.V);
            double principal = 0.5 * Math.Atan2(2 * s.Iuv, s.Iuu - s.Ivv);
            double About(double turn) => Plastic(p => p.V * Math.Cos(turn) - p.U * Math.Sin(turn), p => p.U * Math.Cos(turn) + p.V * Math.Sin(turn));
            s.Flow = () => Enumerable.Range(0, 48).Select(i =>
            {
                // the moment along the line is ∫|distance to it|dA, and across it how that changes as the line turns
                double turn = -principal + i * Math.PI / 24, along = About(turn), across = (About(turn + 1e-4) - About(turn - 1e-4)) / 2e-4;
                return (along * Math.Cos(turn) - across * Math.Sin(turn), along * Math.Sin(turn) + across * Math.Cos(turn));
            }).ToArray();
            // Saint-Venant's: A⁴/(4π²·I_p) for a compact section, exact for an ellipse, 1 % for a square
            double polar = s.Iuu + s.Ivv;
            s.Twist = area * area * area * area / (4 * Math.PI * Math.PI * polar);
            double thin = 2 * Math.Min(s.Outline.Max(p => Math.Abs(p.U)), s.Outline.Max(p => Math.Abs(p.V)));
            s.TwistModulus = thin > 0 ? 2 * s.Twist / thin : 0;

            double beyond = Math.Abs(vol);
            double turn = Math.Sign(vol);
            s.Mass = beyond * density;
            var mid = first * (turn / beyond);
            s.MassCentre = foot + mid;
            double d = density * turn;
            var about = Mat3.Symmetric(d * (yy + zz), d * (xx + zz), d * (xx + yy), -d * xy, -d * xz, -d * yz);
            s.Inertia = about + (Mat3.Identity * mid.LengthSquared - Mat3.Outer(mid, mid)) * -s.Mass;
            return s;
        }

        /// <summary>
        /// The section that is nearest to parting under the loads on the body (points, forces and torques in its frame), its
        /// middle's acceleration, its spin and its spin's change, and the weight's pull (all in its frame).
        /// </summary>
        public (SolidSection Section, SolidSection.Load Load)? Worst(IReadOnlyList<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, Vec3 acceleration, Vec3 spin, Vec3 spinning, Vec3 gravity, in PartingStrength m) =>
            Worst(Sections, loads, acceleration, spin, spinning, gravity, m);

        /// <summary>The same, of these sections.</summary>
        internal (SolidSection Section, SolidSection.Load Load)? Worst(IEnumerable<SolidSection> among, IReadOnlyList<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, Vec3 acceleration, Vec3 spin, Vec3 spinning, Vec3 gravity, in PartingStrength m)
        {
            (SolidSection, SolidSection.Load)? worst = null;
            double most = 0;
            foreach (var s in among)
            {
                var (force, moment) = Through(s, loads, acceleration, spin, spinning, gravity);
                var load = s.Of(force, moment, m);
                if (load.Used <= most) continue;
                most = load.Used;
                worst = (s, load);
            }

            return worst;
        }

        /// <summary>The force and the moment about its centroid that the far side pulls the near side with at a section.</summary>
        public static (Vec3 Force, Vec3 Moment) Through(SolidSection s, IReadOnlyList<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, Vec3 acceleration, Vec3 spin, Vec3 spinning, Vec3 gravity)
        {
            double at = s.Centre.Dot(s.Normal);
            var force = Vec3.Zero;
            var moment = Vec3.Zero;
            foreach (var (point, f, torque) in loads)
            {
                if (point.Dot(s.Normal) < at) continue;
                force += f;
                moment += (point - s.Centre).Cross(f) + torque;
            }

            // less what the far side's own mass takes to move with the body
            var r = s.MassCentre;
            var moves = acceleration + spinning.Cross(r) + spin.Cross(spin.Cross(r)) - gravity;
            force -= moves * s.Mass;
            moment -= (r - s.Centre).Cross(moves * s.Mass) + s.Inertia * spinning + spin.Cross(s.Inertia * spin);
            return (force, moment);
        }

        /// <summary>Whether loads this large together could part any section at all: what nearly every step answers no to.</summary>
        public bool Could(double force, double torque, double strength) => force / LeastArea * 2.2 + (force * 2 * Reach + torque) / LeastModulus > strength;
    }
}
