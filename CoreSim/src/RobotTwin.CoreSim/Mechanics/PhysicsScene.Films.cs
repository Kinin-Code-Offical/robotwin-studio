using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [f-sikisma-filmi] A liquid that wets a point between two bodies: its dynamic viscosity (Pa·s), how thick a film it makes there before it is the liquid's own particles' business (m: their
    /// spacing in a liquid, a condensate's or dew's own thickness) and its density (kg/m³; nought where what it weighs is left out).
    /// </summary>
    public readonly struct WetFilm
    {
        public WetFilm(double viscosity, double spacing, double density = 0, double whole = 0) => (Viscosity, Spacing, Density, Whole) = (viscosity, spacing, density, whole);

        public double Viscosity { get; }

        public double Spacing { get; }

        public double Density { get; }

        /// <summary>[ince-aralik] How narrow the gap is where none of the liquid's particles carries anything in it any more, and the film does it all (m).</summary>
        public double Whole { get; }

        public static implicit operator WetFilm((double Viscosity, double Spacing) film) => new WetFilm(film.Viscosity, film.Spacing);
    }

    /// <summary>
    /// [f-sikisma-filmi] A body closing on another through a liquid squeezes the liquid out of the gap between them, and the
    /// film's viscosity holds it back. Narrower than the liquid's particles, the gap holds none of them: the block sinking
    /// to the floor of a glass met no water under it in its last millimetres and struck the floor dry. Each wet patch gets
    /// its film from Reynolds' lubrication, at the patch's centre: a face on a face as a disc of the patch's area against
    /// the closing speed, F = (3π/2)·μ·R⁴·v / h³ (Stefan), and against its tilt, M = (π/8)·μ·R⁶·ω / h³; [film-kayma] as it
    /// slides, the film's shear, F = μ·A·v / h, and as it turns, M = (π/2)·μ·R⁴·ω / h; a curved body as a
    /// sphere, F = 6π·μ·R²·v / h (what shears round it is its liquid's own business). Each is an implicit damper solved with the contacts, so it holds however narrow the gap.
    /// It fades out as the gap widens to a particle, where the liquid's particles carry it; it pulls as the surfaces part,
    /// up to the ambient pressure over the film (it cavitates past that); below 10 µm the surfaces' roughness meets. Its
    /// work is the contact's heat. Spread over a patch's corners as point dampers, the stiff rows came out 8 % too strong
    /// in the solver's passes and held the tilt six times too hard.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [f-sikisma-filmi] The liquid between two bodies round a point, within a reach (m): null when the point is dry. Set by the world when it has liquids or
        /// condensate. The second body is null for the ground.
        /// </summary>
        public Func<Vec3, double, SceneBody, SceneBody?, WetFilm?>? Wetting { get; set; }

        /// <summary>[f-sikisma-filmi] The film's least thickness (m): where the surfaces' roughness meets.</summary>
        public const double FilmFloor = 10e-6;

        /// <summary>[f-sikisma-filmi] The pressure a film can pull with before it cavitates (Pa).</summary>
        public double AmbientPressure { get; set; } = 101325;

        private struct SqueezeFilm
        {
            public int SA, SB;
            public Vec3 RA, RB, N, T1, T2, Wb;
            public double K, Gamma, Min, P;   // across the gap: its response, its damper, its pull's limit, its impulse
            public double Carry;   // [film-atalet] how fast it would go on by what its liquid carries
            public double Parting;   // (N·s/m) what holds it back as it is thrown off again
            public Vec3 Vb;   // how it went there before the forces
            public double Kt1, Kt2, GammaT, Pt1, Pt2;   // against the tilt
            public double Ks1, Ks2, GammaS, Ps1, Ps2, Kn, GammaN, Pn;   // [film-kayma] its shear: against sliding, and against turning on the other
        }

        private SqueezeFilm[] _films = new SqueezeFilm[8];
        private int _filmCount;
        private Vec3[] _filmPoints = new Vec3[16];
        private double[] _filmGaps = new double[16];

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
            if (_filmPoints.Length < n) (_filmPoints, _filmGaps) = (new Vec3[2 * n], new double[2 * n]);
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
                _filmGaps[k] = Math.Max(c.Sep, FilmFloor);
                gap += _filmGaps[k];
            }

            centre /= n;
            gap /= n;
            var normal = first.N;
            double area = 0;
            if (n >= 3 && !tread)
            {
                area = Face(n, normal, ref centre, ref gap);
                if (!Cap(first.A, normal, ref area, ref centre)) Cap(first.B, normal, ref area, ref centre);
            }

            double roll = first.RollR;
            // wet where the liquid reaches one of its points: a lid on its pot's rim is dry however near the water below (asked
            // round the patch's middle as far as the patch reached, it was wet 65 mm over the water and its film held it down)
            WetFilm? wetting = null;
            var bodyA = Bodies[first.A];
            var bodyB = first.B >= 0 ? Bodies[first.B] : null;
            for (int k = 0; k < n && wetting == null; k++)
                if (Wetting(_filmPoints[k], 0, bodyA, bodyB) is { } at && at.Viscosity > 0) wetting = at;
            if (wetting is not { } wet) return;
            // [f-islak-surtunme] the liquid between them lubricates them: their friction is the wet one while it is there
            for (int k = 0; k < n; k++) _contacts[t + k].Mu *= _contacts[t + k].Wet;
            if (first.MassN <= 0 || tread || !(area > 0) && !(roll > 0) || gap >= wet.Spacing) return;   // an edge, a corner, a tyre: no film to speak of
            double fade = Math.Min(1, (wet.Spacing - gap) / (wet.Spacing - wet.Whole)), mu = wet.Viscosity * fade;
            double across, tilt = 0, wetted, shear = 0, r4 = 0;
            if (area > 0)
            {
                double r2 = area / Math.PI, g3 = gap * gap * gap;
                r4 = r2 * r2;
                across = 1.5 * Math.PI * mu * r4 / g3;
                tilt = Math.PI / 8 * mu * r2 * r2 * r2 / g3;
                wetted = area;
                shear = mu * area / gap;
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
            f.Vb = vb;
            f.Gamma = 1 / (across * h);
            f.Parting = across * h;
            if (area > 0) SqueezedOut(ref f, t, n, r4, mu, wet.Density * fade, gap, ref tilt, h);
            f.Min = -AmbientPressure * wetted * h;
            if (tilt > 0)
            {
                f.Kt1 = f.T1.Dot(invI * f.T1);
                f.Kt2 = f.T2.Dot(invI * f.T2);
                f.GammaT = 1 / (tilt * h);
                f.Ks1 = SlidingResponse(in f, f.T1);
                f.Ks2 = SlidingResponse(in f, f.T2);
                f.GammaS = 1 / (shear * h);
                f.Kn = normal.Dot(invI * normal);
                f.GammaN = f.GammaS / (area / (2 * Math.PI));   // (its area's polar moment, over it: R²/2)
            }

            first.Film = ++_filmCount;
        }

        /// <summary>
        /// A cylinder's cap flat on the other surface: its whole circle, round its axis (its contacts sample it at six points of its rim, a
        /// hexagon of 0.83 of it, and the film goes with the area squared). Not where it hangs over an edge or lies on something smaller: the points are that face's.
        /// </summary>
        private bool Cap(int body, Vec3 normal, ref double area, ref Vec3 centre)
        {
            if (body < 0 || body >= Bodies.Count || _shapes[body] is not { Kind: ShapeKind.Cylinder, Rings: null } shape) return false;
            double circle = Math.PI * shape.Radius * shape.Radius;
            var axis = Bodies[body].Orientation.Rotate(Vec3.UnitZ);
            if (!(Math.Abs(axis.Dot(normal)) > 0.99) || !(area > 0.8 * circle)) return false;
            var off = Bodies[body].Position - centre;
            area = circle;
            centre += off - axis * (off.Dot(normal) / axis.Dot(normal));   // (along the axis to the patch)
            return true;
        }

        /// <summary>
        /// The face a patch's points are the corners of: its area across the normal, its middle and how far apart the two are there. [film-kayma] Not the middle of
        /// the points: a disc a hundredth of a degree off level has its lowest point besides the six round its rim, and its film held it a seventh of its radius to that side.
        /// </summary>
        private double Face(int n, Vec3 normal, ref Vec3 centre, ref double gap)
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
            double sum = 0, apart = 0;
            var middle = Vec3.Zero;
            for (int k = 0; k < n; k++)
            {
                int i = order[k], j = order[(k + 1) % n];
                Vec3 p = _filmPoints[i] - centre, q = _filmPoints[j] - centre;
                double twice = p.Dot(u) * q.Dot(v) - q.Dot(u) * p.Dot(v);
                sum += twice;
                middle += (p + q) * (twice / 3);
                apart += (_filmGaps[i] + _filmGaps[j] - 2 * gap) * (twice / 3);
            }

            if (!(sum > 0)) return 0;
            centre += middle / sum;
            gap += apart / sum;
            return sum / 2;
        }

        /// <summary>
        /// [film-atalet] What a film between two faces takes up as they come at each other in this substep. The liquid has to get out of the way, faster the narrower the gap: with
        /// a parabola's flow it carries (3π/20)·ρ·R⁴ / h of mass with it and pushes with (15π/56)·ρ·R⁴·v² / h² (Kuzma 1968), the most of it lost where it leaves. In water that stops a
        /// falling thing long before viscosity does: a steel cube of 20 mm comes at the floor of its glass a tenth as fast as it fell. [film-kayma] And both are taken over the way it
        /// goes in the substep, not where it began: from 0.7 mm to where its corner touches in one substep, it met next to nothing of its film.
        /// </summary>
        private void SqueezedOut(ref SqueezeFilm f, int first, int n, double r4, double mu, double density, double gap, ref double tilt, double h)
        {
            double u = f.Vb.Dot(f.N), least = gap;
            for (int k = 0; k < n; k++) least = Math.Min(least, _filmGaps[k]);
            double touch = Math.Min(gap, gap - least + FilmFloor), response = f.K, c = 0, carried = 0;   // (the middle's gap when its lowest corner is down)

            // how fast it would end the substep with its film alone, met over the way there
            double Ends(double speed)
            {
                double to = Math.Max(touch, Math.Min(gap, gap + speed * h)), ends = 1 / (gap * to);
                carried = 0.15 * Math.PI * density * r4 * Math.Sqrt(ends);
                c = 0.75 * Math.PI * mu * r4 * (gap + to) * ends * ends * h + carried + 15 * Math.PI / 56 * density * r4 * ends * Math.Max(0, -u) * h;
                return u * (1 + carried * response) / (1 + c * response);
            }

            double end = Ends(0);
            if (u * h < -0.01 * gap)
            {
                double fast = u, slow = 0;
                for (int i = 0; i < 24; i++)
                {
                    end = 0.5 * (fast + slow);
                    if (Ends(end) < end) fast = end;
                    else slow = end;
                }

                double to = Math.Max(touch, gap + end * h);
                tilt *= gap * (gap + to) / (2 * to * to);
                f.Parting = 1.5 * Math.PI * mu * r4 / (to * to * to) * h;
                for (int k = 0; k < n; k++) _contacts[first + k].VnMet *= Math.Max(0, Math.Min(1, end / u));   // (it meets the other as fast as its film leaves it)
            }

            f.Gamma = 1 / c;
            f.Carry = carried * u / c;
        }

        /// <summary>[film-atalet] What was thrown back is held by its film in the same substep: it draws the liquid in after it, no harder than the air's pressure pushes it.</summary>
        private void FilmsHoldBack(int from, int to, int[]? index)
        {
            for (int t = from; t < to; t++)
            {
                ref var c = ref _contacts[index == null ? t : index[t]];
                if (c.Film == 0) continue;
                ref var f = ref _films[c.Film - 1];
                double parts = FilmSpeed(f).Dot(f.N);
                if (!(parts > 0)) continue;
                double lambda = Math.Min(0, Math.Max(-parts * f.Parting / (1 + f.K * f.Parting), f.Min - f.P));
                f.P += lambda;
                if (lambda != 0) ApplyImpulse(f.SA, f.SB, f.RA, f.RB, f.N * lambda);
            }
        }

        private double SlidingResponse(in SqueezeFilm f, Vec3 along)
        {
            ref var sa = ref _state[f.SA];
            var ra = f.RA.Cross(along);
            double k = sa.InvMass + ra.Dot(sa.InvI * ra);
            if (f.SB < 0) return k;
            ref var sb = ref _state[f.SB];
            var rb = f.RB.Cross(along);
            return k + sb.InvMass + rb.Dot(sb.InvI * rb);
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

        /// <summary>What a film has given the first of its two bodies in the substep, at its middle.</summary>
        private static Vec3 FilmPush(in SqueezeFilm f) => f.N * f.P + f.T1 * f.Ps1 + f.T2 * f.Ps2;

        /// <summary>And the moment it has given it besides: against its tilt and its turning.</summary>
        private static Vec3 FilmCouple(in SqueezeFilm f) => f.T1 * f.Pt1 + f.T2 * f.Pt2 + f.N * f.Pn;

        /// <summary>A wet patch's film: implicit dampers on its closing (or parting) speed, its pull held to the cavitation limit, on its tilt and on its sliding and turning.</summary>
        private void SolveFilm(ref SqueezeFilm f)
        {
            double vn = FilmSpeed(f).Dot(f.N);
            double lambda = -(vn - f.Carry + f.Gamma * f.P) / (f.K + f.Gamma);
            double p = Math.Max(f.P + lambda, f.Min);
            lambda = p - f.P;
            f.P = p;
            if (lambda != 0) ApplyImpulse(f.SA, f.SB, f.RA, f.RB, f.N * lambda);
            if (!(f.GammaT > 0)) return;
            var v = FilmSpeed(f);
            double s1 = -(v.Dot(f.T1) + f.GammaS * f.Ps1) / (f.Ks1 + f.GammaS);
            double s2 = -(v.Dot(f.T2) + f.GammaS * f.Ps2) / (f.Ks2 + f.GammaS);
            f.Ps1 += s1;
            f.Ps2 += s2;
            if (s1 != 0 || s2 != 0) ApplyImpulse(f.SA, f.SB, f.RA, f.RB, f.T1 * s1 + f.T2 * s2);
            var w = FilmTurn(f);
            double l1 = -(w.Dot(f.T1) + f.GammaT * f.Pt1) / (f.Kt1 + f.GammaT);
            double l2 = -(w.Dot(f.T2) + f.GammaT * f.Pt2) / (f.Kt2 + f.GammaT);
            double l3 = -(w.Dot(f.N) + f.GammaN * f.Pn) / (f.Kn + f.GammaN);
            f.Pt1 += l1;
            f.Pt2 += l2;
            f.Pn += l3;
            if (l1 != 0 || l2 != 0 || l3 != 0) ApplyAngular(f.SA, f.SB, f.T1 * l1 + f.T2 * l2 + f.N * l3);
        }

        /// <summary>A film's push in the bodies' contact loads (what an accelerometer and the reports read).</summary>
        private void FilmLoad(in Contact c, in SqueezeFilm f)
        {
            Vec3 p = FilmPush(in f), couple = FilmCouple(in f);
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
            Vec3 vm = (f.Vb + FilmSpeed(f)) * 0.5, wm = (f.Wb + FilmTurn(f)) * 0.5;
            return -(FilmPush(in f).Dot(vm) + FilmCouple(in f).Dot(wm));
        }
    }
}
