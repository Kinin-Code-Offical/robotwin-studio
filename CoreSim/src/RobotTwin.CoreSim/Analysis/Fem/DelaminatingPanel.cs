using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kompozit-2] A flat panel of two sublaminates bonded by a cohesive interface, where it delaminates: two layers of
    /// <see cref="LaminateShell"/> elements on one grid of nodes (ten freedoms a node, the lower layer's five then the upper's),
    /// and between them at each node the interface over the node's share of the area (Lobatto's rule: the separations at the
    /// nodes). The separation is the upper layer's lower face less the lower layer's upper face: across, uᵤ − hᵤ/2·φxᵤ − (uₗ +
    /// hₗ/2·φxₗ) and likewise along y; opening, wᵤ − wₗ. The interface's law is bilinear (Camanho and Dávila 2002): stiff (K₀) to
    /// its onset, then softening to nothing; mixed opening and sliding by their effective separation, the onset by the strengths
    /// and the toughness by Benzeggagh and Kenane's law; the damage never heals, and pressing the layers together keeps K₀
    /// (contact; where they are not bonded, a starter crack, they only press on each other and slide freely). Loaded by set
    /// displacements and loads step by step and solved by Newton–Raphson on the interface's consistent tangent, factored as
    /// LDLᵀ since past a limit or a branch the softening leaves it indefinite, with a line search; after a few iterations each
    /// node is held to the branch it lies on (loading or unloading, pressed or apart) and turned only when its separation
    /// leaves that branch. Design: docs/gelistirici/tasarim/kompozit-2.md.
    /// </summary>
    public sealed class DelaminatingPanel
    {
        public const int Dofs = 10;

        private readonly double _a, _b, _hLower, _hUpper;
        private readonly int _nx, _ny;

        // [kompozit-2] the nodes numbered row by row along x (true) or column by column along y, whichever side has fewer:
        // the band of the stiffness is a row or a column of nodes wide
        private readonly bool _rows;
        private readonly double[,] _kLower, _kUpper;
        private readonly double _inPlaneMost;
        private double[] _applied = Array.Empty<double>();
        private readonly bool[] _bonded;
        private readonly double[] _area, _reach;

        // [kompozit-2] each node's branches while a step is solved: of its damage 0 as it lies, 1 held to unloading, 2 held to
        // loading (past what it reached before); across, 0 as it lies, 1 held pressed together, 2 held apart
        private readonly int[] _branch, _across;
        private readonly Dictionary<int, double> _set = new Dictionary<int, double>();
        private readonly double[] _load;

        public DelaminatingPanel(Laminate lower, Laminate upper, double width, double height, int nx, int ny)
        {
            _a = width;
            _b = height;
            _nx = nx;
            _ny = ny;
            _rows = nx <= ny;
            _hLower = lower.Thickness;
            _hUpper = upper.Thickness;
            _kLower = new LaminateShell(lower, width, height, nx, ny).ElementStiffness(width / nx, height / ny);
            _kUpper = new LaminateShell(upper, width, height, nx, ny).ElementStiffness(width / nx, height / ny);
            int nodes = (nx + 1) * (ny + 1);
            _bonded = new bool[nodes];
            _area = new double[nodes];
            _reach = new double[nodes];
            _branch = new int[nodes];
            _across = new int[nodes];
            _load = new double[nodes * Dofs];
            double cell = width / nx * height / ny / 4;
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                foreach (var (di, dj) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
                    _area[Node(i + di, j + dj)] += cell;
            for (int n = 0; n < nodes; n++) _bonded[n] = true;
            // the largest in-plane stiffness of a node inside the panel (four elements round it, at each of their corners)
            foreach (var k in new[] { _kLower, _kUpper })
                for (int d = 0; d < 2; d++)
                {
                    double sum = 0;
                    for (int c = 0; c < 4; c++) sum += k[c * 5 + d, c * 5 + d];
                    _inPlaneMost = Math.Max(_inPlaneMost, sum);
                }
        }

        /// <summary>Mode I and mode II toughness (J/m²), strengths (Pa), the stiffness before onset (Pa/m) and B–K's exponent.</summary>
        public double ToughnessI { get; init; } = 352;

        public double ToughnessII { get; init; } = 1002;

        public double StrengthI { get; init; } = 30e6;

        public double StrengthII { get; init; } = 60e6;

        public double Penalty { get; init; } = 1e15;

        public double BkExponent { get; init; } = 1.45;

        public int Nodes => (_nx + 1) * (_ny + 1);

        public int Node(int i, int j) => _rows ? j * (_nx + 1) + i : i * (_ny + 1) + j;

        public (double X, double Y) Position(int node)
        {
            int i = _rows ? node % (_nx + 1) : node / (_ny + 1), j = _rows ? node / (_nx + 1) : node % (_ny + 1);
            return (i * _a / _nx, j * _b / _ny);
        }

        /// <summary>
        /// A weak spring to the ground on every in-plane freedom of both layers not set, as a share of the largest in-plane
        /// stiffness of a node (0: none): it holds the in-plane movements no edge holds, as <see cref="LaminateShell.InPlaneSpring"/>.
        /// </summary>
        public double InPlaneSpring { get; init; }

        /// <summary>What the loads given are multiplied by in the solves to come: a load raised step by step.</summary>
        public double LoadFactor { get; set; } = 1;

        /// <summary>
        /// The panel's edges held, both layers alike (at x = 0, x = width, y = 0 and y = height): simply supported as
        /// <see cref="PanelEdge.Simple"/> has it or clamped.
        /// </summary>
        public void Hold(PanelEdge left, PanelEdge right, PanelEdge bottom, PanelEdge top)
        {
            void Edge(PanelEdge how, bool alongY, Func<int, int> node, int count)
            {
                if (how == PanelEdge.Free) return;
                for (int k = 0; k < count; k++)
                    for (int layer = 0; layer < 2; layer++)
                    {
                        int n = node(k), first = layer * 5;
                        if (how == PanelEdge.Clamped)
                        {
                            for (int d = 0; d < 5; d++) Set(n, first + d, 0);
                            continue;
                        }

                        Set(n, first + 2, 0);
                        Set(n, first + (alongY ? 1 : 0), 0);
                        Set(n, first + (alongY ? 4 : 3), 0);
                    }
            }

            Edge(left, true, k => Node(0, k), _ny + 1);
            Edge(right, true, k => Node(_nx, k), _ny + 1);
            Edge(bottom, false, k => Node(k, 0), _nx + 1);
            Edge(top, false, k => Node(k, _ny), _nx + 1);
        }

        /// <summary>
        /// A pressure across the panel (Pa, + along z), spread to the nodes as the elements' shape functions weigh it (3 × 3 Gauss
        /// points): along +z it pushes on the lower layer from below, along −z on the upper one from above.
        /// </summary>
        public void Pressure(Func<double, double, double> q)
        {
            double hx = _a / _nx, hy = _b / _ny;
            var g = new[] { -Math.Sqrt(0.6), 0, Math.Sqrt(0.6) };
            var wg = new[] { 5.0 / 9, 8.0 / 9, 5.0 / 9 };
            var sx = new[] { -1, 1, 1, -1 };
            var sy = new[] { -1, -1, 1, 1 };
            for (int ej = 0; ej < _ny; ej++)
            for (int ei = 0; ei < _nx; ei++)
            {
                int[] corners = { Node(ei, ej), Node(ei + 1, ej), Node(ei + 1, ej + 1), Node(ei, ej + 1) };
                for (int p = 0; p < 3; p++)
                for (int r = 0; r < 3; r++)
                {
                    double xi = g[p], eta = g[r], f = q((ei + (xi + 1) / 2) * hx, (ej + (eta + 1) / 2) * hy) * wg[p] * wg[r] * hx * hy / 4;
                    for (int c = 0; c < 4; c++) _load[corners[c] * Dofs + (f > 0 ? 2 : 7)] += f * 0.25 * (1 + sx[c] * xi) * (1 + sy[c] * eta);
                }
            }
        }

        /// <summary>A force across the panel at a node (N, + along z): along +z on the lower layer from below, along −z on the upper one from above.</summary>
        public void Force(int node, double fz) => _load[node * Dofs + (fz > 0 ? 2 : 7)] += fz;

        /// <summary>Where the layers are not bonded at all (a starter crack, a release film).</summary>
        public void Unbond(Func<double, double, bool> where)
        {
            for (int n = 0; n < Nodes; n++)
            {
                var (x, y) = Position(n);
                if (where(x, y)) _bonded[n] = false;
            }
        }

        /// <summary>Sets a freedom (0–4 the lower layer's u, v, w, φx, φy; 5–9 the upper's) to a value for the steps to come.</summary>
        public void Set(int node, int dof, double value) => _set[node * Dofs + dof] = value;

        /// <summary>A generalised force on a freedom.</summary>
        public void Load(int node, int dof, double value) => _load[node * Dofs + dof] += value;

        public double[] Solution { get; private set; } = Array.Empty<double>();

        /// <summary>The force the set freedoms took in the last solve, by freedom.</summary>
        public Dictionary<int, double> Reactions { get; } = new Dictionary<int, double>();

        /// <summary>How many Newton iterations the last solve took.</summary>
        public int Iterations { get; private set; }

        /// <summary>A node's separation: across along x and y, and opening.</summary>
        private (double X, double Y, double Z) Separation(double[] u, int n)
        {
            int l = n * Dofs, up = l + 5;
            return (u[up] - _hUpper / 2 * u[up + 3] - (u[l] + _hLower / 2 * u[l + 3]),
                    u[up + 1] - _hUpper / 2 * u[up + 4] - (u[l + 1] + _hLower / 2 * u[l + 4]),
                    u[up + 2] - u[l + 2]);
        }

        /// <summary>
        /// The law at a separation and the largest effective one so far: the damage and, for the mixed mode the separation has,
        /// its onset and final effective separations (Camanho and Dávila 2002, B–K toughness).
        /// </summary>
        private (double Damage, double Onset, double Final) Law(double sx, double sy, double sz, double reach)
        {
            double shear = Math.Sqrt(sx * sx + sy * sy), open = Math.Max(0, sz);
            double n0 = StrengthI / Penalty, s0 = StrengthII / Penalty;
            double onset, final;
            if (open > 0)
            {
                double beta = shear / open, m2 = beta * beta / (1 + beta * beta);
                onset = n0 * s0 * Math.Sqrt((1 + beta * beta) / (s0 * s0 + beta * beta * n0 * n0));
                double gc = ToughnessI + (ToughnessII - ToughnessI) * Math.Pow(m2, BkExponent);
                final = 2 * gc / (Penalty * onset);
            }
            else
            {
                onset = s0;
                final = 2 * ToughnessII / StrengthII;
            }

            if (reach <= onset) return (0, onset, final);
            double d = reach >= final ? 1 : final * (reach - onset) / (reach * (final - onset));
            return (Math.Max(0, Math.Min(1, d)), onset, final);
        }

        private static double Effective(double sx, double sy, double sz) => Math.Sqrt(sx * sx + sy * sy + Math.Max(0, sz) * Math.Max(0, sz));

        /// <summary>
        /// Solves for the loads and set values now by Newton–Raphson on the interface's consistent tangent (an indefinite one
        /// too: past a limit or a branch the softening leaves it so), then keeps the separations reached: the damage never
        /// heals. Returns the freedoms.
        /// </summary>
        public double[] Solve(int most = 60)
        {
            int n = Nodes * Dofs, band = Band;
            var u = Solution.Length == n ? (double[])Solution.Clone() : new double[n];
            _applied = new double[n];
            for (int i = 0; i < n; i++) _applied[i] = _load[i] * LoadFactor;
            Iterations = 0;
            Stood = Iterate(u, most, band);
            Finish(u, band);
            return u;
        }

        // the stiffness's half band: a node's farthest neighbour is a row (or a column) and a node on
        private int Band => (Math.Min(_nx, _ny) + 3) * Dofs;

        /// <summary>Keeps a solve's freedoms, the reactions they take and the separations reached (the damage never heals).</summary>
        private void Finish(double[] u, int band)
        {
            Solution = u;
            var (_, final) = Assemble(u, band, false);
            Reactions.Clear();
            foreach (var (dof, _) in _set) Reactions[dof] = final[dof] - _applied[dof];
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node]) continue;
                var (sx, sy, sz) = Separation(u, node);
                _reach[node] = Math.Max(_reach[node], Effective(sx, sy, sz));
            }
        }

        /// <summary>
        /// [kompozit-2] Goes on along the panel's path under its loads (the pattern <see cref="Load"/>, <see cref="Force"/> and
        /// <see cref="Pressure"/> gave, times the load factor) until the interface has taken <paramref name="energy"/> more
        /// (J), the load factor found with the freedoms: the path is followed where the load falls as a crack runs, and back
        /// where it snaps (dissipation-controlled arc length: Gutiérrez 2004; Verhoosel, Remmers and Gutiérrez 2009). For an
        /// interface that unloads to nothing, as this one does, a step takes ½·f̂ᵀ(λ₀·Δu − Δλ·u₀). Along a path that takes
        /// nothing (no node softening) the energy fixes no step; there <see cref="Solve"/> raises the load. Every set freedom
        /// must be held at nothing. Returns whether it stood within <paramref name="most"/> iterations; <see cref="LoadFactor"/>
        /// is where it ended.
        /// </summary>
        public bool Dissipate(double energy, int most = 60)
        {
            foreach (var (_, value) in _set)
                if (value != 0) throw new InvalidOperationException("the energy steers the loads alone: every set freedom held at nothing");
            int n = Nodes * Dofs, band = Band;
            var u = Solution.Length == n ? (double[])Solution.Clone() : new double[n];
            var start = (double[])u.Clone();
            double from = LoadFactor, factor = from, before = 0;
            for (int i = 0; i < n; i++) before += _load[i] * start[i];
            _applied = new double[n];
            var pattern = new double[n];
            for (int i = 0; i < n; i++) pattern[i] = _set.ContainsKey(i) ? 0 : _load[i];
            Iterations = 0;
            bool stood = false;
            for (int it = 1; it <= most; it++)
            {
                Iterations++;
                for (int i = 0; i < n; i++) _applied[i] = _load[i] * factor;
                var (kt, internalForce) = Assemble(u, band, true);
                var residual = new double[n];
                double unbalanced = 0, held = 1e-30, taken = 0;
                for (int i = 0; i < n; i++)
                {
                    residual[i] = _applied[i] - internalForce[i];
                    taken += _load[i] * (from * (u[i] - start[i]) - (factor - from) * start[i]);
                    if (_set.ContainsKey(i))
                    {
                        held = Math.Max(held, Math.Abs(residual[i]));
                        residual[i] = 0;
                    }
                    else unbalanced = Math.Max(unbalanced, Math.Abs(residual[i]));
                }

                double miss = 0.5 * taken - energy;
                if (it > 1 && unbalanced < 1e-4 * held && Math.Abs(miss) < 1e-6 * energy && (!Reholds(u) || Unbalanced(Residual(u, band)) < Math.Pow(1e-4 * held, 2)))
                {
                    stood = true;
                    break;
                }

                if (it == Freeze) Hold(u);
                HoldSet(kt, band);
                if (!Factor(kt, band)) break;
                var a = Substitute(kt, residual, band);
                var b = Substitute(kt, (double[])pattern.Clone(), band);
                double ga = 0, gb = 0;
                for (int i = 0; i < n; i++)
                {
                    ga += _load[i] * a[i];
                    gb += _load[i] * b[i];
                }

                // the step's energy as the freedoms and the load factor move: ½·λ₀·f̂ᵀ·δu − ½·f̂ᵀu₀·δλ
                double slope = 0.5 * from * gb - 0.5 * before;
                if (!(Math.Abs(slope) > 1e-12 * (Math.Abs(0.5 * from * gb) + Math.Abs(0.5 * before)))) break;
                double move = -(miss + 0.5 * from * ga) / slope;
                double change = 0, scale = 1e-15;
                for (int i = 0; i < n; i++)
                {
                    double du = a[i] + move * b[i];
                    u[i] += du;
                    change = Math.Max(change, Math.Abs(du));
                    scale = Math.Max(scale, Math.Abs(u[i]));
                }

                factor += move;
                if (change < 1e-12 * scale && Math.Abs(miss) < 1e-6 * energy)
                {
                    stood = true;
                    break;
                }
            }

            Array.Clear(_branch, 0, _branch.Length);
            Array.Clear(_across, 0, _across.Length);
            LoadFactor = factor;
            for (int i = 0; i < n; i++) _applied[i] = _load[i] * factor;
            Stood = stood;
            Finish(u, band);
            return stood;
        }

        // [kompozit-2] the path's steps: by the load or by the energy the interface takes, and that energy now
        private bool _byEnergy;
        private double _steer;

        /// <summary>Whether the last <see cref="Advance"/> stepped by the energy the interface takes (else by the load).</summary>
        public bool ByEnergy => _byEnergy;

        /// <summary>
        /// [kompozit-2] A step along the panel's path under its loads (Verhoosel, Remmers and Gutiérrez 2009). By the load
        /// while the interface only bears: the load factor raised by <paramref name="raise"/>, or less, to just past where the
        /// next node starts to soften. From a state where none softens the path is a straight line through nothing (the
        /// interface unloads to nothing, its contact scales), so that is where the separations reach their onsets or what
        /// they reached before (<see cref="SofteningRatio"/>). Past that by the energy the interface takes
        /// (<see cref="Dissipate"/>): <paramref name="energy"/> at most, half as much again after a step that settled within
        /// eight iterations, halved after one that did not stand (from where it began, eight times at most). A step by energy
        /// whose interface took less than a quarter of what it was given went along a path that takes nothing (the energy's
        /// measure, ½·f̂ᵀ(λ₀·Δu − Δλ·u₀), is first order: where the layers' contact turns it reads what is not there): back to
        /// the load. Each try within <paramref name="most"/> iterations. Returns whether the step stood.
        /// </summary>
        public bool Advance(double raise, double energy, int most = 25)
        {
            var kept = Keep();
            double before = Dissipated();
            if (_byEnergy && Softening() > 0)
            {
                for (int tries = 0; tries < 8; tries++)
                {
                    bool stood = Dissipate(_steer, most);
                    if (stood && Dissipated() - before >= 0.25 * _steer)
                    {
                        if (Iterations <= 8) _steer = Math.Min(energy, _steer * 1.5);
                        return true;
                    }

                    Return(kept);
                    if (stood) break;   // the path takes nothing here
                    _steer /= 2;
                }
            }

            _byEnergy = false;
            double ratio = SofteningRatio(), next = ratio > 0 ? kept.Factor / ratio : double.PositiveInfinity;
            if (kept.Factor + raise < next)
            {
                LoadFactor = kept.Factor + raise;
                Solve(most);
                return Stood;
            }

            // just past where the next node starts to soften, then by energy
            LoadFactor = next * (1 + 1e-6);
            Solve(most);
            _byEnergy = true;
            _steer = _steer > 0 ? Math.Min(_steer, energy) : energy / 16;
            return Stood;
        }

        /// <summary>
        /// The largest ratio over the bonded nodes that bear (not failed, not softening now) of the effective separation after
        /// the last solve to where it starts to soften: its onset for its mix of opening and sliding, or what it reached before
        /// if more. From a state where none softens, the load factor over this ratio is where the next one starts to; nodes
        /// softening now (a crack's last ones, nearly failed, as the load rises again) go on as the load does.
        /// </summary>
        public double SofteningRatio()
        {
            double most = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node]) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                double m = Effective(sx, sy, sz);
                if (m <= 0) continue;
                var (d, onset, _) = Law(sx, sy, sz, _reach[node]);
                if (d >= 1 || d > 0 && m >= _reach[node] * (1 - 1e-9)) continue;
                most = Math.Max(most, m / Math.Max(onset, _reach[node]));
            }

            return most;
        }

        /// <summary>The panel as a solve left it, to go back to: its freedoms, what each node's separation reached, the load factor.</summary>
        public sealed class State
        {
            internal State(double[] solution, double[] reach, double factor)
            {
                Solution = solution;
                Reach = reach;
                Factor = factor;
            }

            internal double[] Solution { get; }

            internal double[] Reach { get; }

            internal double Factor { get; }
        }

        public State Keep() => new State((double[])Solution.Clone(), (double[])_reach.Clone(), LoadFactor);

        public void Return(State state)
        {
            Solution = (double[])state.Solution.Clone();
            Array.Copy(state.Reach, _reach, _reach.Length);
            LoadFactor = state.Factor;
        }

        /// <summary>
        /// Whether the last solve stood within its iterations: where the crack jumps (its start in an end-notched flexure, a
        /// snap the loads cannot follow) it may not, and what the last iteration reached is kept.
        /// </summary>
        public bool Stood { get; private set; } = true;

        /// <summary>Newton–Raphson for the set values and loads now from <paramref name="u"/>: true if it stood within <paramref name="most"/> iterations.</summary>
        private bool Iterate(double[] u, int most, int band)
        {
            int n = u.Length;
            bool stood = false;
            for (int it = 1; it <= most; it++)
            {
                Iterations++;
                var (kt, internalForce) = Assemble(u, band, true);
                var residual = new double[n];
                double unbalanced = 0, held = 1e-30;
                for (int i = 0; i < n; i++)
                {
                    residual[i] = _applied[i] - internalForce[i];
                    if (_set.ContainsKey(i)) held = Math.Max(held, Math.Abs(residual[i]));
                    else unbalanced = Math.Max(unbalanced, Math.Abs(residual[i]));
                }

                // stood: what is left unbalanced at the free freedoms a ten-thousandth of what the held ones carry, each node on
                // the branch it is held to as its separation says, or turning those that are not changes nothing that counts (a
                // node grazing the other layer, one at the edge of the softening zone)
                if (it > 1 && unbalanced < 1e-4 * held && (!Reholds(u) || Unbalanced(Residual(u, band)) < Math.Pow(1e-4 * held, 2)))
                {
                    stood = true;
                    break;
                }

                if (it == Freeze) Hold(u);
                var du = Step(kt, residual, u, band);
                if (du == null)
                {
                    var (ks, _) = Assemble(u, band, false);
                    du = Step(ks, residual, u, band);
                    if (du == null) break;
                }

                // a line search on what is left unbalanced at the free freedoms: where the step overshoots it is shortened, at
                // most six times halved
                double alpha = 1;
                if (it > 1)
                {
                    double before = Unbalanced(residual), best = double.MaxValue, bestAlpha = 1;
                    for (int tries = 0; tries < 7; tries++, alpha /= 2)
                    {
                        var trial = new double[n];
                        for (int i = 0; i < n; i++) trial[i] = u[i] + alpha * du[i];
                        var (_, at) = Assemble(trial, band, false, false);
                        for (int i = 0; i < n; i++) at[i] = _applied[i] - at[i];
                        double after = Unbalanced(at);
                        if (after < best)
                        {
                            best = after;
                            bestAlpha = alpha;
                        }

                        if (after <= (1 - 1e-4 * alpha) * before) break;
                    }

                    alpha = bestAlpha;
                }

                double change = 0, scale = 1e-15;
                for (int i = 0; i < n; i++)
                {
                    u[i] += alpha * du[i];
                    change = Math.Max(change, Math.Abs(alpha * du[i]));
                    scale = Math.Max(scale, Math.Abs(u[i]));
                }

                if (change < 1e-12 * scale)
                {
                    stood = true;
                    break;
                }
            }

            Array.Clear(_branch, 0, _branch.Length);
            Array.Clear(_across, 0, _across.Length);
            return stood;
        }

        /// <summary>
        /// The Newton iteration after which each node is held to the branch it lies on, loading (past the separation it reached
        /// before) or unloading: a node at the edge of the softening zone otherwise turns between the two, its tangent with it,
        /// and the iteration never stands.
        /// </summary>
        private const int Freeze = 6;

        // how many times the across states were turned in this solve: twice at most, then they stand as they are (layers
        // lying on each other with next to no pressure, a starter crack's, turn a node or two each time and never settle)
        private int _acrossTurns;

        private void Hold(double[] u)
        {
            _acrossTurns = 0;
            for (int node = 0; node < Nodes; node++)
            {
                var (sx, sy, sz) = Separation(u, node);
                _across[node] = sz < 0 || _bonded[node] && sz == 0 ? 1 : 2;
                if (_bonded[node]) _branch[node] = Effective(sx, sy, sz) > _reach[node] ? 2 : 1;
            }
        }

        /// <summary>Turns the nodes held to a branch their separation now leaves by more than a slack (pressed ones pulled apart and apart ones pressed, an unloading one past its reach, a loading one short of it); true if any.</summary>
        private bool Reholds(double[] u)
        {
            // a ten-thousandth of the separation the interface starts to soften at: what the residual's tolerance leaves
            double slack = 1e-4 * Math.Min(StrengthI, StrengthII) / Penalty;
            bool any = false, across = false;
            for (int node = 0; node < Nodes; node++)
            {
                if (_across[node] == 0) continue;
                var (sx, sy, sz) = Separation(u, node);
                if (_acrossTurns < 2 && (_across[node] == 1 && sz > slack || _across[node] == 2 && sz < -slack))
                {
                    _across[node] = 3 - _across[node];
                    any = across = true;
                }

                if (_branch[node] == 0) continue;
                double m = Effective(sx, sy, sz), reach = _reach[node];
                if (_branch[node] == 1 && m > reach + slack || _branch[node] == 2 && m < reach - slack)
                {
                    _branch[node] = 3 - _branch[node];
                    any = true;
                }
            }

            if (across) _acrossTurns++;
            return any;
        }

        /// <summary>The loads less the internal forces at a state.</summary>
        private double[] Residual(double[] u, int band)
        {
            var (_, internalForce) = Assemble(u, band, false, false);
            for (int i = 0; i < u.Length; i++) internalForce[i] = _applied[i] - internalForce[i];
            return internalForce;
        }

        /// <summary>The square of what is left unbalanced at the free freedoms.</summary>
        private double Unbalanced(double[] residual)
        {
            double sum = 0;
            for (int i = 0; i < residual.Length; i++)
                if (!_set.ContainsKey(i)) sum += residual[i] * residual[i];
            return sum;
        }

        /// <summary>A Newton step: the set freedoms moved to their values, the others by K·Δu = r; null where K is not positive.</summary>
        private double[]? Step(double[,] kb, double[] residual, double[] u, int band)
        {
            int n = residual.Length;
            var f = (double[])residual.Clone();
            foreach (var (dof, value) in _set)
            {
                double move = value - u[dof];
                for (int d = 0; d <= band; d++)
                {
                    if (dof + d < n) f[dof + d] -= kb[dof, d] * move;
                    if (d > 0 && dof - d >= 0) f[dof - d] -= kb[dof - d, d] * move;
                }
            }

            foreach (var (dof, value) in _set)
            {
                for (int d = 0; d <= band; d++) kb[dof, d] = 0;
                for (int d = 1; d <= band && dof - d >= 0; d++) kb[dof - d, d] = 0;
                kb[dof, 0] = 1;
                f[dof] = value - u[dof];
            }

            try
            {
                return BandLdl(kb, f, band);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>The set freedoms' rows and columns out of a band stiffness, one on their diagonal.</summary>
        private void HoldSet(double[,] kb, int band)
        {
            foreach (var (dof, _) in _set)
            {
                for (int d = 0; d <= band; d++) kb[dof, d] = 0;
                for (int d = 1; d <= band && dof - d >= 0; d++) kb[dof - d, d] = 0;
                kb[dof, 0] = 1;
            }
        }

        /// <summary>
        /// K·x = f for a symmetric band K that need not be positive (K = Uᵀ·D·U, U unit upper, no pivoting): a softening interface
        /// leaves the tangent indefinite past a limit or a branch, where Newton still converges on it.
        /// </summary>
        private static double[] BandLdl(double[,] kb, double[] f, int band)
        {
            if (!Factor(kb, band)) throw new InvalidOperationException("the tangent is singular");
            return Substitute(kb, f, band);
        }

        /// <summary>
        /// Factors a symmetric band K in place as Uᵀ·D·U (U unit upper, no pivoting); false where a pivot is nothing. Row by row,
        /// each row's share taken from the rows below it within the band at once (the rows lie in memory as they are read).
        /// </summary>
        private static bool Factor(double[,] kb, int band)
        {
            int n = kb.GetLength(0), w = band + 1;
            var k = MemoryMarshal.CreateSpan(ref kb[0, 0], kb.Length);   // k[i·w + t] = K[i, i + t]
            var scale = new double[n];
            for (int i = 0; i < n; i++) scale[i] = Math.Abs(k[i * w]);
            for (int i = 0; i < n; i++)
            {
                double d = k[i * w];
                if (!(Math.Abs(d) > 1e-13 * scale[i])) return false;
                int top = Math.Min(n - 1, i + band);
                var row = k.Slice(i * w, top - i + 1);
                for (int j = i + 1; j <= top; j++)
                {
                    double kij = row[j - i];
                    if (kij == 0) continue;
                    double factor = kij / d;
                    var below = k.Slice(j * w, top - j + 1);   // K[j, j..top] less K[i, j]·K[i, j..top] / d
                    var from = row.Slice(j - i);
                    for (int t = 0; t < below.Length; t++) below[t] -= factor * from[t];
                }

                for (int t = 1; t < row.Length; t++) row[t] /= d;
            }

            return true;
        }

        /// <summary>Solves the factored band K·x = f (f is taken as x).</summary>
        private static double[] Substitute(double[,] kb, double[] f, int band)
        {
            int n = f.Length, w = band + 1;
            var k = MemoryMarshal.CreateSpan(ref kb[0, 0], kb.Length);
            var x = f;
            for (int i = 0; i < n; i++)
            {
                double xi = x[i];
                if (xi == 0) continue;
                int top = Math.Min(n - 1, i + band);
                for (int j = i + 1; j <= top; j++) x[j] -= k[i * w + j - i] * xi;
            }

            for (int i = 0; i < n; i++) x[i] /= k[i * w];
            for (int i = n - 1; i >= 0; i--)
            {
                int top = Math.Min(n - 1, i + band);
                double sum = x[i];
                for (int j = i + 1; j <= top; j++) sum -= k[i * w + j - i] * x[j];
                x[i] = sum;
            }

            return x;
        }

        /// <summary>The energy the interface has taken (J): at each node its share of the area × what its law has dissipated.</summary>
        public double Dissipated()
        {
            double total = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node] || _reach[node] <= 0) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                var (d, onset, final) = Law(sx, sy, sz, _reach[node]);
                if (d <= 0) continue;
                double gc = Penalty * onset * final / 2;
                double reach = Math.Min(_reach[node], final), peak = Penalty * onset, t = peak * (final - reach) / (final - onset);
                double under = 0.5 * peak * onset + 0.5 * (peak + t) * (reach - onset), kept = 0.5 * t * reach;
                total += (_reach[node] >= final ? gc : under - kept) * _area[node];
            }

            return total;
        }

        /// <summary>The area (m²) where the interface has fully failed.</summary>
        public double Failed()
        {
            double area = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node] || _reach[node] <= 0) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                if (Law(sx, sy, sz, _reach[node]).Damage >= 1) area += _area[node];
            }

            return area;
        }

        /// <summary>The area (m²) where the interface is softening: damaged, not yet failed.</summary>
        public double Softening()
        {
            double area = 0;
            for (int node = 0; node < Nodes; node++)
            {
                double d = _bonded[node] ? Damage(node) : 0;
                if (d > 0 && d < 1) area += _area[node];
            }

            return area;
        }

        /// <summary>A node's damage after the last solve: 0 whole, 1 failed (where the layers were never bonded, 1 too).</summary>
        public double Damage(int node)
        {
            if (!_bonded[node]) return 1;
            if (_reach[node] <= 0) return 0;
            var (sx, sy, sz) = Separation(Solution, node);
            return Law(sx, sy, sz, _reach[node]).Damage;
        }

        /// <summary>Whether a node's layers were bonded at all (not a starter crack).</summary>
        public bool Bonded(int node) => _bonded[node];

        /// <summary>A node's deflection after the last solve (m), of the lower layer (0) or the upper one (1).</summary>
        public double W(int node, int layer) => Solution[node * Dofs + layer * 5 + 2];

        /// <summary>
        /// The largest ratio over the bonded nodes of the effective separation after the last solve to the one at which the
        /// interface starts to soften for its mix of opening and sliding: under loads raised from nothing it grows with them,
        /// until it reaches 1 where the first node starts to soften.
        /// </summary>
        public double OnsetRatio()
        {
            double most = 0;
            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node]) continue;
                var (sx, sy, sz) = Separation(Solution, node);
                double m = Effective(sx, sy, sz);
                if (m > 0) most = Math.Max(most, m / Law(sx, sy, sz, 0).Onset);
            }

            return most;
        }

        private static double Row(double[,] kb, double[] u, int i, int band)
        {
            double s = 0;
            for (int d = 0; d <= band && i + d < u.Length; d++) s += kb[i, d] * u[i + d];
            for (int d = 1; d <= band && i - d >= 0; d++) s += kb[i - d, d] * u[i - d];
            return s;
        }

        /// <summary>
        /// The stiffness (band) and the internal forces at a state: the two layers' elements, and at each bonded node the interface,
        /// its tractions (1 − d)·K₀·δ (pressing together: K₀·δ) and, with <paramref name="tangent"/>, their consistent tangent where
        /// it is softening: (1 − d)·K₀·I − K₀·d′·δ·δᵀ/δm; else the secant (1 − d)·K₀.
        /// </summary>
        private (double[,] Stiffness, double[] Internal) Assemble(double[] u, int band, bool tangent, bool stiffness = true)
        {
            int n = Nodes * Dofs;
            var kb = stiffness ? new double[n, band + 1] : new double[1, 1];
            var internalForce = new double[n];
            for (int ej = 0; ej < _ny; ej++)
            for (int ei = 0; ei < _nx; ei++)
            {
                int[] corners = { Node(ei, ej), Node(ei + 1, ej), Node(ei + 1, ej + 1), Node(ei, ej + 1) };
                for (int layer = 0; layer < 2; layer++)
                {
                    var ke = layer == 0 ? _kLower : _kUpper;
                    for (int ci = 0; ci < 4; ci++)
                    for (int di = 0; di < 5; di++)
                    {
                        int gi = corners[ci] * Dofs + layer * 5 + di;
                        for (int cj = 0; cj < 4; cj++)
                        for (int dj = 0; dj < 5; dj++)
                        {
                            int gj = corners[cj] * Dofs + layer * 5 + dj;
                            double k = ke[ci * 5 + di, cj * 5 + dj];
                            internalForce[gi] += k * u[gj];
                            if (stiffness && gj >= gi) kb[gi, gj - gi] += k;
                        }
                    }
                }
            }

            if (InPlaneSpring > 0)
            {
                double ks = InPlaneSpring * _inPlaneMost;
                for (int node = 0; node < Nodes; node++)
                    foreach (int d in new[] { 0, 1, 5, 6 })
                    {
                        int i = node * Dofs + d;
                        if (_set.ContainsKey(i)) continue;
                        internalForce[i] += ks * u[i];
                        if (stiffness) kb[i, 0] += ks;
                    }
            }

            for (int node = 0; node < Nodes; node++)
            {
                if (!_bonded[node])
                {
                    // unbonded (a starter crack, a release film): the layers only press on each other, sliding freely
                    double press = u[node * Dofs + 7] - u[node * Dofs + 2];
                    if (_across[node] == 2 || _across[node] == 0 && press >= 0) continue;
                    double k0 = Penalty * _area[node];
                    internalForce[node * Dofs + 7] += k0 * press;
                    internalForce[node * Dofs + 2] -= k0 * press;
                    if (!stiffness) continue;
                    kb[node * Dofs + 2, 0] += k0;
                    kb[node * Dofs + 2, 5] -= k0;
                    kb[node * Dofs + 7, 0] += k0;
                    continue;
                }

                var (sx, sy, sz) = Separation(u, node);
                double m = Effective(sx, sy, sz);
                int branch = _branch[node];
                var (d, onset, final) = Law(sx, sy, sz, branch == 1 ? _reach[node] : Math.Max(_reach[node], m));
                bool pressed = _across[node] == 1 || _across[node] == 0 && sz <= 0;
                double area = _area[node], open = pressed ? 1 : 1 - d;
                int l = node * Dofs, up = l + 5;
                // the separation's three parts as combinations of the node's freedoms
                var parts = new[]
                {
                    new[] { (up, 1.0), (up + 3, -_hUpper / 2), (l, -1.0), (l + 3, -_hLower / 2) },
                    new[] { (up + 1, 1.0), (up + 4, -_hUpper / 2), (l + 1, -1.0), (l + 4, -_hLower / 2) },
                    new[] { (up + 2, 1.0), (l + 2, -1.0) }
                };
                var sep = new[] { sx, sy, sz };
                var t = new[] { (1 - d) * Penalty * sx, (1 - d) * Penalty * sy, open * Penalty * sz };
                var dmat = new double[3, 3];
                dmat[0, 0] = dmat[1, 1] = (1 - d) * Penalty;
                dmat[2, 2] = open * Penalty;
                bool softening = tangent && (branch == 2 || branch == 0 && m >= _reach[node]) && m > onset && m < final;
                if (softening)
                {
                    double slope = final * onset / (m * m * (final - onset));   // ∂d/∂δm
                    var e = new[] { sx, sy, pressed ? 0 : Math.Max(0, sz) };
                    for (int a = 0; a < 3; a++)
                        for (int b = 0; b < 3; b++) dmat[a, b] -= Penalty * slope * sep[a] * e[b] / m * (a == 2 && pressed ? 0 : 1);
                }

                for (int a = 0; a < 3; a++)
                {
                    foreach (var (i, ci) in parts[a]) internalForce[i] += ci * t[a] * area;
                    if (!stiffness) continue;
                    for (int b = 0; b < 3; b++)
                    {
                        double k = dmat[a, b] * area;
                        if (k == 0) continue;
                        foreach (var (i, ci) in parts[a])
                            foreach (var (j, cj) in parts[b])
                                if (j >= i) kb[i, j - i] += k * ci * cj;   // (the lower triangle mirrors the upper one)
                    }
                }
            }

            return (kb, internalForce);
        }
    }
}
