using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [liquid] A body of liquid as particles: position-based fluids (Macklin &amp; Müller 2013), i.e. incompressibility as
    /// a density constraint per particle solved like every other XPBD constraint of the scene (the cables' rope uses the
    /// same scheme). Each particle carries an equal share of the liquid's mass at the real density ρ0.
    /// <list type="bullet">
    /// <item>Density: cubic-spline SPH sum over neighbours within 2 spacings; the solver drives ρ/ρ0 − 1 to zero (pressure
    /// only pushes, the free surface is free).</item>
    /// <item>Walls: every solid and the ground contribute the density of the liquid a wall would hold back, as a function of
    /// the particle's distance to it (density maps, Koschier &amp; Bender 2017, for a locally flat wall). The wall therefore
    /// carries the hydrostatic pressure of the liquid, the particle never needs to touch it, and the push on the wall is the
    /// force on that body: a glass feels the weight of its water, a block in it feels buoyancy.</item>
    /// <item>No tunnelling: a particle may not cross a solid within a step, judged in the body's own frame (the glass may
    /// be turning), as for the cables.</item>
    /// <item>Viscosity: the real one, ν = μ/ρ, with the SPH Laplacian of Morris et al. (1997), solved implicitly so honey
    /// stays stable at the same step; the wall is a no-slip boundary moving with the body.</item>
    /// <item>Surface tension: the real σ as the continuum surface force σκn (Brackbill et al. 1992; Müller et al. 2003).</item>
    /// </list>
    /// Steps are subdivided so no particle moves more than 0.3 spacing per substep. Everything runs in parallel and is
    /// deterministic for a given particle order.
    /// </summary>
    public sealed partial class LiquidBody
    {
        private const int MaxNeighbours = 64;
        private const int Slots = 5;   // wall slots per particle: ground + the nearest faces (_faces of them in use)

        private readonly double _l, _h, _sigma, _s3;
        private readonly double[] _phi, _area;   // half-space kernel integrals, tabulated over [0, h]
        private const int Table = 128;

        private double[] _x = Array.Empty<double>(), _v = Array.Empty<double>(), _p = Array.Empty<double>();
        private int[] _id = Array.Empty<int>();   // each particle's lasting number (memory order changes, this does not)
        private double[] _rho = Array.Empty<double>(), _lam = Array.Empty<double>(), _q = Array.Empty<double>(), _vsrc = Array.Empty<double>();
        private double[] _nut = Array.Empty<double>();   // [liquid] each particle's eddy viscosity (m²/s): the flow finer than its spacing
        private double[] _nrm = Array.Empty<double>();   // [sivi-yuzey-modeli] each particle's surface normal, h·Σ m/ρ_j ∇W (Akinci)
        private int[] _nb = Array.Empty<int>(), _nbCount = Array.Empty<int>();
        private double[] _nbw = Array.Empty<double>();   // per neighbour pair: W'(r)/r · m/ρ0 at this iteration (0 = out of reach)
        private int[] _wb = Array.Empty<int>();   // body slot (index into _near), -2 = ground, -1 = none
        private double[] _wd = Array.Empty<double>(), _wn = Array.Empty<double>(), _wv = Array.Empty<double>();
        private double[] _wphi = Array.Empty<double>(), _wg = Array.Empty<double>();   // wall's kernel share Φ and ∇Φ (world)
        private bool[] _wfield = Array.Empty<bool>();   // Φ from the body's precomputed density map (else a flat face)
        private double[] _imp = Array.Empty<double>();   // positional push each slot gave its wall this substep (m)
        // [liquid] the part of this substep's wall push-outs that only freed a particle from an overlap (m): it moves the particle
        // but gives it no speed and its wall no push back (see Walls)
        private double[] _corr = Array.Empty<double>();
        private double[] _gstop = Array.Empty<double>();   // [enerji-momentum] what stopped each particle against the ground this substep (m)
        private int[] _cell = Array.Empty<int>(), _cellStart = Array.Empty<int>(), _sorted = Array.Empty<int>();
        private readonly List<SceneBody> _near = new List<SceneBody>(), _nearBefore = new List<SceneBody>();
        private Vec3[] _pushForce = Array.Empty<Vec3>(), _pushMoment = Array.Empty<Vec3>();
        private bool[] _pushTouched = Array.Empty<bool>();
        private int[] _pushWet = Array.Empty<int>();
        private readonly Dictionary<SceneBody, (Vec3 X, Quat Q, double Far)> _poses = new Dictionary<SceneBody, (Vec3, Quat, double)>();   // (Far: how far it was going to go, LiquidBody.Movers.cs)
        private (Vec3 X, Quat Q)[] _start = Array.Empty<(Vec3, Quat)>();
        // [sivi-duvar-yolu] where each near body stood at the last step's end, and where it stands at this substep's
        private (Vec3 X, Quat Q)[] _was = Array.Empty<(Vec3, Quat)>(), _now = Array.Empty<(Vec3, Quat)>(), _goal = Array.Empty<(Vec3, Quat)>();
        private int _substeps;

        public LiquidBody(string id, LiquidKind kind, double spacing)
        {
            Id = id;
            Kind = kind;
            Spacing = spacing;
            Radius = 0.5 * spacing;
            _l = spacing;
            _h = 2 * spacing;
            _sigma = 1 / (Math.PI * _l * _l * _l);
            _s3 = spacing * spacing * spacing;
            // Rest-lattice sum: a perfect cubic lattice at this spacing is exactly at the real density.
            double sum = 0;
            for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
            for (int k = -3; k <= 3; k++)
                sum += W(Math.Sqrt(i * i + j * j + k * k) * spacing);
            LatticeSum = sum;
            double even = 0;
            for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
            for (int k = -3; k <= 3; k++)
            {
                double r = Math.Sqrt(i * i + j * j + k * k) * spacing;
                if (r > 0) even -= Wd(r) * r / (3 * sum);
            }

            _evenAtRest = even;
            PullAtRest();
            Mass = kind.Density / sum;
            // A(z) = ∫∫ W over the plane at height z = 2π ∫_z^h W(r) r dr;  Φ(d) = ∫_d^h A(z) dz (the share of the
            // kernel beyond a flat wall at distance d).
            _area = new double[Table + 1];
            _phi = new double[Table + 1];
            const int sub = 64;
            for (int t = Table; t >= 0; t--)
            {
                double z = _h * t / Table, a = 0, dr = (_h - z) / sub;
                for (int q = 0; q < sub; q++)
                {
                    double r = z + (q + 0.5) * dr;
                    a += W(r) * r * dr;
                }

                _area[t] = 2 * Math.PI * a;
                _phi[t] = t == Table ? 0 : _phi[t + 1] + 0.5 * (_area[t] + _area[t + 1]) * (_h / Table);
                double z1 = _h * (t + 1) / Table;
                _visc[t] = t == Table ? 0 : _visc[t + 1] + 2 * Math.PI * 0.5 * (W(z) + W(z1)) * (_h / Table);
                _still[t] = t == Table ? 0 : _still[t + 1] + 2 * Math.PI * 0.5 * (z * W(z) + z1 * W(z1)) * (_h / Table);
                _across[t] = t == Table ? 0 : _across[t + 1] + 2 * Math.PI * 0.5 * (z * z * W(z) + z1 * z1 * W(z1)) * (_h / Table);
            }
        }

        private readonly double[] _visc = new double[Table + 1], _still = new double[Table + 1];

        // [sivi-yonsuz-basinc] a wall's share of the stress across it, 2π ∫_d^h z² W(z) dz, and a particle's own in the rest lattice
        private readonly double[] _across = new double[Table + 1];
        private readonly double _evenAtRest;
        private double[] _even = Array.Empty<double>();

        private double Sigma => Kind.SurfaceTension * SurfaceTensionFactor;

        /// <summary>The longest substep it may take: what it was given, or what its surface tension bears (<see cref="WaveStep"/>).</summary>
        private double LongestStep() => Math.Min(Math.Min(LongestAsked(), Bears * WaveStep()), PressedStep());

        /// <summary>
        /// [sivi-ince-adim] The time of a capillary wave on one particle, √(ρs³/2πσ) (s): the pulls are stepped explicitly, and past it they boil the liquid. Water:
        /// 4.2 ms at 2 mm, 1.5 at 1 mm, 0.52 at 0.5 mm.
        /// </summary>
        private double WaveStep()
        {
            if (_members == null) return Sigma > 0 ? Math.Sqrt(RestDensity * _s3 / (2 * Math.PI * Sigma)) : double.PositiveInfinity;
            double least = double.PositiveInfinity;
            foreach (var l in _members) least = Math.Min(least, l.WaveStep());
            return least;
        }

        /// <summary>The share of that wave a step may last: up to 0.6 of it still water goes at about 1 mm/s, at 0.7–0.9 at 10 to 40, and at twice it, it leaves its vessel. (1 ms in particles of 1.15 mm.)</summary>
        private const double Bears = 0.55;

        /// <summary>[sivi-yonsuz-basinc] How far round a particle its neighbours may lie to one side before its pushes are left as they are (a spray, an edge).</summary>
        private const double EvenReach = 0.6;

        private double WallAcross(double d)
        {
            double u = Math.Max(0, Math.Min(_h, d)) / _h * Table;
            int t = Math.Min(Table - 1, (int)u);
            return _across[t] + (_across[t + 1] - _across[t]) * (u - t);
        }

        /// <summary>
        /// [sivi-yonsuz-basinc] The pressure's pushes made as strong one way as another. A pair pushes along its own line, so what a particle's pushes
        /// pass is λ·S with S = Σ −W′/r·(m/ρ₀)·r⊗r, the arrangement of its neighbours, and an arrangement that has been sheared passes more one
        /// way than another: water between narrow walls, its particles in rows, held shear as a heap of grains does and stood still 25 to 60 %
        /// off its level. With each particle's pressure times the inverse of its S the stress is λ alone. A wall takes its share across it
        /// (its half of the kernel); along it there is nothing beyond to pass any, so the neighbours along the wall pass it all.
        /// What is kept is λ·(S⁻¹ − 1), to the second order in S − 1.
        /// </summary>
        private void Even(int i, double lam, double sxx, double syy, double szz, double sxy, double syz, double szx)
        {
            int e = 6 * i;
            if (lam == 0)
            {
                Array.Clear(_even, e, 6);
                return;
            }

            double wall = Mass / (_s3 * RestDensity);
            for (int s = 0; s < Slots; s++)
            {
                int ws = i * Slots + s;
                if (_wb[ws] == -1 && s > 0) break;
                if (_wb[ws] == -1 || _wphi[ws] <= 0 || Mirrors(ws)) continue;
                double nx = _wn[3 * ws], ny = _wn[3 * ws + 1], nz = _wn[3 * ws + 2], across = wall * WallAcross(_wd[ws]);
                sxx += across * nx * nx;
                syy += across * ny * ny;
                szz += across * nz * nz;
                sxy += across * nx * ny;
                syz += across * ny * nz;
                szx += across * nz * nx;
            }

            double k = 1 / _evenAtRest;
            double xx = k * sxx - 1, yy = k * syy - 1, zz = k * szz - 1, xy = k * sxy, yz = k * syz, zx = k * szx;
            double size = Math.Sqrt(xx * xx + yy * yy + zz * zz + 2 * (xy * xy + yz * yz + zx * zx)), second = size > EvenReach ? 0 : 1, keep = size > EvenReach ? lam * EvenReach / size : lam;
            _even[e] = keep * (-xx + second * (xx * xx + xy * xy + zx * zx));
            _even[e + 1] = keep * (-yy + second * (xy * xy + yy * yy + yz * yz));
            _even[e + 2] = keep * (-zz + second * (zx * zx + yz * yz + zz * zz));
            _even[e + 3] = keep * (-xy + second * (xx * xy + xy * yy + zx * yz));
            _even[e + 4] = keep * (-yz + second * (xy * zx + yy * yz + yz * zz));
            _even[e + 5] = keep * (-zx + second * (xx * zx + xy * yz + zx * zz));
        }

        /// <summary>∫ over the half-space beyond a wall at distance d of −W'(r)/r: the wall's share of the viscous Laplacian.</summary>
        private double WallViscous(double d)
        {
            double u = Math.Max(0, Math.Min(_h, d)) / _h * Table;
            int t = Math.Min(Table - 1, (int)u);
            return _visc[t] + (_visc[t + 1] - _visc[t]) * (u - t);
        }

        /// <summary>
        /// [agdali-cozum] The same for a wall the liquid sticks to: a flow that is as fast as the wall at it goes on past it the other way, so a point z behind it drags by 1 + z/d
        /// of the particle's speed over the wall's, (2π/d)·∫_d^h z W(z) dz (Morris et al. 1997). Taken to go with the wall, all that lay past it held the liquid as if it
        /// stood half a spacing farther off: honey eight particles across ran a quarter too fast. What lies nearer than half a spacing, against the contact, is still a particle
        /// thick: its middle is where it was.
        /// </summary>
        private double WallStill(double d)
        {
            d = Math.Max(0.5 * _l, d);
            double u = Math.Min(_h, d) / _h * Table;
            int t = Math.Min(Table - 1, (int)u);
            return (_still[t] + (_still[t + 1] - _still[t]) * (u - t)) / d;
        }

        public string Id { get; }
        public LiquidKind Kind { get; }

        /// <summary>Particle spacing at rest (m).</summary>
        public double Spacing { get; }

        /// <summary>Contact radius of a particle against solids (half the spacing).</summary>
        public double Radius { get; }

        /// <summary>Mass of one particle (kg).</summary>
        public double Mass { get; private set; }

        /// <summary>
        /// Shares a total mass (kg) equally over the particles: a lattice counts the cells of a round volume only to within
        /// a few per cent, the liquid's mass is exact. The solver then spaces the particles to the real density.
        /// </summary>
        public void SetTotalMass(double kg)
        {
            if (Count > 0 && kg > 0) Mass = kg / Count;
        }

        public double LatticeSum { get; }
        public int Count { get; private set; }

        /// <summary>Solver iterations per substep (more = stiffer, less compression); the minimum when a tolerance is set, and up to twice as many while a blow has it pressed together.</summary>
        public int Iterations { get; set; } = 4;

        /// <summary>
        /// When above 0, the pressure solve is iterated until no particle is compressed by more than this (0.002 = 0.2 %),
        /// up to <see cref="MaxIterations"/>: incompressible to a stated accuracy rather than to a fixed effort (renders).
        /// </summary>
        public double CompressionTolerance { get; set; }

        public int MaxIterations { get; set; } = 40;

        /// <summary>
        /// (of the density at rest) How much too dense a particle may be after the rounds, and by how many times as many rounds that is seen to. [carpma-tur] Four rounds are
        /// enough for a liquid that flows; what lands on it presses it in a millisecond, and the water under a cup set down in it stayed 15 to 23 % too dense for up to 30 ms.
        /// </summary>
        private const double WellApart = 0.02;

        private const int MoreRounds = 2;

        /// <summary>Pressure iterations the last substep used.</summary>
        public int LastIterations { get; private set; }

        /// <summary>
        /// Air drag on spray, drops and thin streams (particles with few neighbours, i.e. exposed to the air): a sphere of the
        /// particle's volume, Schiller–Naumann drag, the world's air density and wind. The bulk is shielded by itself.
        /// </summary>
        public bool AirDrag { get; set; } = true;

        /// <summary>Bodies the liquid passes through (propeller discs: the disc is not a solid).</summary>
        public HashSet<SceneBody>? Ignore { get; set; }

        /// <summary>Largest compression ρ/ρ0 − 1 after the last substep.</summary>
        public double MaxCompression { get; private set; }

        /// <summary>Mean density of the particles with a full neighbourhood after the last substep (kg/m³).</summary>
        public double MeanInteriorDensity { get; private set; }

        public double TotalMass => _members == null ? Count * Mass + _owed : MassOfAll();

        /// <summary>
        /// [enerji-momentum] What the liquid holds now: Σ m·v (N·s). Asleep, what it fell asleep with: its walls pulled it in its last step
        /// and have not pushed it back yet, which they do in its first step awake.
        /// </summary>
        public Vec3 Momentum()
        {
            return _members != null ? MomentumOfAll() : ParticlesMomentum() + _owedMoves;
        }

        private Vec3 ParticlesMomentum()
        {
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < Count; i++)
            {
                x += _v[3 * i];
                y += _v[3 * i + 1];
                z += _v[3 * i + 2];
            }

            return new Vec3(x, y, z) * Mass;
        }

        /// <summary>
        /// [enerji-momentum] The liquid's own momentum books since <see cref="ResetBooks"/>: each impulse it took (N·s) and
        /// the mass that came and went (kg). Its pressure and viscosity push particle on particle, equal and opposite, and
        /// are not in them (but for the other liquids' it touches): what the books do not explain is the solver's own error.
        /// </summary>
        public sealed class Books
        {
            /// <summary>Gravity on its particles.</summary>
            public Vec3 Gravity;
            /// <summary>The walls of moving bodies (equal and opposite to its push on them), of fixed ones, the ground.</summary>
            public Vec3 Moving, Fixed, Ground;
            /// <summary>The air's drag on its spray, pushes from outside (a propeller's disc), the momentum of the particles that came minus that of those that went.</summary>
            public Vec3 Air, Pushed, Carried;
            /// <summary>Mass come in (sources, pumps' outlets), taken (pumps' inlets), boiled away, fallen off the world (kg).</summary>
            public double Added, Taken, Evaporated, Fallen;

            /// <summary>[e-toprak] Mass soaked into the ground (loose soil drinking it, by Darcy) (kg).</summary>
            public double Soaked;

            /// <summary>[sivi-karismaz] The other liquids it is solved with: what they push and drag it with. Over all of them it adds up to nothing.</summary>
            public Vec3 Others;

            /// <summary>All of its impulses.</summary>
            public Vec3 Impulses => Gravity + Moving + Fixed + Ground + Air + Pushed + Carried + Others;
        }

        /// <summary>[enerji-momentum] The books since they were last opened.</summary>
        public Books Book { get; private set; } = new Books();

        /// <summary>[enerji-momentum] Opens new books.</summary>
        public void ResetBooks() => Book = new Books();

        private string _dropReason = "";

        /// <summary>Volume at rest density (m³): at its temperature's (see <see cref="DensityFactor"/>).</summary>
        public double Volume => TotalMass / RestDensity;

        /// <summary>
        /// [shared] The liquid's rest density now over its kind's at 20 °C: its temperature's (<see cref="LiquidKind.DensityAt"/>).
        /// The particles keep their mass, so a warm liquid takes more room: water stands 2.7 % taller at 80 °C than at 20 °C.
        /// </summary>
        public double DensityFactor
        {
            get => _densityFactor;
            set
            {
                if (value > 0 && !double.IsInfinity(value)) _densityFactor = value;
            }
        }

        private double _densityFactor = 1, _restDensityFactor = 1;

        /// <summary>[shared] The density its particles are held to now (kg/m³).</summary>
        public double RestDensity => Kind.Density * _densityFactor;

        /// <summary>Substeps the last <see cref="Step"/> used.</summary>
        public int LastSubsteps { get; private set; }

        /// <summary>The liquid stood still and did not need stepping (bodies around it at rest too).</summary>
        public bool Asleep { get; private set; }

        /// <summary>Fastest particle at the start of the last <see cref="Step"/> (m/s).</summary>
        public double LastMaxSpeed { get; private set; }

        /// <summary>[diagnostics] Called at each window of <see cref="Settle"/>: steps so far, the most any particle moved in the window and the mean (m).</summary>
        public static Action<int, double, double>? SettleTrace { get; set; }

        /// <summary>How long the last <see cref="Settle"/> ran the liquid before it lay still (seconds of its own time).</summary>
        public double LastSettleSeconds { get; private set; }

        /// <summary>Fastest motion of a body around the liquid at the last <see cref="Step"/> (m/s).</summary>
        public double LastBodyMotion { get; private set; }

        private readonly Dictionary<SceneBody, Vec3> _forces = new Dictionary<SceneBody, Vec3>();
        private readonly Dictionary<SceneBody, Vec3> _torques = new Dictionary<SceneBody, Vec3>();

        /// <summary>Force (N) the liquid puts on each body it touches, averaged over its last step.</summary>
        public IReadOnlyDictionary<SceneBody, Vec3> LastForces => _forces;

        /// <summary>[kaldirma-merkezi] The twist the liquid put on each body in the last step, about its centre (N·m).</summary>
        public IReadOnlyDictionary<SceneBody, Vec3> LastTorques => _torques;

        /// <summary>
        /// [render] One cell of a body's surface the liquid presses on (cells two spacings wide, in the body's frame): the
        /// surface points and normals of the particles at it summed, and the liquid's force on the body there over the last
        /// step (N, the step's mean, body frame): the whole push, not only its part along a normal.
        /// </summary>
        private struct PressureCell
        {
            public Vec3 Local, Normal, Force;
            public int Touches;
            public double Wet;   // what its first-layer particles wet of the face (in spacings²), summed over the substeps
            public double Bears, By;   // the pressure those bear at the face (Pa) by how much each wets, and how much that is of them that tell it
        }

        private Dictionary<SceneBody, Dictionary<long, PressureCell>> _pressure = new Dictionary<SceneBody, Dictionary<long, PressureCell>>();
        private int _pressSubsteps;
        private Vec3 _falls;   // gravity, as the substep had it

        /// <summary>[render] The bodies the liquid pressed on over its last step.</summary>
        public IEnumerable<SceneBody> PressedBodies
        {
            get
            {
                foreach (var kv in _pressure)
                    if (kv.Value.Count > 0)
                        yield return kv.Key;
            }
        }

        /// <summary>
        /// [render] How the liquid presses on a body's surface over its last step, cell by cell (two spacings wide): each
        /// cell's place (world, the mean of the particles' points on the surface there), the direction it is pressed from (its
        /// outward normal as the liquid pushes it: against the cell's force), its pressure (Pa: that force over the face it
        /// wets) and that wetted area (m²: the particles lying against the face there, about a spacing² each, at least one). The
        /// cells' pressure × area × normal add up to the liquid's whole force on the body: in a glass's floor-to-wall corner
        /// a particle nearest the wall pushes up and out at once, and with only the part along the wall's normal kept, the
        /// cells carried 97–98 % of the water's weight (96.98 % on Linux, under its test's 97 %). A cell a curved wall only
        /// grazes, or one at a floor's rim, reads its own pressure rather than its push spread over a whole cell. What the
        /// render colours a body's wetted surface with.
        /// </summary>
        public IReadOnlyList<(Vec3 Position, Vec3 Normal, double Pressure, double Area)> PressureOn(SceneBody body)
        {
            var list = new List<(Vec3, Vec3, double, double)>();
            if (!_pressure.TryGetValue(body, out var cells)) return list;
            double share = Spacing * Spacing;
            int subs = Math.Max(1, _pressSubsteps);
            foreach (var c in cells.Values)
            {
                if (c.Touches == 0) continue;
                var local = c.Local / c.Touches;
                double push = c.Force.Length;
                var n = push > 1e-15 ? c.Force / -push : c.Normal.LengthSquared > 0 ? c.Normal / c.Normal.Length : Vec3.UnitZ;
                // [kucuk-basinc] Past an edge there is liquid the face has nothing before it of: by the liquid beside it a plate 20 mm wide was wet over 2190 mm² of its 1200 and read
                // half its pressure. Told by what its liquid bears, the area is what that pressure pushes so hard on, at most what lies along the face.
                double area = Math.Max(1, c.Wet / subs) * share, bears = c.By > 0 ? c.Bears / c.By : 0;
                if (bears * area > push) area = push / bears;
                list.Add((body.Position + body.Orientation.Rotate(local), body.Orientation.Rotate(n), area > 0 ? push / area : bears, area));
            }

            return list;
        }

        public Vec3 Position(int i) => new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]);
        public Vec3 Velocity(int i) => Asleep ? Vec3.Zero : new Vec3(_v[3 * i], _v[3 * i + 1], _v[3 * i + 2]);

        /// <summary>Sets a particle's velocity (m/s): a flow given to the liquid as it stands (a mode to ring, a stirred start).</summary>
        public void SetVelocity(int i, Vec3 v)
        {
            _v[3 * i] = v.X;
            _v[3 * i + 1] = v.Y;
            _v[3 * i + 2] = v.Z;
            Asleep = false;
        }

        /// <summary>[sivi-olcum] A particle's density as the solver found it last (kg/m³) and how many neighbours it had.</summary>
        public double DensityOf(int i) => i < _rho.Length ? _rho[i] : double.NaN;

        public int NeighboursOf(int i) => i < _nbCount.Length ? _nbCount[i] : 0;

        /// <summary>Particle i's lasting number (the memory order changes as the liquid moves; this does not).</summary>
        public int ParticleId(int i) => _id[i];

        /// <summary>
        /// [vapour] Which particles are in the liquid's pools: joined (particle to particle, a spacing and a half apart at most)
        /// to a tenth of its particles or more, else to its largest part. A splash thrown onto a rim or under a lid, and
        /// condensate hanging there, are not: neither the surface its vapour leaves nor what boils away. (Found from where the
        /// particles are now: the last step's neighbours are stale once some have boiled away.)
        /// </summary>
        public bool[] Pools()
        {
            // [per-takim] once a step: the heat step's vessel, headspace and vapour all ask, and it built a dictionary of
            // lists each time (7 MB of garbage a simulated second in a glass of water); its buffers are kept
            int n = Count;
            if (_poolBuilt == _wetStep && _poolCount == n && _pool.Length == n) return _pool;
            _poolBuilt = _wetStep;
            _poolCount = n;
            if (_pool.Length != n) _pool = new bool[n];
            var pool = _pool;
            if (n == 0) return pool;
            if (_poolParent.Length < n)
            {
                int cap = Math.Max(n, 2 * _poolParent.Length);
                _poolParent = new int[cap];
                _poolSize = new int[cap];
                _poolKey = new long[cap];
                _poolIdx = new int[cap];
            }

            double reach = 1.5 * Spacing, inv = 1 / reach, reach2 = reach * reach;
            var parent = _poolParent;
            for (int i = 0; i < n; i++) parent[i] = i;

            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }

            // each particle's cell, packed 21 bits a side, and the particles sorted by it: a cell's particles side by side
            var key = _poolKey;
            var idx = _poolIdx;
            long Pack(long x, long y, long z) => ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF);
            for (int i = 0; i < n; i++)
            {
                key[i] = Pack((long)Math.Floor(_x[3 * i] * inv), (long)Math.Floor(_x[3 * i + 1] * inv), (long)Math.Floor(_x[3 * i + 2] * inv));
                idx[i] = i;
            }

            var sorted = _poolSorted.Length >= n ? _poolSorted : (_poolSorted = new long[Math.Max(n, 2 * _poolSorted.Length)]);
            Array.Copy(key, sorted, n);
            Array.Sort(sorted, idx, 0, n);
            int First(long k)
            {
                int lo = 0, hi = n;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (sorted[mid] < k) lo = mid + 1;
                    else hi = mid;
                }

                return lo;
            }

            for (int i = 0; i < n; i++)
            {
                long cx = (long)Math.Floor(_x[3 * i] * inv), cy = (long)Math.Floor(_x[3 * i + 1] * inv), cz = (long)Math.Floor(_x[3 * i + 2] * inv);
                for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                for (long dz = -1; dz <= 1; dz++)
                {
                    long k = Pack(cx + dx, cy + dy, cz + dz);
                    for (int s = First(k); s < n && sorted[s] == k; s++)
                    {
                        int j = idx[s];
                        if (j <= i) continue;
                        double ex = _x[3 * j] - _x[3 * i], ey = _x[3 * j + 1] - _x[3 * i + 1], ez = _x[3 * j + 2] - _x[3 * i + 2];
                        if (ex * ex + ey * ey + ez * ez > reach2) continue;
                        int a = Root(i), b = Root(j);
                        if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
                    }
                }
            }

            var size = _poolSize;
            Array.Clear(size, 0, n);
            for (int i = 0; i < n; i++) size[Root(i)]++;
            int largest = 0;
            for (int i = 0; i < n; i++) largest = Math.Max(largest, size[i]);
            int least = Math.Min(largest, Math.Max(1, n / 10));
            for (int i = 0; i < n; i++) pool[i] = size[Root(i)] >= least;
            return pool;
        }

        private bool[] _pool = Array.Empty<bool>();
        private int _poolBuilt = -1, _poolCount = -1;
        private int[] _poolParent = Array.Empty<int>(), _poolSize = Array.Empty<int>(), _poolIdx = Array.Empty<int>();
        private long[] _poolKey = Array.Empty<long>(), _poolSorted = Array.Empty<long>();

        /// <summary>
        /// All positions as x, y, z floats (for drawing and recording), each particle at its lasting number: two snapshots
        /// line up particle by particle, so their difference is each particle's motion.
        /// </summary>
        public float[] Snapshot()
        {
            var a = new float[3 * Count];
            for (int i = 0; i < Count; i++)
            {
                int j = 3 * _id[i];
                a[j] = (float)_x[3 * i];
                a[j + 1] = (float)_x[3 * i + 1];
                a[j + 2] = (float)_x[3 * i + 2];
            }

            return a;
        }

        /// <summary>All velocities as vx, vy, vz floats (for drawing).</summary>
        public float[] VelocitySnapshot()
        {
            var a = new float[3 * Count];
            if (Asleep) return a;
            for (int i = 0; i < Count; i++)
            {
                int j = 3 * _id[i];
                a[j] = (float)_v[3 * i];
                a[j + 1] = (float)_v[3 * i + 1];
                a[j + 2] = (float)_v[3 * i + 2];
            }

            return a;
        }

        /// <summary>
        /// [shared] The area the liquid covers seen from above (m²): the spacing-wide columns that hold a particle. A glass's
        /// mouth, a puddle's top, two puddles together; a drop thrown out adds its own column, not its height.
        /// </summary>
        private readonly HashSet<long> _columns = new HashSet<long>();

        public double FootprintArea()
        {
            if (Count == 0) return 0;
            var columns = _columns;   // [per-takim] kept from the last time
            columns.Clear();
            double inv = 1 / Spacing;
            for (int i = 0; i < Count; i++)
            {
                long ix = (long)Math.Floor(_x[3 * i] * inv), iy = (long)Math.Floor(_x[3 * i + 1] * inv);
                columns.Add(PairKeys.Way((int)ix, (int)iy));
            }

            return columns.Count * Spacing * Spacing;
        }

        public (Vec3 Lo, Vec3 Hi) Bounds()
        {
            if (Count == 0) return (Vec3.Zero, Vec3.Zero);
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            for (int i = 0; i < Count; i++)
            {
                x0 = Math.Min(x0, _x[3 * i]);
                x1 = Math.Max(x1, _x[3 * i]);
                y0 = Math.Min(y0, _x[3 * i + 1]);
                y1 = Math.Max(y1, _x[3 * i + 1]);
                z0 = Math.Min(z0, _x[3 * i + 2]);
                z1 = Math.Max(z1, _x[3 * i + 2]);
            }

            return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
        }

        public double KineticEnergy()
        {
            double e = 0;
            if (Asleep) return e;
            for (int i = 0; i < 3 * Count; i++) e += _v[i] * _v[i];
            return 0.5 * Mass * e;
        }

        public Vec3 CentreOfMass()
        {
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < Count; i++)
            {
                x += _x[3 * i];
                y += _x[3 * i + 1];
                z += _x[3 * i + 2];
            }

            return Count == 0 ? Vec3.Zero : new Vec3(x, y, z) / Count;
        }

        /// <summary>Lattice points at this spacing inside a region (world frame), to fill a volume at rest density.</summary>
        /// <param name="up">The step between its layers where it is not the spacing (m).</param>
        public static List<Vec3> Lattice(Vec3 lo, Vec3 hi, double spacing, Func<Vec3, bool> inside, double up = 0)
        {
            if (!(up > 0)) up = spacing;
            var list = new List<Vec3>();
            // to a millionth of a step over: 12 mm at 4 mm are three layers wherever they lie (at 17 mm 2.9999999: two of them held the mass of three, and burst)
            int nx = (int)Math.Floor((hi.X - lo.X) / spacing + 1e-6), ny = (int)Math.Floor((hi.Y - lo.Y) / spacing + 1e-6), nz = (int)Math.Floor((hi.Z - lo.Z) / up + 1e-6);
            // Centred in the region so the layer against each face is half a spacing from it.
            var o = lo + new Vec3((hi.X - lo.X - nx * spacing) / 2, (hi.Y - lo.Y - ny * spacing) / 2, (hi.Z - lo.Z - nz * up) / 2);
            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                var p = o + new Vec3((i + 0.5) * spacing, (j + 0.5) * spacing, (k + 0.5) * up);
                if (inside(p)) list.Add(p);
            }

            return list;
        }

        public void Add(IReadOnlyList<Vec3> points, Vec3 velocity = default)
        {
            Book.Carried += velocity * (points.Count * Mass);   // [enerji-momentum]
            Book.Added += points.Count * Mass;
            Place(points, velocity);
        }

        private void Place(IReadOnlyList<Vec3> points, Vec3 velocity)
        {
            int n0 = Count, n = n0 + points.Count;
            Grow(n);
            for (int i = 0; i < points.Count; i++)
            {
                int k = 3 * (n0 + i);
                _x[k] = points[i].X;
                _x[k + 1] = points[i].Y;
                _x[k + 2] = points[i].Z;
                _v[k] = velocity.X;
                _v[k + 1] = velocity.Y;
                _v[k + 2] = velocity.Z;
                _id[n0 + i] = n0 + i;
            }

            Count = n;
            Asleep = false;
            _restTime = -1;
        }

        private void Grow(int n)
        {
            if (_x.Length >= 3 * n) return;
            int cap = Math.Max(n, 2 * Count);
            Array.Resize(ref _x, 3 * cap);
            Array.Resize(ref _v, 3 * cap);
            Array.Resize(ref _id, cap);
            _p = new double[3 * cap];
            _q = new double[3 * cap];
            _vsrc = new double[3 * cap];
            _nut = new double[cap];
            _nrm = new double[3 * cap];
            _rho = new double[cap];
            _lam = new double[cap];
            _nb = new int[cap * MaxNeighbours];
            _nbw = new double[cap * MaxNeighbours];
            _nbCount = new int[cap];
            _wb = new int[cap * Slots];
            _wd = new double[cap * Slots];
            _wn = new double[3 * cap * Slots];
            _wnWas = new double[3 * cap * Slots];
            _wdWas = new double[cap * Slots];
            _early = new double[3 * cap * Slots];
            _wv = new double[3 * cap * Slots];
            _wphi = new double[cap * Slots];
            _wg = new double[3 * cap * Slots];
            _wfield = new bool[cap * Slots];
            _imp = new double[3 * cap * Slots];
            _corr = new double[3 * cap];
            _gstop = new double[3 * cap];
            _cell = new int[cap];
            _cellAt = new int[3 * cap];
            _sorted = new int[cap];
        }

        // ------------------------------------------------------------------ kernel

        private double W(double r)
        {
            double q = r / _l;
            if (q >= 2) return 0;
            if (q < 1) return _sigma * (1 - 1.5 * q * q + 0.75 * q * q * q);
            double t = 2 - q;
            return _sigma * 0.25 * t * t * t;
        }

        /// <summary>
        /// [perf] W(r) and dW/dr together, with the same arithmetic as <see cref="W"/> and <see cref="Wd"/> (bit for bit),
        /// sharing r/l and the branch: the pressure iterations take both for every pair.
        /// </summary>
        private void WAndWd(double r, out double w, out double wd)
        {
            double q = r / _l;
            if (q >= 2)
            {
                w = 0;
                wd = 0;
                return;
            }

            if (q < 1)
            {
                w = _sigma * (1 - 1.5 * q * q + 0.75 * q * q * q);
                wd = _sigma / _l * (-3 * q + 2.25 * q * q);
                return;
            }

            double t = 2 - q;
            w = _sigma * 0.25 * t * t * t;
            wd = -_sigma / _l * 0.75 * t * t;
        }

        /// <summary>dW/dr.</summary>
        private double Wd(double r)
        {
            double q = r / _l;
            if (q >= 2) return 0;
            if (q < 1) return _sigma / _l * (-3 * q + 2.25 * q * q);
            double t = 2 - q;
            return -_sigma / _l * 0.75 * t * t;
        }

        /// <summary>Share of the kernel beyond a flat wall at distance d, and its rate of change (−A).</summary>
        private void WallKernel(double d, out double phi, out double area)
        {
            if (d >= _h)
            {
                phi = area = 0;
                return;
            }

            double u = Math.Max(0, d) / _h * Table;
            int t = Math.Min(Table - 1, (int)u);
            double f = u - t;
            phi = _phi[t] + (_phi[t + 1] - _phi[t]) * f;
            area = _area[t] + (_area[t + 1] - _area[t]) * f;
            if (d < 0)
            {
                // Inside the wall (only transiently): keep growing so the particle is pushed out.
                phi = _phi[0] + _area[0] * -d;
                area = _area[0];
            }
        }

        // ------------------------------------------------------------------ step

        /// <summary>
        /// Longest liquid (sub)step (s). A resting column keeps its density within 0.3 % at 1 to 5 ms with 4 iterations ([sivi-adim]: before its pressure
        /// was found on coarse nodes it gave way by 8 % at 3 ms).
        /// </summary>
        public double MaxStep { get; set; } = 1e-3;

        /// <summary>A liquid at rest in resting containers stops being stepped until something moves (live view only).</summary>
        public bool SleepEnabled { get; set; } = true;

        /// <summary>
        /// The step the liquid wants next: <see cref="MaxStep"/>, or as long as no particle and no wall goes more than 0.3 spacing. A slow liquid is stepped once
        /// for several physics steps, a fast one with each of them, for it goes ahead of the bodies and does not see them turn on the way.
        /// </summary>
        public double SuggestedStep { get; private set; } = 1e-3;

        /// <summary>
        /// Advances the liquid by <paramref name="dt"/> against the scene as it is now (bodies already stepped). Its push on
        /// each body over the step is kept as an average force (<see cref="LastForces"/>); <see cref="ApplyForces"/> applies
        /// it on every physics step until the next liquid step.
        /// </summary>
        public void Step(PhysicsScene scene, double dt)
        {
            if (!Asleep) _wetStep++;   // [f-sikisma-filmi] where it is wet is read afresh
            if (dt > 0) ShareOut(dt, Up(scene));   // [sivi-iki-boy]
            if (dt <= 0) return;
            Goes(dt);
            if (Count == 0)
            {
                ClearPushes();   // [bosalan-sivi] what has all gone pushes no more
                return;
            }

            Gather(scene, dt);
            double vmax = 0;
            for (int i = 0; i < Count && !Asleep; i++)
            {
                double v2 = _v[3 * i] * _v[3 * i] + _v[3 * i + 1] * _v[3 * i + 1] + _v[3 * i + 2] * _v[3 * i + 2];
                if (v2 > vmax) vmax = v2;
            }

            vmax = Math.Sqrt(vmax);
            // How fast the walls move: their own speed, or how far they went since the last step (a body moved by hand
            // has no speed of its own).
            double bodyMove = 0;
            for (int i = 0; i < _near.Count; i++)
            {
                var b = _near[i];
                Foresee(i, dt);
                if (!b.Goes) continue;   // [hareketli-yuz]
                double r = b.EffectiveShape?.BoundingRadius ?? 0;
                bodyMove = Math.Max(bodyMove, b.Velocity.Length + b.AngularVelocity.Length * r);
                bodyMove = Math.Max(bodyMove, Moved(_was[i], _goal[i], r) / dt);
            }

            LastMaxSpeed = vmax;
            LastBodyMotion = bodyMove;
            if (SleepEnabled && Rest(scene, dt, bodyMove))
            {
                _before.Clear();
                _poses.Clear();
                foreach (var b in _near) _poses[b] = (b.Position, b.Orientation, 0);   // the next step's motion is from here
                return;
            }

            if (Asleep) _wetStep++;
            Asleep = false;
            ClearPushes();
            double speed = Pace(scene, dt);
            // Substeps: no particle moves more than 0.3 spacing (CFL), and none is longer than MaxStep (a render's 0.1 ms
            // accuracy means the liquid too is solved every 0.1 ms).
            double longest = LongestStep();
            int sub = Math.Max(1, Math.Min(64, Math.Max((int)Math.Ceiling(speed * dt / (0.3 * Spacing)), (int)Math.Ceiling(dt / longest - 1e-9))));
            LastSubsteps = sub;
            double h = dt / sub;
            // [sivi-duvar-yolu] a wall goes its way evenly over the substeps
            for (int b = 0; b < _near.Count; b++) _now[b] = _was[b];
            _moving = 0;
            if (GivesWay) FindMovers(scene);   // [sivi-govde]
            for (int k = 0; k < sub; k++)
            {
                for (int b = 0; b < _near.Count; b++)
                {
                    _start[b] = _now[b];
                    _now[b] = Between(_was[b], _goal[b], k + 1, sub);
                }

                _substep = h;   // (the movers' supports ask for it before the liquid moves)
                if (_moving > 0) MoveOn(h);
                Substep(scene, h, dt);
                if (_moving > 0) MoversGain((k + 1) * h, dt);
            }

            KeepMovers(dt);
            if (!DivergenceFree) PushBeneath(scene);   // [dipte-kaldirma] (the other solver keeps no pressure to press with) (what the liquid was solved with is kept without it)
            _poses.Clear();   // (one that has gone and comes back from elsewhere has not swept the way between)
            for (int b = 0; b < _near.Count; b++) _poses[_near[b]] = (_now[b].X, _now[b].Q, _far[b]);
            double cfl = 0.3 * Spacing / Math.Max(speed, 1e-9);
            SuggestedStep = Math.Max(1e-4, Math.Min(longest, cfl));
        }

        /// <summary>
        /// [sivi-duvar-yolu] How fast its parts go against each other and against what is near it (m/s): what its substeps are counted by.
        /// Water riding in a tank stands still in it: counted by its own speed, a tank at 5 m/s took twelve substeps for one.
        /// </summary>
        private double Pace(PhysicsScene scene, double dt)
        {
            var mean = Momentum() / TotalMass;
            double own = 0, against = scene.GroundEnabled ? mean.Length : 0;
            for (int i = 0; i < Count; i++) own = Math.Max(own, (Velocity(i) - mean).LengthSquared);
            for (int i = 0; i < _near.Count; i++)
            {
                var b = _near[i];
                if (!b.Goes)
                {
                    against = Math.Max(against, mean.Length);
                    continue;
                }

                // a body moved by hand has no speed of its own: how far it went since the last step
                double r = b.EffectiveShape?.BoundingRadius ?? 0;
                against = Math.Max(against, Math.Max((b.Velocity - mean).Length + b.AngularVelocity.Length * r, Moved((_was[i].X + mean * dt, _was[i].Q), _goal[i], r) / dt));
            }

            return Math.Sqrt(own) + against;
        }

        /// <summary>[sivi-duvar-yolu] The pose k of n parts of the way from one to another.</summary>
        private static (Vec3 X, Quat Q) Between((Vec3 X, Quat Q) a, (Vec3 X, Quat Q) b, int k, int n)
        {
            if (k >= n) return b;
            double u = (double)k / n, v = a.Q.W * b.Q.W + a.Q.X * b.Q.X + a.Q.Y * b.Q.Y + a.Q.Z * b.Q.Z < 0 ? -u : u;
            var q = new Quat(a.Q.W * (1 - u) + b.Q.W * v, a.Q.X * (1 - u) + b.Q.X * v, a.Q.Y * (1 - u) + b.Q.Y * v, a.Q.Z * (1 - u) + b.Q.Z * v);
            return (a.X + (b.X - a.X) * u, q.Normalized());
        }

        /// <summary>[sivi-duvar-yolu] The speed of a body's surface at a point (m/s): one that is moved, standing for no force, moves its water all the same.</summary>
        private Vec3 SurfaceSpeed(int b, Vec3 at)
        {
            var body = _near[b];
            return !body.Goes ? body.SurfaceVelocity : body.Velocity + body.AngularVelocity.Cross(at - _now[b].X) + Gained(b, at);
        }

        /// <summary>How far a surface goes from a pose to another: its centre's move plus the turn at its bounding radius.</summary>
        private static double Moved((Vec3 X, Quat Q) a, (Vec3 X, Quat Q) b, double radius)
        {
            double dot = Math.Min(1, Math.Abs(a.Q.W * b.Q.W + a.Q.X * b.Q.X + a.Q.Y * b.Q.Y + a.Q.Z * b.Q.Z));
            return (a.X - b.X).Length + 2 * Math.Acos(dot) * radius;
        }

        // [liquid] Rest is judged by where the particles are, not by their speed. A position-based liquid standing still
        // quivers about fixed places by about g·h² each step (10 µm at 1 ms), which reads as a speed of about g·h
        // (10 mm/s) that never dies away, so a still liquid was never found slower than 1.5 mm/s and never slept. Over a
        // window of 0.2 s the quiver cancels and only real flow adds up.
        private double[] _restX = Array.Empty<double>(), _went = Array.Empty<double>();
        private readonly Dictionary<SceneBody, (Vec3 X, Quat Q)> _restPoses = new Dictionary<SceneBody, (Vec3 X, Quat Q)>();
        private double _restTime = -1;

        /// <summary>The window over which the liquid must stand still before it sleeps (s).</summary>
        public double RestWindow { get; set; } = 0.2;

        /// <summary>
        /// True when the liquid sleeps through this step. It falls asleep when, over <see cref="RestWindow"/>, the liquid went
        /// nowhere by half a spacing and on average by under a tenth of it, while the bodies around it stayed within
        /// 2 % of the spacing of where they stood. Asleep, its containers carry what it pushed them with over that window; it wakes when a body
        /// moves that far from where it stood when the liquid fell asleep, or faster than two spacings a second. What floats in it is judged and held by <see cref="Afloat"/>.
        /// </summary>
        private bool Rest(PhysicsScene scene, double dt, double bodyMove)
        {
            if (!Asleep) FindAfloat(scene, dt);
            // [shared] a liquid warming or cooling moves too: it wakes when its density has gone 0.02 % from where it fell asleep
            bool bodiesStill = bodyMove < 2 * Spacing && !BodiesMoved() && !Swelled();
            if (Asleep)
            {
                if (bodiesStill && KeepAfloat(scene, dt))
                {
                    SuggestedStep = MaxStep;
                    return true;
                }

                _restTime = -1;
                return false;
            }

            if (!bodiesStill || _restTime < 0)
            {
                BeginRest();
                return false;
            }

            _restTime += dt;
            if (_members == null) KeepPushes(dt);
            else
                foreach (var l in _members) l.KeepPushes(dt);
            if (_restTime < RestWindow) return false;
            if (!AfloatStand())
            {
                BeginRest();
                return false;
            }

            // [sivi-ic-cekim] by where the liquid went round each particle: its own way averaged with its neighbours'. A still
            // liquid's particles wander among each other, each its own way, and go nowhere together.
            double worst = 0, sum = 0;
            if (_went.Length < 3 * Count) _went = new double[_x.Length];
            for (int i = 0; i < Count; i++)
            {
                int k = 3 * i, r = 3 * _id[i];
                for (int c = 0; c < 3; c++) _went[k + c] = _x[k + c] - _restX[r + c];
            }

            for (int i = 0; i < Count; i++)
            {
                int k = 3 * i, b0 = i * MaxNeighbours, with = 1;
                double dx = _went[k], dy = _went[k + 1], dz = _went[k + 2];
                for (int a = 0; a < _nbCount[i]; a++)
                {
                    int j = 3 * _nb[b0 + a];
                    if (j >= 3 * Count) continue;
                    dx += _went[j];
                    dy += _went[j + 1];
                    dz += _went[j + 2];
                    with++;
                }

                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) / with;
                worst = Math.Max(worst, d);
                sum += d;
            }

            if (worst < 0.5 * Spacing && sum / Count < 0.1 * Spacing)
            {
                if (_members == null) CarryMeanPushes(_restTime);
                else
                    foreach (var l in _members) l.CarryMeanPushes(_restTime);
                HoldAfloat(_restTime);
                Asleep = true;   // (its particles keep their speeds for when it wakes, and show none: the quiver is not motion)
                SuggestedStep = MaxStep;
                return true;
            }

            BeginRest();
            return false;
        }

        // [sivi-uyku-itis] what it pushed each body with over the window it stands still in, summed over the time
        private Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)> _restPushes = new Dictionary<SceneBody, (Vec3 Force, Vec3 Torque)>();
        private Dictionary<SceneBody, Dictionary<long, PressureCell>> _restPressure = new Dictionary<SceneBody, Dictionary<long, PressureCell>>();
        private int _restPressSubsteps;

        private void KeepPushes(double dt)
        {
            foreach (var (body, force) in _forces)
            {
                _restPushes.TryGetValue(body, out var sum);
                _torques.TryGetValue(body, out var torque);
                _restPushes[body] = (sum.Force + force * dt, sum.Torque + torque * dt);
            }

            _restPressSubsteps += _pressSubsteps;
            foreach (var (body, cells) in _pressure)
            {
                if (!_restPressure.TryGetValue(body, out var into)) _restPressure[body] = into = new Dictionary<long, PressureCell>();
                foreach (var (key, c) in cells)
                {
                    into.TryGetValue(key, out var sum);
                    sum.Local += c.Local;
                    sum.Normal += c.Normal;
                    sum.Force += c.Force * dt;   // (a step's cell holds that step's mean)
                    sum.Touches += c.Touches;
                    sum.Wet += c.Wet;
                    sum.Bears += c.Bears;
                    sum.By += c.By;
                    into[key] = sum;
                }
            }
        }

        /// <summary>
        /// [sivi-uyku-itis] Asleep, it pushes with what it pushed on average as it came to rest. With what its last step gave, which its particles' quiver
        /// throws about, a tank carried from a hundredth to a twenty-fifth less or more than its water weighs for as long as the water slept.
        /// </summary>
        private void CarryMeanPushes(double over)
        {
            _forces.Clear();
            _torques.Clear();
            foreach (var (body, sum) in _restPushes)
            {
                _forces[body] = sum.Force / over;
                _torques[body] = sum.Torque / over;
            }

            foreach (var cells in _restPressure.Values)
                foreach (long key in cells.Keys.ToArray())
                {
                    var c = cells[key];
                    c.Force /= over;
                    cells[key] = c;
                }

            (_pressure, _restPressure) = (_restPressure, _pressure);
            _pressSubsteps = _restPressSubsteps;
        }

        private void BeginRest()
        {
            _restTime = 0;
            if (_members == null) BeginRestPushes();
            else
                foreach (var l in _members) l.BeginRestPushes();
            if (_restX.Length < 3 * Count) _restX = new double[_x.Length];
            for (int i = 0; i < Count; i++)
            {
                int k = 3 * i, r = 3 * _id[i];
                _restX[r] = _x[k];
                _restX[r + 1] = _x[k + 1];
                _restX[r + 2] = _x[k + 2];
            }

            BeginAfloat();
            _restPoses.Clear();
            foreach (var b in _near)
                if (b.Goes)
                    _restPoses[b] = (b.Position, b.Orientation);
        }

        private void BeginRestPushes()
        {
            _restPushes.Clear();
            _restPressSubsteps = 0;
            foreach (var cells in _restPressure.Values) cells.Clear();
            _restDensityFactor = _densityFactor;
        }

        private bool Swelled()
        {
            if (_members == null) return Math.Abs(_densityFactor / _restDensityFactor - 1) >= 2e-4;
            foreach (var l in _members)
                if (l.Swelled()) return true;
            return false;
        }

        private void ClearPushes()
        {
            if (_members != null)
            {
                foreach (var l in _members) l.ClearPushes();
                return;
            }

            _forces.Clear();
            _torques.Clear();
            foreach (var g in _faces6.Values) Array.Clear(g, 0, 36);
            foreach (var cells in _pressure.Values) cells.Clear();   // [render]
            _pressSubsteps = 0;
        }

        private bool BodiesMoved()
        {
            int moving = 0;
            foreach (var b in _near)
            {
                if (!b.Goes) continue;   // [hareketli-yuz]
                moving++;
                if (!Asleep && _afloat.ContainsKey(b) && _restPoses.ContainsKey(b)) continue;   // [yuzen-uyku]
                if (!_restPoses.TryGetValue(b, out var pose) || Moved(pose, (b.Position, b.Orientation), b.EffectiveShape?.BoundingRadius ?? 0) > 0.02 * Spacing) return true;
            }

            return moving != _restPoses.Count;
        }

        /// <summary>Applies the liquid's last average push to each body it touched (call once per physics step).</summary>
        public void ApplyForces()
        {
            foreach (var kv in _forces)
            {
                if (kv.Key.IsStatic) continue;
                kv.Key.AddForce(kv.Value);
                if (_torques.TryGetValue(kv.Key, out var t)) kv.Key.AddTorque(t);
            }
        }

        private void Gather(PhysicsScene scene, double dt)
        {
            var (lo, hi) = Bounds();
            double pad = Math.Max(_h, _pullH) + 0.02;
            lo -= new Vec3(pad, pad, pad);
            hi += new Vec3(pad, pad, pad);
            var before = _nearBefore;   // [per-takim] kept from step to step
            before.Clear();
            before.AddRange(_near);
            _near.Clear();
            foreach (var b in scene.Bodies)
            {
                if (!b.Collides || (Ignore != null && Ignore.Contains(b))) continue;
                var s = b.WireShape;   // [acik-kabuk-sivi] an open model's own surface, not the hull that fills its hollow
                if (s == null || !s.HasSolid) continue;
                double r = s.BoundingRadius + b.Velocity.Length * dt;
                var c = b.Position;
                if (s.Kind != ShapeKind.Mesh && (c.X + r < lo.X || c.X - r > hi.X || c.Y + r < lo.Y || c.Y - r > hi.Y || c.Z + r < lo.Z || c.Z - r > hi.Z)) continue;
                _near.Add(b);
            }

            int nn = _near.Count;
            if (_start.Length < nn)
            {
                _start = new (Vec3, Quat)[nn];
                _was = new (Vec3, Quat)[nn];
                _goal = new (Vec3, Quat)[nn];
                _far = new double[nn];
                _now = new (Vec3, Quat)[nn];
                _nearShape = new CollisionShape[nn];
                _nearField = new Field?[nn];
                _nearCurved = new bool[nn];
                _nearWets = new double[nn * Kinds];
                _nearHolds = new double[nn * Kinds];
                _nearLo = new Vec3[nn];
                _nearHi = new Vec3[nn];
            }

            // Built here, read in parallel below: per particle and body only array reads.
            for (int b = 0; b < nn; b++)
            {
                var shape = _near[b].WireShape!;
                var field = FieldOf(_near[b]);
                _nearShape[b] = shape;
                _nearField[b] = field;
                _nearCurved[b] = Curved(shape) || _near[b].Pieces is { } pieces && Array.Exists(System.Linq.Enumerable.ToArray(pieces), Curved);
                (_nearLo[b], _nearHi[b]) = LocalBounds(shape, field);
                for (int m = 0; m < Kinds; m++)
                {
                    var kind = _members == null ? Kind : _members[m].Kind;
                    _nearWets[m * nn + b] = Wets(_near[b].Material, kind);
                    _nearHolds[m * nn + b] = ContactHold(_near[b].Material, kind);
                }
            }

            if (before.Count != nn) _restTime = -1;
        }

        // [perf] Per near body, gathered once per step: its shape, its distance field and a box in its own frame that
        // holds its solid. A particle farther from that box than the kernel's reach plus its move cannot touch the body:
        // the long wall of a channel is skipped by the particles across it, where its bounding sphere took them all in.
        private CollisionShape[] _nearShape = Array.Empty<CollisionShape>();
        private Field?[] _nearField = Array.Empty<Field?>();
        private Vec3[] _nearLo = Array.Empty<Vec3>(), _nearHi = Array.Empty<Vec3>();

        private static bool Curved(CollisionShape s) => s.Kind != ShapeKind.Box && s.Kind != ShapeKind.ConvexHull && s.Kind != ShapeKind.Points;

        private static (Vec3 Lo, Vec3 Hi) LocalBounds(CollisionShape s, Field? f)
        {
            if (f != null) return (f.Lo, f.Lo + new Vec3((f.Nx - 1) * f.Cell, (f.Ny - 1) * f.Cell, (f.Nz - 1) * f.Cell));
            var h = s.Kind switch
            {
                ShapeKind.Box => s.HalfExtents,
                ShapeKind.Sphere => new Vec3(s.Radius, s.Radius, s.Radius),
                ShapeKind.Cylinder => new Vec3(s.Radius, s.Radius, s.HalfHeight),
                _ => new Vec3(s.BoundingRadius, s.BoundingRadius, s.BoundingRadius)
            };
            return (-h, h);
        }

        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
        private readonly double[] _phase = new double[6];

        /// <summary>Wall-clock seconds spent per phase since the start: walls, neighbours, pressure, viscosity and surface tension, air drag, rest.</summary>
        public IReadOnlyList<double> PhaseSeconds => _phase;

        private void Lap(int phase)
        {
            _phase[phase] += _clock.Elapsed.TotalSeconds;
            _clock.Restart();
        }

        private void Substep(PhysicsScene scene, double h, double stepDt)
        {
            _clock.Restart();
            int n = Count;
            var g = _falls = scene.Gravity;
            _spilled.Clear();
            _substep = h;
            _lean = h > LeanTime * (1 + 1e-9) ? LeanTime / h : 1;   // [sivi-adim]
            _pullScene = scene;
            ChooseWalls();
            if (DivergenceFree)
            {
                if (++_substeps % 16 == 1) Reorder(scene);
                SubstepDfsph(scene, h, stepDt);   // [sivi-yuzey-modeli] Mechanics/LiquidBody.Dfsph.cs
                return;
            }

            if (_caught.Length < n) (_caught, _over, _low) = (new int[_x.Length / 3], new Vec3[_x.Length / 3], new (int, double)[_x.Length / 3]);
            else Array.Clear(_caught, 0, n);   // [ince-aralik]
            if (_crowded) MakeRoom(scene, h);   // [sivi-iki-boy]
            BookGravity(n, g * h);   // [enerji-momentum]
            if (++_substeps % 16 == 1) Reorder(scene);
            int gridMask = GridSize(n) - 1;
            double cellInv = 1 / _h;

            // [perf] Each pass over the particles wakes every core; at a few thousand particles that costs about as much
            // as the work, so passes that touch only the particle's own data are done in one.
            _leapsWent = false;
            // 1. Predict, then 2. walls: no crossing within the step, the walls within reach recorded for the pressure.
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i;
                    _v[k] += g.X * h;
                    _v[k + 1] += g.Y * h;
                    _v[k + 2] += g.Z * h;
                    _p[k] = _x[k] + _v[k] * h;
                    _p[k + 1] = _x[k + 1] + _v[k + 1] * h;
                    _p[k + 2] = _x[k + 2] + _v[k + 2] * h;
                    Array.Clear(_imp, 3 * Slots * i, 3 * Slots);
                    _corr[k] = _corr[k + 1] = _corr[k + 2] = 0;
                    _gstop[k] = _gstop[k + 1] = _gstop[k + 2] = 0;
                    SqueezeOut(scene, i, h);   // [ince-aralik]
                    Walls(scene, i, h, true);
                    MarkLeap(i);   // [altinda-ezilen]
                    // the particle's grid cell for the neighbour search, here where its place is final ([perf] one pass less)
                    PutInCell(i, cellInv, gridMask);
                }
            });

            Lap(0);
            // 3. Neighbours.
            Neighbours(n);
            Lap(1);

            // 4. Incompressibility.
            WetMovers(n);   // [sivi-govde]
            Project(n, Iterations);
            MoversStand();

            Lap(2);
            // 5. Exact non-penetration against the true surfaces (the iterations tracked them to first order), and the
            // velocities from the move.
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    Walls(scene, i, h, false);
                    MarkLeap(i);
                    if (_holds) Hold(i, h);
                    int k = 3 * i;
                    // [liquid] the move less what only freed it from an overlap
                    _v[k] = (_p[k] - _x[k] - _corr[k]) / h;
                    _v[k + 1] = (_p[k + 1] - _x[k + 1] - _corr[k + 1]) / h;
                    _v[k + 2] = (_p[k + 2] - _x[k + 2] - _corr[k + 2]) / h;
                }

                Array.Copy(_imp, 3 * Slots * from, _early, 3 * Slots * from, 3 * Slots * (to - from));
            });

            Lap(0);
            // 6. The real viscosity and surface tension.
            ViscosityAndTension(h);
            Lap(3);
            if (AirDrag) Drag(scene, h);
            Lap(4);
            if (_members == null) Compressed(this, n, -1, 1);
            else
                for (int m = 0; m < _members.Length; m++) Compressed(_members[m], n, m, _rests[m]);
            (_x, _q) = (_q, _x);   // where they stood, for the pushes' arms
            Array.Copy(_p, _x, 3 * n);
            if (_members == null)
            {
                Couple(this, -1, h, stepDt);
                BookWalls(this, -1, h);
                _dropReason = "fallen";
                Cull(scene);
                _dropReason = "";
            }
            else
                for (int m = 0; m < _members.Length; m++)
                {
                    Couple(_members[m], m, h, stepDt);
                    BookWalls(_members[m], m, h);
                }

            Lap(5);
        }

        /// <summary>What a liquid was pressed together by in this substep, and what went through its gates (only: whose of these particles count, −1 all; rest: its density at rest over these').</summary>
        private void Compressed(LiquidBody of, int n, int only, double rest)
        {
            double rho0 = RestDensity * rest, maxComp = 0, sumRho = 0;
            int interior = 0;
            for (int i = 0; i < n; i++)
            {
                if (only >= 0 && _of[i] != only) continue;
                maxComp = Math.Max(maxComp, _rho[i] / rho0 - 1);
                if (_nbCount[i] >= 26)
                {
                    sumRho += _rho[i];
                    interior++;
                }
            }

            of.MaxCompression = maxComp;
            of.MeanInteriorDensity = (interior > 0 ? sumRho / interior : rho0) * (only < 0 ? 1 : of.RestDensity / rho0);
            if (of._gates.Count > 0) PassGates(of, n, only);
        }

        /// <summary>
        /// [yuzey-gerilim-dogrulama] The line two particles push each other along: between where they stood at the step's start, as long as their
        /// separation now: central about those places, so the pushes turn the liquid no more than they move it. Along the predicted line
        /// (p_i − p_j) the velocity from the move, (p − x)/h, gained h·Σ v × Δ of spin each substep: a spinning drop compressed by its own cohesion spun
        /// faster and faster until it flew apart. Where the pair turned sharply in the substep (squeezed out under a landing part) its predicted
        /// line is kept: the old one would push across the film and let the part bounce.
        /// [sivi-basinc-surtunme] The arrangement a particle's pushes are evened by is taken along the same lines: along the predicted ones it was off
        /// by how far the flow had sheared them in the step, and the pressure times that is a shear stress: water under 50 mm of it was as if
        /// 500 times as viscous (p·h/ρ).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void Line(int k, int kj, ref double dx, ref double dy, ref double dz)
        {
            double ex = _x[k] - _x[kj], ey = _x[k + 1] - _x[kj + 1], ez = _x[k + 2] - _x[kj + 2];
            double e2 = ex * ex + ey * ey + ez * ez, d2 = dx * dx + dy * dy + dz * dz, dot = ex * dx + ey * dy + ez * dz;
            if (!(e2 > 1e-24 && dot > 0 && dot * dot > 0.9025 * e2 * d2)) return;   // within 18°
            double scale = Math.Sqrt(d2 / e2);
            dx = ex * scale;
            dy = ey * scale;
            dz = ez * scale;
        }

        /// <summary>
        /// [sivi-adim] How long before its end a substep's pushes are weighed (s): each pair's by how far apart the two stand that long after its start. A push weighed
        /// where the substep ends takes from the flow as a viscosity of p·h/ρ does, 500 times water's at 50 mm of depth and a millisecond, and more the longer the substep: sloshing water lost 0.5 % of
        /// critical damping for every millisecond of it. Weighed where it starts it takes nothing, and the particles, which nothing stills any more, quiver at 30 to
        /// 50 mm/s in still water. So it is a millisecond's worth whatever the substep.
        /// </summary>
        private const double LeanTime = 1e-3;

        private double _lean = 1;   // how far along the substep that is (1: at its end)

        /// <summary>[sivi-adim] <see cref="Line"/>, as long as it is <see cref="_lean"/> of the way along the substep: that length, or 0 where the predicted line is kept.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private double LineAt(int k, int kj, ref double dx, ref double dy, ref double dz)
        {
            double ex = _x[k] - _x[kj], ey = _x[k + 1] - _x[kj + 1], ez = _x[k + 2] - _x[kj + 2];
            double e2 = ex * ex + ey * ey + ez * ez, d2 = dx * dx + dy * dy + dz * dz, dot = ex * dx + ey * dy + ez * dz;
            if (!(e2 > 1e-24 && dot > 0 && dot * dot > 0.9025 * e2 * d2)) return 0;
            double was = Math.Sqrt(e2), at = was + _lean * (Math.Sqrt(d2) - was);
            if (!(at < _h)) return 0;
            double scale = at / was;
            dx = ex * scale;
            dy = ey * scale;
            dz = ez * scale;
            return at;
        }

        /// <summary>The density constraint, solved <paramref name="iterations"/> times on the predicted positions (Jacobi).</summary>
        private void Project(int n, int iterations)
        {
            double rho0 = RestDensity, m = Mass, eps = 1e-2 / (Spacing * Spacing);
            bool mixed = _members != null;   // [sivi-karismaz]
            double wallScale = m / (_s3 * rho0);
            double w0 = W(0);
            double tol = CompressionTolerance;
            if (_even.Length < 6 * n) _even = new double[2 * _x.Length];
            int cap = tol > 0 ? Math.Max(iterations, MaxIterations) : MoreRounds * iterations;
            LastIterations = cap;
            // [sivi-ilik-basinc] each particle's λ = −p·h²/ρ₀ gathered over the rounds: a round may take back what one before it gave, the
            // whole only pushes. The first gives a share of what the last substep came to. Each substep from nothing, and every round
            // only pushing, still water was pressed by its weight and thrown back a thousand times a second. [render-ilik] So was a
            // liquid solved to a tolerance until 25 December: as dense as asked, and each particle's pressure a fifth of the tank's off, so
            // that a cylinder on its floor was lifted by 1.01 to 1.30 of what it displaces, by where it stood. It goes on until it is there.
            bool found = false;
            int ids = 0;
            for (int i = 0; i < n; i++) ids = Math.Max(ids, _id[i] + 1);
            if (_lastLam.Length < ids) Array.Resize(ref _lastLam, ids + ids / 4);
            if (_sumLam.Length < n) _sumLam = new double[_x.Length / 3];
            if (_cAt.Length < n) (_cAt, _softAt, _gAt, _sAt) = (new double[_x.Length / 3], new double[_x.Length / 3], new double[_x.Length], new double[2 * _x.Length]);

            if (_mirrored) MirrorsFor(n);
            double begin = _lastLamStep > 0 ? BeginWith * _substep * _substep / (_lastLamStep * _lastLamStep) : 0;
            _lastLamStep = _substep;
#if NET7_0_OR_GREATER
            bool four = SimdReady;
#endif
            bool last = false, first = true, wide = false, leans = _lean < 1, over = false, stood = false, gone = false;
            int sweep = 0;
            // [cevrim-disi-sikisma] what a blow left it pressed together by is let go little by little (CatchUp), not thrown off in the next substep. (Only what is over what the
            // rounds mostly leave: that comes back each time, and let go as slowly it grew to 0.2 % in still water, and drops drew together and slid off early.) [render-patlama] And
            // where it is solved to a tolerance all the same: in a render's short steps a particle caught under a block that came down was thrown out at up to 24 m/s.
            bool eases = _slack == 0;
            double keep = eases ? Math.Exp(-_substep / CatchUp) : 0, dwell = 1 - Math.Exp(-_substep / Mostly);
            if (eases && _leftOver.Length < _lastLam.Length)
            {
                Array.Resize(ref _leftOver, _lastLam.Length);
                Array.Resize(ref _usual, _lastLam.Length);
            }

            // (On its own: two liquids solved together bring the two above with them, and what leapt in them was thrown.)
            if (eases && _leapt.Length < _lastLam.Length) Array.Resize(ref _leapt, _lastLam.Length);

            Action<int, int>? look = null, share = null, push = null;   // [per-takim] made once, not every round
            for (int it = 0; it < cap; it++)
            {
                (last, first, wide) = (it == cap - 1, it == 0, it == 1);   // [sivi-kaba-duzey]
                _wdAt = _wd;
                look ??= (from, to) =>
                {
                    if (first && _mirrored) Look(from, to);
                    for (int i = from; i < to; i++)
                    {
                        int k = 3 * i;
                        double px = _p[k], py = _p[k + 1], pz = _p[k + 2];
                        double sum = w0, gx = 0, gy = 0, gz = 0, g2 = 0;
                        double sxx = 0, syy = 0, szz = 0, sxy = 0, syz = 0, szx = 0;   // [sivi-yonsuz-basinc]
                        int cnt = _nbCount[i], whole = _nbWhole[i], b0 = i * MaxNeighbours, done = 0;
#if NET7_0_OR_GREATER
                        if (four)   // [sivi-hiz] four neighbours at once, bit for bit as below (LiquidBody.Simd.cs)
                        {
                            var all = new Around { Sum = w0 };
                            done = Around4(i, whole, m, rho0, ref all);
                            (sum, gx, gy, gz, g2) = (all.Sum, all.Gx, all.Gy, all.Gz, all.G2);
                            (sxx, syy, szz, sxy, syz, szx) = (all.Sxx, all.Syy, all.Szz, all.Sxy, all.Syz, all.Szx);
                        }
#endif
                        for (int a = done; a < cnt; a++)
                        {
                            int j = _nb[b0 + a], kj = 3 * j;
                            double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                            double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            _nbw[b0 + a] = 0;
                            if (r >= _h) continue;
                            WAndWd(r, out double wr, out double wdr);
                            double shows = a < whole ? 1 : _nbShows[b0 + a];
                            sum += shows * wr;
                            if (r < 1e-12) continue;
                            double f = shows * (wdr / r * m / rho0);
                            _nbw[b0 + a] = f;   // the correction below is at the same positions
                            double ex = f * dx, ey = f * dy, ez = f * dz;
                            if (leans)
                            {
                                double at = LineAt(k, kj, ref dx, ref dy, ref dz);   // [sivi-adim]
                                if (at > 0)
                                {
                                    WAndWd(at, out _, out wdr);
                                    _nbw[b0 + a] = f = shows * (wdr / at * m / rho0);
                                }
                            }
                            else Line(k, kj, ref dx, ref dy, ref dz);
                            sxx -= f * dx * dx;
                            syy -= f * dy * dy;
                            szz -= f * dz * dz;
                            sxy -= f * dx * dy;
                            syz -= f * dy * dz;
                            szx -= f * dz * dx;
                            gx += ex;
                            gy += ey;
                            gz += ez;
                            g2 += ex * ex + ey * ey + ez * ez;
                        }

                        if (_mirrored && _seenCount[i] > 0) AddImages(i, m, rho0, ref sum, ref gx, ref gy, ref gz, ref g2, ref sxx, ref syy, ref szz, ref sxy, ref syz, ref szx);   // [sivi-ayna-duvar]
                        double rho = m * sum;
                        for (int s = 0; s < Slots; s++)
                        {
                            int ws = i * Slots + s;
                            if (_wb[ws] == -1 && s > 0) break;   // (the bodies' slots fill in turn)
                            if (_wb[ws] == -1 || Mirrors(ws)) continue;
                            rho += m / _s3 * _wphi[ws];
                            gx += wallScale * _wg[3 * ws];
                            gy += wallScale * _wg[3 * ws + 1];
                            gz += wallScale * _wg[3 * ws + 2];
                        }

                        if (over)
                        {
                            int id = _id[i];
                            double left = Math.Max(0, rho / rho0 - (mixed ? _rests[_of[i]] : 1) - _slack);
                            if (_leapsWent) _rho[i] = rho;   // as it stands now
                            _leftOver[id] = Math.Min(left, Math.Max(_leapt[id] == 2 ? 0 : keep * _leftOver[id], left - _usual[id]));
                            if (_leapt[id] == 2 && _leftOver[id] < 0.01) _leapt[id] = 0;
                            _usual[id] += (left - _usual[id]) * dwell;
                            continue;
                        }

                        if (stood)   // [sessiz-birak] how dense it may stay: all but what the leaps pressed together
                        {
                            double by = rho / rho0;
                            _aim[i] = _leapt[_id[i]] == 2 ? by - Math.Min(_leftOver[_id[i]], Math.Max(0, by - (mixed ? _rests[_of[i]] : 1))) : by;
                            continue;
                        }

                        if (gone)
                        {
                            double gives = (mixed ? Gives(i, g2, gx * gx + gy * gy + gz * gz) : g2 + gx * gx + gy * gy + gz * gz) + eps, before = _goLam[i];
                            _goLam[i] = Math.Min(0, before - Eased[sweep % Eased.Length] * (rho / rho0 - _aim[i]) / gives);
                            _lam[i] = _goLam[i] - before;
                            Even(i, _lam[i], sxx, syy, szz, sxy, syz, szx);
                            continue;
                        }

                        _rho[i] = rho;
                        double c = rho / rho0 - 1 - _slack, soft = g2 + gx * gx + gy * gy + gz * gz + eps;
                        if (mixed) (c, soft) = (rho / rho0 - _rests[_of[i]] - _slack, Gives(i, g2, gx * gx + gy * gy + gz * gz) + eps);
                        if (eases) c -= (_leapt[_id[i]] == 2 ? 1 : keep) * _leftOver[_id[i]];   // (what a leap pressed together goes below, without speed)
                        if (wide)
                        {
                            (_cAt[i], _softAt[i]) = (c, soft);
                            (_gAt[k], _gAt[k + 1], _gAt[k + 2]) = (gx, gy, gz);
                            int s6 = 6 * i;
                            (_sAt[s6], _sAt[s6 + 1], _sAt[s6 + 2], _sAt[s6 + 3], _sAt[s6 + 4], _sAt[s6 + 5]) = (sxx, syy, szz, sxy, syz, szx);
                            continue;
                        }

                        double had = first ? 0 : _sumLam[i], now = Math.Min(0, first ? begin * _lastLam[_id[i]] : had - Eased[(found ? it - 2 : it - 1) % Eased.Length] * c / soft);
                        _lam[i] = now - had;
                        _sumLam[i] = now;
                        Even(i, _lam[i], sxx, syy, szz, sxy, syz, szx);
                    }
                };
                For(n, look);
                if (first && eases) EaseLeaps(n);

                if (wide)
                {
                    found = Coarse(n);
                    share ??= (from, to) =>
                    {
                        for (int i = from; i < to; i++)
                        {
                            double had = _sumLam[i], now = Math.Min(0, had + (found ? _wide[i] : -Eased[0] * _cAt[i] / _softAt[i]));
                            _lam[i] = now - had;
                            _sumLam[i] = now;
                            int s6 = 6 * i;
                            Even(i, _lam[i], _sAt[s6], _sAt[s6 + 1], _sAt[s6 + 2], _sAt[s6 + 3], _sAt[s6 + 4], _sAt[s6 + 5]);
                        }
                    };
                    For(n, share);
                }

                if (tol > 0 && it >= iterations - 1)
                {
                    if (StillPressed(n, keep) < tol)
                    {
                        LastIterations = it + 1;
                        for (int i = 0; i < n; i++) _sumLam[i] -= _lam[i];   // (found, and not given)
                        break;
                    }
                }

                // The correction, applied to a second copy of the positions (every particle's is computed from where the
                // others stood), so the walls are kept up in the same pass.
                if (_mirrored) TurnDistances();
                push ??= (from, to) =>
                {
                    for (int i = from; i < to; i++)
                    {
                        int k = 3 * i;
                        double px = _p[k], py = _p[k + 1], pz = _p[k + 2], li = _lam[i];
                        double ux = 0, uy = 0, uz = 0;
                        int cnt = _nbCount[i], b0 = i * MaxNeighbours, done = 0;
#if NET7_0_OR_GREATER
                        if (four) done = Pushed4(i, cnt, li, ref ux, ref uy, ref uz);   // [sivi-hiz]
#endif
                        for (int a = done; a < cnt; a++)
                        {
                            double w = _nbw[b0 + a];
                            if (w == 0) continue;
                            int j = _nb[b0 + a], kj = 3 * j;
                            double f = (li + _lam[j]) * w;
                            double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                            if (leans) LineAt(k, kj, ref dx, ref dy, ref dz);
                            else Line(k, kj, ref dx, ref dy, ref dz);
                            int p6 = 6 * i, q6 = 6 * j;
                            double cxx = _even[p6] + _even[q6], cyy = _even[p6 + 1] + _even[q6 + 1], czz = _even[p6 + 2] + _even[q6 + 2];
                            double cxy = _even[p6 + 3] + _even[q6 + 3], cyz = _even[p6 + 4] + _even[q6 + 4], czx = _even[p6 + 5] + _even[q6 + 5];
                            ux += f * dx + w * (cxx * dx + cxy * dy + czx * dz);
                            uy += f * dy + w * (cxy * dx + cyy * dy + cyz * dz);
                            uz += f * dz + w * (czx * dx + cyz * dy + czz * dz);
                        }

                        double light = 1;
                        if (mixed)
                        {
                            light = _lights[_of[i]];
                            ux *= light;
                            uy *= light;
                            uz *= light;
                        }

                        if (_mirrored && _seenCount[i] > 0) PushImages(i, li, light, ref ux, ref uy, ref uz);
                        for (int s = 0; s < Slots; s++)
                        {
                            int ws = i * Slots + s;
                            if (_wb[ws] == -1 && s > 0) break;
                            if (_wb[ws] == -1 || li == 0 || Mirrors(ws)) continue;
                            // Δx = λ ∇C with ∇C = (m / (s³ρ0)) ∇Φ: away from the solid (λ < 0).
                            double lw = li * light * wallScale, px2 = lw * _wg[3 * ws], py2 = lw * _wg[3 * ws + 1], pz2 = lw * _wg[3 * ws + 2];
                            AsItStood(ws, ref px2, ref py2, ref pz2);
                            ux += px2;
                            uy += py2;
                            uz += pz2;
                            _imp[3 * ws] += px2;
                            _imp[3 * ws + 1] += py2;
                            _imp[3 * ws + 2] += pz2;
                        }

                        double qx = px + ux, qy = py + uy, qz = pz + uz;
                        // The walls moved relative to the particle by its correction; keep it off them.
                        for (int s = 0; s < Slots; s++)
                        {
                            int ws = i * Slots + s;
                            if (_wb[ws] == -1 && s > 0) break;
                            if (_wb[ws] == -1) continue;
                            double nx = _wn[3 * ws], ny = _wn[3 * ws + 1], nz = _wn[3 * ws + 2];
                            double along = nx * ux + ny * uy + nz * uz;
                            double d = _wdAt[ws] + along;
                            if (d < _touch)
                            {
                                double push = _touch - d, ax = _wnWas[3 * ws] * push, ay = _wnWas[3 * ws + 1] * push, az = _wnWas[3 * ws + 2] * push;
                                qx += ax;
                                qy += ay;
                                qz += az;
                                _imp[3 * ws] += ax;
                                _imp[3 * ws + 1] += ay;
                                _imp[3 * ws + 2] += az;
                                d = _touch;
                            }

                            double moved = d - _wdAt[ws];
                            _wd[ws] = d;
                            if (_wfield[ws])
                            {
                                // First order along the move: Φ changes by ∇Φ·Δx (the push-out moved it along n).
                                _wphi[ws] += _wg[3 * ws] * ux + _wg[3 * ws + 1] * uy + _wg[3 * ws + 2] * uz
                                             + (_wg[3 * ws] * nx + _wg[3 * ws + 1] * ny + _wg[3 * ws + 2] * nz) * (moved - along);
                                if (_wphi[ws] < 0) _wphi[ws] = 0;
                            }
                            else PlanarSlot(ws);
                        }

                        if (!_mirrored) Corner(i * Slots);
                        _q[k] = qx;
                        _q[k + 1] = qy;
                        _q[k + 2] = qz;
                    }
                };
                For(n, push);

                (_p, _q) = (_q, _p);
                if (_moving > 0) GiveWay(wide && found);   // [sivi-govde]
                if (tol == 0 && it >= iterations - 1 && StillPressed(n, keep) < WellApart)   // [carpma-tur]
                {
                    LastIterations = it + 1;
                    break;
                }
            }

            if (_moving > 0) ShareTheRest();
            if (eases && Pressing(n))
            {
                Stand(n);
                (first, wide, stood) = (false, false, true);
                _wdAt = _wd;
                For(n, look!);
                (stood, gone) = (false, true);
                for (; sweep < LeapRounds; sweep++)
                {
                    _wdAt = _wd;
                    For(n, look!);
                    if (_mirrored) TurnDistances();
                    For(n, push!);
                    (_p, _q) = (_q, _p);
                }

                gone = false;
                Went(n);
            }

            if (eases)
            {
                (over, first, wide) = (true, false, false);
                _wdAt = _wd;
                For(n, look!);
            }

            _pressed = found ? Pressed(n) : 0;
            for (int i = 0; i < n; i++) _lastLam[_id[i]] = _sumLam[i];
        }

        /// <summary>
        /// [sivi-ilik-basinc] The share of the last substep's pressure the next begins with, and of a round's correction that is taken. Measured on a
        /// sloshing tank, a still one and a weightless block together: all three hold from 0.3 to 0.5 and from 0.35 to 0.5; the
        /// quiver grows from a share of 0.6 on (the pressure lags behind the flow and feeds it), and the rounds run away at 0.7.
        /// [sivi-sikisma] What it does not begin with is found anew each substep, from how far the water stands pressed together: the more its rounds take, the
        /// less that is. A larger share, then a small one and a middling one (as Chebyshev's steps: each quiets what the one before stirred) leave 50 mm of
        /// water in 2 mm particles 1.6 % too dense for 2.0. With 1, 0.4 and 0.7 it is 1.2 %, but a puddle of 1.7 mL quivers for a second and a half. [sivi-kaba-duzey]
        /// The wide part of it no share could take is found on coarse nodes now (Coarse), and what is left to these is rough.
        /// </summary>
        private const double BeginWith = 0.4;

        /// <summary>(of the density at rest) By how much the particle most pressed together is too dense where the last round found them, over what a blow left it that is let go little by little.</summary>
        private double StillPressed(int n, double keep)
        {
            bool mixed = _members != null, eases = _slack == 0;
            double worst = 0;
            for (int i = 0; i < n; i++)
                worst = Math.Max(worst, _rho[i] / RestDensity - (mixed ? _rests[_of[i]] : 1) - (eases ? (_leapt[_id[i]] == 2 ? 1 : keep) * _leftOver[_id[i]] : 0));
            return worst;
        }

        private static readonly double[] Eased = { 0.7, 0.4, 0.5 };

        private double[] _lastLam = Array.Empty<double>(), _sumLam = Array.Empty<double>();   // by lasting number; by place
        private double _substep, _lastLamStep;
        /// <summary>Over how long what the rounds leave is what they mostly leave (s).</summary>
        private const double Mostly = 0.1;

        private double[] _leftOver = Array.Empty<double>(), _usual = Array.Empty<double>();   // by lasting number: how much more too dense than it mostly is the last substep left it; and that

        /// <summary>
        /// Brings a freshly poured liquid to rest before the world starts, as if it had been poured a moment earlier: it is
        /// stepped under gravity against its containers (held where they stand) with its motion damped each step, until over
        /// the last 25 ms no particle went a quarter of the spacing and on average they went under 1 % of it (at most 0.4 s).
        /// It then starts still, at its real density, carrying its own weight in hydrostatic balance.
        /// </summary>
        /// <remarks>
        /// The rest is judged by how far the particles went, as the running liquid's sleep is: at rest each step's gravity
        /// kick (g·h) and the incompressibility projection that takes it back leave a step-to-step speed of ~25 mm/s that
        /// never falls below a speed threshold, and a few particles at the free surface and in corners keep quivering by
        /// up to a millimetre, while the body of the liquid stays where it is.
        /// </remarks>
        public void Settle(PhysicsScene scene, double maxTime = 0.4)
        {
            _poolBuilt = -1;   // [per-takim] they move: the pools are found again
            if (Count == 0) return;
            // At the step it will run with: the resting state of a 0.1 ms liquid is not that of a 1 ms one. [perf] A finer
            // step first comes to rest at 1 ms (a tenth of the substeps; less where its surface tension asks), then settles at its own until it rests there too
            // (at least 30 ms of it): the 41 000 particles of the boiling-water example took 52 s to settle at 0.1 ms.
            double h = Math.Min(1e-3, LongestStep()), coarse = Math.Min(1e-3, Bears * WaveStep());   // [sivi-ince-adim] laid down in steps its surface tension bears
            if (h < 0.999 * coarse)
            {
                // [sivi-hiz] There it only has to lie down: to a per cent of compression (forty rounds a step took its pressure to the tolerance, for
                // half of a render's time), and until what still moves is the quivering that never ends. A glass of water left so stirs no more
                // when the world starts, its middle within two thousandths of its depth of where it comes to stand.
                double tolerance = CompressionTolerance;
                if (tolerance > 0) CompressionTolerance = Math.Max(tolerance, LayTo);
                double lay = SettleAt(scene, coarse, maxTime, true);
                CompressionTolerance = tolerance;
                LastSettleSeconds = lay + SettleAt(scene, h, Math.Max(0.03, maxTime - lay), true);
            }
            else LastSettleSeconds = SettleAt(scene, h, maxTime, false);

            Array.Clear(_v, 0, 3 * Count);
            foreach (var l in _members ?? new[] { this })
            {
                l._forces.Clear();
                l._torques.Clear();
            }

            foreach (var b in _near) _poses[b] = (b.Position, b.Orientation, 0);
        }

        /// <summary>
        /// Steps the liquid at <paramref name="h"/> with its motion damped each step until over the last 25 ms no particle
        /// went a quarter of the spacing and on average they went under 1 % of it (at least 30 ms, at most
        /// <paramref name="maxTime"/>); the time it took (s). With <paramref name="quivers"/> it is at rest at a fortieth of the
        /// spacing on average already, as much as a still glass of water's particles quiver.
        /// </summary>
        private double SettleAt(PhysicsScene scene, double h, double maxTime, bool quivers)
        {
            int maxSteps = (int)Math.Ceiling(maxTime / h), minSteps = (int)Math.Ceiling(0.03 / h);
            int window = Math.Max(1, (int)Math.Ceiling(0.025 / h));
            double keep = Math.Pow(0.6, h / 1e-3);   // the same damping per millisecond at any step
            int ids = 0;
            for (int i = 0; i < Count; i++) ids = Math.Max(ids, _id[i] + 1);
            var mark = new double[3 * ids];   // positions at the window's start, by lasting number
            void Mark()
            {
                for (int i = 0; i < Count; i++)
                {
                    int j = 3 * _id[i], k = 3 * i;
                    mark[j] = _x[k];
                    mark[j + 1] = _x[k + 1];
                    mark[j + 2] = _x[k + 2];
                }
            }

            (double Worst, double Mean) Moved()
            {
                double far = 0, sum = 0;
                for (int i = 0; i < Count; i++)
                {
                    int j = 3 * _id[i], k = 3 * i;
                    double dx = _x[k] - mark[j], dy = _x[k + 1] - mark[j + 1], dz = _x[k + 2] - mark[j + 2];
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    far = Math.Max(far, d);
                    sum += d;
                }

                return (far, sum / Math.Max(1, Count));
            }

            Gather(scene, h);
            Mark();
            _moving = 0;   // what holds it stands still meanwhile
            int steps = 0;
            for (int k = 0; k < maxSteps; k++)
            {
                for (int b = 0; b < _near.Count; b++) _start[b] = _now[b] = (_near[b].Position, _near[b].Orientation);
                Substep(scene, h, h);
                steps = k + 1;
                for (int i = 0; i < 3 * Count; i++) _v[i] *= keep;   // quasi-static: the pour's sloshing is gone by the time the world starts
                if ((k + 1) % window != 0) continue;
                var (worst, all) = Moved();
                SettleTrace?.Invoke(k + 1, worst, all);
                if (k + 1 >= minSteps && (worst < 0.25 * Spacing && all < 0.01 * Spacing || quivers && all < 0.025 * Spacing)) break;
                Mark();
            }

            return steps * h;
        }

        /// <summary>[perf] Chunks of 32 or more, about eight per core: since a chunk is taken with one atomic add, finer chunks balance the slower cores better (dam break −6 %).</summary>
        private static int Chunk(int n) => Math.Max(32, n / (8 * Environment.ProcessorCount) + 1);

        /// <summary>
        /// [sivi-hiz] The cores a liquid of <see cref="WideFrom"/> particles or more is shared by (0: the solver's eight). A render's fine liquid has
        /// passes of milliseconds, long enough for all of them: 42 000 particles took 41 ms a step on eight threads and 21 on twenty three.
        /// The result is the same on any number.
        /// </summary>
        public int Cores { get; set; }

        private const int WideFrom = 8000;

        private const double LayTo = 0.01;   // how far a liquid that lies down may be compressed meanwhile

        /// <summary>
        /// A pass over the particles [0, n) on every core: on the solver's work team, which stays awake between the
        /// passes of a step (Mechanics/WorkTeam.cs), or on the thread pool when the team is busy with another liquid.
        /// </summary>
        private void For(int n, Action<int, int> body)
        {
            int chunk = Chunk(n);
            if ((Cores > 0 && n >= WideFrom ? WorkTeam.Wide(Cores) : WorkTeam.Shared).RunOrWait(n, chunk, body)) return;
            Parallel.ForEach(Partitioner.Create(0, n, chunk), range => body(range.Item1, range.Item2));
        }

        /// <summary>
        /// The walls near particle i: ground, and the nearest bodies within the kernel's reach, each with its distance,
        /// outward normal and surface velocity. With <paramref name="sweep"/>, the move from the last position may not cross
        /// a solid (continuous collision in the body's frame).
        /// </summary>
        private void Walls(PhysicsScene scene, int i, double h, bool sweep)
        {
            int k = 3 * i;
            var p = new Vec3(_p[k], _p[k + 1], _p[k + 2]);
            int s0 = i * Slots;
            if (sweep)
                for (int s = 0; s < Slots; s++) _wb[s0 + s] = -1;
            double reach = _h;
            var from = new Vec3(_x[k], _x[k + 1], _x[k + 2]);
            // [liquid] Of a push-out of touch − d along a wall's normal n, the part that stops the particle against the wall
            // (its speed along n brought to the wall's, u·n: an inelastic contact) is a push, the rest only frees it from an
            // overlap: a particle a wall moved into, one caught between a sinking block and the floor of its glass. As a push
            // that rest became speed and a push back on the wall each substep: a steel block sinking onto the floor of a glass
            // of water threw a trapped particle out at 27 m/s and leapt 10 cm out of the glass itself.
            double Freed(Vec3 at, Vec3 n, Vec3 wall, double amount)
            {
                double vn = (at.X - from.X - _corr[k]) * n.X + (at.Y - from.Y - _corr[k + 1]) * n.Y + (at.Z - from.Z - _corr[k + 2]) * n.Z;
                double excess = Math.Max(0, amount - Math.Max(0, wall.Dot(n) * h - vn));
                _corr[k] += n.X * excess;
                _corr[k + 1] += n.Y * excess;
                _corr[k + 2] += n.Z * excess;
                return excess;
            }

            int caught = i < _caught.Length ? _caught[i] - 1 : -1;
            var low = caught >= 0 ? _low[i] : (On: -1, High: _touch);   // [ince-aralik]

            // Ground.
            if (scene.GroundEnabled)
            {
                double gz = scene.GroundHeight(p.X, p.Y), touch = low.On == -2 ? low.High : _touch;
                var gn = scene.GroundNormal(p.X, p.Y);
                double d = (p.Z - gz) * gn.Z;
                if (d < touch)
                {
                    double push = touch - d;
                    double stop = push - Freed(p, gn, Vec3.Zero, push);
                    _gstop[k] += gn.X * stop;   // [enerji-momentum] what stops it is the ground's push
                    _gstop[k + 1] += gn.Y * stop;
                    _gstop[k + 2] += gn.Z * stop;
                    p += gn * push;
                }

                d = Math.Max(d, _touch);

                if (sweep && d < reach)
                {
                    SetSlot(s0, -2, d, gn, Vec3.Zero);
                    _wdWas[s0] = Math.Max(0, d - (p - from).Dot(gn));
                    PlanarSlot(s0);
                }
            }

            double moved = (p - from).Length;
            for (int b = 0; b < _near.Count; b++)
            {
                if (b == caught)
                {
                    // [ince-aralik] it goes out from under it, not into the floor; what presses it presses the face over it all the same
                    int under = sweep ? FreeSlot(s0) : -1;
                    if (under < 0) continue;
                    SetSlot(under, b, _touch, _over[i], SurfaceSpeed(b, p - _over[i] * _touch));
                    Stood(under, b, from, p, Vec3.Zero);
                    PlanarSlot(under);
                    continue;
                }

                var body = _near[b];
                var shape = _nearShape[b];
                var field = _nearField[b];
                var (bx, bq) = _now[b];
                // Far from this body (the box of its solid in its own frame, plus the kernel's reach and this move):
                // nothing to do.
                var le = bq.InverseRotate(p - bx);
                double m = reach + moved;
                Vec3 blo = _nearLo[b], bhi = _nearHi[b];
                if (le.X < blo.X - m || le.Y < blo.Y - m || le.Z < blo.Z - m || le.X > bhi.X + m || le.Y > bhi.Y + m || le.Z > bhi.Z + m)
                    continue;

                var push = Vec3.Zero;
                if (sweep)
                {
                    // Continuous: from where it was (in the body as it stood then) to where it would go (in the body now).
                    var (sx, sq) = _start[b];
                    var ls = sq.InverseRotate(new Vec3(_x[k], _x[k + 1], _x[k + 2]) - sx);
                    var dl = le - ls;
                    double len = dl.Length;
                    // A solid can only be crossed when the clearances at both ends together are shorter than the move (the
                    // distance changes by at most the distance moved): most particles skip the exact ray.
                    bool maybe = len > 1e-9 && (shape.Kind == ShapeKind.Mesh || ClosestOnSegment(ls, dl, len) < shape.BoundingRadius + _touch);
                    if (maybe)
                    {
                        double slack = 2 * _touch + 4 * (field?.Cell ?? 0);
                        double ds = Distance(field, body, shape, ls, double.MaxValue, out double dsv, out _) ? dsv : double.MaxValue;
                        double de = Distance(field, body, shape, le, double.MaxValue, out double dev, out _) ? dev : double.MaxValue;
                        // Started inside: the push-out below frees it by the nearest face instead.
                        maybe = ds >= 0 && ds + de <= len + slack;
                    }

                    if (maybe)
                    {
                        var dir = dl / len;
                        if (body.RaycastSolid(shape, ls, dir, len, out double t, out var nl))
                        {
                            var hit = ls + dir * t;
                            var stopped = le + nl * ((hit - le).Dot(nl) + _touch);
                            var np = bx + bq.Rotate(stopped);
                            // [malzeme-sicaklik] Of the move back in front of the face, only what stops the particle against
                            // it is a push; the rest frees it, as the push-out below. Booked whole, a particle caught under a
                            // block landing on a glass's floor was put back under the face every substep and its whole
                            // move pushed the block: 70 N on a 62 g block that came down at 0.5 m/s, sent back up at 1 m/s.
                            var sn = bq.Rotate(nl);
                            var wall = SurfaceSpeed(b, bx + bq.Rotate(hit));
                            push += np - p - sn * Freed(p, sn, wall, (np - p).Dot(sn));
                            p = np;
                        }
                    }
                }

                double dist = double.PositiveInfinity;
                var nw = Vec3.UnitZ;
                bool near = shape.Kind == ShapeKind.Mesh || (p - bx).LengthSquared <= (shape.BoundingRadius + reach) * (shape.BoundingRadius + reach);
                if (near)
                {
                    var local = bq.InverseRotate(p - bx);
                    if (Face(field, body, shape, local, reach, out double sd, out var nlocal))
                    {
                        // [liquid] The contact itself is with the true solid. A field's interpolated distance runs short in
                        // a concave corner (a tank's floor meeting its walls) and its gradient turns from cell to cell
                        // there, so a particle resting in the corner was pushed off a wall it did not touch, a different
                        // way every step: the liquid never came to rest. The field still gives the pressure (Φ).
                        bool exact = field != null && sd < _touch + 2 * field.Cell;
                        if (exact)
                        {
                            if (body.SignedDistanceSolid(shape, local, reach, out double ed, out var en) && ed < reach)
                            {
                                sd = ed;
                                nlocal = en;
                            }
                            else sd = reach;
                        }

                        dist = sd;
                        nw = bq.Rotate(Turned(field, local, nlocal, ref dist));
                        // A corner touches on two or three faces: each push frees it from the nearest one in turn.
                        double touch = b == low.On ? low.High : _touch;
                        for (int pass = 0; dist < touch && pass < 3; pass++)
                        {
                            var np = p + nw * (touch - dist);
                            var wall = SurfaceSpeed(b, p - nw * dist);
                            push += np - p - nw * Freed(p, nw, wall, touch - dist);
                            p = np;
                            dist = touch;
                            if (!exact) break;
                            local = bq.InverseRotate(p - bx);
                            if (!body.SignedDistanceSolid(shape, local, reach, out double ed, out var en)) break;
                            en = Turned(field, local, en, ref ed);
                            if (ed >= touch) break;
                            dist = ed;
                            nw = bq.Rotate(en);
                        }

                        dist = Math.Max(dist, _touch);
                    }
                }

                if (dist >= reach && push.LengthSquared == 0) continue;
                if (!sweep)
                {
                    p += BookPush(i, b, push);
                    continue;
                }

                // The nearest bodies keep a slot (pressure, viscosity and the reaction of their pushes).
                int slot = FreeSlot(s0);
                if (slot < 0)
                {
                    int far = s0 + 1;
                    for (int s = s0 + 2; s < s0 + _faces; s++)
                        if (_wd[s] >= _wd[far]) far = s;
                    if (Math.Min(dist, reach) < _wd[far])
                    {
                        slot = far;
                        Spill(i, _wb[far], new Vec3(_imp[3 * far], _imp[3 * far + 1], _imp[3 * far + 2]));
                    }
                }

                if (slot < 0)
                {
                    Spill(i, b, push);
                    continue;
                }

                var surface = dist >= reach ? Vec3.Zero : SurfaceSpeed(b, p - nw * dist);
                SetSlot(slot, b, Math.Min(dist, reach), nw, surface);
                Stood(slot, b, from, p, Vec3.Zero);
                if (_mirrored)
                {
                    PlanarSlot(slot);
                    if (field != null && dist < reach) MoreFaces(s0, b, field, from, p, dist, nw);
                }
                else if (field != null && !field.TwoSided && Sample(field, field.Phi, bq.InverseRotate(p - bx), out double fphi, out var fg))
                {
                    var gw = bq.Rotate(fg);
                    _wfield[slot] = true;
                    _wphi[slot] = fphi;
                    _wg[3 * slot] = gw.X;
                    _wg[3 * slot + 1] = gw.Y;
                    _wg[3 * slot + 2] = gw.Z;
                }
                else PlanarSlot(slot);
                double ix = push.X, iy = push.Y, iz = push.Z;
                AsItStood(slot, ref ix, ref iy, ref iz);
                p += new Vec3(ix, iy, iz) - push;
                _imp[3 * slot] = ix;
                _imp[3 * slot + 1] = iy;
                _imp[3 * slot + 2] = iz;
            }

            _p[k] = p.X;
            _p[k + 1] = p.Y;
            _p[k + 2] = p.Z;
            if (sweep)
            {
                if (_mirrored) KeepStanding(s0, from, p);
                else
                {
                    Shadow(s0);
                    Corner(s0);
                }
            }
        }

        /// <summary>
        /// A wall's density map counts the whole half-space behind it as solid. A second wall facing the same way further
        /// back (the arm behind a glass's 2.5 mm wall, the table under a bowl's floor) lies inside that half-space: counting
        /// it too would double the wall's push. It keeps its slot for the reaction of contacts, without pressure. Walls at
        /// an angle to each other (a corner) both count.
        /// </summary>
        private void Shadow(int s0)
        {
            for (int a = 0; a < Slots; a++)
            {
                int wa = s0 + a;
                if (_wb[wa] == -1 || _wd[wa] >= _h) continue;
                for (int b = 0; b < Slots; b++)
                {
                    int wb = s0 + b;
                    if (a == b || _wb[wb] == -1 || _wb[wb] == _wb[wa] || _wfield[wb] || _wd[wb] >= _h || _wd[wb] < _wd[wa]) continue;
                    double dot = _wn[3 * wa] * _wn[3 * wb] + _wn[3 * wa + 1] * _wn[3 * wb + 1] + _wn[3 * wa + 2] * _wn[3 * wb + 2];
                    if (dot > 0.5)
                    {
                        _wd[wb] = _h;
                        PlanarSlot(wb);
                    }
                }
            }
        }

        /// <summary>
        /// [sivi-kose-yogunluk] Two walls at an angle stand for the liquid behind each of them, and what lies behind both was counted
        /// twice: in a tank's corner the water stood 2 to 4 % thinner than in its middle, rose there as if it were warm, and a still
        /// tank went round and round at a few millimetres a second. Behind both of two walls square to each other lies the product
        /// of their shares (exact for a Gaussian kernel, within 0.002 of the whole for this one), behind facing ones nothing.
        /// </summary>
        private void Corner(int s0)
        {
            Span<int> at = stackalloc int[Slots];
            int n = 0;
            for (int s = 0; s < Slots; s++)
                if (_wb[s0 + s] != -1 && !_wfield[s0 + s] && _wphi[s0 + s] > 0) at[n++] = s0 + s;
            if (n < 2) return;
            double Both(int a, int b) => Math.Max(0, Math.Min(1, 1 + _wn[3 * a] * _wn[3 * b] + _wn[3 * a + 1] * _wn[3 * b + 1] + _wn[3 * a + 2] * _wn[3 * b + 2]));
            Span<double> phi = stackalloc double[Slots], keep = stackalloc double[Slots];
            for (int a = 0; a < n; a++) phi[a] = _wphi[at[a]];
            double sum = 0, all = 0, three = n == 3 ? Both(at[0], at[1]) * Both(at[1], at[2]) * Both(at[0], at[2]) : 0;
            for (int a = 0; a < n; a++)
            {
                sum += phi[a];
                keep[a] = 1;
                for (int b = 0; b < n; b++)
                    if (b != a) keep[a] -= Both(at[a], at[b]) * phi[b];
                if (three > 0) keep[a] += three * phi[(a + 1) % 3] * phi[(a + 2) % 3];
                all += phi[a] * (1 + keep[a]) / 2;   // each pair's share taken half from either
            }

            if (three > 0) all -= three * phi[0] * phi[1] * phi[2] / 2;
            for (int a = 0; a < n; a++)
            {
                int ws = at[a];
                _wphi[ws] = phi[a] * all / sum;
                double g = Math.Max(0, keep[a]);
                _wg[3 * ws] *= g;
                _wg[3 * ws + 1] *= g;
                _wg[3 * ws + 2] *= g;
            }
        }

        private static double ClosestOnSegment(Vec3 a, Vec3 d, double len)
        {
            double f = Math.Max(0, Math.Min(1, -a.Dot(d) / (len * len)));
            return (a + d * f).Length;
        }

        /// <summary>Diagnostics: particle i's wall slots after the last substep (body, distance, normal, Φ, field).</summary>
        internal string DebugSlots(int i)
        {
            var sb = new System.Text.StringBuilder();
            for (int s = 0; s < Slots; s++)
            {
                int ws = i * Slots + s;
                if (_wb[ws] == -1) continue;
                sb.Append($"[{(_wb[ws] == -2 ? "ground" : "b" + _wb[ws])} d={_wd[ws] * 1000:F2} n=({_wn[3 * ws]:F2},{_wn[3 * ws + 1]:F2},{_wn[3 * ws + 2]:F2}) Φ={_wphi[ws]:F3}{(_wfield[ws] ? " field" : "")}] ");
            }

            sb.Append($"ρ/ρ0={_rho[i] / RestDensity:F3} nb={_nbCount[i]}");
            return sb.ToString();
        }

        /// <summary>A flat face at the slot's distance: Φ(d) from the half-space table, ∇Φ = −A(d) n.</summary>
        private void PlanarSlot(int ws)
        {
            WallKernel(_wd[ws], out double phi, out double area);
            _wfield[ws] = false;
            _wphi[ws] = phi;
            _wg[3 * ws] = -area * _wn[3 * ws];
            _wg[3 * ws + 1] = -area * _wn[3 * ws + 1];
            _wg[3 * ws + 2] = -area * _wn[3 * ws + 2];
        }

        private void SetSlot(int ws, int body, double d, Vec3 n, Vec3 v)
        {
            _wb[ws] = body;
            _wd[ws] = d;
            _wn[3 * ws] = n.X;
            _wn[3 * ws + 1] = n.Y;
            _wn[3 * ws + 2] = n.Z;
            _wv[3 * ws] = v.X;
            _wv[3 * ws + 1] = v.Y;
            _wv[3 * ws + 2] = v.Z;
            _wdWas[ws] = d;
            _wnWas[3 * ws] = n.X;
            _wnWas[3 * ws + 1] = n.Y;
            _wnWas[3 * ws + 2] = n.Z;
        }

        // [sivi-basinc-surtunme] each slot's distance and normal as they stood at the substep's start, the particle where it was and the wall too
        private double[] _wdWas = Array.Empty<double>(), _wnWas = Array.Empty<double>();
        private double[] _early = Array.Empty<double>();   // the pushes given at the start's places (the rest: the pulls and the drag at the end's)
        private bool[] _nearCurved = Array.Empty<bool>();

        /// <summary>
        /// [sivi-basinc-surtunme] How far a slot's wall was and which way it faced when the substep began. A wall pushes along that, as two particles
        /// push along the line between where they stood: along its normal at the end, met by a particle still at the start, the pressure of water going
        /// round with its vessel braked it by the turn of a step (210 µN·m on 190 ml at 4 rad/s), and so it did water going round in a still glass.
        /// </summary>
        private void Stood(int ws, int b, Vec3 from, Vec3 p, Vec3 off)
        {
            var (sx, sq) = _start[b];
            var (bx, bq) = _now[b];
            int t = 3 * ws;
            Vec3 was = sq.InverseRotate(from - sx), at = bq.InverseRotate(p - bx), n = bq.InverseRotate(new Vec3(_wn[t], _wn[t + 1], _wn[t + 2]));
            double d = _wd[ws];
            // a curved wall's own change over the way, by the same measure at both ends (off: the point a further face is seen from)
            if (_nearField[b] is { Turn: { } } turning)
            {
                // [yuz-donusu] its faces' distances along the way, its normal as it turned
                if (Distance(turning, _near[b], _nearShape[b], at + off, 2 * _h, out double e1, out _) && Distance(turning, _near[b], _nearShape[b], was + off, 2 * _h, out double e0, out _))
                {
                    Turned(turning, at + off, n, ref e1);
                    var before = Turned(turning, was + off, n, ref e0);
                    d += e0 - off.Dot(before) - (e1 - off.Dot(n));
                    n = before;
                }
                else d -= (at - was).Dot(n);
            }
            else if (_nearCurved[b] && Distance(_nearField[b], _near[b], _nearShape[b], at + off, _h, out double d1, out var n1)
                && Distance(_nearField[b], _near[b], _nearShape[b], was + off, _h, out double d0, out var n0) && n0.Dot(n1) > 0.95)
            {
                d += d0 - off.Dot(n0) - (d1 - off.Dot(n1));
                n = (n + n0 - n1).Normalized();
            }
            else d -= (at - was).Dot(n);

            _wdWas[ws] = Math.Max(0, d);
            n = sq.Rotate(n);
            _wnWas[t] = n.X;
            _wnWas[t + 1] = n.Y;
            _wnWas[t + 2] = n.Z;
        }

        /// <summary>A push of a slot's wall turned as its normal turns back to where it stood at the substep's start.</summary>
        private void AsItStood(int ws, ref double x, ref double y, ref double z)
        {
            int t = 3 * ws;
            double nx = _wn[t], ny = _wn[t + 1], nz = _wn[t + 2], mx = _wnWas[t], my = _wnWas[t + 1], mz = _wnWas[t + 2];
            double wx = ny * mz - nz * my, wy = nz * mx - nx * mz, wz = nx * my - ny * mx;
            if (wx == 0 && wy == 0 && wz == 0) return;
            double ax = wy * z - wz * y, ay = wz * x - wx * z, az = wx * y - wy * x;
            x += ax;
            y += ay;
            z += az;
        }

        // [sivi-kose-itis] this substep's pushes of the walls a particle has no slot for: in a tank's corner it touches three bodies and has
        // slots for two, and the third's push was given to neither the body nor the books
        private readonly List<(int Particle, int Body, Vec3 Push)> _spilled = new List<(int, int, Vec3)>();

        /// <summary>
        /// The order the spilled pushes are summed in. One body can push a particle twice in a step, in a round and after the last: those two by the pushes themselves,
        /// or their order, and the sum's last bit, would be the threads'.
        /// </summary>
        internal static int InTurn((int Particle, int Body, Vec3 Push) a, (int Particle, int Body, Vec3 Push) b)
        {
            int by = a.Particle.CompareTo(b.Particle);
            if (by == 0) by = a.Body.CompareTo(b.Body);
            if (by == 0) by = a.Push.X.CompareTo(b.Push.X);
            if (by == 0) by = a.Push.Y.CompareTo(b.Push.Y);
            return by == 0 ? a.Push.Z.CompareTo(b.Push.Z) : by;
        }

        private void Spill(int i, int b, Vec3 push)
        {
            if (push.LengthSquared == 0) return;
            lock (_spilled) _spilled.Add((i, b, push));
        }

        /// <summary>A push from body b in the final contact pass: booked on that body's slot (or a free one) for the reaction. What turning it as the wall stood adds.</summary>
        private Vec3 BookPush(int i, int b, Vec3 push)
        {
            if (push.LengthSquared == 0) return Vec3.Zero;
            int s0 = i * Slots;
            for (int s = 1; s < _faces; s++)
            {
                int ws = s0 + s;
                if (_wb[ws] != b && _wb[ws] != -1) continue;
                if (_wb[ws] == -1)
                {
                    SetSlot(ws, b, _h, push / push.Length, Vec3.Zero);   // no pressure from it: it was not within reach when the pressure was solved
                    _wfield[ws] = false;
                    _wphi[ws] = 0;
                    _wg[3 * ws] = _wg[3 * ws + 1] = _wg[3 * ws + 2] = 0;
                }

                double x = push.X, y = push.Y, z = push.Z;
                AsItStood(ws, ref x, ref y, ref z);
                _imp[3 * ws] += x;
                _imp[3 * ws + 1] += y;
                _imp[3 * ws + 2] += z;
                return new Vec3(x, y, z) - push;
            }

            Spill(i, b, push);
            return Vec3.Zero;
        }

        /// <summary>
        /// [phys] Newton's third law: every push a wall gave a particle (pressure and contact) pushes the body back. Summed
        /// over the substeps as an average force and moment over the liquid's step.
        /// </summary>
        // [shared] how many particles touch each body now: the face the liquid wets (for the heat it takes away)
        private readonly Dictionary<SceneBody, int> _wet = new Dictionary<SceneBody, int>();

        /// <summary>[shared] The surface of <paramref name="body"/> the liquid wets now (m²): each particle touching it covers a spacing² of its face.</summary>
        public double WettedArea(SceneBody body) => _wet.TryGetValue(body, out int n) ? n * Spacing * Spacing : 0;

        /// <summary>
        /// [e-render-fizik] Where the liquid wets a body: the particles that touched it at its last coupling (world, m), one for
        /// each patch of a spacing squared <see cref="WettedArea"/> counts.
        /// </summary>
        public void WetPoints(SceneBody body, List<Vec3> into)
        {
            if (!_wet.ContainsKey(body)) return;
            int b = _near.IndexOf(body);
            if (b < 0) return;
            for (int i = 0; i < Count; i++)
                for (int s = 1; s < Slots; s++)
                    if (i * Slots + s < _wb.Length && _wb[i * Slots + s] == b)
                    {
                        into.Add(new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]));
                        break;
                    }
        }

        private void Couple(LiquidBody of, int only, double h, double stepDt)
        {
            of._wet.Clear();
            foreach (var g in of._faces6.Values) Array.Clear(g, 0, 36);   // [yuzen-titreme]
            if (_near.Count == 0) return;
            int nb = _near.Count;
            if (_pushForce.Length < nb)
            {
                _pushForce = new Vec3[nb];
                _pushMoment = new Vec3[nb];
                _pushTouched = new bool[nb];
                _pushWet = new int[nb];
            }

            // [per-takim] kept from step to step, cleared for the bodies near now
            var force = _pushForce;
            var moment = _pushMoment;
            var touched = _pushTouched;
            var wet = _pushWet;
            Array.Clear(force, 0, nb);
            Array.Clear(moment, 0, nb);
            Array.Clear(touched, 0, nb);
            Array.Clear(wet, 0, nb);
            double scale = of.Mass / (h * stepDt);
            of._pressSubsteps++;
            for (int i = 0; i < Count; i++)
            {
                if (only >= 0 && _of[i] != only) continue;
                for (int s = 1; s < Slots; s++)
                {
                    int ws = i * Slots + s, b = _wb[ws];
                    if (b < 0) continue;
                    bool again = false;
                    for (int t = 1; t < s; t++) again |= _wb[i * Slots + t] == b;
                    if (!again) wet[b]++;   // a body it is by on two faces it wets once
                    var imp = new Vec3(_imp[3 * ws], _imp[3 * ws + 1], _imp[3 * ws + 2]);
                    bool first = _wd[ws] < Spacing;   // [render] lying against the face (the first layer, at about half a spacing)
                    if (imp.LengthSquared == 0 && !first) continue;
                    var at = new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]);
                    var n = new Vec3(_wn[3 * ws], _wn[3 * ws + 1], _wn[3 * ws + 2]);
                    if (first && !_near[b].IsStatic) of.NoteFace(_near[b], at - _now[b].X, n);
                    if (imp.LengthSquared == 0)
                    {
                        Press(of, i, b, at, n, _wd[ws], Vec3.Zero, true);
                        continue;
                    }

                    var f = imp * -scale;
                    force[b] += f;
                    if (DivergenceFree) moment[b] += (at - _now[b].X).Cross(f);
                    else
                    {
                        // what each turned the liquid by: a push where the particle stood at the start, a pull or a drag where it is
                        var early = new Vec3(_early[3 * ws], _early[3 * ws + 1], _early[3 * ws + 2]) * -scale;
                        moment[b] += (new Vec3(_q[3 * i], _q[3 * i + 1], _q[3 * i + 2]) - _start[b].X).Cross(early) + (at - _now[b].X).Cross(f - early);
                    }

                    touched[b] = true;
                    Press(of, i, b, at, n, _wd[ws], f, first);
                }
            }

            // [sivi-kose-itis] in the particles' order, however the threads came by them
            if (_spilled.Count > 1) _spilled.Sort(InTurn);
            foreach (var (i, b, push) in _spilled)
            {
                if (b < 0 || only >= 0 && _of[i] != only) continue;
                var f = push * -scale;
                force[b] += f;
                moment[b] += (new Vec3(_x[3 * i], _x[3 * i + 1], _x[3 * i + 2]) - _now[b].X).Cross(f);
                touched[b] = true;
            }

            CouplePulls(of, only, scale, force, moment, touched);
            for (int b = 0; b < nb; b++)
            {
                if (wet[b] > 0) of._wet[_near[b]] = wet[b];
                if (!touched[b]) continue;
                var body = _near[b];
                of._forces.TryGetValue(body, out var f0);
                of._forces[body] = f0 + force[b];
                of._torques.TryGetValue(body, out var t0);
                of._torques[body] = t0 + moment[b];
            }
        }

        /// <summary>
        /// [enerji-momentum] The walls' and the ground's pushes this substep into the books: each slot's push (the part that
        /// stopped its particle; what only freed it from an overlap is not momentum) times the particle's mass over the
        /// substep, by its wall, and the ground's stopping push.
        /// </summary>
        private void BookWalls(LiquidBody of, int only, double h)
        {
            double k = of.Mass / h;
            Vec3 moving = Vec3.Zero, fixedWalls = Vec3.Zero, ground = Vec3.Zero;
            for (int i = 0; i < Count; i++)
            {
                if (only >= 0 && _of[i] != only) continue;
                ground += new Vec3(_gstop[3 * i], _gstop[3 * i + 1], _gstop[3 * i + 2]);
                for (int s = 0; s < Slots; s++)
                {
                    int ws = i * Slots + s, b = _wb[ws];
                    if (b == -1) continue;
                    var imp = new Vec3(_imp[3 * ws], _imp[3 * ws + 1], _imp[3 * ws + 2]);
                    if (b == -2) ground += imp;
                    else if (b >= 0 && b < _near.Count && _near[b].IsStatic) fixedWalls += imp;
                    else if (b >= 0) moving += imp;
                }
            }

            foreach (var (i, b, push) in _spilled)
            {
                if (b < 0 || only >= 0 && _of[i] != only) continue;
                if (_near[b].IsStatic) fixedWalls += push;
                else moving += push;
            }

            BookPulls(only, ref moving, ref fixedWalls, ref ground);
            of.Book.Moving += moving * k;
            of.Book.Fixed += fixedWalls * k;
            of.Book.Ground += ground * k;
        }

        /// <summary>[render] Books a particle's push on a body at the cell of the body's surface under it.</summary>
        private void Press(LiquidBody of, int i, int b, Vec3 at, Vec3 n, double d, Vec3 force, bool first)
        {
            var body = _near[b];
            var (bx, bq) = _now[b];
            if (!of._pressure.TryGetValue(body, out var cells)) of._pressure[body] = cells = new Dictionary<long, PressureCell>();
            var surface = at - n * d;
            var local = bq.InverseRotate(surface - bx);
            var nl = bq.InverseRotate(n);
            long key = FaceKey(local, nl);
            cells.TryGetValue(key, out var c);
            c.Local += local;
            c.Normal += nl;
            c.Touches++;
            double wets = Spacing / (d + Spacing / 2);   // its volume over the slab it fills, from the face to half a spacing past it
            if (first) c.Wet += wets;
            else wets *= 1e-3;   // (what is farther off tells the pressure only where nothing lies against the face)
            if (!DivergenceFree && _lastLamStep > 0)
            {
                double density = _members == null ? RestDensity : _members[_of[i]].RestDensity;
                (c.Bears, c.By) = (c.Bears + wets * Math.Max(0, PressureAt(i) - d * n.Dot(_falls) * density), c.By + wets);   // (at the face, not where the particle is)
            }

            c.Force += bq.InverseRotate(force);   // the whole push, into the body
            cells[key] = c;
        }

        // ------------------------------------------------------------------ neighbours

        private int[] _fill = Array.Empty<int>();

        /// <summary>The hash grid's size for n particles: a power of two, at least 2n.</summary>
        private static int GridSize(int n)
        {
            int size = 1;
            while (size < 2 * n) size <<= 1;
            return size;
        }

        /// <summary>The neighbour lists from the particles' grid cells (<see cref="_cell"/>, set by the first pass of the substep).</summary>
        private void Neighbours(int n)
        {
            int size = GridSize(n);
            if (_cellStart.Length < size + 1) _cellStart = new int[size + 1];
            Array.Clear(_cellStart, 0, size + 1);
            int mask = size - 1;
            for (int i = 0; i < n; i++) _cellStart[_cell[i] + 1]++;

            for (int c = 0; c < size; c++) _cellStart[c + 1] += _cellStart[c];
            if (_fill.Length < size) _fill = new int[size];
            var fill = _fill;
            Array.Clear(fill, 0, size);
            for (int i = 0; i < n; i++)
            {
                int c = _cell[i];
                _sorted[_cellStart[c] + fill[c]++] = i;
            }

            double h2 = _h * _h;
            if (_nbWhole.Length < _nbCount.Length) (_nbWhole, _nbShows) = (new int[_nbCount.Length], new float[_nb.Length]);
            if (_members != null) Array.Clear(_meets, 0, _meets.Length);
            // [perf] The particles are kept in cell order (Reorder), so the next one is mostly in the same cell as the
            // last: the candidates of the 27 cells around it (each cell once, in the same order as before) are gathered
            // with their positions once per cell and every particle of the cell is tested against that short list. The
            // neighbour lists come out exactly as a search per particle gives them.
            For(n, (from, to) =>
            {
                Span<int> seen = stackalloc int[27];
                var cand = t_cand ??= new int[512];
                var cp = t_candP ??= new double[3 * 512];
                int lastX = int.MinValue, lastY = 0, lastZ = 0, nc = 0;
                for (int i = from; i < to; i++)
                {
                    int k = 3 * i, cnt = 0, b0 = i * MaxNeighbours;
                    double px = _p[k], py = _p[k + 1], pz = _p[k + 2];
                    int cx = _cellAt[k], cy = _cellAt[k + 1], cz = _cellAt[k + 2];
                    if (cx != lastX || cy != lastY || cz != lastZ)
                    {
                        lastX = cx;
                        lastY = cy;
                        lastZ = cz;
                        nc = 0;
                        int nseen = 0;
                        for (int dz = -1; dz <= 1; dz++)
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int c = Hash(cx + dx, cy + dy, cz + dz) & mask;
                            bool dup = false;
                            for (int q = 0; q < nseen; q++)
                                if (seen[q] == c)
                                {
                                    dup = true;
                                    break;
                                }

                            if (dup) continue;
                            seen[nseen++] = c;
                            int s0 = _cellStart[c], s1 = _cellStart[c + 1];
                            if (nc + s1 - s0 > cand.Length)
                            {
                                int grow = Math.Max(2 * cand.Length, nc + s1 - s0);
                                Array.Resize(ref cand, grow);
                                Array.Resize(ref cp, 3 * grow);
                                t_cand = cand;
                                t_candP = cp;
                            }

                            for (int a = s0; a < s1; a++)
                            {
                                int j = _sorted[a], kj = 3 * j;
                                cand[nc] = j;
                                cp[3 * nc] = _p[kj];
                                cp[3 * nc + 1] = _p[kj + 1];
                                cp[3 * nc + 2] = _p[kj + 2];
                                nc++;
                            }
                        }
                    }

                    bool walled = _near.Count > 0 && ByAWall(i);
                    int parts = 0;
                    (int, float)[]? part = null;
                    for (int a = 0; a < nc; a++)
                    {
                        double ex = px - cp[3 * a], ey = py - cp[3 * a + 1], ez = pz - cp[3 * a + 2];
                        if (ex * ex + ey * ey + ez * ez >= h2) continue;
                        int j = cand[a];
                        if (j == i) continue;
                        double shows = walled ? Shows(i, j) : 1;
                        if (shows <= 0) continue;
                        if (_members != null && _of[j] != _of[i]) _meets[_of[i] * _members.Length + _of[j]] = true;
                        if (shows < 1)
                        {
                            part ??= t_part ??= new (int, float)[MaxNeighbours];
                            if (parts < part.Length) part[parts++] = (j, (float)shows);
                            continue;
                        }

                        _nb[b0 + cnt++] = j;
                        if (cnt == MaxNeighbours) break;
                    }

                    _nbWhole[i] = cnt;
                    for (int a = 0; a < parts && cnt < MaxNeighbours; a++) (_nb[b0 + cnt], _nbShows[b0 + cnt++]) = part![a];
                    _nbCount[i] = cnt;
                }
            });
        }

        // [kenar-gorus] how many of a particle's neighbours, the first in its list, are seen whole, and how much of each of the others is
        private int[] _nbWhole = Array.Empty<int>();
        private float[] _nbShows = Array.Empty<float>();
        [ThreadStatic] private static (int, float)[]? t_part;
        [ThreadStatic] private static int[]? t_cand;
        [ThreadStatic] private static double[]? t_candP;

        /// <summary>The grid cell a particle is in, for the neighbour search and the surface tension's pull.</summary>
        private void PutInCell(int i, double inv, int mask)
        {
            int k = 3 * i, x = (int)Math.Floor(_p[k] * inv), y = (int)Math.Floor(_p[k + 1] * inv), z = (int)Math.Floor(_p[k + 2] * inv);
            (_cellAt[k], _cellAt[k + 1], _cellAt[k + 2]) = (x, y, z);
            _cell[i] = Hash(x, y, z) & mask;
        }

        private static int Hash(int x, int y, int z) => (x * 73856093) ^ (y * 19349663) ^ (z * 83492791);

        /// <summary>
        /// [render] A cell's own key: its three indices packed 21 bits each (±1 048 576 cells), so no two cells share one. The
        /// bucket hash above may collide (its buckets are searched by distance), a dictionary key may not: (x·p₁) ⊕ (y·p₂) ⊕
        /// (z·p₃) gives a cell and its mirror the same key whenever x and y are odd ((−1, 5) and (1, −5)), and a glass's floor
        /// cells on opposite sides were booked as one: their pushes summed over one cell's area, their place half-way between,
        /// the middle of the floor. It read 480–520 Pa for ρ·g·H's 294.
        /// </summary>
        internal static long CellKey(long x, long y, long z) => ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF);

        /// <summary>[render] A cell's own key for each of the six ways a face in it may look (20 bits an index).</summary>
        private static long CellKey(long x, long y, long z, int faces) => ((x & 0xFFFFF) << 43) | ((y & 0xFFFFF) << 23) | ((z & 0xFFFFF) << 3) | (long)faces;

        /// <summary>[render] The cell of a body's surface a point of it is in, by the way it faces there (both in the body's frame).</summary>
        private long FaceKey(Vec3 local, Vec3 nl)
        {
            double inv = 1 / (2 * Spacing);
            long ix = (long)Math.Floor(local.X * inv), iy = (long)Math.Floor(local.Y * inv), iz = (long)Math.Floor(local.Z * inv);
            // a floor and the wall that rises from it are two faces, each with its own push over its own area: as one cell their pushes went up and out
            // at once over both areas, and the rim of a glass's floor read 0.7 of ρ·g·H
            double ax = Math.Abs(nl.X), ay = Math.Abs(nl.Y), az = Math.Abs(nl.Z);
            int faces = az >= ax && az >= ay ? nl.Z > 0 ? 0 : 1 : ax >= ay ? nl.X > 0 ? 2 : 3 : nl.Y > 0 ? 4 : 5;
            return CellKey(ix, iy, iz, faces);
        }

        /// <summary>
        /// Puts particles that are close in space close in memory (every 16 substeps), for the caches. [per-takim] Into spare
        /// arrays kept from the last time and swapped in: it made new ones each time (15 MB of garbage a simulated second in
        /// a glass of water).
        /// </summary>
        private void Reorder(PhysicsScene scene)
        {
            int n = Count;
            if (n < 2) return;
            if (_reorderKey.Length < n)
            {
                _reorderKey = new long[_x.Length / 3];
                _reorderIdx = new int[_x.Length / 3];
            }

            var key = _reorderKey;
            var idx = _reorderIdx;
            double inv = 1 / _h;
            for (int i = 0; i < n; i++)
            {
                long cx = (long)Math.Floor(_x[3 * i] * inv) & 0x1FFFFF, cy = (long)Math.Floor(_x[3 * i + 1] * inv) & 0x1FFFFF, cz = (long)Math.Floor(_x[3 * i + 2] * inv) & 0x1FFFFF;
                key[i] = (cz << 42) | (cy << 21) | cx;
                idx[i] = i;
            }

            Array.Sort(key, idx, 0, n);
            if (_spareX.Length != _x.Length) _spareX = new double[_x.Length];
            if (_spareV.Length != _v.Length) _spareV = new double[_v.Length];
            if (_spareId.Length != _id.Length) _spareId = new int[_id.Length];
            if (_members != null && _spareOf.Length != _of.Length) _spareOf = new byte[_of.Length];
            var x = _spareX;
            var v = _spareV;
            var ids = _spareId;
            for (int a = 0; a < n; a++)
            {
                int i = idx[a];
                ids[a] = _id[i];
                if (_members != null) _spareOf[a] = _of[i];
                for (int c = 0; c < 3; c++)
                {
                    x[3 * a + c] = _x[3 * i + c];
                    v[3 * a + c] = _v[3 * i + c];
                }
            }

            (_spareX, _x) = (_x, x);
            (_spareV, _v) = (_v, v);
            (_spareId, _id) = (_id, ids);
            if (_members != null) (_spareOf, _of) = (_of, _spareOf);
        }

        private long[] _reorderKey = Array.Empty<long>();
        private int[] _reorderIdx = Array.Empty<int>();
        private double[] _spareX = Array.Empty<double>(), _spareV = Array.Empty<double>();
        private int[] _spareId = Array.Empty<int>();

        // ------------------------------------------------------------------ viscosity, surface tension

        /// <summary>
        /// The real viscosity and surface tension, in one pass over the neighbours (each reads the velocities as they
        /// were before it, so the order of the particles does not matter).
        /// </summary>
        /// <summary>[shared] The liquid's viscosity now over its kind's at 20 °C: its temperature's (a warm honey runs).</summary>
        public double ViscosityFactor { get; set; } = 1;

        /// <summary>[d4-6] Its surface tension as a share of its kind's at 20 °C (its temperature's, set by the world).</summary>
        public double SurfaceTensionFactor { get; set; } = 1;

        /// <summary>
        /// [liquid] The Smagorinsky constant of the sub-particle-scale turbulence (Dalrymple and Rogers 2006 use 0.12 for SPH;
        /// 0 leaves only the liquid's own viscosity).
        /// </summary>
        public double Smagorinsky { get; set; } = 0.12;

        private void ViscosityAndTension(double h)
        {
            int n = Count;
            double nu = Kind.KinematicViscosity * ViscosityFactor, sigma = Kind.SurfaceTension * SurfaceTensionFactor;
            if (_members != null) (nu, sigma) = Properties();
            _pulls = _holds = false;
            if (nu <= 0 && sigma <= 0) return;
            if (nu > 0) Array.Copy(_v, _vsrc, 3 * n);
            // [liquid] the flow finer than the particles: at a few millimetres and metres a second water is turbulent below
            // the spacing, and those eddies carry momentum between neighbours far faster than its own viscosity does. Without
            // them a jet squeezed out from under a landing block kept its 6 m/s, ran up the glass's wall and left the water at
            // 2.4 m/s; with them it spreads into the water round it, as a real one mixes.
            if (nu > 0 && Smagorinsky > 0)
            {
                double cs = Smagorinsky * Spacing, cs2 = cs * cs;
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++) _nut[i] = cs2 * StrainRate(i);
                });
            }
            else Array.Clear(_nut, 0, n);
            double gamma = Tension == TensionModel.Akinci && sigma > 0 ? AkinciScale * sigma : 0;
            if (gamma > 0)
                For(n, (from, to) =>
                {
                    for (int i = from; i < to; i++) Normal(i);
                });
            _pulls = sigma > 0;
            if (_pulls) Pull(n, h, sigma, gamma == 0);
            // [agdali-cozum] what drags itself along within the substep is solved, not swept
            bool thick = nu > 0 && Thick(nu, h, n);
            For(n, (from, to) =>
            {
                for (int i = from; i < to; i++) ViscosityAndTension(i, h, thick ? 0 : _members == null ? nu : _nus[_of[i]], gamma);
            });
            LastDragRounds = 0;
            if (!thick) return;
            for (int k = 0; k < 3 * n; k++) _v[k] -= _vsrc[k];   // what the tension gave
            DragAlong(n, h, nu);
            for (int k = 0; k < 3 * n; k++) _v[k] += _vsrc[k];
        }

        /// <summary>
        /// [liquid] The magnitude of the strain rate at particle i, √(2 S:S), from its neighbours' velocities
        /// (S = ½(∇v + ∇vᵀ), ∇v ≈ Σ m/ρ_j (v_j − v_i) ⊗ ∇W_ij).
        /// </summary>
        private double StrainRate(int i)
        {
            int k = 3 * i;
            double px = _p[k], py = _p[k + 1], pz = _p[k + 2];
            double vx = _vsrc[k], vy = _vsrc[k + 1], vz = _vsrc[k + 2], m = Mass;
            double gxx = 0, gxy = 0, gxz = 0, gyx = 0, gyy = 0, gyz = 0, gzx = 0, gzy = 0, gzz = 0;
            int cnt = _nbCount[i], b0 = i * MaxNeighbours;
            for (int a = 0; a < cnt; a++)
            {
                int j = _nb[b0 + a], kj = 3 * j;
                double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (r >= _h || r < 1e-12) continue;
                double w = m / Math.Max(_rho[j], 1e-9) * Wd(r) / r;   // ∇W_ij = W'(r)·(x_i − x_j)/r
                double ux = _vsrc[kj] - vx, uy = _vsrc[kj + 1] - vy, uz = _vsrc[kj + 2] - vz;
                gxx += ux * w * dx; gxy += ux * w * dy; gxz += ux * w * dz;
                gyx += uy * w * dx; gyy += uy * w * dy; gyz += uy * w * dz;
                gzx += uz * w * dx; gzy += uz * w * dy; gzz += uz * w * dz;
            }

            double sxy = 0.5 * (gxy + gyx), sxz = 0.5 * (gxz + gzx), syz = 0.5 * (gyz + gzy);
            return Math.Sqrt(2 * (gxx * gxx + gyy * gyy + gzz * gzz + 2 * (sxy * sxy + sxz * sxz + syz * syz)));
        }

        /// <summary>[sivi-yuzey-modeli] How a liquid's surface tension acts between its particles.</summary>
        public enum TensionModel
        {
            /// <summary>[sivi-genis-cekim] A pair attraction that reaches four spacings (<see cref="Pull"/>).</summary>
            Pair,

            /// <summary>Akinci, Akinci and Teschner (2013): a cohesion that pushes apart closer than h/2 and pulls beyond, and a curvature term from the neighbours' surface normals.</summary>
            Akinci,
        }

        /// <summary>[sivi-yuzey-modeli] The surface tension model.</summary>
        public TensionModel Tension { get; set; } = TensionModel.Pair;

        /// <summary>[sivi-yuzey-modeli] Akinci's γ per unit of σ (the model's γ is proportional to σ, not equal to it).</summary>
        public double AkinciScale { get; set; } = 1;

        /// <summary>Akinci's cohesion kernel C(r) (32/(πh⁹)·…): negative (apart) under h/2, positive (together) to h.</summary>
        private double Cohesion(double r)
        {
            double hh = _h;
            if (r >= hh || r <= 0) return 0;
            double k = 32 / (Math.PI * Math.Pow(hh, 9)), a = (hh - r) * (hh - r) * (hh - r) * r * r * r;
            return 2 * r > hh ? k * a : k * (2 * a - Math.Pow(hh, 6) / 64);
        }

        /// <summary>A particle's surface normal for Akinci's curvature term: h·Σ m/ρ_j ∇W_ij (zero inside, outward-pointing at a surface... its length the surface's).</summary>
        private void Normal(int i)
        {
            int k = 3 * i;
            double px = _p[k], py = _p[k + 1], pz = _p[k + 2], nx = 0, ny = 0, nz = 0;
            int cnt = _nbCount[i], b0 = i * MaxNeighbours;
            for (int a = 0; a < cnt; a++)
            {
                int j = _nb[b0 + a], kj = 3 * j;
                double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (r >= _h || r < 1e-12) continue;
                double w = Mass / Math.Max(_rho[j], 1e-9) * Wd(r) / r;
                nx += w * dx;
                ny += w * dy;
                nz += w * dz;
            }

            _nrm[k] = _h * nx;
            _nrm[k + 1] = _h * ny;
            _nrm[k + 2] = _h * nz;
        }

        /// <summary>
        /// The real viscosity: Morris' SPH Laplacian between neighbours and a no-slip wall moving with each body, taken
        /// implicitly (one Jacobi sweep of v = v* + h·ν∇²v) so even honey (ν = 7·10⁻³ m²/s) is stable at this step. With it goes Akinci's surface tension
        /// for a liquid kept free of divergence; every other's is <see cref="Pull"/>.
        /// </summary>
        private void ViscosityAndTension(int i, double h, double nu, double gamma)
        {
            double m = Mass, eta2 = 0.01 * _l * _l;
            bool mixed = _members != null;
            var src = _vsrc;
            int k = 3 * i;
            double px = _p[k], py = _p[k + 1], pz = _p[k + 2], rhoi = Math.Max(_rho[i], 1e-9);
            double diag = 0, sx = 0, sy = 0, sz = 0, ax = 0, ay = 0, az = 0, film = _pulls ? _film[i] : 1;
            int cnt = _nbCount[i], b0 = i * MaxNeighbours;
            for (int a = 0; a < cnt; a++)
            {
                int j = _nb[b0 + a], kj = 3 * j;
                double dx = px - _p[kj], dy = py - _p[kj + 1], dz = pz - _p[kj + 2];
                double r2 = dx * dx + dy * dy + dz * dz, r = Math.Sqrt(r2);
                if (r >= _h || r < 1e-12) continue;
                if (nu > 0)
                {
                    // c_ij = 2ν m/ρ_j · (r·∇W)/(r² + η²) is negative; the term is −c_ij (v_i − v_j)… written as a weight.
                    // [liquid] ν with the pair's eddy viscosity
                    double c = -2 * (mixed && _of[i] != _of[j] ? Between(i, j) : nu + 0.5 * (_nut[i] + _nut[j])) * m / Math.Max(_rho[j], 1e-9) * (Wd(r) * r) / (r2 + eta2);
                    diag += c;
                    sx += c * src[kj];
                    sy += c * src[kj + 1];
                    sz += c * src[kj + 2];
                }

                if (gamma > 0)
                {
                    // [sivi-yuzey-modeli] Akinci: K_ij (−γ m_j C(r) d/r − γ (n_i − n_j)), as accelerations (÷ m_i)
                    double kij = 2 * RestDensity / (rhoi + Math.Max(_rho[j], 1e-9));
                    double c = gamma * m * Cohesion(r) / r;
                    ax -= kij * (c * dx + gamma * (_nrm[k] - _nrm[kj]));
                    ay -= kij * (c * dy + gamma * (_nrm[k + 1] - _nrm[kj + 1]));
                    az -= kij * (c * dz + gamma * (_nrm[k + 2] - _nrm[kj + 2]));
                }
            }

            if (_pulls)
            {
                ax += _pull[k];
                ay += _pull[k + 1];
                az += _pull[k + 2];
            }

            for (int s = 0; s < Slots; s++)
            {
                int ws = i * Slots + s;
                if (_wb[ws] == -1) continue;
                if (nu > 0)
                {
                    // The wall as liquid beyond it, for the viscosity one that stands still at it; for the eddies one moving with it,
                    // ∫ −W'(r)/r dV = 2π ∫_d^h W(z) dz. (All that lies past it is there, however little there is round the particle: a film's is told by its thickness.)
                    double c = 2 * film * (nu * WallStill(_wd[ws]) + _nut[i] * WallViscous(_wd[ws])) / (LatticeSum * _s3);
                    diag += c;
                    sx += c * _wv[3 * ws];
                    sy += c * _wv[3 * ws + 1];
                    sz += c * _wv[3 * ws + 2];
                }
            }

            if (nu > 0 && diag > 0)
            {
                double inv = 1 / (1 + h * diag);
                _v[k] = (src[k] + h * sx) * inv;
                _v[k + 1] = (src[k + 1] + h * sy) * inv;
                _v[k + 2] = (src[k + 2] + h * sz) * inv;
                // [enerji-momentum] Newton's third law for the no-slip walls: of v − v* = h·Σ c (v_j − v) + h·Σ c_w (v_w − v),
                // each wall's share drags the liquid and the liquid the wall as much (booked like its pushes). Unbooked, a
                // part moving through the liquid felt no viscous drag from it: 2 % of a jolted box of water's pushes.
                for (int s = 0; s < Slots; s++)
                {
                    int ws = i * Slots + s;
                    if (_wb[ws] == -1) continue;
                    double c = 2 * film * (nu * WallStill(_wd[ws]) + _nut[i] * WallViscous(_wd[ws])) / (LatticeSum * _s3);
                    double hh = h * h * c;
                    _imp[3 * ws] += hh * (_wv[3 * ws] - _v[k]);
                    _imp[3 * ws + 1] += hh * (_wv[3 * ws + 1] - _v[k + 1]);
                    _imp[3 * ws + 2] += hh * (_wv[3 * ws + 2] - _v[k + 2]);
                }
            }

            _v[k] += h * ax;
            _v[k + 1] += h * ay;
            _v[k + 2] += h * az;
        }

        /// <summary>
        /// Water's contact angle (degrees) on a body's material: how much it wets it (Young). Handbook values for clean
        /// surfaces; other liquids than water wet most solids better (oils, alcohol ≈ 20°).
        /// </summary>
        public static double ContactAngle(string? material, LiquidKind kind)
        {
            if (kind == LiquidKind.Ethanol || kind == LiquidKind.Oil) return 20;
            return (material ?? string.Empty) switch
            {
                "glass" => 25,
                "steel" => 70,
                "aluminium" => 80,
                "pla" => 75,
                "petg" => 72,
                "abs" => 80,
                "acrylic" => 70,
                "nylon" => 63,
                "wood" or "mdf" or "paper" => 60,
                "concrete" or "tile" => 40,
                "rubber" => 100,
                "ptfe" => 110,
                "superhydrophobic" => 160,   // [sivi-yuzey-modeli] a lotus-like coating (silica nanoparticles in a fluoropolymer)
                "carbon" or "fr4" => 75,
                _ => 70
            };
        }

        /// <summary>
        /// Air drag on exposed particles: a = (3/8)(ρ_air/ρ)(C_d/r)|u|u with u the velocity relative to the wind, r the radius
        /// of a sphere of the particle's volume and C_d = 24/Re (1 + 0.15 Re^0.687) up to Re 1000, 0.44 above; integrated
        /// implicitly (u ← u / (1 + k|u|h)), so it never overshoots.
        /// </summary>
        private void Drag(PhysicsScene scene, double h)
        {
            double rhoAir = scene.AirDensity;
            if (rhoAir <= 0) return;
            const double nuAir = 1.5e-5;
            double r = 0, ratio = 0;
            LiquidBody? of = null;
            for (int i = 0; i < Count; i++)
            {
                if (_nbCount[i] >= 12) continue;
                var its = _members == null ? this : _members[_of[i]];
                if (its != of)
                {
                    of = its;
                    r = Math.Pow(3 * of.Mass / (4 * Math.PI * of.RestDensity), 1.0 / 3);
                    ratio = 0.375 * rhoAir / of.RestDensity / r;
                }

                int k = 3 * i;
                var p = new Vec3(_x[k], _x[k + 1], _x[k + 2]);
                var wind = scene.WindAt(p);
                double ux = _v[k] - wind.X, uy = _v[k + 1] - wind.Y, uz = _v[k + 2] - wind.Z;
                double u = Math.Sqrt(ux * ux + uy * uy + uz * uz);
                if (u < 1e-6) continue;
                double re = 2 * r * u / nuAir;
                double cd = re < 1000 ? 24 / re * (1 + 0.15 * Math.Pow(re, 0.687)) : 0.44;
                double f = 1 / (1 + ratio * cd * u * h);
                of.Book.Air -= new Vec3(ux, uy, uz) * ((1 - f) * of.Mass);   // [enerji-momentum]
                _v[k] = wind.X + ux * f;
                _v[k + 1] = wind.Y + uy * f;
                _v[k + 2] = wind.Z + uz * f;
            }
        }

        /// <summary>Particles that fell far below the ground (off the world) are dropped.</summary>
        private void Cull(PhysicsScene scene) => Compact(i => _x[3 * i + 2] < -20);

        /// <summary>
        /// [shared] Takes <paramref name="n"/> particles off the liquid's free surface, its highest ones: what boils away. Returns
        /// how many it took. [vapour] Those of its pools go first: a drop of condensate hanging under a lid, or a splash thrown
        /// there, is higher than the pot's surface, but it is not what boils.
        /// </summary>
        public int Evaporate(int n)
        {
            n = Math.Min(n, Count);
            if (n <= 0) return 0;
            var depth = new double[Count];
            var order = new int[Count];
            var pool = Pools();
            for (int i = 0; i < Count; i++)
            {
                depth[i] = -_x[3 * i + 2] + (pool[i] ? 0 : 1e6);
                order[i] = i;
            }

            Array.Sort(depth, order);   // highest first
            var gone = new bool[Count];
            for (int r = 0; r < n; r++) gone[order[r]] = true;
            _dropReason = "evaporated";
            Compact(i => gone[i]);
            _dropReason = "";
            Asleep = false;
            return n;
        }

        private readonly System.Collections.Generic.HashSet<long> _wetCells = new System.Collections.Generic.HashSet<long>();
        private int _wetStep, _wetBuilt = -1, _wetCount = -1;

        /// <summary>[f-sikisma-filmi] Its dynamic viscosity (Pa·s): ν·ρ at its temperature's density.</summary>
        public double DynamicViscosity => Kind.KinematicViscosity * ViscosityFactor * RestDensity;

        /// <summary>
        /// [f-sikisma-filmi] Whether the liquid is round a point, within <paramref name="reach"/> and a particle: a film too thin
        /// for its particles between two surfaces in it is wet all the same. Read from coarse cells of four particles the
        /// particles were in at the end of its last step.
        /// </summary>
        public bool Wets(Vec3 at, double reach)
        {
            if (Count == 0) return false;
            double cell = 4 * Spacing;
            if (_wetBuilt != _wetStep || _wetCount != Count)
            {
                _wetCells.Clear();
                for (int i = 0; i < Count; i++)
                    _wetCells.Add(WetKey((long)Math.Floor(_x[3 * i] / cell), (long)Math.Floor(_x[3 * i + 1] / cell), (long)Math.Floor(_x[3 * i + 2] / cell)));
                _wetBuilt = _wetStep;
                _wetCount = Count;
            }

            double r = reach + 1.5 * Spacing;
            long x0 = (long)Math.Floor((at.X - r) / cell), x1 = (long)Math.Floor((at.X + r) / cell);
            long y0 = (long)Math.Floor((at.Y - r) / cell), y1 = (long)Math.Floor((at.Y + r) / cell);
            long z0 = (long)Math.Floor((at.Z - r) / cell), z1 = (long)Math.Floor((at.Z + r) / cell);
            for (long z = z0; z <= z1; z++)
            for (long y = y0; y <= y1; y++)
            for (long x = x0; x <= x1; x++)
            {
                if (!_wetCells.Contains(WetKey(x, y, z))) continue;
                // the cell's nearest point to it within the reach
                double dx = Math.Max(0, Math.Max(x * cell - at.X, at.X - (x + 1) * cell));
                double dy = Math.Max(0, Math.Max(y * cell - at.Y, at.Y - (y + 1) * cell));
                double dz = Math.Max(0, Math.Max(z * cell - at.Z, at.Z - (z + 1) * cell));
                if (dx * dx + dy * dy + dz * dz <= r * r) return true;
            }

            return false;
        }

        private static long WetKey(long x, long y, long z) => ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF);

        /// <summary>[d20-16] Whether a point is in the liquid: a particle within <paramref name="reach"/> of it (at least a spacing and a fifth).</summary>
        public bool Surrounds(Vec3 at, double reach = 0)
        {
            if (!Wets(at, reach)) return false;   // its coarse cells first: far from it, no particle to look at
            double r = Math.Max(1.2 * Spacing, reach), r2 = r * r;
            for (int i = 0; i < Count; i++)
            {
                double dx = _x[3 * i] - at.X, dy = _x[3 * i + 1] - at.Y, dz = _x[3 * i + 2] - at.Z;
                if (dx * dx + dy * dy + dz * dz <= r2) return true;
            }

            return false;
        }

        /// <summary>
        /// [d20-16] Shares an impulse (N·s) among the particles within <paramref name="radius"/> of <paramref name="at"/>:
        /// what a propeller's disc gives the water it drives. Returns how many took it.
        /// </summary>
        public int Push(Vec3 at, double radius, Vec3 impulse)
        {
            if (Count == 0 || impulse.LengthSquared == 0) return 0;
            double r2 = radius * radius;
            int n = 0;
            for (int i = 0; i < Count; i++)
            {
                double dx = _x[3 * i] - at.X, dy = _x[3 * i + 1] - at.Y, dz = _x[3 * i + 2] - at.Z;
                if (dx * dx + dy * dy + dz * dz <= r2) n++;
            }

            if (n == 0) return 0;
            Book.Pushed += impulse;   // [enerji-momentum]
            double k = 1.0 / (n * Mass);
            for (int i = 0; i < Count; i++)
            {
                double dx = _x[3 * i] - at.X, dy = _x[3 * i + 1] - at.Y, dz = _x[3 * i + 2] - at.Z;
                if (dx * dx + dy * dy + dz * dz > r2) continue;
                _v[3 * i] += impulse.X * k;
                _v[3 * i + 1] += impulse.Y * k;
                _v[3 * i + 2] += impulse.Z * k;
            }

            Asleep = false;
            return n;
        }

        /// <summary>
        /// [cf-aktuator] Takes up to <paramref name="n"/> particles within <paramref name="radius"/> of <paramref name="at"/>, the
        /// nearest first (a pump's inlet drawing from the liquid round it). Returns how many it took; <paramref name="energy"/>
        /// is what they carried per unit mass, summed: ½v² and g·z (J/kg).
        /// </summary>
        public int Take(Vec3 at, double radius, int n, double g, out double energy) => TakeAs(at, radius, n, g, out energy, "taken");

        /// <summary>
        /// [e-toprak] As <see cref="Take"/>, the particles soaking into the ground under them (loose soil drinking them): its
        /// books count them as soaked, apart from what pumps take.
        /// </summary>
        public int Soak(Vec3 at, double radius, int n, double g, out double energy) => TakeAs(at, radius, n, g, out energy, "soaked");

        private int TakeAs(Vec3 at, double radius, int n, double g, out double energy, string reason)
        {
            energy = 0;
            if (n <= 0 || Count == 0) return 0;
            var near = new List<(double D, int I)>();
            double r2 = radius * radius;
            for (int i = 0; i < Count; i++)
            {
                double dx = _x[3 * i] - at.X, dy = _x[3 * i + 1] - at.Y, dz = _x[3 * i + 2] - at.Z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d <= r2) near.Add((d, i));
            }

            if (near.Count == 0) return 0;
            near.Sort((a, b) => a.D.CompareTo(b.D));
            n = Math.Min(n, near.Count);
            var gone = new bool[Count];
            for (int k = 0; k < n; k++)
            {
                int i = near[k].I;
                gone[i] = true;
                double vx = _v[3 * i], vy = _v[3 * i + 1], vz = _v[3 * i + 2];
                energy += 0.5 * (vx * vx + vy * vy + vz * vz) + g * _x[3 * i + 2];
            }

            _dropReason = reason;
            Compact(i => gone[i]);
            _dropReason = "";
            Asleep = false;
            return n;
        }

        /// <summary>Drops the particles <paramref name="drop"/> picks (by their place now), keeping the others in order.</summary>
        private void Compact(Func<int, bool> drop)
        {
            int n = Count, w = 0;
            for (int i = 0; i < n; i++)
            {
                if (drop(i))
                {
                    // [enerji-momentum] what it carried leaves the books with it
                    Book.Carried -= new Vec3(_v[3 * i], _v[3 * i + 1], _v[3 * i + 2]) * Mass;
                    if (_dropReason == "evaporated") Book.Evaporated += Mass;
                    else if (_dropReason == "taken") Book.Taken += Mass;
                    else if (_dropReason == "soaked") Book.Soaked += Mass;
                    else Book.Fallen += Mass;
                    continue;
                }

                if (w != i)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        _x[3 * w + c] = _x[3 * i + c];
                        _v[3 * w + c] = _v[3 * i + c];
                    }

                    _id[w] = _id[i];
                }

                w++;
            }

            if (w == n) return;
            Count = w;
            _restTime = -1;   // the numbers change: the rest window starts again
            // Lasting numbers stay 0 … Count − 1 (in their old order), so snapshots keep lining up from here on.
            var order = new int[w];
            for (int i = 0; i < w; i++) order[i] = i;
            var keys = new int[w];
            Array.Copy(_id, keys, w);
            Array.Sort(keys, order);
            for (int r = 0; r < w; r++) _id[order[r]] = r;
            // [numara-kaymasi] what is known of a particle by its number goes with it (keys[r] ≥ r: moved down in place)
            Follow(_lastLam, 1, 0.0);
            Follow(_leftOver, 1, 0.0);
            Follow(_usual, 1, 0.0);
            Follow(_leapt, 1, (byte)0);
            Follow(_shapes, 1, 1.0);
            Follow(_edges, Edges, default);

            void Follow<T>(T[] known, int each, T fresh)
            {
                int all = known.Length / each;
                for (int r = 0; r < w && r < all; r++)
                    for (int e = 0; e < each; e++) known[each * r + e] = keys[r] < all ? known[each * keys[r] + e] : fresh;
                for (int k = each * w; k < known.Length; k++) known[k] = fresh;
            }
        }
    }
}
