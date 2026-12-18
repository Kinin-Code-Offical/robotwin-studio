using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [f-sikisma-filmi] A body closing on another through a liquid squeezes the liquid out of the gap between them, and the
    /// film's viscosity holds it back. Narrower than the liquid's particles, the gap holds none of them: the block sinking
    /// to the floor of a glass met no water under it in its last millimetres and struck the floor dry. Each wet patch gets
    /// its film from Reynolds' lubrication, at the patch's centre: a face on a face as a disc of the patch's area against
    /// the closing speed, F = (3π/2)·μ·R⁴·v / h³ (Stefan), and against its tilt, M = (π/8)·μ·R⁶·ω / h³; a curved body as a
    /// sphere, F = 6π·μ·R²·v / h. Each is an implicit damper solved with the contacts, so it holds however narrow the gap.
    /// It fades out as the gap widens to a particle, where the liquid's particles carry it; it pulls as the surfaces part,
    /// up to the ambient pressure over the film (it cavitates past that); below 10 µm the surfaces' roughness meets. Its
    /// work is the contact's heat. Spread over a patch's corners as point dampers, the stiff rows came out 8 % too strong
    /// in the solver's passes and held the tilt six times too hard.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [f-sikisma-filmi] The liquid between two bodies round a point, within a reach (m): its dynamic viscosity (Pa·s) and
        /// how thick a film it makes there before it is the liquid's own particles' business (m: their spacing in a liquid,
        /// a condensate's or dew's own thickness); null when the point is dry. Set by the world when it has liquids or
        /// condensate. The second body is null for the ground.
        /// </summary>
        public Func<Vec3, double, SceneBody, SceneBody?, (double Viscosity, double Spacing)?>? Wetting { get; set; }

        /// <summary>[f-sikisma-filmi] The film's least thickness (m): where the surfaces' roughness meets.</summary>
        public const double FilmFloor = 10e-6;

        /// <summary>[f-sikisma-filmi] The pressure a film can pull with before it cavitates (Pa).</summary>
        public double AmbientPressure { get; set; } = 101325;

        private struct SqueezeFilm
        {
            public int SA, SB;
            public Vec3 RA, RB, N, T1, T2, Wb;
            public double K, Gamma, Min, P, Vb;   // across the gap: its response, its damper, its pull's limit, its impulse, its closing before the forces
            public double Kt1, Kt2, GammaT, Pt1, Pt2;   // against the tilt
        }

        private SqueezeFilm[] _films = new SqueezeFilm[8];
        private int _filmCount;
        private Vec3[] _filmPoints = new Vec3[16];

        /// <summary>After the contacts are found: each wet patch's film, on its first contact.</summary>
        private void PrepareFilms(double h)
        {
            _filmCount = 0;
            if (Wetting == null) return;
            for (int t = 0; t < _contactCount;)
            {
                int n = 1;
                while (t + n < _contactCount && _contacts[t + n].SA == _contacts[t].SA && _contacts[t + n].SB == _contacts[t].SB) n++;
                Film(t, n, h);
                t += n;
            }
        }

        private void Film(int t, int n, double h)
        {
            if (_filmPoints.Length < n) _filmPoints = new Vec3[Math.Max(n, 2 * _filmPoints.Length)];
            ref var first = ref _contacts[t];
            var centre = Vec3.Zero;
            double gap = 0;
            bool tread = false;
            for (int k = 0; k < n; k++)
            {
                ref var c = ref _contacts[t + k];
                tread |= c.TreadCount > 0;
                _filmPoints[k] = _state[c.SA].X + c.RA;
                centre += _filmPoints[k];
                gap += Math.Max(c.Sep, FilmFloor);
            }

            centre /= n;
            gap /= n;
            var normal = first.N;
            double area = n >= 3 && !tread ? CapArea(first.A, normal) ?? CapArea(first.B, normal) ?? PatchArea(n, centre, normal) : 0;
            double roll = first.RollR;
            // wet where the liquid reaches one of its points: a lid on its pot's rim is dry however near the water below (asked
            // round the patch's middle as far as the patch reached, it was wet 65 mm over the water and its film held it down)
            (double Viscosity, double Spacing)? wetting = null;
            var bodyA = Bodies[first.A];
            var bodyB = first.B >= 0 ? Bodies[first.B] : null;
            for (int k = 0; k < n && wetting == null; k++)
                if (Wetting(_filmPoints[k], 0, bodyA, bodyB) is { } at && at.Viscosity > 0) wetting = at;
            if (wetting is not { } wet) return;
            // [f-islak-surtunme] the liquid between them lubricates them: their friction is the wet one while it is there
            for (int k = 0; k < n; k++) _contacts[t + k].Mu *= _contacts[t + k].Wet;
            if (first.MassN <= 0 || tread || !(area > 0) && !(roll > 0) || gap >= wet.Spacing) return;   // an edge, a corner, a tyre: no film to speak of
            double fade = 1 - gap / wet.Spacing, mu = wet.Viscosity * fade;
            double across, tilt = 0, wetted;
            if (area > 0)
            {
                double r2 = area / Math.PI, g3 = gap * gap * gap;
                across = 1.5 * Math.PI * mu * r2 * r2 / g3;
                tilt = Math.PI / 8 * mu * r2 * r2 * r2 / g3;
                wetted = area;
            }
            else
            {
                across = 6 * Math.PI * mu * roll * roll / gap;
                wetted = 2 * Math.PI * roll * gap;   // where the film is under twice its least thickness
            }

            if (!(across > 0)) return;
            if (_filmCount == _films.Length) Array.Resize(ref _films, 2 * _films.Length);
            ref var f = ref _films[_filmCount];
            f = default;
            f.SA = first.SA;
            f.SB = first.SB;
            f.N = normal;
            f.T1 = first.T1;
            f.T2 = first.T2;
            ref var sa = ref _state[f.SA];
            f.RA = centre - sa.X;
            var rn = f.RA.Cross(normal);
            f.K = sa.InvMass + rn.Dot(sa.InvI * rn);
            var invI = sa.InvI;
            var vb = sa.V0 + sa.W0.Cross(f.RA);
            f.Wb = sa.W0;
            if (f.SB >= 0)
            {
                ref var sb = ref _state[f.SB];
                f.RB = centre - sb.X;
                var rnb = f.RB.Cross(normal);
                f.K += sb.InvMass + rnb.Dot(sb.InvI * rnb);
                invI = invI + sb.InvI;
                vb -= sb.V0 + sb.W0.Cross(f.RB);
                f.Wb -= sb.W0;
            }

            if (!(f.K > 0)) return;
            f.Vb = vb.Dot(normal);
            f.Gamma = 1 / (across * h);
            f.Min = -AmbientPressure * wetted * h;
            if (tilt > 0)
            {
                f.Kt1 = f.T1.Dot(invI * f.T1);
                f.Kt2 = f.T2.Dot(invI * f.T2);
                f.GammaT = 1 / (tilt * h);
            }

            first.Film = ++_filmCount;
        }

        /// <summary>
        /// A cylinder's cap flat on the other surface: its whole circle (its contacts sample it at six points of its rim, a
        /// hexagon of 0.83 of it, and the film goes with the area squared). Null for anything else.
        /// </summary>
        private double? CapArea(int body, Vec3 normal)
        {
            if (body < 0 || body >= Bodies.Count || _shapes[body] is not { Kind: ShapeKind.Cylinder } shape) return null;
            var axis = Bodies[body].Orientation.Rotate(Vec3.UnitZ);
            return Math.Abs(axis.Dot(normal)) > 0.99 ? Math.PI * shape.Radius * shape.Radius : null;
        }

        /// <summary>The area of a patch's points across its normal: the polygon round them (they are a face's corners).</summary>
        private double PatchArea(int n, Vec3 centre, Vec3 normal)
        {
            n = Math.Min(n, 64);
            var u = normal.AnyPerpendicular().Normalized();
            var v = normal.Cross(u);
            Span<double> angle = stackalloc double[n];
            Span<int> order = stackalloc int[n];
            for (int k = 0; k < n; k++)
            {
                var d = _filmPoints[k] - centre;
                angle[k] = Math.Atan2(d.Dot(v), d.Dot(u));
                order[k] = k;
            }

            for (int a = 1; a < n; a++)
            for (int b = a; b > 0 && angle[order[b]] < angle[order[b - 1]]; b--)
                (order[b], order[b - 1]) = (order[b - 1], order[b]);
            double sum = 0;
            for (int k = 0; k < n; k++)
            {
                var p = _filmPoints[order[k]] - centre;
                var q = _filmPoints[order[(k + 1) % n]] - centre;
                sum += p.Dot(u) * q.Dot(v) - q.Dot(u) * p.Dot(v);
            }

            return Math.Abs(sum) / 2;
        }

        private Vec3 FilmSpeed(in SqueezeFilm f)
        {
            ref var sa = ref _state[f.SA];
            var v = sa.V + sa.W.Cross(f.RA);
            if (f.SB >= 0)
            {
                ref var sb = ref _state[f.SB];
                v -= sb.V + sb.W.Cross(f.RB);
            }

            return v;
        }

        private Vec3 FilmTurn(in SqueezeFilm f) => _state[f.SA].W - (f.SB >= 0 ? _state[f.SB].W : Vec3.Zero);

        /// <summary>A wet patch's film: implicit dampers on its closing (or parting) speed, its pull held to the cavitation limit, and on its tilt.</summary>
        private void SolveFilm(ref SqueezeFilm f)
        {
            double vn = FilmSpeed(f).Dot(f.N);
            double lambda = -(vn + f.Gamma * f.P) / (f.K + f.Gamma);
            double p = Math.Max(f.P + lambda, f.Min);
            lambda = p - f.P;
            f.P = p;
            if (lambda != 0) ApplyImpulse(f.SA, f.SB, f.RA, f.RB, f.N * lambda);
            if (!(f.GammaT > 0)) return;
            var w = FilmTurn(f);
            double l1 = -(w.Dot(f.T1) + f.GammaT * f.Pt1) / (f.Kt1 + f.GammaT);
            double l2 = -(w.Dot(f.T2) + f.GammaT * f.Pt2) / (f.Kt2 + f.GammaT);
            f.Pt1 += l1;
            f.Pt2 += l2;
            if (l1 != 0 || l2 != 0) ApplyAngular(f.SA, f.SB, f.T1 * l1 + f.T2 * l2);
        }

        /// <summary>A film's push in the bodies' contact loads (what an accelerometer and the reports read).</summary>
        private void FilmLoad(in Contact c, in SqueezeFilm f)
        {
            var p = f.N * f.P;
            var couple = f.T1 * f.Pt1 + f.T2 * f.Pt2;
            var at = _state[f.SA].X + f.RA;
            Bodies[c.A].StepContactImpulse += p;
            Bodies[c.A].StepContactAngular += (at - Bodies[c.A].Position).Cross(p) + couple;
            GroundLoad(c.A, c.B, p, at, couple);   // [tutulan-takim]
            if (c.B < 0) return;
            Bodies[c.B].StepContactImpulse -= p;
            Bodies[c.B].StepContactAngular -= (at - Bodies[c.B].Position).Cross(p) + couple;
        }

        /// <summary>The heat a film made in the substep: its impulses' work over the mean of the motion before the forces and at the end.</summary>
        private double FilmHeat(in SqueezeFilm f)
        {
            double v1 = FilmSpeed(f).Dot(f.N);
            var w1 = FilmTurn(f);
            var wm = (w1 + f.Wb) * 0.5;
            return -(f.P * (f.Vb + v1) / 2 + f.Pt1 * wm.Dot(f.T1) + f.Pt2 * wm.Dot(f.T2));
        }
    }
}
