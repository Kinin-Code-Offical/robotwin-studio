using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    public static partial class AnalysisRun
    {
        /// <summary>
        /// [hava-ince] A box of the air's lattice with the world's parts in it: what stands fixed and the ground laid out once, what moves
        /// laid out again as it goes, each cell's distance to the nearest wall and the wall's own speed. The render's box is one, and the
        /// finer one round the parts inside it another.
        /// </summary>
        private sealed class AirGrid
        {
            /// <summary>Where a moving part is laid out: its cells' box (none: X1 &lt; X0) and the pose it was laid out at.</summary>
            private sealed class Spot
            {
                public AirPart Part = null!;
                public Solid Solid = null!;   // [kabuk-hava] as these cells see it
                public int X0 = 1, X1, Y0, Y1, Z0, Z1;
                public Vec3 LastC;   // from the box's corner
                public Quat LastQ = Quat.Identity;
                public bool Thin;
            }

            private readonly List<Spot> _spots;
            private readonly List<(Solid Solid, bool Thin)> _near;
            private readonly bool _ground;
            private Vec3 _staticsAt, _frame;   // where the box stood as what stands still was laid out, and its speed in the lattice
            private int[] _standing = Array.Empty<int>();
            private readonly List<int> _left = new List<int>();
            private readonly float[] _staticDist;
            private readonly bool[] _staticSolid, _next, _ofPart;
            private readonly bool[]? _floor;   // [zemin-yasasi] the ground's cells

            public AirGrid(Lbm3D lbm, double dx, Vec3 origin, IReadOnlyList<AirPart> moving, IEnumerable<(PartGeometry Part, Vec3 At, Quat Turn)> near, bool ground)
            {
                (Lbm, Dx, Origin, _ground) = (lbm, dx, origin, ground);
                (Nx, Ny, Nz) = (lbm.Nx, lbm.Ny, lbm.Nz);
                int n = Nx * Ny * Nz;
                Wall = new float[3 * n];
                Dist = new float[n];
                Mask = new bool[n];
                Owner = new int[n];
                _staticDist = new float[n];
                _staticSolid = new bool[n];
                _ofPart = new bool[n];
                lbm.WallVelocity = Wall;
                lbm.WallDistance = Dist;
                lbm.ForceMask = Mask;
                if (ground) lbm.Floor = _floor = new bool[n];
                lbm.SaysWhatItTouches = true;   // [hava-hiz]
                lbm.Touch();
                _near = near.Select(s => (s.Part.On(dx).Transformed(s.At, s.Turn), s.Part.Thinnest < 2 * dx)).ToList();
                _spots = moving.Select(ap => new Spot { Part = ap, Solid = ap.Part.On(dx), Thin = ap.Part.Thinnest < 2 * dx }).ToList();
                Statics();
                _next = (bool[])_staticSolid.Clone();
                Array.Copy(_staticDist, Dist, n);
                Array.Copy(_staticSolid, lbm.Solid, n);
                for (int i = 0; i < n; i++) Owner[i] = -1;
            }

            public Lbm3D Lbm { get; }
            public int Nx { get; }
            public int Ny { get; }
            public int Nz { get; }
            public double Dx { get; }
            public Vec3 Origin { get; private set; }

            /// <summary>Each cell's wall speed (3 a cell, lattice units), its distance to the nearest wall (cells), whether the air's force on it counts and which moving part it is of (−1: none).</summary>
            public float[] Wall { get; }

            public float[] Dist { get; }
            public bool[] Mask { get; }
            public int[] Owner { get; }

            /// <summary>[hava-cerceve] The box's own speed over the world (m/s): its air is solved as seen from it, what stands still going the other way.</summary>
            public Vec3 Frame { get; private set; }

            /// <summary>How many times the parts were laid out, and the cells they left to the air.</summary>
            public int Revoxels { get; private set; }

            public int Uncovered { get; private set; }

            public Vec3 Centre(int i) => Origin + new Vec3((i % Nx + 0.5) * Dx, (i / Nx % Ny + 0.5) * Dx, (i / (Nx * Ny) + 0.5) * Dx);

            /// <summary>[yuzey-hucre] Where a cell's distance to the parts is read.</summary>
            public Vec3 Read(int i) => Centre(i) + new Vec3(1, 1, 1) * (Lbm3D.Aside * Dx);

            private void Statics()
            {
                _staticsAt = Origin;
                Parallel.For(0, Nz, Slab);
                var standing = new List<int>();
                for (int i = 0; i < _staticSolid.Length; i++)
                    if (_staticSolid[i]) standing.Add(i);
                _standing = standing.ToArray();
                Lbm.Touch();
            }

            private void Slab(int z)
            {
                for (int y = 0; y < Ny; y++)
                for (int x = 0; x < Nx; x++)
                {
                    int i = (z * Ny + y) * Nx + x;
                    var w = Read(i);
                    double best = _ground ? w.Z / Dx : 1e9;
                    foreach (var (so, thin) in _near)
                    {
                        var b = so.Bounds;
                        double ox = Math.Max(0, Math.Max(b.Min.X - w.X, w.X - b.Max.X));
                        double oy = Math.Max(0, Math.Max(b.Min.Y - w.Y, w.Y - b.Max.Y));
                        double oz = Math.Max(0, Math.Max(b.Min.Z - w.Z, w.Z - b.Max.Z));
                        double boxDist = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                        double dk = (boxDist > 2 * Dx ? boxDist : so.Distance(w)) / Dx;
                        if (thin && dk > 0 && dk < 0.5) dk = -1e-3;   // [hava-sabit] as a moving one: a sheet between two cells' middles would let the wind through
                        if (dk < best) best = dk;
                    }

                    _staticDist[i] = (float)best;
                    _staticSolid[i] = best < 0;
                    if (_floor != null) _floor[i] = w.Z < 0;
                }
            }

            /// <summary>The cells of a part that stands still whose force counts ([hava-sabit] with nothing moving, the air's force is the one on those).</summary>
            public void Count(AirPart ap)
            {
                var placed = ap.Part.On(Dx).Transformed(ap.Cn, ap.Qn);
                var box = Box(ap);
                Touch(box);
                Over(box, i =>
                {
                    if (Lbm.Solid[i] && placed.Distance(Read(i)) < 0.5 * Dx) Mask[i] = true;
                });
            }

            /// <summary>The air's speed (lattice units) at a place in cells, whole numbers being cells' middles; inside a part, the part's own.</summary>
            public Vec3 AirAt(double x, double y, double z)
            {
                int i0 = Math.Max(0, Math.Min(Nx - 2, (int)x)), j0 = Math.Max(0, Math.Min(Ny - 2, (int)y)), k0 = Math.Max(0, Math.Min(Nz - 2, (int)z));
                double fx = x - i0, fy = y - j0, fz = z - k0;
                double vx = 0, vy = 0, vz = 0;
                for (int c = 0; c < 8; c++)
                {
                    int m = ((k0 + ((c >> 2) & 1)) * Ny + j0 + ((c >> 1) & 1)) * Nx + i0 + (c & 1);
                    double w = ((c & 1) != 0 ? fx : 1 - fx) * (((c >> 1) & 1) != 0 ? fy : 1 - fy) * (((c >> 2) & 1) != 0 ? fz : 1 - fz);
                    bool solid = Lbm.Solid[m];
                    vx += w * (solid ? Wall[3 * m] : Lbm.Ux[m]);
                    vy += w * (solid ? Wall[3 * m + 1] : Lbm.Uy[m]);
                    vz += w * (solid ? Wall[3 * m + 2] : Lbm.Uz[m]);
                }

                return new Vec3(vx, vy, vz);
            }

            private float[] _sent = Array.Empty<float>(), _back = Array.Empty<float>();

            /// <summary>[hava-hiz] <see cref="AirAt"/> at <paramref name="count"/> places (3 a place), read on the GPU when the air is there.</summary>
            public void AirsAt(double[] places, int count, Vec3[] speeds)
            {
                if (Lbm.Gpu is not { } gpu)
                {
                    for (int k = 0; k < count; k++) speeds[k] = AirAt(places[3 * k], places[3 * k + 1], places[3 * k + 2]);
                    return;
                }

                if (_sent.Length < 4 * count) (_sent, _back) = (new float[4 * count], new float[4 * count]);
                for (int k = 0; k < count; k++) (_sent[4 * k], _sent[4 * k + 1], _sent[4 * k + 2]) = ((float)places[3 * k], (float)places[3 * k + 1], (float)places[3 * k + 2]);
                gpu.Sample(_sent, count, _back);
                for (int k = 0; k < count; k++) speeds[k] = new Vec3(_back[4 * k], _back[4 * k + 1], _back[4 * k + 2]);
            }

            private (int X0, int X1, int Y0, int Y1, int Z0, int Z1) Box(AirPart ap)
            {
                var b = ap.Local;
                var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                for (int c = 0; c < 8; c++)
                {
                    var corner = ap.Cn + ap.Qn.Rotate(new Vec3((c & 1) != 0 ? b.Max.X : b.Min.X, (c & 2) != 0 ? b.Max.Y : b.Min.Y, (c & 4) != 0 ? b.Max.Z : b.Min.Z));
                    lo = Vec3.Min(lo, corner);
                    hi = Vec3.Max(hi, corner);
                }

                return CellsOf(lo, hi, 2);
            }

            /// <summary>The cells a box of the world reaches, and <paramref name="more"/> round it.</summary>
            public (int X0, int X1, int Y0, int Y1, int Z0, int Z1) CellsOf(Vec3 lo, Vec3 hi, int more) =>
                (Math.Max(0, (int)Math.Floor((lo.X - Origin.X) / Dx) - more), Math.Min(Nx - 1, (int)Math.Ceiling((hi.X - Origin.X) / Dx) + more),
                 Math.Max(0, (int)Math.Floor((lo.Y - Origin.Y) / Dx) - more), Math.Min(Ny - 1, (int)Math.Ceiling((hi.Y - Origin.Y) / Dx) + more),
                 Math.Max(0, (int)Math.Floor((lo.Z - Origin.Z) / Dx) - more), Math.Min(Nz - 1, (int)Math.Ceiling((hi.Z - Origin.Z) / Dx) + more));

            public void Over((int X0, int X1, int Y0, int Y1, int Z0, int Z1) box, Action<int> body)
            {
                var (x0, x1, y0, y1, z0, z1) = box;
                if (x1 < x0 || y1 < y0 || z1 < z0) return;
                Parallel.For(z0, z1 + 1, z =>
                {
                    for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        body((z * Ny + y) * Nx + x);
                });
            }

            private IEnumerable<int> Cells((int X0, int X1, int Y0, int Y1, int Z0, int Z1) box)
            {
                for (int z = box.Z0; z <= box.Z1; z++)
                for (int y = box.Y0; y <= box.Y1; y++)
                for (int x = box.X0; x <= box.X1; x++)
                    yield return (z * Ny + y) * Nx + x;
            }

            /// <summary>[hava-hiz] The cells of a box were, or are about to be, written.</summary>
            private void Touch((int X0, int X1, int Y0, int Y1, int Z0, int Z1) box)
            {
                for (int z = box.Z0; z <= box.Z1 && box.X1 >= box.X0 && box.Y1 >= box.Y0; z++) Lbm.Touch((z * Ny + box.Y0) * Nx + box.X0, (z * Ny + box.Y1) * Nx + box.X1);
            }

            private static (int, int, int, int, int, int) At(Spot s) => (s.X0, s.X1, s.Y0, s.Y1, s.Z0, s.Z1);

            /// <summary>Whether a part has gone a third of a cell from where it is laid out.</summary>
            public bool Moved()
            {
                foreach (var s in _spots)
                {
                    var dq = (s.Part.Qn * s.LastQ.Conjugate).Normalized();
                    double angle = 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W)));
                    if ((s.Part.Cn - Origin - s.LastC).Length + angle * s.Part.Radius > 0.35 * Dx) return true;
                }

                return StaticsMoved();
            }

            /// <summary>[hava-cerceve] Whether the box has gone a third of a cell past what stands still (over bare ground, up or down).</summary>
            private bool StaticsMoved()
            {
                if (!_ground && _near.Count == 0) return false;
                var gone = Origin - _staticsAt;
                return (_near.Count == 0 ? Math.Abs(gone.Z) : gone.Length) > 0.35 * Dx;
            }

            public void Voxelize()
            {
                Revoxels++;
                if (StaticsMoved())
                {
                    Statics();
                    Array.Copy(_staticSolid, _next, _next.Length);
                    Array.Copy(_staticDist, Dist, Dist.Length);
                    Array.Clear(Mask, 0, Mask.Length);
                    for (int i = 0; i < Owner.Length; i++) Owner[i] = -1;
                    foreach (var s in _spots) (s.X0, s.X1) = (1, 0);
                    Parts();
                    Settle(Enumerable.Range(0, _next.Length));
                    Standing();
                    return;
                }

                // Back to the fixed geometry where the parts were …
                foreach (var s in _spots)
                    Over(At(s), i =>
                    {
                        _next[i] = _staticSolid[i];
                        Dist[i] = _staticDist[i];
                        Owner[i] = -1;
                        Mask[i] = false;
                        if (_staticSolid[i]) Stand(i);
                    });
                var old = _spots.Select(At).ToList();
                foreach (var box in old) Touch(box);
                // … then every part where it is now.
                Parts();
                // Cells a part has left become air as their neighbours are; cells it entered become solid.
                Settle(old.Concat(_spots.Select(At)).SelectMany(Cells));
            }

            private void Parts()
            {
                foreach (var s in _spots)
                {
                    (s.X0, s.X1, s.Y0, s.Y1, s.Z0, s.Z1) = Box(s.Part);
                    (s.LastC, s.LastQ) = (s.Part.Cn - Origin, s.Part.Qn);
                    Touch(At(s));
                }

                for (int k = 0; k < _spots.Count; k++)
                {
                    var s = _spots[k];
                    var solid = s.Solid.Transformed(s.Part.Cn, s.Part.Qn);
                    int kk = k;
                    Over(At(s), i =>
                    {
                        double dk = solid.Distance(Read(i)) / Dx;
                        if (dk < Dist[i]) Dist[i] = (float)dk;
                        if (!(dk < 0) && !(s.Thin && dk < 0.5)) return;
                        _next[i] = true;
                        Owner[i] = kk;
                        Mask[i] = true;
                    });
                }
            }

            private Vec3 _swept;

            /// <summary>
            /// [hava-ince] The momentum (lattice units) the parts took from the air of the cells they went into, less what they gave the cells they
            /// left, since the last call: a push on them as much as what bounces off their surfaces (Aidun, Lu and Ding 1998). Without it a block
            /// moving through still air felt 0.8 to 0.9 of what the same wind puts on it standing.
            /// </summary>
            public Vec3 TakeSwept()
            {
                var s = _swept;
                _swept = Vec3.Zero;
                return s;
            }

            private void Settle(IEnumerable<int> cells)
            {
                _left.Clear();
                foreach (int i in cells)
                {
                    if (Lbm.Solid[i] == _next[i]) continue;
                    if (!_next[i]) _left.Add(i);
                    else
                    {
                        if (Owner[i] >= 0) _swept += new Vec3(Lbm.Ux[i], Lbm.Uy[i], Lbm.Uz[i]) * Lbm.Rho[i];
                        _ofPart[i] = Owner[i] >= 0;
                        Lbm.Solid[i] = true;
                    }
                }

                // (a cell in two parts' boxes is there twice: the second time fills it the same)
                foreach (int i in _left) Lbm.Uncover(i, Wall[3 * i], Wall[3 * i + 1], Wall[3 * i + 2]);
                foreach (int i in _left)
                {
                    if (!Lbm.Solid[i]) continue;
                    Lbm.Solid[i] = false;
                    Uncovered++;
                    if (_ofPart[i]) _swept -= new Vec3(Lbm.Ux[i], Lbm.Uy[i], Lbm.Uz[i]) * Lbm.Rho[i];
                }
            }

            /// <summary>Each moving part's cells go as it goes (<paramref name="toLat"/>: m/s to lattice speed, the same in a box of half the cells and half the steps).</summary>
            public void WallVelocities(double toLat)
            {
                for (int k = 0; k < _spots.Count; k++)
                {
                    var s = _spots[k];
                    int kk = k;
                    Touch(At(s));
                    Over(At(s), i =>
                    {
                        if (Owner[i] == kk) Go(i, s.Part, toLat);
                    });
                }
            }

            private void Go(int i, AirPart part, double toLat)
            {
                var v = (part.V - Frame + part.W.Cross(Centre(i) - part.Cn)) * toLat;
                Wall[3 * i] = (float)v.X;
                Wall[3 * i + 1] = (float)v.Y;
                Wall[3 * i + 2] = (float)v.Z;
            }

            private void Stand(int i) => (Wall[3 * i], Wall[3 * i + 1], Wall[3 * i + 2]) = ((float)-_frame.X, (float)-_frame.Y, (float)-_frame.Z);

            private void Standing()
            {
                foreach (int i in _standing)
                    if (Owner[i] < 0)
                    {
                        Stand(i);
                        Lbm.Touch(i, i);
                    }
            }

            /// <summary>
            /// [hava-cerceve] The box goes at <paramref name="frame"/> (m/s) from here on, its air's speed seen from it already
            /// (<see cref="Lbm3D.Boost"/>): what stands still goes past it.
            /// </summary>
            public void Go(Vec3 frame, double toLat)
            {
                Frame = frame;
                _frame = frame * toLat;
                Standing();
            }

            /// <summary>[hava-cerceve] The box goes on for <paramref name="dt"/> seconds.</summary>
            public void Advance(double dt) => Origin += Frame * dt;

            private readonly List<(int Cell, double W)> _weights = new List<(int, double)>();

            /// <summary>[air-disk] A propeller's thrust pushes the air of its disc back the other way: Δu = F·dt²/(ρ·dx⁴) in lattice units, shared over the disc's cells.</summary>
            public void Push(Vec3 centre, Vec3 axis, double diameter, double force, double dt, double rho)
            {
                double r = diameter / 2;
                // the disc's cells: within its radius, a cell thick along its axis (weighted so it never falls between planes)
                _weights.Clear();
                double total = 0;
                int reach = (int)Math.Ceiling(r / Dx) + 1;
                int cx = (int)Math.Floor((centre.X - Origin.X) / Dx), cy = (int)Math.Floor((centre.Y - Origin.Y) / Dx), cz = (int)Math.Floor((centre.Z - Origin.Z) / Dx);
                for (int z = cz - reach; z <= cz + reach; z++)
                for (int y = cy - reach; y <= cy + reach; y++)
                for (int x = cx - reach; x <= cx + reach; x++)
                {
                    var d3 = Origin + new Vec3((x + 0.5) * Dx, (y + 0.5) * Dx, (z + 0.5) * Dx) - centre;
                    double along = d3.Dot(axis), radial = (d3 - axis * along).Length;
                    if (radial > r || Math.Abs(along) >= Dx) continue;
                    bool inside = x >= 0 && y >= 0 && z >= 0 && x < Nx && y < Ny && z < Nz;
                    int i = inside ? (z * Ny + y) * Nx + x : -1;
                    if (inside && Lbm.Solid[i]) continue;
                    double w = 1 - Math.Abs(along) / Dx;
                    total += w;   // what lies outside this box keeps its share
                    if (inside) _weights.Add((i, w));
                }

                if (!(total > 0)) return;
                double perWeight = force * dt * dt / (rho * Math.Pow(Dx, 4) * total);
                foreach (var (i, w) in _weights) Lbm.AddMomentum(i, -axis.X * perWeight * w, -axis.Y * perWeight * w, -axis.Z * perWeight * w);
            }
        }
    }
}
