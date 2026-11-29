using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Aero
{
    /// <summary>
    /// Air state seen by an aerodynamic model, in the model's own frame (the frame of the object it is
    /// attached to: x forward, y left, z up for aircraft parts; z along the axis for rockets).
    /// </summary>
    public readonly struct AeroState
    {
        public AeroState(Vec3 velocity, Vec3 rates, double density, double speedOfSound, double viscosity)
        {
            Velocity = velocity;
            Rates = rates;
            Density = density;
            SpeedOfSound = speedOfSound;
            Viscosity = viscosity;
        }

        /// <summary>Velocity of the frame origin relative to the surrounding air (m/s, model frame).</summary>
        public Vec3 Velocity { get; }

        /// <summary>Angular velocity of the frame (rad/s, model frame).</summary>
        public Vec3 Rates { get; }

        public double Density { get; }
        public double SpeedOfSound { get; }

        /// <summary>Dynamic viscosity (Pa·s).</summary>
        public double Viscosity { get; }

        /// <summary>Velocity of a point of the frame relative to the air.</summary>
        public Vec3 PointVelocity(Vec3 r) => Velocity + Rates.Cross(r);
    }

    /// <summary>Aerodynamic loads in the model frame, about the frame origin.</summary>
    public struct AeroLoads
    {
        public Vec3 Force;
        public Vec3 Moment;

        /// <summary>Angle of attack / sideslip of the reference flow (rad), airspeed (m/s), dynamic pressure (Pa), Mach number.</summary>
        public double Alpha, Beta, Airspeed, DynamicPressure, Mach;

        /// <summary>Overall lift coefficient referred to the model's reference area, and the fraction of the span that is stalled.</summary>
        public double LiftCoefficient, StalledFraction;

        public static AeroLoads operator +(AeroLoads a, AeroLoads b) => new AeroLoads { Force = a.Force + b.Force, Moment = a.Moment + b.Moment };
    }

    /// <summary>
    /// [aero] A real-time aerodynamic force model. The world integration evaluates every model once per
    /// physics step and applies the result to the owning body. The offline analysis mode can replace any
    /// model with one built from CFD results (e.g. <see cref="CoefficientTableModel"/>) without touching
    /// the rest of the simulation. Implementations must be deterministic and allocation-free per call.
    /// </summary>
    public interface IAeroForceModel
    {
        string Name { get; }

        AeroLoads Evaluate(in AeroState state);
    }

    /// <summary>
    /// [aero] Whole-body aerodynamics from coefficient tables in body axes: C_X, C_Y, C_Z (forces) and
    /// C_l, C_m, C_n (moments) as functions of angle of attack α and sideslip β (degrees), optionally
    /// per Mach number, plus rate-damping derivatives. Force = q·S·C, moment = q·S·L·C. This is the
    /// interchange format for the offline CFD/wind-tunnel analysis: tabulate there, fly here.
    /// </summary>
    public sealed class CoefficientTableModel : IAeroForceModel
    {
        private readonly double[] _alpha;
        private readonly double[] _beta;
        private readonly double[,,] _c;   // [6, alpha, beta]

        /// <param name="alphaDeg">Ascending α breakpoints (deg).</param>
        /// <param name="betaDeg">Ascending β breakpoints (deg).</param>
        /// <param name="coefficients">[6, α, β]: C_X, C_Y, C_Z, C_l, C_m, C_n.</param>
        public CoefficientTableModel(string name, double referenceArea, double referenceLength, double[] alphaDeg, double[] betaDeg, double[,,] coefficients)
        {
            if (coefficients.GetLength(0) != 6 || coefficients.GetLength(1) != alphaDeg.Length || coefficients.GetLength(2) != betaDeg.Length)
                throw new ArgumentException("Katsayı tablosunun boyutu α/β kırılma noktalarıyla uyuşmuyor.", nameof(coefficients));
            Name = name;
            ReferenceArea = referenceArea;
            ReferenceLength = referenceLength;
            _alpha = alphaDeg;
            _beta = betaDeg;
            _c = coefficients;
        }

        public string Name { get; }
        public double ReferenceArea { get; }
        public double ReferenceLength { get; }

        /// <summary>Rate damping C_lp, C_mq, C_nr (per non-dimensional rate p·L/2V …).</summary>
        public Vec3 RateDamping { get; set; } = new Vec3(-0.4, -10, -0.15);

        public AeroLoads Evaluate(in AeroState s)
        {
            var v = -s.Velocity;   // air relative to the body
            double speed = v.Length;
            var loads = new AeroLoads { Airspeed = speed };
            if (speed < 1e-3) return loads;
            double alpha = Math.Atan2(-s.Velocity.Z, s.Velocity.X);
            double beta = Math.Asin(Math.Max(-1, Math.Min(1, s.Velocity.Y / speed)));
            double q = 0.5 * s.Density * speed * speed;
            double ad = alpha * 180 / Math.PI, bd = beta * 180 / Math.PI;
            Span<double> c = stackalloc double[6];
            for (int k = 0; k < 6; k++) c[k] = Interp(k, ad, bd);
            double l2v = ReferenceLength / (2 * speed);
            var p = s.Rates;
            double sq = q * ReferenceArea;
            loads.Force = new Vec3(c[0], c[1], c[2]) * sq;
            loads.Moment = new Vec3(c[3] + RateDamping.X * p.X * l2v, c[4] + RateDamping.Y * p.Y * l2v, c[5] + RateDamping.Z * p.Z * l2v) * (sq * ReferenceLength);
            loads.Alpha = alpha;
            loads.Beta = beta;
            loads.DynamicPressure = q;
            loads.Mach = speed / Math.Max(1, s.SpeedOfSound);
            loads.LiftCoefficient = -c[2] * Math.Cos(alpha) + c[0] * Math.Sin(alpha);
            return loads;
        }

        private double Interp(int k, double a, double b)
        {
            var (ia, ta) = Bracket(_alpha, a);
            var (ib, tb) = Bracket(_beta, b);
            int ia1 = Math.Min(ia + 1, _alpha.Length - 1), ib1 = Math.Min(ib + 1, _beta.Length - 1);
            double c00 = _c[k, ia, ib], c10 = _c[k, ia1, ib], c01 = _c[k, ia, ib1], c11 = _c[k, ia1, ib1];
            return (c00 * (1 - ta) + c10 * ta) * (1 - tb) + (c01 * (1 - ta) + c11 * ta) * tb;
        }

        private static (int, double) Bracket(double[] x, double v)
        {
            if (x.Length == 1 || v <= x[0]) return (0, 0);
            if (v >= x[x.Length - 1]) return (x.Length - 1, 0);
            int i = 0;
            while (i < x.Length - 2 && x[i + 1] < v) i++;
            return (i, (v - x[i]) / (x[i + 1] - x[i]));
        }
    }

    /// <summary>A trailing-edge control surface on part of a <see cref="LiftingSurface"/>.</summary>
    public sealed class ControlSurface
    {
        public string Name { get; set; } = "Kanatçık";

        /// <summary>Spanwise extent in the surface's span coordinate η (−1 … +1 for symmetric surfaces, 0 … 1 otherwise).</summary>
        public double EtaStart { get; set; }

        public double EtaEnd { get; set; } = 1;

        /// <summary>Flap chord / local chord.</summary>
        public double ChordRatio { get; set; } = 0.25;

        /// <summary>Deflection (rad): + moves the trailing edge so that the surface's lift (along its normal) increases.</summary>
        public double Deflection { get; set; }

        /// <summary>Mechanical travel limit (rad).</summary>
        public double MaxDeflection { get; set; } = 30 * Math.PI / 180;

        /// <summary>Aerodynamic hinge moment of the last evaluation (N·m, + = pushes towards + deflection).</summary>
        public double HingeMoment { get; internal set; }

        internal bool Covers(double eta) => eta >= Math.Min(EtaStart, EtaEnd) && eta <= Math.Max(EtaStart, EtaEnd);
    }

    /// <summary>
    /// [aero] A lifting surface (wing, horizontal/vertical tail, canard, fin) by strip theory with a
    /// lifting-line induced-angle correction:
    /// <list type="bullet">
    /// <item>The span is cut into strips; each sees the local air velocity V + ω×r (so roll/pitch/yaw
    /// damping and asymmetric stall come out of the geometry), minus the spanwise component
    /// (simple sweep theory).</item>
    /// <item>Strip α_e = α − α_i. On a mirrored surface (wing, tailplane) α_i comes from a lifting line: a horseshoe
    /// vortex on each strip's quarter-chord line, its two legs trailing downstream, carrying Γ = ½·V·c·C_l; the
    /// downwash all of them induce at a strip's centre is its α_i (Prandtl, nonlinear in C_l as in Phillips and
    /// Snyder 2000), solved with the section polars by damped fixed-point iteration. The span loading, the tip loss,
    /// the induced drag (the section force tilted back by α_i) and which strips stall first follow the planform:
    /// a rectangular AR 6 wing gets e ≈ 0.95, a 0.5-tapered one ≈ 0.98, as Glauert's series solution gives. A single
    /// panel (a fin on a fuselage) and an aspect-ratio override keep α_i = C_l/(π·e·AR) per strip.</item>
    /// <item>Section coefficients from an <see cref="IAirfoilPolar"/> over ±180° (stall and post-stall).</item>
    /// <item>Control surfaces shift α by τ·η(δ)·δ (<see cref="FlapTheory"/>) and report their hinge moment;
    /// plain-flap profile drag increment ΔC_D = 0.0144·E·(|δ|−10°) per degree (Raymer, Eq. 12.61).</item>
    /// <item>Optional downwash from a wing ahead: ε = 2·C_L,w/(π·AR_w)·κ (far-field lifting-line value, κ ≈ 1).</item>
    /// </list>
    /// Geometry is given in the frame of the object the surface belongs to.
    /// </summary>
    public sealed class LiftingSurface : IAeroForceModel
    {
        private Strip[] _strips = Array.Empty<Strip>();
        private bool _dirty = true;
        private double _area, _ar;

        private struct Strip
        {
            public Vec3 R, C, N, S;
            public double Chord, Area, Eta;
            public int Control;
            public double AlphaI;
            public Vec3 P, Q;   // [lifting-line] the bound vortex, from P to Q (towards the −span side, so that Γ > 0 lifts)
        }

        // [lifting-line] α_i,i = Σ_j K[i,j]·C_l,j·V_j/V_i (null: the per-strip model); and per evaluation the strips' state
        private double[,]? _k, _jinv;   // and the inverse of the linear system's matrix I + a₀·K (a quasi-Newton step)
        private bool _warm;
        private double[] _alpha = Array.Empty<double>(), _speed = Array.Empty<double>(), _re = Array.Empty<double>(), _flap = Array.Empty<double>(),
            _delta = Array.Empty<double>(), _q = Array.Empty<double>(), _cl = Array.Empty<double>();
        private Vec3[] _fc = Array.Empty<Vec3>(), _fn = Array.Empty<Vec3>();

        public string Name { get; set; } = "Kanat";

        /// <summary>Quarter-chord point of the root (for symmetric surfaces the centre line).</summary>
        public Vec3 Root { get; set; }

        /// <summary>Forward chord direction (leading edge side).</summary>
        public Vec3 ChordAxis { get; set; } = Vec3.UnitX;

        /// <summary>Span direction (towards the η &gt; 0 tip). The surface normal is Chord × Span.</summary>
        public Vec3 SpanAxis { get; set; } = Vec3.UnitY;

        /// <summary>Tip-to-tip span for symmetric surfaces, root-to-tip otherwise (m).</summary>
        public double Span { get; set; } = 1.0;

        public double RootChord { get; set; } = 0.2;
        public double TipChord { get; set; } = 0.2;

        /// <summary>Quarter-chord sweep (rad, + = tips aft).</summary>
        public double Sweep { get; set; }

        /// <summary>Dihedral (rad, + = tips towards the normal).</summary>
        public double Dihedral { get; set; }

        /// <summary>Incidence relative to the chord axis (rad, + = leading edge towards the normal).</summary>
        public double Incidence { get; set; }

        /// <summary>Mirrored about the root (main wings, horizontal tails); false for a single panel (vertical fin).</summary>
        public bool Symmetric { get; set; } = true;

        /// <summary>Strips per half span.</summary>
        public int StripsPerSide { get; set; } = 4;

        /// <summary>Oswald span efficiency e.</summary>
        public double Oswald { get; set; } = 0.85;

        /// <summary>Aspect ratio override (0 = from the planform; a single panel on a fuselage uses 1.55·b²/S, the end-plate effect).</summary>
        public double AspectRatioOverride { get; set; }

        public IAirfoilPolar Airfoil { get; set; } = ParametricAirfoil.ClarkY;

        public List<ControlSurface> Controls { get; } = new List<ControlSurface>();

        /// <summary>Wing whose downwash this surface flies in (horizontal tails), and the downwash factor κ.</summary>
        public LiftingSurface? DownwashSource { get; set; }

        public double DownwashFactor { get; set; } = 1.0;

        /// <summary>Planform area (m²).</summary>
        public double Area
        {
            get
            {
                Build();
                return _area;
            }
        }

        public double AspectRatio
        {
            get
            {
                Build();
                return _ar;
            }
        }

        /// <summary>Lift coefficient of the last evaluation (referred to <see cref="Area"/>).</summary>
        public double LastLiftCoefficient { get; private set; }

        /// <summary>[lifting-line] Induced drag of the last evaluation (N): each strip's lift times the sine of its induced angle.</summary>
        public double LastInducedDrag { get; private set; }

        /// <summary>
        /// [flex-wing] Each strip's own frame on a flexible wing: for strip i at its (unbent) point, the air's velocity
        /// relative to it and its turn from the unbent surface, both in the surface's frame. Null: a rigid surface, every
        /// strip moving with it.
        /// </summary>
        public Func<int, Vec3, (Vec3 Velocity, Quat Turn)>? StripFrame { get; set; }

        /// <summary>[flex-wing] Each strip's force and pitching moment (surface frame) with its unbent point, for a flexible wing to put on its own piece.</summary>
        public Action<int, Vec3, Vec3, Vec3>? StripLoad { get; set; }

        /// <summary>How many strips the surface is cut into.</summary>
        public int StripCount
        {
            get
            {
                Build();
                return _strips.Length;
            }
        }

        /// <summary>Strip quarter-chord points, their last local lift coefficients, whether they stall and their areas (for drawing and inspection).</summary>
        public IEnumerable<(Vec3 Point, double Cl, bool Stalled, double Area)> StripStates()
        {
            Build();
            for (int i = 0; i < _strips.Length; i++) yield return (_strips[i].R, _lastCl.Length > i ? _lastCl[i] : 0, _lastStall.Length > i && _lastStall[i], _strips[i].Area);
        }

        private double[] _lastCl = Array.Empty<double>();
        private bool[] _lastStall = Array.Empty<bool>();

        /// <summary>Marks the geometry changed (call after editing properties once it has been evaluated).</summary>
        public void Invalidate() => _dirty = true;

        private void Build()
        {
            if (!_dirty) return;
            _dirty = false;
            var c0 = ChordAxis.Normalized();
            var s0 = (SpanAxis - c0 * SpanAxis.Dot(c0)).Normalized();
            var n0 = c0.Cross(s0);
            int per = Math.Max(1, StripsPerSide);
            var list = new List<Strip>();
            double half = Symmetric ? Span / 2 : Span;
            double cg = Math.Cos(Dihedral), sg = Math.Sin(Dihedral);
            double ci = Math.Cos(Incidence), si = Math.Sin(Incidence);
            foreach (int side in Symmetric ? new[] { -1, 1 } : new[] { 1 })
            {
                var s = s0 * (side * cg) + n0 * sg;            // outward span direction of this half
                var n = n0 * cg - s0 * (side * sg);            // its normal
                var c = c0 * ci + n * si;
                var nn = n * ci - c0 * si;
                for (int k = 0; k < per; k++)
                {
                    // [lifting-line] cosine spacing, the strips narrowing towards the tip where the loading falls fastest:
                    // with the control point at the middle angle the discrete lifting line matches Glauert's series
                    // solution within 0.3 % from four strips a side (evenly spaced ones overshoot e above 1)
                    double e0 = Math.Sin(Math.PI / 2 * k / per), e1 = Math.Sin(Math.PI / 2 * (k + 1) / per), em = Math.Sin(Math.PI / 2 * (k + 0.5) / per);
                    double y = em * half;
                    double chord = RootChord + (TipChord - RootChord) * em;
                    double meanChord = RootChord + (TipChord - RootChord) * (e0 + e1) / 2;
                    var r = Root + s * y - c0 * (y * Math.Tan(Sweep));
                    Vec3 Edge(double e) => Root + s * (e * half) - c0 * (e * half * Math.Tan(Sweep));
                    var inner = Edge(e0);
                    var outer = Edge(e1);
                    bool outward = (outer - inner).Dot(s0) > 0;   // the right half runs towards +span: its bound vortex runs back
                    var st = new Strip
                    {
                        R = r, C = c, N = nn, S = s, Chord = chord, Area = meanChord * (e1 - e0) * half, Eta = side * em, Control = -1,
                        P = outward ? outer : inner, Q = outward ? inner : outer
                    };
                    for (int j = 0; j < Controls.Count; j++)
                    {
                        if (Controls[j].Covers(st.Eta)) st.Control = j;
                    }

                    list.Add(st);
                }
            }

            _strips = list.ToArray();
            int count = _strips.Length;
            _lastCl = new double[count];
            _lastStall = new bool[count];
            _alpha = new double[count];
            _speed = new double[count];
            _re = new double[count];
            _flap = new double[count];
            _delta = new double[count];
            _q = new double[count];
            _cl = new double[count];
            _fc = new Vec3[count];
            _fn = new Vec3[count];
            _warm = false;
            _area = 0;
            foreach (var st in _strips) _area += st.Area;
            double b = Symmetric ? Span : Span;
            _ar = AspectRatioOverride > 0 ? AspectRatioOverride : Symmetric ? b * b / Math.Max(1e-9, _area) : 1.55 * b * b / Math.Max(1e-9, _area);
            if (Airfoil is ParametricAirfoil pa && Math.Abs(pa.AspectRatio - _ar) > 1e-6) Airfoil = pa.WithAspectRatio(_ar);
            _k = Symmetric && AspectRatioOverride <= 0 && count > 1 ? Influence(_strips, -c0) : null;
            _jinv = null;
            if (_k != null)
            {
                // The section's linear lift slope: in the linear range one step lands on the solution, beyond it the
                // steps still shrink (a plain damped fixed point grows on the narrow tip strips' short-wave modes).
                double a0 = (Airfoil.Evaluate(0.03, 0, 3e5).Cl - Airfoil.Evaluate(-0.03, 0, 3e5).Cl) / 0.06;
                var j = new double[count, count];
                for (int i = 0; i < count; i++)
                    for (int m = 0; m < count; m++) j[i, m] = (i == m ? 1 : 0) + Math.Max(0, a0) * _k[i, m];
                _jinv = Invert(j);
            }
        }

        /// <summary>Gauss–Jordan inverse with partial pivoting (small, well-conditioned matrices: I + a₀·K).</summary>
        private static double[,]? Invert(double[,] a)
        {
            int n = a.GetLength(0);
            var m = new double[n, 2 * n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) m[i, j] = a[i, j];
                m[i, n + i] = 1;
            }

            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                if (Math.Abs(m[p, c]) < 1e-12) return null;
                if (p != c)
                    for (int j = 0; j < 2 * n; j++) (m[p, j], m[c, j]) = (m[c, j], m[p, j]);
                double d = m[c, c];
                for (int j = 0; j < 2 * n; j++) m[c, j] /= d;
                for (int r = 0; r < n; r++)
                {
                    if (r == c || m[r, c] == 0) continue;
                    double f = m[r, c];
                    for (int j = 0; j < 2 * n; j++) m[r, j] -= f * m[c, j];
                }
            }

            var inv = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) inv[i, j] = m[i, n + j];
            return inv;
        }

        /// <summary>
        /// [lifting-line] K[i,j]: strip i's induced angle per unit C_l·V_j/V_i of strip j, from j's horseshoe vortex (its
        /// bound segment P→Q and the two legs trailing downstream along <paramref name="downstream"/>) of circulation
        /// ½·c_j, the downwash taken along strip i's normal at its centre. A strip's own bound segment passes through its
        /// centre and induces nothing there.
        /// </summary>
        private static double[,] Influence(Strip[] strips, Vec3 downstream)
        {
            int n = strips.Length;
            var k = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                var x = strips[i].R;
                for (int j = 0; j < n; j++)
                {
                    var v = Trailing(x, strips[j].Q, downstream) - Trailing(x, strips[j].P, downstream);
                    if (i != j) v += Segment(x, strips[j].P, strips[j].Q);
                    k[i, j] = -0.5 * strips[j].Chord * v.Dot(strips[i].N);
                }
            }

            return k;
        }

        /// <summary>Velocity at <paramref name="x"/> of a unit vortex line from <paramref name="a"/> to infinity along <paramref name="d"/> (Biot–Savart).</summary>
        private static Vec3 Trailing(Vec3 x, Vec3 a, Vec3 d)
        {
            var r = x - a;
            var cross = d.Cross(r);
            double h2 = cross.LengthSquared, len = r.Length;
            if (h2 < 1e-14 || len < 1e-9) return Vec3.Zero;
            return cross * ((1 + d.Dot(r) / len) / (4 * Math.PI * h2));
        }

        /// <summary>Velocity at <paramref name="x"/> of a unit vortex segment from <paramref name="a"/> to <paramref name="b"/>.</summary>
        private static Vec3 Segment(Vec3 x, Vec3 a, Vec3 b)
        {
            Vec3 r1 = x - a, r2 = x - b, r0 = b - a;
            var cross = r1.Cross(r2);
            double c2 = cross.LengthSquared, l1 = r1.Length, l2 = r2.Length;
            if (c2 < 1e-14 * Math.Max(1e-12, r0.LengthSquared) || l1 < 1e-9 || l2 < 1e-9) return Vec3.Zero;
            return cross * (r0.Dot(r1 / l1 - r2 / l2) / (4 * Math.PI * c2));
        }

        public AeroLoads Evaluate(in AeroState state)
        {
            Build();
            var loads = new AeroLoads();
            foreach (var cs in Controls) cs.HingeMoment = 0;
            double k = 1.0 / (Math.PI * Math.Max(0.3, Oswald) * Math.Max(0.5, _ar));
            double eps = DownwashSource != null ? DownwashFactor * 2 * DownwashSource.LastLiftCoefficient / (Math.PI * Math.Max(0.5, DownwashSource.AspectRatio)) : 0;
            double stallAngle = Airfoil.StallAngle;
            double liftSum = 0, refQ = 0, stalledArea = 0;
            var vref = state.Velocity;
            double speedRef = vref.Length;
            int count = _strips.Length;
            // 1. Each strip's flow: its angle of attack, speed, Reynolds number and flap.
            for (int i = 0; i < count; i++)
            {
                ref var st = ref _strips[i];
                Vec3 sc0 = st.C, sn0 = st.N, ss0 = st.S, u;
                if (StripFrame != null)
                {
                    // [flex-wing] the strip as its piece carries it: bent and twisted, moving with the piece
                    var (vel, turn) = StripFrame(i, st.R);
                    sc0 = turn.Rotate(st.C);
                    sn0 = turn.Rotate(st.N);
                    ss0 = turn.Rotate(st.S);
                    u = -vel;
                }
                else
                {
                    u = -state.PointVelocity(st.R);                 // air velocity relative to the strip
                }

                u -= ss0 * u.Dot(ss0);                             // spanwise flow does not lift
                double uc = -u.Dot(sc0), un = u.Dot(sn0);
                double v2 = uc * uc + un * un;
                _fc[i] = sc0;
                _fn[i] = sn0;
                if (v2 < 1e-6)
                {
                    _speed[i] = 0;
                    _cl[i] = 0;
                    continue;
                }

                _speed[i] = Math.Sqrt(v2);
                _alpha[i] = Math.Atan2(un, uc) - eps;
                _q[i] = 0.5 * state.Density * v2;
                _re[i] = state.Density * _speed[i] * st.Chord / Math.Max(1e-7, state.Viscosity);
                ControlSurface? c = st.Control >= 0 ? Controls[st.Control] : null;
                _delta[i] = c == null ? 0 : Math.Max(-c.MaxDeflection, Math.Min(c.MaxDeflection, c.Deflection));
                _flap[i] = c == null ? 0 : FlapTheory.EquivalentAlpha(c.ChordRatio, _delta[i]);
            }

            // 2. Induced angles from the previous step's values: on a mirrored surface the strips' downwash on each other
            // (lifting line, quasi-Newton steps with I + a₀·K), on a single panel each strip's own (damped fixed point).
            int rounds = _warm ? 3 : 12;
            _warm = true;
            for (int it = 0; it < rounds; it++)
            {
                for (int i = 0; i < count; i++)
                    _cl[i] = _speed[i] > 0 ? Airfoil.Evaluate(_alpha[i] - _strips[i].AlphaI, _flap[i], _re[i]).Cl : 0;
                if (_k != null && _jinv != null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (_speed[i] <= 0)
                        {
                            _q[i] = 0;
                            continue;
                        }

                        double sum = 0;
                        for (int j = 0; j < count; j++) sum += _k[i, j] * _cl[j] * _speed[j];
                        _q[i] = Math.Max(-0.35, Math.Min(0.35, sum / _speed[i])) - _strips[i].AlphaI;   // the residual (q is refilled below)
                    }

                    for (int i = 0; i < count; i++)
                    {
                        if (_speed[i] <= 0) continue;
                        double step = 0;
                        for (int j = 0; j < count; j++) step += _jinv[i, j] * _q[j];
                        _strips[i].AlphaI = Math.Max(-0.35, Math.Min(0.35, _strips[i].AlphaI + 0.9 * step));
                    }

                    continue;
                }

                for (int i = 0; i < count; i++)
                {
                    if (_speed[i] <= 0) continue;
                    double target = Math.Max(-0.35, Math.Min(0.35, _cl[i] * k));
                    _strips[i].AlphaI += 0.7 * (target - _strips[i].AlphaI);
                }
            }

            for (int i = 0; i < count; i++) _q[i] = 0.5 * state.Density * _speed[i] * _speed[i];

            // 3. Forces.
            double induced = 0;
            for (int i = 0; i < count; i++)
            {
                if (_speed[i] <= 0)
                {
                    _lastCl[i] = 0;
                    _lastStall[i] = false;
                    continue;
                }

                ref var st = ref _strips[i];
                Vec3 sc0 = _fc[i], sn0 = _fn[i];
                double alpha = _alpha[i], ai = st.AlphaI, q = _q[i], delta = _delta[i], flap = _flap[i];
                ControlSurface? ctl = st.Control >= 0 ? Controls[st.Control] : null;
                var sc = Airfoil.Evaluate(alpha - ai, flap, _re[i]);
                double ae = alpha - ai;
                // Section forces in the strip's flow frame (rotated by the induced angle: induced drag).
                double cl = sc.Cl, cd = sc.Cd;
                if (ctl != null && Math.Abs(delta) > 10 * Math.PI / 180)
                    cd += 0.0144 * ctl.ChordRatio * (Math.Abs(delta) - 10 * Math.PI / 180) * 180 / Math.PI;
                double ca = Math.Cos(alpha + eps), sa = Math.Sin(alpha + eps);
                // Lift ⟂ local flow (incl. downwash), drag along it; the induced angle tilts the section force back.
                var drag = sc0 * -ca + sn0 * sa;         // unit vector along the air flow
                var lift = sc0 * sa + sn0 * ca;          // unit vector ⟂ flow, = normal at α = 0
                double cai = Math.Cos(ai + eps), sai = Math.Sin(ai + eps);
                // Downwash turns the effective flow down by α_i: the section lift tilts back towards the
                // drag direction (that tilt IS the induced drag D_i = L·sin α_i) and the drag turns with the flow.
                var liftEff = lift * cai + drag * sai;
                var dragEff = drag * cai - lift * sai;
                double qs = q * st.Area;
                var f = liftEff * (cl * qs) + dragEff * (cd * qs);
                var m = sc0.Cross(sn0) * (sc.Cm * qs * st.Chord);
                StripLoad?.Invoke(i, f, st.R, m);
                loads.Force += f;
                loads.Moment += st.R.Cross(f) + m;
                liftSum += cl * qs;
                refQ += qs;
                induced += cl * qs * sai;
                bool stalled = Math.Abs(ae + flap) > Math.Abs(stallAngle) + 0.02 && Math.Abs(cl) > 0;
                _lastCl[i] = cl;
                _lastStall[i] = stalled;
                if (stalled) stalledArea += st.Area;
                if (ctl != null)
                {
                    var (cha, chd) = FlapTheory.HingeCoefficients(ctl.ChordRatio);
                    double aLim = Math.Max(-0.3, Math.Min(0.3, ae));
                    double ch = cha * aLim + chd * delta;
                    double cf = ctl.ChordRatio * st.Chord;
                    ctl.HingeMoment += ch * q * (st.Area * ctl.ChordRatio) * cf;
                }
            }

            LastLiftCoefficient = refQ > 0 ? liftSum / refQ : 0;
            LastInducedDrag = induced;
            loads.LiftCoefficient = LastLiftCoefficient;
            loads.StalledFraction = _area > 0 ? stalledArea / _area : 0;
            loads.Airspeed = speedRef;
            loads.DynamicPressure = 0.5 * state.Density * speedRef * speedRef;
            loads.Mach = speedRef / Math.Max(1, state.SpeedOfSound);
            if (speedRef > 1e-6)
            {
                var c0 = ChordAxis.Normalized();
                var s0 = (SpanAxis - c0 * SpanAxis.Dot(c0)).Normalized();
                var n0 = c0.Cross(s0);
                var u = -vref;
                loads.Alpha = Math.Atan2(u.Dot(n0), -u.Dot(c0)) + Incidence;
                loads.Beta = Math.Asin(Math.Max(-1, Math.Min(1, u.Dot(s0) / speedRef)));
            }

            return loads;
        }
    }
}
