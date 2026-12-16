using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Analysis.Geometry;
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
                public int X0 = 1, X1, Y0, Y1, Z0, Z1;
                public Vec3 LastC;
                public Quat LastQ = Quat.Identity;
                public bool Thin;
            }

            private readonly List<Spot> _spots;
            private readonly List<(Solid Solid, bool Thin)> _near;
            private readonly bool _ground;
            private readonly float[] _staticDist;
            private readonly bool[] _staticSolid, _next;

            public AirGrid(Lbm3D lbm, double dx, Vec3 origin, IReadOnlyList<AirPart> moving, IEnumerable<(Solid Solid, double Thickness)> near, bool ground)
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
                lbm.WallVelocity = Wall;
                lbm.WallDistance = Dist;
                lbm.ForceMask = Mask;
                _near = near.Select(s => (s.Solid, s.Thickness < 2 * dx)).ToList();
                _spots = moving.Select(ap => new Spot { Part = ap, Thin = 2 * Math.Min(ap.Part.Size.X, Math.Min(ap.Part.Size.Y, ap.Part.Size.Z)) < 2 * dx }).ToList();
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

            /// <summary>How many times the parts were laid out, and the cells they left to the air.</summary>
            public int Revoxels { get; private set; }

            public int Uncovered { get; private set; }

            public Vec3 Centre(int i) => Origin + new Vec3((i % Nx + 0.5) * Dx, (i / Nx % Ny + 0.5) * Dx, (i / (Nx * Ny) + 0.5) * Dx);

            private void Statics() => Parallel.For(0, Nz, z =>
            {
                for (int y = 0; y < Ny; y++)
                for (int x = 0; x < Nx; x++)
                {
                    int i = (z * Ny + y) * Nx + x;
                    var w = Centre(i);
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
                }
            });

            /// <summary>The cells of a part that stands still whose force counts ([hava-sabit] with nothing moving, the air's force is the one on those).</summary>
            public void Count(AirPart ap)
            {
                var placed = ap.Part.Solid.Transformed(ap.Cn, ap.Qn);
                var box = Box(ap);
                Over(box, i =>
                {
                    if (Lbm.Solid[i] && placed.Distance(Centre(i)) < 0.5 * Dx) Mask[i] = true;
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

            private void InOrder((int X0, int X1, int Y0, int Y1, int Z0, int Z1) box, Action<int> body)
            {
                for (int z = box.Z0; z <= box.Z1; z++)
                for (int y = box.Y0; y <= box.Y1; y++)
                for (int x = box.X0; x <= box.X1; x++)
                    body((z * Ny + y) * Nx + x);
            }

            private static (int, int, int, int, int, int) At(Spot s) => (s.X0, s.X1, s.Y0, s.Y1, s.Z0, s.Z1);

            /// <summary>Whether a part has gone a third of a cell from where it is laid out.</summary>
            public bool Moved()
            {
                foreach (var s in _spots)
                {
                    var dq = (s.Part.Qn * s.LastQ.Conjugate).Normalized();
                    double angle = 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W)));
                    if ((s.Part.Cn - s.LastC).Length + angle * s.Part.Radius > 0.35 * Dx) return true;
                }

                return false;
            }

            public void Voxelize()
            {
                Revoxels++;
                // Back to the fixed geometry where the parts were …
                foreach (var s in _spots)
                    Over(At(s), i =>
                    {
                        _next[i] = _staticSolid[i];
                        Dist[i] = _staticDist[i];
                        Owner[i] = -1;
                        Mask[i] = false;
                        if (_staticSolid[i]) Wall[3 * i] = Wall[3 * i + 1] = Wall[3 * i + 2] = 0;   // the ground and fixed parts stand still
                    });
                var old = new (int, int, int, int, int, int)[_spots.Count];
                for (int k = 0; k < _spots.Count; k++)
                {
                    var s = _spots[k];
                    old[k] = At(s);
                    (s.X0, s.X1, s.Y0, s.Y1, s.Z0, s.Z1) = Box(s.Part);
                    (s.LastC, s.LastQ) = (s.Part.Cn, s.Part.Qn);
                }

                // … then every part where it is now.
                for (int k = 0; k < _spots.Count; k++)
                {
                    var s = _spots[k];
                    var solid = s.Part.Part.Solid.Transformed(s.Part.Cn, s.Part.Qn);
                    int kk = k;
                    Over(At(s), i =>
                    {
                        double dk = solid.Distance(Centre(i)) / Dx;
                        if (dk < Dist[i]) Dist[i] = (float)dk;
                        if (!(dk < 0) && !(s.Thin && dk < 0.5)) return;
                        _next[i] = true;
                        Owner[i] = kk;
                        Mask[i] = true;
                    });
                }

                // Cells a part has left become air with the wall's velocity; cells it entered become solid.
                for (int k = 0; k < _spots.Count; k++)
                {
                    // In order, not in parallel: a cell that becomes air takes its neighbours' density (deterministic).
                    InOrder(old[k], Settle);
                    InOrder(At(_spots[k]), Settle);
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

            private void Settle(int i)
            {
                bool now = _next[i];
                if (Lbm.Solid[i] == now) return;
                if (!now)
                {
                    Lbm.Uncover(i, Wall[3 * i], Wall[3 * i + 1], Wall[3 * i + 2]);
                    Uncovered++;
                    _swept -= new Vec3(Wall[3 * i], Wall[3 * i + 1], Wall[3 * i + 2]) * Lbm.Rho[i];
                }
                else if (Owner[i] >= 0) _swept += new Vec3(Lbm.Ux[i], Lbm.Uy[i], Lbm.Uz[i]) * Lbm.Rho[i];

                Lbm.Solid[i] = now;
            }

            /// <summary>Each moving part's cells go as it goes (<paramref name="toLat"/>: m/s to lattice speed, the same in a box of half the cells and half the steps).</summary>
            public void WallVelocities(double toLat)
            {
                for (int k = 0; k < _spots.Count; k++)
                {
                    var s = _spots[k];
                    int kk = k;
                    Over(At(s), i =>
                    {
                        if (Owner[i] == kk) Go(i, s.Part, toLat);
                    });
                }
            }

            private void Go(int i, AirPart part, double toLat)
            {
                var v = (part.V + part.W.Cross(Centre(i) - part.Cn)) * toLat;
                Wall[3 * i] = (float)v.X;
                Wall[3 * i + 1] = (float)v.Y;
                Wall[3 * i + 2] = (float)v.Z;
            }

            /// <summary>
            /// [air-follow] The box has gone by whole cells, its air shifted in the lattice: the fixed parts and the ground are laid out where it is
            /// now, the parts again, and every cell that changed between air and solid settles.
            /// </summary>
            public void Follow(int sx, int sy, int sz, double toLat)
            {
                Origin += new Vec3(sx, sy, sz) * Dx;
                int n = Nx * Ny * Nz;
                Statics();
                Array.Copy(_staticSolid, _next, n);
                Array.Copy(_staticDist, Dist, n);
                Array.Clear(Mask, 0, n);
                Array.Clear(Wall, 0, Wall.Length);
                // the cells the parts filled, moved with the air, keep the parts' own speed: one they have left becomes air
                // moving as its wall did (still air there gave the falling block a kick at every shift, its drag 2.3 times)
                foreach (var s in _spots)
                {
                    var (x0, x1, y0, y1, z0, z1) = Box(s.Part);
                    Over((Math.Max(0, x0 - 3), Math.Min(Nx - 1, x1 + 3), Math.Max(0, y0 - 3), Math.Min(Ny - 1, y1 + 3), Math.Max(0, z0 - 3), Math.Min(Nz - 1, z1 + 3)), i =>
                    {
                        if (Lbm.Solid[i] && !_staticSolid[i]) Go(i, s.Part, toLat);
                    });
                }

                for (int i = 0; i < n; i++) Owner[i] = -1;
                foreach (var s in _spots) (s.X0, s.X1) = (1, 0);
                Voxelize();
                for (int i = 0; i < n; i++) Settle(i);
                WallVelocities(toLat);
            }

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
