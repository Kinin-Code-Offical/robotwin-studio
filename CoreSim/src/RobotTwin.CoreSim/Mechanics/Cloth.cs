using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[kumas-zar] How a sheet resists: per unit width, along its two directions (warp u, weft v).</summary>
    public readonly struct SheetStiffness
    {
        public SheetStiffness(double stretchU, double stretchV, double shear, double bendU, double bendV, double areal, double nu = 0.3)
        {
            StretchU = stretchU;
            StretchV = stretchV;
            Shear = shear;
            BendU = bendU;
            BendV = bendV;
            Areal = areal;
            Nu = nu;
        }

        /// <summary>Tensile stiffness along u and along v (N/m): the force per width that stretches it by its own length.</summary>
        public double StretchU { get; }
        public double StretchV { get; }

        /// <summary>In-plane shear stiffness (N/m): the shear force per width that skews it by a radian.</summary>
        public double Shear { get; }

        /// <summary>Bending rigidity (N·m: moment per width per unit curvature) for bending along u and along v.</summary>
        public double BendU { get; }
        public double BendV { get; }

        /// <summary>Mass per area (kg/m²).</summary>
        public double Areal { get; }

        /// <summary>Its bending Poisson's ratio: twisting it takes 2·B·(1 − ν) per unit twist.</summary>
        public double Nu { get; }
    }

    /// <summary>
    /// [kumas-zar] A cloth, a membrane, a sheet of paper or a thin shell as a grid of particles stepped by backward Euler
    /// (Baraff and Witkin 1998: one Newton step a substep, its linear system solved by conjugate gradients over the whole
    /// sheet; at rest that is the exact balance of forces whatever its particles weigh, where position-based dynamics'
    /// one solve a substep left it softer by h²/m and a particle-by-particle sweep crept for seconds through a stiff
    /// sheet's soft bend): stretch along warp and weft (springs
    /// along the grid lines, stiffness per width × width / length), shear (the cells' diagonals, G·d²/(2ab) each, the warp
    /// and weft springs left what the diagonals add), bending along both grid lines (the signed turn at each particle about
    /// the grid's other direction, B·width/length) and twisting (each cell's corners out of their plane, 2B(1 − ν)/(ab)).
    /// A sheet whose bending moment passes its plastic moment σy·t²/4 a unit width keeps a crease: the hinge's rest turn
    /// moves so the moment stays there, hardened by (H/E)·k for each radian it has turned. Its particles collide with every
    /// body of the scene and the ground (Coulomb friction from the two materials, a body pushed back as hard as it pushes),
    /// with one another (two particles further apart than two grid steps keep a cell's width apart), and the air presses on
    /// each triangle across it (½ρ·C_n·v_n² with C_n 1.17, a flat plate's) and drags along it. Pinned particles follow a
    /// body (or the world) and pull on it with what their constraints carry.
    /// </summary>
    /// <summary>[h-kumas-durum] A cloth's state at a moment (<see cref="ClothSheet.State"/>).</summary>
    public sealed class ClothState
    {
        public int Particles, Nx, Ny;
        public bool Creased;
        public double KineticJ;
        public double StretchMax, StretchMean;
        public Vec3 StretchAt;
        public double ShearMaxDeg;
        public double BendMaxCurvature;
        public Vec3 BendAt;
        public List<int> Pinned { get; } = new List<int>();
        public List<(Vec3 From, Vec3 To, double AngleDeg)> Folds { get; } = new List<(Vec3, Vec3, double)>();
    }

    /// <summary>
    /// [kumas-muhendislik] One grid cell's membrane state: its strains along the warp (u) and the weft (v) from its two
    /// grid lines' springs over their rest, its shear (the corner's angle off its rest, rad), and the forces per width they
    /// carry, N = Y·ε along each direction and G·γ in shear (N/m: the sheet's own stiffnesses).
    /// </summary>
    public readonly struct ClothCell
    {
        public ClothCell(int i, int j, Vec3 centre, double strainU, double strainV, double shear, double forceU, double forceV, double forceShear)
        {
            I = i;
            J = j;
            Centre = centre;
            StrainU = strainU;
            StrainV = strainV;
            Shear = shear;
            ForceU = forceU;
            ForceV = forceV;
            ForceShear = forceShear;
        }

        public int I { get; }
        public int J { get; }
        public Vec3 Centre { get; }
        public double StrainU { get; }
        public double StrainV { get; }
        public double Shear { get; }
        public double ForceU { get; }
        public double ForceV { get; }
        public double ForceShear { get; }
    }

    public sealed partial class ClothSheet
    {
        private struct Link
        {
            public int A, B;
            public double Rest, Compliance;
            public double Width;   // [kumas-muhendislik] the width of sheet a grid line's spring stands for (m); 0 a diagonal
            public bool Seam;      // it crosses the seam
        }

        private struct Hinge
        {
            public int A, M, B, T0, T1;
            public double Rest, K, Turned, Cap;
        }

        private struct Twist
        {
            public int A, B, C, D;
            public double Compliance;
        }

        public const double PlateNormalCoefficient = 1.17, SkinFriction = 0.02;

        private readonly Vec3[] _x, _p, _v, _f, _y, _push;
        private readonly int[] _adjStart, _adjIndex;
        private readonly byte[] _adjKind;
        private readonly double[] _w, _m;
        private readonly SceneBody?[] _pinBody;
        private readonly Vec3[] _pinLocal;
        private readonly bool[] _pinned;
        private readonly Link[] _links;
        private readonly Hinge[] _hinges;
        private readonly Twist[] _twists;
        private readonly List<SceneBody> _near = new List<SceneBody>();
        private readonly double _hardening;

        public ClothSheet(string id, int nx, int ny, double lengthU, double lengthV, double thickness, SheetStiffness s, Func<int, int, Vec3> at,
            string material, double yieldMoment = 0, double hardening = 0, int seamU = -1)
        {
            SeamU = seamU;
            Id = id;
            Nx = Math.Max(2, nx);
            Ny = Math.Max(2, ny);
            Dx = lengthU / (Nx - 1);
            Dy = lengthV / (Ny - 1);
            Thickness = thickness;
            Stiffness = s;
            Material = material;
            YieldMoment = yieldMoment;
            _hardening = hardening;
            int n = Nx * Ny;
            _x = new Vec3[n];
            _p = new Vec3[n];
            _v = new Vec3[n];
            _f = new Vec3[n];
            _y = new Vec3[n];
            _push = new Vec3[n];
            _w = new double[n];
            _m = new double[n];
            _pinBody = new SceneBody?[n];
            _pinLocal = new Vec3[n];
            _pinned = new bool[n];
            for (int i = 0; i < Nx; i++)
                for (int j = 0; j < Ny; j++)
                {
                    int k = Index(i, j);
                    _x[k] = at(i, j);
                    double share = (i == 0 || i == Nx - 1 ? 0.5 : 1) * (j == 0 || j == Ny - 1 ? 0.5 : 1);
                    _m[k] = Math.Max(1e-9, s.Areal * Dx * Dy * share);
                    _w[k] = 1 / _m[k];
                }

            Mass = s.Areal * lengthU * lengthV;

            // shear: each cell's two diagonals, G·d²/(2ab) each; what they add along u and v comes off the grid lines' springs
            double d2 = Dx * Dx + Dy * Dy, kd = s.Shear * d2 / (2 * Dx * Dy);
            var links = new List<Link>();
            void Add(int a, int b, double k)
            {
                if (k > 0) links.Add(new Link { A = a, B = b, Rest = (_x[a] - _x[b]).Length, Compliance = 1 / k });
            }

            for (int i = 0; i < Nx; i++)
                for (int j = 0; j < Ny; j++)
                {
                    if (i + 1 < Nx)
                    {
                        // a u line's spring: half of each cell beside it (one on an edge)
                        int cells = (j > 0 ? 1 : 0) + (j < Ny - 1 ? 1 : 0);
                        double k = cells * 0.5 * Math.Max(0.1 * s.StretchU * Dy / Dx, s.StretchU * Dy / Dx - 2 * kd * Dx * Dx / d2);
                        Add(Index(i, j), Index(i + 1, j), k);
                        if (k > 0) links[links.Count - 1] = links[links.Count - 1] with { Width = cells * 0.5 * Dy, Seam = i == seamU };
                    }

                    if (j + 1 < Ny)
                    {
                        int cells = (i > 0 ? 1 : 0) + (i < Nx - 1 ? 1 : 0);
                        double k = cells * 0.5 * Math.Max(0.1 * s.StretchV * Dx / Dy, s.StretchV * Dx / Dy - 2 * kd * Dy * Dy / d2);
                        Add(Index(i, j), Index(i, j + 1), k);
                        if (k > 0) links[links.Count - 1] = links[links.Count - 1] with { Width = cells * 0.5 * Dx };
                    }

                    if (i + 1 < Nx && j + 1 < Ny)
                    {
                        Add(Index(i, j), Index(i + 1, j + 1), kd);
                        Add(Index(i + 1, j), Index(i, j + 1), kd);
                    }
                }

            _links = links.ToArray();

            // bending along each grid line at every inner particle, about the other direction there
            var hinges = new List<Hinge>();
            for (int i = 0; i < Nx; i++)
                for (int j = 0; j < Ny; j++)
                {
                    double wv = Dy * (j == 0 || j == Ny - 1 ? 0.5 : 1), wu = Dx * (i == 0 || i == Nx - 1 ? 0.5 : 1);
                    if (i > 0 && i < Nx - 1)
                        hinges.Add(new Hinge { A = Index(i - 1, j), M = Index(i, j), B = Index(i + 1, j), T0 = Index(i, Math.Max(0, j - 1)), T1 = Index(i, Math.Min(Ny - 1, j + 1)), K = s.BendU * wv / Dx, Cap = yieldMoment * wv });
                    if (j > 0 && j < Ny - 1)
                        hinges.Add(new Hinge { A = Index(i, j - 1), M = Index(i, j), B = Index(i, j + 1), T0 = Index(Math.Min(Nx - 1, i + 1), j), T1 = Index(Math.Max(0, i - 1), j), K = s.BendV * wu / Dy, Cap = yieldMoment * wu });
                }

            _hinges = hinges.ToArray();
            for (int h = 0; h < _hinges.Length; h++) _hinges[h].Rest = Turn(ref _hinges[h], _x, out _, out _, out _);

            var twists = new List<Twist>();
            double kt = 2 * Math.Sqrt(s.BendU * s.BendV) * (1 - s.Nu) / (Dx * Dy);
            if (kt > 0)
                for (int i = 0; i + 1 < Nx; i++)
                    for (int j = 0; j + 1 < Ny; j++)
                        twists.Add(new Twist { A = Index(i, j), B = Index(i + 1, j), C = Index(i, j + 1), D = Index(i + 1, j + 1), Compliance = 1 / kt });
            _twists = twists.ToArray();
            // each particle's constraints (0 a spring, 1 a hinge, 2 a cell's twist), for its own solve
            var adj = new List<(byte Kind, int C)>[n];
            for (int k = 0; k < n; k++) adj[k] = new List<(byte, int)>();
            for (int c = 0; c < _links.Length; c++)
            {
                adj[_links[c].A].Add((0, c));
                adj[_links[c].B].Add((0, c));
            }

            for (int c = 0; c < _hinges.Length; c++)
            {
                adj[_hinges[c].A].Add((1, c));
                adj[_hinges[c].M].Add((1, c));
                adj[_hinges[c].B].Add((1, c));
            }

            for (int c = 0; c < _twists.Length; c++)
                foreach (int v in new[] { _twists[c].A, _twists[c].B, _twists[c].C, _twists[c].D }) adj[v].Add((2, c));
            _adjStart = new int[n + 1];
            for (int k = 0; k < n; k++) _adjStart[k + 1] = _adjStart[k] + adj[k].Count;
            _adjIndex = new int[_adjStart[n]];
            _adjKind = new byte[_adjStart[n]];
            for (int k = 0, e = 0; k < n; k++)
                foreach (var (kind, c) in adj[k])
                {
                    _adjKind[e] = kind;
                    _adjIndex[e++] = c;
                }

            CollisionRadius = Math.Max(thickness / 2, 5e-4);
            SelfRadius = 0.45 * Math.Min(Dx, Dy);
        }

        public string Id { get; }
        public int Nx { get; }
        public int Ny { get; }
        public double Dx { get; }
        public double Dy { get; }
        public double Thickness { get; }
        public double Mass { get; }
        public string Material { get; }
        public SheetStiffness Stiffness { get; }

        /// <summary>Its plastic moment a unit width (N·m/m): 0 for a sheet that springs back from any bend.</summary>
        public double YieldMoment { get; }

        /// <summary>How close its particles keep to a body or the ground (m): half its thickness, at least half a millimetre.</summary>
        public double CollisionRadius { get; set; }

        /// <summary>How far apart two of its particles further than two grid steps apart keep (m).</summary>
        public double SelfRadius { get; set; }

        /// <summary>Its own damping of motion (1/s), on top of the air's.</summary>
        public double Damping { get; set; } = 0.2;

        /// <summary>The longest substep it takes (s).</summary>
        public double MaxSubstep { get; set; } = 1e-3;

        /// <summary>Whether any hinge has taken a set (a crease).</summary>
        public bool Creased { get; private set; }

        public int Index(int i, int j) => i * Ny + j;

        public IReadOnlyList<Vec3> Positions => _x;
        public IReadOnlyList<Vec3> Velocities => _v;

        /// <summary>Its triangles, three particle indices each: two per cell.</summary>
        public IEnumerable<(int A, int B, int C)> Triangles()
        {
            for (int i = 0; i + 1 < Nx; i++)
                for (int j = 0; j + 1 < Ny; j++)
                {
                    yield return (Index(i, j), Index(i + 1, j), Index(i + 1, j + 1));
                    yield return (Index(i, j), Index(i + 1, j + 1), Index(i, j + 1));
                }
        }

        /// <summary>A steady force on a particle (N), held until it is set again (a finger's press, a weight hung on it).</summary>
        public void Push(int k, Vec3 force) => _push[k] = force;

        /// <summary>Holds a particle where it is now, on <paramref name="body"/> (null: the world).</summary>
        public void Pin(int k, SceneBody? body)
        {
            _pinned[k] = true;
            _pinBody[k] = body;
            _pinLocal[k] = body != null ? body.Orientation.InverseRotate(_x[k] - body.Position) : _x[k];
            _w[k] = 0;
        }

        public bool IsPinned(int k) => _pinned[k];

        /// <summary>Moves a pinned particle to a new place in its body's frame (or the world's).</summary>
        public void MovePin(int k, Vec3 local)
        {
            if (_pinned[k]) _pinLocal[k] = local;
        }

        public Vec3 PinLocal(int k) => _pinLocal[k];

        /// <summary>Lets a pinned particle go.</summary>
        public void Unpin(int k)
        {
            if (!_pinned[k]) return;
            _pinned[k] = false;
            _pinBody[k] = null;
            _w[k] = 1 / _m[k];
        }

        /// <summary>The kinetic energy of its particles (J).</summary>
        /// <summary>
        /// [h-kumas-durum] The sheet's physical state as it stands: how far its links are stretched (their length over their
        /// rest length), how far its cells are sheared (their corner off square), how sharply it bends (the turn between
        /// neighbouring triangles over their shared edge's reach) and where it is folded (edges whose two triangles face
        /// more than 120° apart, joined into lines), for an outside tester's 0.12 report: none of it could be read.
        /// </summary>
        private Dictionary<long, int>? _linkOf;

        private int LinkOf(int a, int b)
        {
            if (_linkOf == null)
            {
                _linkOf = new Dictionary<long, int>();
                for (int c = 0; c < _links.Length; c++) _linkOf[Math.Min(_links[c].A, _links[c].B) * (long)_x.Length + Math.Max(_links[c].A, _links[c].B)] = c;
            }

            return _linkOf.TryGetValue(Math.Min(a, b) * (long)_x.Length + Math.Max(a, b), out int k) ? k : -1;
        }

        /// <summary>[kumas-muhendislik] Every cell's strains and forces per width, the sheet's strain and stress map.</summary>
        public List<ClothCell> StrainMap()
        {
            var cells = new List<ClothCell>((Nx - 1) * (Ny - 1));
            double Strain(int a, int b)
            {
                int c = LinkOf(a, b);
                return c >= 0 && _links[c].Rest > 0 ? (_x[a] - _x[b]).Length / _links[c].Rest - 1 : 0;
            }

            double Angle(double u, double v, double d) => Math.Acos(Math.Max(-1, Math.Min(1, (u * u + v * v - d * d) / Math.Max(1e-18, 2 * u * v))));
            double RestOf(int a, int b, double fallback)
            {
                int c = LinkOf(a, b);
                return c >= 0 ? _links[c].Rest : fallback;
            }

            for (int i = 0; i + 1 < Nx; i++)
                for (int j = 0; j + 1 < Ny; j++)
                {
                    int p00 = Index(i, j), p10 = Index(i + 1, j), p01 = Index(i, j + 1), p11 = Index(i + 1, j + 1);
                    double eu = 0.5 * (Strain(p00, p10) + Strain(p01, p11)), ev = 0.5 * (Strain(p00, p01) + Strain(p10, p11));
                    double ru = RestOf(p00, p10, Dx), rv = RestOf(p00, p01, Dy), rd = RestOf(p00, p11, Math.Sqrt(Dx * Dx + Dy * Dy));
                    double gamma = Angle(ru, rv, rd) - Angle((_x[p10] - _x[p00]).Length, (_x[p01] - _x[p00]).Length, (_x[p11] - _x[p00]).Length);
                    var centre = (_x[p00] + _x[p10] + _x[p01] + _x[p11]) * 0.25;
                    // the forces across the cell: its grid lines' springs (each shared with the cell beside it) and its diagonals,
                    // resolved along the cell's own u and v and taken per width
                    var du = (_x[p10] - _x[p00] + _x[p11] - _x[p01]).Normalized();
                    var dv = (_x[p01] - _x[p00] + _x[p11] - _x[p10]).Normalized();
                    double fu = 0, fv = 0;
                    void Take(int a, int b, int share)
                    {
                        int c = LinkOf(a, b);
                        if (c < 0) return;
                        var d = _x[b] - _x[a];
                        double len = d.Length;
                        if (len < 1e-15) return;
                        var f = d * ((len - _links[c].Rest) / _links[c].Compliance / len / share);
                        fu += Math.Abs(f.Dot(du));
                        fv += Math.Abs(f.Dot(dv));
                    }

                    int sharesU0 = (j > 0 ? 1 : 0) + 1, sharesU1 = 1 + (j + 1 < Ny - 1 ? 1 : 0);
                    int sharesV0 = (i > 0 ? 1 : 0) + 1, sharesV1 = 1 + (i + 1 < Nx - 1 ? 1 : 0);
                    double fuLines = 0, fvLines = 0, fuDiag = 0, fvDiag = 0;
                    Take(p00, p10, sharesU0);
                    Take(p01, p11, sharesU1);
                    fuLines = fu;
                    fvLines = fv;
                    fu = fv = 0;
                    Take(p00, p01, sharesV0);
                    Take(p10, p11, sharesV1);
                    double fuV = fu, fvV = fv;
                    fu = fv = 0;
                    Take(p00, p11, 1);
                    Take(p10, p01, 1);
                    fuDiag = fu;
                    fvDiag = fv;
                    double forceU = (fuLines + fuDiag) / Dy, forceV = (fvV + fvDiag) / Dx;   // a diagonal crosses both cuts, each its own component
                    cells.Add(new ClothCell(i, j, centre, eu, ev, gamma, forceU * Math.Sign(eu), forceV * Math.Sign(ev), Stiffness.Shear * gamma));
                }

            return cells;
        }

        /// <summary>
        /// [kumas-muhendislik] The elastic energy the sheet holds now (J): its springs' ½k·(l − l₀)² (stretch and shear) and its
        /// hinges' ½K·(φ − φ₀)² (bending, against each hinge's rest turn, a crease's included).
        /// </summary>
        public (double Membrane, double Bending) ElasticEnergy()
        {
            double membrane = 0, bending = 0;
            foreach (var l in _links)
            {
                double d = (_x[l.A] - _x[l.B]).Length - l.Rest;
                membrane += 0.5 * d * d / l.Compliance;
            }

            for (int h = 0; h < _hinges.Length; h++)
            {
                var hg = _hinges[h];
                double e = Turn(ref hg, _x, out _, out _, out _) - hg.Rest;
                bending += 0.5 * hg.K * e * e;
            }

            return (membrane, bending);
        }

        /// <summary>[kumas-muhendislik] The sheet as it is now, a Wavefront OBJ: its particles and its grid's triangles.</summary>
        public string ToObj()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("# ").Append(Id).Append(' ').Append(Nx).Append(" x ").Append(Ny).Append('\n');
            foreach (var p in _x)
                sb.Append("v ").Append(p.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                  .Append(p.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                  .Append(p.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            foreach (var (a, b, c) in Triangles()) sb.Append("f ").Append(a + 1).Append(' ').Append(b + 1).Append(' ').Append(c + 1).Append('\n');
            return sb.ToString();
        }

        public ClothState State()
        {
            var st = new ClothState { Particles = _x.Length, Nx = Nx, Ny = Ny, Creased = Creased, KineticJ = KineticEnergy };
            for (int k = 0; k < _x.Length; k++)
                if (_pinned[k]) st.Pinned.Add(k);
            double sum = 0;
            int n = 0;
            foreach (var l in _links)
            {
                if (!(l.Rest > 0)) continue;
                double e = (_x[l.A] - _x[l.B]).Length / l.Rest - 1;
                sum += e;
                n++;
                if (e > st.StretchMax)
                {
                    st.StretchMax = e;
                    st.StretchAt = (_x[l.A] + _x[l.B]) * 0.5;
                }
            }

            st.StretchMean = n > 0 ? sum / n : 0;
            for (int i = 0; i + 1 < Nx; i++)
                for (int j = 0; j + 1 < Ny; j++)
                {
                    var u = _x[Index(i + 1, j)] - _x[Index(i, j)];
                    var v = _x[Index(i, j + 1)] - _x[Index(i, j)];
                    double cos = u.Dot(v) / Math.Max(1e-12, u.Length * v.Length);
                    st.ShearMaxDeg = Math.Max(st.ShearMaxDeg, Math.Abs(90 - Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI));
                }

            // every interior edge: the turn between the triangles on its two sides
            var tris = Triangles().ToList();
            var normals = tris.Select(t => (_x[t.B] - _x[t.A]).Cross(_x[t.C] - _x[t.A]).Normalized()).ToList();
            var edges = new Dictionary<long, int>();
            var folds = new List<(int A, int B, double Deg)>();
            for (int k = 0; k < tris.Count; k++)
            {
                var (a, b, c) = tris[k];
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                {
                    long key = Math.Min(p, q) * (long)_x.Length + Math.Max(p, q);
                    if (!edges.TryGetValue(key, out int other))
                    {
                        edges[key] = k;
                        continue;
                    }

                    double turn = Math.Acos(Math.Max(-1, Math.Min(1, normals[k].Dot(normals[other])))) * 180 / Math.PI;
                    double reach = Math.Max(1e-9, 0.5 * (Dx + Dy));
                    double curvature = 2 * Math.Sin(turn * Math.PI / 360) / reach;
                    if (curvature > st.BendMaxCurvature)
                    {
                        st.BendMaxCurvature = curvature;
                        st.BendAt = (_x[p] + _x[q]) * 0.5;
                    }

                    if (turn > 120) folds.Add((p, q, turn));
                }
            }

            // fold edges sharing a particle are one fold: its ends the two farthest of its particles
            var parent = new Dictionary<int, int>();
            int Find(int x)
            {
                while (parent.TryGetValue(x, out int px) && px != x) x = px;
                return x;
            }

            foreach (var (a, b, _) in folds)
            {
                if (!parent.ContainsKey(a)) parent[a] = a;
                if (!parent.ContainsKey(b)) parent[b] = b;
                parent[Find(a)] = Find(b);
            }

            foreach (var group in folds.GroupBy(f => Find(f.A)))
            {
                var pts = group.SelectMany(f => new[] { f.A, f.B }).Distinct().ToList();
                int s0 = pts[0], s1 = pts[0];
                double best = -1;
                foreach (var p in pts)
                    foreach (var q in pts)
                    {
                        double d = (_x[p] - _x[q]).LengthSquared;
                        if (d > best)
                        {
                            best = d;
                            s0 = p;
                            s1 = q;
                        }
                    }

                st.Folds.Add((_x[s0], _x[s1], group.Max(f => f.Deg)));
            }

            return st;
        }

        public double KineticEnergy
        {
            get
            {
                double e = 0;
                for (int k = 0; k < _x.Length; k++) e += 0.5 * _m[k] * _v[k].LengthSquared;
                return e;
            }
        }

        /// <summary>Its centre of mass (m).</summary>
        public Vec3 Centre
        {
            get
            {
                var c = Vec3.Zero;
                double m = 0;
                for (int k = 0; k < _x.Length; k++)
                {
                    c += _x[k] * _m[k];
                    m += _m[k];
                }

                return c / m;
            }
        }

        /// <summary>The largest stretch of any warp or weft line against its rest length (strain).</summary>
        public double MaxStretch
        {
            get
            {
                double s = 0;
                foreach (var l in _links) s = Math.Max(s, (_x[l.A] - _x[l.B]).Length / l.Rest - 1);
                return s;
            }
        }

        /// <summary>The set its creases keep: the largest rest turn a hinge has taken (rad).</summary>
        public double LargestSet
        {
            get
            {
                double s = 0;
                foreach (var h in _hinges) s = Math.Max(s, Math.Abs(h.Rest));
                return s;
            }
        }

        /// <summary>The bending moment its u hinges carry across grid line <paramref name="i"/> now (N·m), and their mean turn there (rad).</summary>
        public (double Moment, double Turn) BendingAt(int i)
        {
            double m = 0, t = 0;
            int count = 0;
            for (int c = 0; c < _hinges.Length; c++)
            {
                ref var hg = ref _hinges[c];
                if (hg.M / Ny != i || hg.A / Ny == i) continue;   // a u hinge at that line
                double e = Turn(ref hg, _x, out _, out _, out _) - hg.Rest;
                m += hg.K * e;
                t += e;
                count++;
            }

            return (m, count > 0 ? t / count : 0);
        }

        /// <summary>The force on particle <paramref name="k"/> now (N): its constraints' and its weight under <paramref name="gravity"/>.</summary>
        public Vec3 ForceOn(int k, Vec3 gravity) => -Elastic(k, _x, out _) + gravity * _m[k];

        private static Vec3 Pinned(SceneBody? body, Vec3 local) => body != null ? body.Position + body.Orientation.Rotate(local) : local;

        /// <summary>Steps it over <paramref name="dt"/> in the scene: its bodies, the ground, gravity and the air.</summary>
        /// <summary>
        /// [kumas-muhendislik] Its tensile strength per width (N/m), along the warp and the weft alike: a grid line's spring
        /// whose force per the width it stands for passes it breaks, and the load it carried moves to its neighbours, so a
        /// tear runs on by itself; 0 never tears. A woven fabric's from its strip test (ASTM D5035, N per 25 or 50 mm); a film,
        /// a paper or a sheet of plastic or metal its material's tensile strength times its thickness.
        /// </summary>
        public double Strength { get; set; }

        /// <summary>
        /// [kumas-muhendislik] A seam across the warp between grid columns <see cref="SeamU"/> and SeamU + 1 (−1 for none):
        /// two panels sewn together there, holding <see cref="SeamEfficiency"/> of the fabric's strength.
        /// </summary>
        public int SeamU { get; }

        public double SeamEfficiency { get; set; } = 0.8;

        /// <summary>[kumas-muhendislik] Springs torn so far, and the first tear's place and time (s since it was made).</summary>
        public int Torn { get; private set; }

        public Vec3 FirstTearAt { get; private set; }

        public bool SeamTorn { get; private set; }

        private void Tear()
        {
            if (!(Strength > 0)) return;
            for (int c = 0; c < _links.Length; c++)
            {
                var l = _links[c];
                if (!(l.Width > 0) || double.IsInfinity(l.Compliance)) continue;
                double tension = ((_x[l.A] - _x[l.B]).Length - l.Rest) / l.Compliance;
                double limit = Strength * (l.Seam ? SeamEfficiency : 1) * l.Width;
                if (tension <= limit) continue;
                if (Torn == 0) FirstTearAt = (_x[l.A] + _x[l.B]) * 0.5;
                if (l.Seam) SeamTorn = true;
                _links[c].Compliance = double.PositiveInfinity;   // it carries nothing more
                Torn++;
                CutCellsBeside(l.A, l.B);
            }
        }

        private bool Cut(int a, int b)
        {
            int c = LinkOf(a, b);
            return c < 0 || double.IsInfinity(_links[c].Compliance);
        }

        /// <summary>A cell whose two grid lines across the same direction are both torn is parted: its diagonals go too.</summary>
        private void CutCellsBeside(int a, int b)
        {
            int ia = a / Ny, ja = a % Ny, ib = b / Ny, jb = b % Ny;
            void Diagonals(int i, int j)
            {
                if (i < 0 || j < 0 || i + 1 >= Nx || j + 1 >= Ny) return;
                int p00 = Index(i, j), p10 = Index(i + 1, j), p01 = Index(i, j + 1), p11 = Index(i + 1, j + 1);
                bool parted = (Cut(p00, p10) && Cut(p01, p11)) || (Cut(p00, p01) && Cut(p10, p11));
                if (!parted) return;
                foreach (var (x, y) in new[] { (p00, p11), (p10, p01) })
                {
                    int d = LinkOf(x, y);
                    if (d >= 0) _links[d].Compliance = double.PositiveInfinity;
                }
            }

            int i0 = Math.Min(ia, ib), j0 = Math.Min(ja, jb);
            if (ja == jb) { Diagonals(i0, j0 - 1); Diagonals(i0, j0); }   // a u line: the cells on its two sides
            else { Diagonals(i0 - 1, j0); Diagonals(i0, j0); }           // a v line
        }

        public void Step(PhysicsScene scene, double dt)
        {
            if (!(dt > 0)) return;
            int n = _x.Length;
            int subs = Math.Max(1, (int)Math.Ceiling(dt / MaxSubstep));
            double h = dt / subs, invH2 = 1 / (h * h);
            Near(scene);
            Air(scene);
            var g = scene.Gravity;
            double keep = Math.Max(0, 1 - Damping * h);
            for (int s = 0; s < subs; s++)
            {
                // where each particle would go on its own (its inertia, gravity, the air): backward Euler's target
                // [hareketli-yuz] the cloth's own loss is on its motion against what carries it: taken from the world, a cloth on a car
                // at 12 m/s was pulled back at a quarter of its weight with no air about
                var (way, spin, middle) = Carrier(out var along);
                for (int k = 0; k < n; k++)
                {
                    if (_pinned[k])
                    {
                        // [hareketli-yuz] its share of the step's way: the whole of it in the first substep flung the cloth along
                        _p[k] = _x[k] + (Pinned(_pinBody[k], _pinLocal[k]) - _x[k]) / (subs - s);
                        continue;
                    }

                    _y[k] = _x[k] + (along + (_v[k] - along) * keep) * h + (g + _f[k] * _w[k]) * (h * h);
                    // the Newton step from where it is (a hard push's target can lie far off the sheet's shape), gone on with its carrier:
                    // with its pins alone gone on, each row under them stood askew by a step's way, and a curtain on a cart at 1 m/s
                    // folded under its rail and stayed so
                    _p[k] = _x[k] + (way + spin.Cross(_x[k] - middle)) * h;
                }

                Newton(invH2);
                double left = (subs - s - 1) * h;
                if (left > 0) StandBack(left);
                Collide(scene, h, 1.0 / subs);
                if (left > 0) StandAgain();
                Rise(scene.MaxPushout * h);
                SelfCollide();
                for (int k = 0; k < n; k++)
                {
                    _v[k] = (_p[k] - _x[k]) / h;
                    _x[k] = _p[k];
                }
            }

            // what the pinned particles hold: each pulls on its body at its pin with its constraints' force and its weight
            for (int k = 0; k < n; k++)
            {
                if (!_pinned[k] || _pinBody[k] is not { IsStatic: false } body) continue;
                var f = -Elastic(k, _x, out _) + g * _m[k];
                if (f.LengthSquared > 0 && double.IsFinite(f.X + f.Y + f.Z)) body.AddForceAtPoint(f, _x[k]);
            }

            Yield();
            Tear();   // [kumas-muhendislik]
        }

        private readonly List<(SceneBody B, Vec3 X, Quat Q)> _stood = new List<(SceneBody, Vec3, Quat)>();

        /// <summary>[adim-yolu] The bodies near it where they were <paramref name="ago"/> seconds before the step's end: a plate that went its whole way in the first substep flung the cloth on it.</summary>
        private void StandBack(double ago)
        {
            _stood.Clear();
            foreach (var b in _near)
            {
                if (!b.Goes) continue;
                _stood.Add((b, b.Position, b.Orientation));
                b.Position -= b.Velocity * ago;
                double w = b.AngularVelocity.Length;
                if (w * ago > 1e-12) b.Orientation = (Quat.FromAxisAngle(b.AngularVelocity / w, -w * ago) * b.Orientation).Normalized();
            }
        }

        private void StandAgain()
        {
            foreach (var (b, x, q) in _stood) (b.Position, b.Orientation) = (x, q);
        }

        /// <summary>
        /// [hareketli-yuz] The motion that all it is pinned to has in common, at the pins' middle: one cart's own; none where one of them is
        /// the world or stands. A loose cloth has no carrier; its own loss goes with its middle (<paramref name="own"/>).
        /// </summary>
        private (Vec3 Way, Vec3 Spin, Vec3 Middle) Carrier(out Vec3 own)
        {
            int pins = 0;
            Vec3 middle = Vec3.Zero, momentum = Vec3.Zero;
            double mass = 0;
            for (int k = 0; k < _x.Length; k++)
            {
                mass += _m[k];
                momentum += _v[k] * _m[k];
                if (!_pinned[k]) continue;
                pins++;
                middle += _x[k];
            }

            own = pins == 0 && mass > 0 ? momentum / mass : Vec3.Zero;
            if (pins == 0) return default;
            middle /= pins;
            Vec3 way = Vec3.Zero, spin = Vec3.Zero;
            SceneBody? last = null;
            for (int k = 0; k < _x.Length; k++)
            {
                if (!_pinned[k]) continue;
                if (_pinBody[k] is not { Goes: true } b) return default;
                if (b == last) continue;
                (way, spin) = last == null ? (b.PointVelocity(middle), b.AngularVelocity) : (Common(way, b.PointVelocity(middle)), Common(spin, b.AngularVelocity));
                last = b;
            }

            own = way;
            return (way, spin, middle);

            static Vec3 Common(Vec3 a, Vec3 b) => new Vec3(Least(a.X, b.X), Least(a.Y, b.Y), Least(a.Z, b.Z));
            static double Least(double a, double b) => a * b <= 0 ? 0 : Math.Abs(a) < Math.Abs(b) ? a : b;
        }

        /// <summary>The last solve's conjugate-gradient iterations and its residual against its start.</summary>
        public int LastIterations { get; private set; }
        public double LastResidual { get; private set; }

        /// <summary>The most conjugate-gradient iterations a substep's solve takes.</summary>
        public int Iterations { get; set; } = 300;

        /// <summary>
        /// One Newton step of backward Euler from where it is: (M/h² + H)·Δ = −(M/h²·(x − y) + ∇E), H the energy's
        /// stiffness (Gauss–Newton), solved by conjugate gradients with each particle's own 3 × 3 block as the
        /// preconditioner; pinned particles do not move. At rest its answer is the exact balance of forces.
        /// </summary>
        private void Newton(double invH2)
        {
            int n = _x.Length;
            if (_cx.Length != 3 * n) LayOut();
            Linearise(invH2);
            Solve();   // Mechanics/Cloth.Solve.cs
            for (int k = 0; k < n; k++)
            {
                double x = _cx[k], y = _cx[n + k], z = _cx[2 * n + k];
                if (!_pinned[k] && double.IsFinite(x + y + z)) _p[k] += new Vec3(x, y, z);
            }
        }

        /// <summary>A symmetric 3 × 3 matrix: a particle's stiffness.</summary>
        private struct Sym
        {
            public double Xx, Yy, Zz, Xy, Xz, Yz;

            public void AddOuter(Vec3 a, double k)
            {
                Xx += k * a.X * a.X;
                Yy += k * a.Y * a.Y;
                Zz += k * a.Z * a.Z;
                Xy += k * a.X * a.Y;
                Xz += k * a.X * a.Z;
                Yz += k * a.Y * a.Z;
            }

            /// <summary>Adds a·aᵀ + s·1.</summary>
            public void Add(Vec3 a, double s)
            {
                Xx += a.X * a.X + s;
                Yy += a.Y * a.Y + s;
                Zz += a.Z * a.Z + s;
                Xy += a.X * a.Y;
                Xz += a.X * a.Z;
                Yz += a.Y * a.Z;
            }
        }

        /// <summary>
        /// The gradient of its elastic energy at particle <paramref name="k"/> (the force on it, the other way) and that
        /// energy's stiffness there: each spring's (its compression's sideways part left out, which keeps it positive),
        /// each hinge's and each cell's twist's (Gauss–Newton: the constraint's gradient squared).
        /// </summary>
        private Vec3 Elastic(int k, Vec3[] x, out Sym hess)
        {
            hess = default;
            var grad = Vec3.Zero;
            for (int e = _adjStart[k]; e < _adjStart[k + 1]; e++)
            {
                int c = _adjIndex[e];
                switch (_adjKind[e])
                {
                    case 0:
                    {
                        ref var l = ref _links[c];
                        int other = l.A == k ? l.B : l.A;
                        var d = x[k] - x[other];
                        double len = d.Length;
                        if (len < 1e-12) break;
                        var dir = d / len;
                        double kk = 1 / l.Compliance;
                        grad += dir * (kk * (len - l.Rest));
                        double side = Math.Max(0, 1 - l.Rest / len);
                        hess.Xx += kk * side;
                        hess.Yy += kk * side;
                        hess.Zz += kk * side;
                        hess.AddOuter(dir, kk * (1 - side));
                        break;
                    }
                    case 1:
                    {
                        ref var hg = ref _hinges[c];
                        if (!(hg.K > 0)) break;
                        double phi = Turn(ref hg, x, out var t, out var a, out var b);
                        double la = a.LengthSquared, lb = b.LengthSquared;
                        if (la < 1e-20 || lb < 1e-20) break;
                        var ga = t.Cross(a) / la;
                        var gb = t.Cross(b) / lb;
                        var gk = k == hg.A ? ga : k == hg.B ? gb : -(ga + gb);
                        double err = phi - hg.Rest;
                        if (err > Math.PI) err -= 2 * Math.PI;
                        else if (err < -Math.PI) err += 2 * Math.PI;
                        grad += gk * (hg.K * err);
                        hess.AddOuter(gk, hg.K);
                        break;
                    }
                    default:
                    {
                        ref var tw = ref _twists[c];
                        var nrm = (x[tw.D] - x[tw.A]).Cross(x[tw.C] - x[tw.B]);
                        double nl = nrm.Length;
                        if (nl < 1e-20) break;
                        nrm /= nl;
                        double C = (x[tw.A] - x[tw.B] - x[tw.C] + x[tw.D]).Dot(nrm);
                        double sign = k == tw.A || k == tw.D ? 1 : -1, kt = 1 / tw.Compliance;
                        grad += nrm * (kt * C * sign);
                        hess.AddOuter(nrm, kt);
                        break;
                    }
                }
            }

            return grad;
        }

        /// <summary>The hinge's signed turn at its middle particle about its axis, and its gradients' parts.</summary>
        private static double Turn(ref Hinge c, Vec3[] x, out Vec3 axis, out Vec3 a, out Vec3 b)
        {
            axis = x[c.T1] - x[c.T0];
            double al = axis.Length;
            axis = al > 1e-12 ? axis / al : Vec3.UnitZ;
            a = x[c.M] - x[c.A];
            b = x[c.B] - x[c.M];
            a -= axis * axis.Dot(a);
            b -= axis * axis.Dot(b);
            return Math.Atan2(axis.Dot(a.Cross(b)), a.Dot(b));
        }

        /// <summary>[kagit-kat] A hinge bent past its plastic moment keeps the turn beyond it (hardened as it goes).</summary>
        private void Yield()
        {
            if (!(YieldMoment > 0)) return;
            for (int c = 0; c < _hinges.Length; c++)
            {
                ref var hg = ref _hinges[c];
                if (!(hg.K > 0) || !(hg.Cap > 0)) continue;
                double e = Turn(ref hg, _x, out _, out _, out _) - hg.Rest;
                if (e > Math.PI) e -= 2 * Math.PI;
                else if (e < -Math.PI) e += 2 * Math.PI;
                double cap = hg.Cap + _hardening * hg.K * hg.Turned;
                if (Math.Abs(hg.K * e) <= cap) continue;
                double d = (Math.Abs(hg.K * e) - cap) / (hg.K * (1 + _hardening));
                hg.Rest += Math.Sign(e) * d;
                if (hg.Rest > Math.PI) hg.Rest -= 2 * Math.PI;
                else if (hg.Rest < -Math.PI) hg.Rest += 2 * Math.PI;
                hg.Turned += d;
                Creased = true;
            }
        }

        /// <summary>The bodies near it now: those whose bounds come within a cell of its own.</summary>
        private void Near(PhysicsScene scene)
        {
            _near.Clear();
            var lo = _x[0];
            var hi = _x[0];
            foreach (var x in _x)
            {
                lo = new Vec3(Math.Min(lo.X, x.X), Math.Min(lo.Y, x.Y), Math.Min(lo.Z, x.Z));
                hi = new Vec3(Math.Max(hi.X, x.X), Math.Max(hi.Y, x.Y), Math.Max(hi.Z, x.Z));
            }

            double pad = Math.Max(Dx, Dy) + CollisionRadius + 0.05;
            foreach (var b in scene.Bodies)
            {
                if (!b.Collides || b.WireShape is not { } shape) continue;   // [acik-kabuk-sivi] an open model's surface, not its hull
                double r = shape.BoundingRadius + pad;
                var c = b.Position;
                if (c.X + r < lo.X || c.X - r > hi.X || c.Y + r < lo.Y || c.Y - r > hi.Y || c.Z + r < lo.Z || c.Z - r > hi.Z) continue;
                _near.Add(b);
            }
        }

        /// <summary>The air on each triangle: its pressure across it and its drag along it, shared by its three particles.</summary>
        private void Air(PhysicsScene scene)
        {
            for (int k = 0; k < _f.Length; k++) _f[k] = _push[k];
            double rho = scene.AirDensity;
            if (!(rho > 0)) return;
            var wind = scene.Wind;
            foreach (var (a, b, c) in Triangles())
            {
                var cross = (_x[b] - _x[a]).Cross(_x[c] - _x[a]);
                double twice = cross.Length;
                if (twice < 1e-14) continue;
                var nrm = cross / twice;
                double area = twice / 2;
                var rel = (_v[a] + _v[b] + _v[c]) / 3 - wind;
                double vn = rel.Dot(nrm);
                var along = rel - nrm * vn;
                var f = nrm * (-0.5 * rho * PlateNormalCoefficient * Math.Abs(vn) * vn * area) - along * (0.5 * rho * SkinFriction * along.Length * area);
                f /= 3;
                _f[a] += f;
                _f[b] += f;
                _f[c] += f;
            }
        }

        private void Collide(PhysicsScene scene, double h, double share)
        {
            double r = CollisionRadius, most = scene.MaxPushout * Math.Min(h, Settles);
            int n = _x.Length;
            for (int k = 0; k < n; k++)
            {
                if (_pinned[k]) continue;
                if (scene.GroundEnabled)
                {
                    double gz = scene.GroundHeight(_p[k].X, _p[k].Y);
                    double pen = gz + r - _p[k].Z;
                    if (pen > 0)
                    {
                        var nrm = scene.GroundNormal(_p[k].X, _p[k].Y);
                        pen = Leave(k, nrm, pen, Came(k, nrm, Vec3.Zero, h), most);
                        _p[k] += nrm * pen;
                        Rub(k, nrm, pen, Vec3.Zero, Materials.Pair(Material, scene.GroundMaterial), null, h, share);
                    }
                }

                foreach (var b in _near)
                {
                    var shape = b.WireShape!;
                    var local = b.Orientation.InverseRotate(_p[k] - b.Position);
                    if (local.LengthSquared > (shape.BoundingRadius + r) * (shape.BoundingRadius + r)) continue;
                    if (!b.SignedDistanceSolid(shape, local, r, out double d, out var nl) || d >= r) continue;
                    var nrm = b.Orientation.Rotate(nl);
                    var surface = b.FaceVelocity(_p[k]);
                    double pen = Leave(k, nrm, r - d, Came(k, nrm, surface, h), most);
                    var before = _p[k];
                    _p[k] += nrm * pen;
                    Rub(k, nrm, pen, surface, Materials.Pair(Material, b.Material), b, h, share);
                    if (!b.IsStatic)
                    {
                        // the body takes what the particle was pushed by, the other way, over its share of the step
                        var push = (_p[k] - before) * (_m[k] / (h * h));
                        b.AddForceAtPoint(-push * share, _p[k]);
                    }
                }
            }

            CollideTriangles(scene, h, share, most);
        }

        /// <summary>How far a particle came into a surface over the substep (m).</summary>
        private double Came(int k, Vec3 nrm, Vec3 surface, double h) => Math.Max(0, -nrm.Dot(_p[k] - _x[k] - surface * h));

        /// <summary>The time a particle's stiffest springs answer in (s): moved out of a surface faster than that, it squeezes a steel sheet as nothing real could.</summary>
        private double Settles => Math.Min(Dx / Math.Sqrt(Stiffness.StretchU / Stiffness.Areal), Dy / Math.Sqrt(Stiffness.StretchV / Stiffness.Areal));

        /// <summary>
        /// [kumas-zemin] What of a push out of a surface gives speed: the way it came in over the substep. What it was in the surface already is
        /// undone in place (at most <paramref name="most"/>): a curtain hung 10 cm into the floor was thrown out of it at 100 m/s.
        /// </summary>
        private double Leave(int k, Vec3 nrm, double pen, double came, double most)
        {
            double old = pen - came;
            if (old <= 0) return pen;
            var back = nrm * Math.Min(old, most);
            _p[k] += back;
            _x[k] += back;
            var still = nrm * (old - back.Length);
            _in = (Vec3.Min(_in.Lo, still), Vec3.Max(_in.Hi, still));
            return came;
        }

        private (Vec3 Lo, Vec3 Hi) _in;   // how far it is still in surfaces, to each side

        /// <summary>A loose sheet set into a surface comes out of it whole, as a body does, at most <paramref name="most"/>: its lowest rows alone would be pushed up into the rest of it.</summary>
        private void Rise(double most)
        {
            var way = _in.Lo + _in.Hi;
            double far = way.Length;
            _in = default;
            if (far <= CollisionRadius || Torn > 0 || Array.IndexOf(_pinned, true) >= 0) return;
            way *= Math.Min(1, most / far);
            for (int k = 0; k < _x.Length; k++)
            {
                _p[k] += way;
                _x[k] += way;
            }
        }

        /// <summary>
        /// [h-kumas-masa] Its triangles as plates of its collision radius: particles resting on a table's top and hanging
        /// down its side have a triangle between them that cuts the table's edge (a 29 mm grid over a square edge cut 12 mm
        /// into it, the top showing through the cloth). Each triangle near a solid is pushed out of it by the least move
        /// that frees it, by separating axes for a box or a convex hull (the solid's faces, the triangle's own normal, its
        /// edges crossed with the solid's axes); for a round solid by its signed distance at the triangle's middle and the
        /// middles of its edges. The push moves its free particles alike (the triangle as a whole), with friction, and
        /// acts back on the body; a triangle pinned to a body does not collide with that body.
        /// </summary>
        private void CollideTriangles(PhysicsScene scene, double h, double share, double most)
        {
            if (_near.Count == 0) return;
            double r = CollisionRadius;
            for (int i = 0; i + 1 < Nx; i++)
                for (int j = 0; j + 1 < Ny; j++)
                {
                    TriangleContact(Index(i, j), Index(i + 1, j), Index(i + 1, j + 1), r, h, share, most);
                    TriangleContact(Index(i, j), Index(i + 1, j + 1), Index(i, j + 1), r, h, share, most);
                }
        }

        private void TriangleContact(int a, int b, int c, double r, double h, double share, double most)
        {
            bool fa = !_pinned[a], fb = !_pinned[b], fc = !_pinned[c];
            int free = (fa ? 1 : 0) + (fb ? 1 : 0) + (fc ? 1 : 0);
            if (free == 0) return;
            var mid = (_p[a] + _p[b] + _p[c]) / 3;
            double reach = Math.Max((_p[a] - mid).Length, Math.Max((_p[b] - mid).Length, (_p[c] - mid).Length)) + r;
            foreach (var body in _near)
            {
                // a triangle held by a pin on this body is fastened to it there, not lying on it
                if ((!fa && _pinBody[a] == body) || (!fb && _pinBody[b] == body) || (!fc && _pinBody[c] == body)) continue;
                var shape = body.WireShape!;
                var lm = body.Orientation.InverseRotate(mid - body.Position);
                if ((lm - shape.LocalCentre).LengthSquared > (shape.LocalRadius + reach) * (shape.LocalRadius + reach)) continue;
                if (!body.SignedDistanceSolid(shape, lm, reach, out _, out _)) continue;
                var la = body.Orientation.InverseRotate(_p[a] - body.Position);
                var lb = body.Orientation.InverseRotate(_p[b] - body.Position);
                var lc = body.Orientation.InverseRotate(_p[c] - body.Position);
                Vec3? local = null;
                if (body.Pieces is { Length: > 0 } pieces)
                {
                    foreach (var piece in pieces)
                        if (TrianglePush(piece, la, lb, lc, r) is { } q && (local == null || q.LengthSquared > local.Value.LengthSquared)) local = q;
                }
                else
                {
                    local = TrianglePush(shape, la, lb, lc, r);
                }

                if (local is not { } pl) continue;
                var push = body.Orientation.Rotate(pl) * (3.0 / free);
                double pen = push.Length;
                if (!(pen > 0)) continue;
                var surface = body.FaceVelocity(mid);
                var pair = Materials.Pair(Material, body.Material);
                var nrm = push / pen;
                double came = Math.Max(Came(a, nrm, surface, h), Math.Max(Came(b, nrm, surface, h), Came(c, nrm, surface, h))) * (3.0 / free);
                var moved = Vec3.Zero;
                foreach (var (k, isFree) in new[] { (a, fa), (b, fb), (c, fc) })
                {
                    if (!isFree) continue;
                    double in1 = Leave(k, nrm, pen, came, most);
                    var before = _p[k];
                    _p[k] += nrm * in1;
                    Rub(k, nrm, in1, surface, pair, body, h, share);
                    moved += (_p[k] - before) * _m[k];
                }

                if (!body.IsStatic) body.AddForceAtPoint(-moved * (share / (h * h)), mid);
                mid = (_p[a] + _p[b] + _p[c]) / 3;
            }
        }

        /// <summary>
        /// The least move (the solid's frame) that takes a triangle, thickened by <paramref name="r"/> on both sides, out of
        /// one convex solid; null when they do not touch.
        /// </summary>
        private static Vec3? TrianglePush(CollisionShape shape, Vec3 a, Vec3 b, Vec3 c, double r)
        {
            if (shape.Kind == ShapeKind.Box || shape.Kind == ShapeKind.ConvexHull || shape.Kind == ShapeKind.Points)
            {
                if (shape.Planes.Length == 0 && shape.Kind != ShapeKind.Box) return null;
                double best = double.MaxValue;
                var bestN = Vec3.Zero;
                var spans = shape.Kind == ShapeKind.Box ? null : shape.PlaneSpans;
                bool Overlaps(Vec3 n, int face = -1)
                {
                    double nl = n.Length;
                    if (nl < 1e-9) return true;
                    n /= nl;
                    double lo, hi;
                    if (shape.Kind == ShapeKind.Box)
                    {
                        var e = shape.HalfExtents;
                        hi = e.X * Math.Abs(n.X) + e.Y * Math.Abs(n.Y) + e.Z * Math.Abs(n.Z);
                        lo = -hi;
                    }
                    else if (face >= 0)
                    {
                        (lo, hi) = spans![face];
                    }
                    else
                    {
                        lo = double.MaxValue;
                        hi = double.MinValue;
                        foreach (var v in shape.Vertices)
                        {
                            double q = v.Dot(n);
                            if (q < lo) lo = q;
                            if (q > hi) hi = q;
                        }
                    }

                    double pa = a.Dot(n), pb = b.Dot(n), pc = c.Dot(n);
                    double smin = Math.Min(pa, Math.Min(pb, pc)) - r, smax = Math.Max(pa, Math.Max(pb, pc)) + r;
                    double up = hi - smin, down = smax - lo;
                    if (up <= 0 || down <= 0) return false;
                    if (up < best)
                    {
                        best = up;
                        bestN = n;
                    }

                    if (down < best)
                    {
                        best = down;
                        bestN = -n;
                    }

                    return true;
                }

                if (shape.Kind == ShapeKind.Box)
                {
                    if (!Overlaps(Vec3.UnitX) || !Overlaps(Vec3.UnitY) || !Overlaps(Vec3.UnitZ)) return null;
                }
                else
                {
                    var planes = shape.Planes;
                    for (int k = 0; k < planes.Length; k++)
                        if (!Overlaps(planes[k].Normal, k)) return null;
                }

                if (!Overlaps((b - a).Cross(c - a))) return null;
                foreach (var e in new[] { b - a, c - b, a - c })
                    if (!Overlaps(e.Cross(Vec3.UnitX)) || !Overlaps(e.Cross(Vec3.UnitY)) || !Overlaps(e.Cross(Vec3.UnitZ))) return null;
                return bestN * best;
            }

            // round or mesh: its signed distance at the triangle's middle and at its edges' middles, the deepest of them
            Vec3? push = null;
            double worst = 0;
            foreach (var p in new[] { (a + b + c) / 3, (a + b) * 0.5, (b + c) * 0.5, (c + a) * 0.5 })
            {
                if (!shape.SignedDistance(p, r, out double d, out var n) || d >= r) continue;
                if (r - d > worst)
                {
                    worst = r - d;
                    push = n * worst;
                }
            }

            return push;
        }

        /// <summary>Coulomb friction on a particle pushed out of a surface by <paramref name="pen"/>: it holds where it touched, or slides less.</summary>
        private void Rub(int k, Vec3 nrm, double pen, Vec3 surface, ContactProperties pair, SceneBody? body, double h, double share)
        {
            var moved = _p[k] - _x[k] - surface * h;
            var tangent = moved - nrm * moved.Dot(nrm);
            double tl = tangent.Length;
            if (tl < 1e-15) return;
            Vec3 take = tl <= pair.StaticFriction * pen ? tangent : tangent * Math.Min(1, pair.KineticFriction * pen / tl);
            _p[k] -= take;
            if (body is { IsStatic: false }) body.AddForceAtPoint(take * (_m[k] / (h * h) * share), _p[k]);
        }

        /// <summary>Its own particles keep apart: two further than two grid steps apart along it stay a cell's width apart.</summary>
        private void SelfCollide()
        {
            double r = SelfRadius, cell = 2 * r;
            if (!(r > 0)) return;
            SortByCell(cell);
            for (int k = 0; k < _p.Length; k++)
            {
                int ik = k / Ny, jk = k % Ny;
                var p = _p[k];
                long cx = (long)Math.Floor(p.X / cell), cy = (long)Math.Floor(p.Y / cell), cz = (long)Math.Floor(p.Z / cell);
                for (long ox = -1; ox <= 1; ox++)
                    for (long oy = -1; oy <= 1; oy++)
                        for (long oz = -1; oz <= 1; oz++)
                        {
                            long key = Pack(cx + ox, cy + oy, cz + oz);
                            int slot = Slot(key);
                            for (int e = _slotStart[slot]; e < _slotStart[slot + 1]; e++)
                            {
                                int o = _slotItem[e];
                                if (o <= k || _cellKey[o] != key) continue;
                                int io = o / Ny, jo = o % Ny;
                                if (Math.Abs(io - ik) <= 2 && Math.Abs(jo - jk) <= 2) continue;
                                var d = _p[o] - _p[k];
                                double l2 = d.LengthSquared;
                                if (l2 >= cell * cell || l2 < 1e-24) continue;
                                double l = Math.Sqrt(l2), wk = _w[k], wo = _w[o];
                                if (wk + wo <= 0) continue;
                                var push = d / l * (cell - l);
                                _p[k] -= push * (wk / (wk + wo));
                                _p[o] += push * (wo / (wk + wo));
                            }
                        }
            }
        }

        private long[] _cellKey = Array.Empty<long>();
        private int[] _slotStart = Array.Empty<int>(), _slotItem = Array.Empty<int>();

        private int Slot(long key) => (int)((ulong)(key * -7046029254386353131L) >> 40) & (_slotStart.Length - 2);

        /// <summary>[kumas-hiz] The particles by the cell they are in, those of one cell in their own order, in one table instead of a list a cell.</summary>
        private void SortByCell(double cell)
        {
            int n = _p.Length;
            if (_cellKey.Length != n)
            {
                int slots = 64;
                while (slots < 2 * n) slots *= 2;
                _cellKey = new long[n];
                _slotItem = new int[n];
                _slotStart = new int[slots + 1];
            }

            Array.Clear(_slotStart, 0, _slotStart.Length);
            for (int k = 0; k < n; k++) _slotStart[Slot(_cellKey[k] = Key(_p[k], cell)) + 1]++;
            for (int c = 1; c < _slotStart.Length; c++) _slotStart[c] += _slotStart[c - 1];
            for (int k = n - 1; k >= 0; k--) _slotItem[--_slotStart[Slot(_cellKey[k]) + 1]] = k;
            // each start went down to its own cell's first: one place over, as the next cell's end was
            for (int c = 0; c + 1 < _slotStart.Length; c++) _slotStart[c] = _slotStart[c + 1];
            _slotStart[^1] = n;
        }

        private static long Key(Vec3 p, double cell) => Pack((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));

        private static long Pack(long x, long y, long z) => ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF);
    }
}
