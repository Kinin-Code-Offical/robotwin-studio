using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [d3-8] A part that flies in its own 3D air, both ways: "air3d" = "1" puts a lattice-Boltzmann box
    /// (<see cref="Lbm3D"/>: regularized collision, LES, an absorbing layer, open faces carrying the world's wind) around it,
    /// stepped with the world. Each air step lays its solids out in the box again, each cell taking the velocity its piece
    /// has there (a moving wall), so the part pushes the air as it moves and bends; the air's momentum over every link
    /// into a piece is that piece's force and moment, applied to it for the world's next step. A flexible part's pieces
    /// each take their own: the air bends it, and its bending changes the air. The box goes with the part by whole cells.
    /// The part's generic drag and its strip aerodynamics give way to the 3D air. Options: "air3d.cells" (cells along the
    /// box's side, 40), "air3d.box" (the box's side in the part's largest size, 4), "air3d.speed" (the fastest air
    /// expected relative to the part, m/s, 10: the lattice's time step). Limits: the box holds only the part (the floor and
    /// other parts are not walls in its air); a face is a staircase of cells, no thinner than one.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string Air3DKey = "air3d";
        public const string Air3DCellsKey = "air3d.cells";
        public const string Air3DBoxKey = "air3d.box";
        public const string Air3DSpeedKey = "air3d.speed";

        private const double Air3DLattice = 0.1;   // the lattice speed of the fastest air expected

        private sealed class AirBox
        {
            public Item Item = null!;
            public Lbm3D Lbm = null!;
            public double Dx, Dt;
            public Vec3 Origin;   // the world point of the lattice's (0, 0, 0) corner
            public SceneBody[] Pieces = Array.Empty<SceneBody>();
            public bool[] Was = Array.Empty<bool>();
            public double Pending;
            public Vec3[] Force = Array.Empty<Vec3>(), Moment = Array.Empty<Vec3>();   // world, per piece, about the lattice origin (N, N·m)
            public int Steps;
            public Vec3 LastForce;
            public bool Started;   // the air laid out at the room's wind at the first step (the wind is set after the parts)
        }

        private List<AirBox>? _airBoxes;

        private void BuildAir3D()
        {
            _airBoxes = null;
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (it.Body == null || !Flag(o, Air3DKey)) continue;
                var pieces = SolidsOf(it).Where(b => b.Shape.Kind != ShapeKind.Mesh).ToArray();
                if (pieces.Length == 0) continue;
                var (lo, hi) = Bounds(pieces);
                double size = Math.Max(1e-3, Math.Max(hi.X - lo.X, Math.Max(hi.Y - lo.Y, hi.Z - lo.Z)));
                var p = ParamsOf(o);
                int cells = Math.Max(16, Math.Min(160, (int)Read(p, Air3DCellsKey, 40)));
                double side = Math.Max(1.5, Read(p, Air3DBoxKey, 4)) * size, dx = side / cells;
                double speed = Math.Max(0.1, Read(p, Air3DSpeedKey, 10)), dt = Air3DLattice * dx / speed;
                double nu = 1.5e-5 * dt / (dx * dx);
                var lbm = new Lbm3D(cells, cells, cells, 3 * nu + 0.5, 0)
                {
                    WorldBox = true, Smagorinsky = 0.17, Sponge = Math.Max(2, cells / 10), FarField = LbmFarField.Open,
                    WallVelocity = new float[3 * cells * cells * cells], Owner = new int[cells * cells * cells], Pieces = pieces.Length
                };
                var centre = (lo + hi) * 0.5;
                var box = new AirBox
                {
                    Item = it, Lbm = lbm, Dx = dx, Dt = dt, Origin = centre - new Vec3(1, 1, 1) * (side / 2), Pieces = pieces,
                    Was = new bool[cells * cells * cells], Force = new Vec3[pieces.Length], Moment = new Vec3[pieces.Length]
                };
                // the 3D air replaces the generic drag and the strips
                foreach (var b in pieces) b.DragArea = Vec3.Zero;
                _wings.RemoveAll(w => ReferenceEquals(w.Item, it));
                (_airBoxes ??= new List<AirBox>()).Add(box);
                LayOut(box);
            }
        }

        private static (Vec3 Lo, Vec3 Hi) Bounds(IEnumerable<SceneBody> pieces)
        {
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = -lo;
            foreach (var b in pieces)
                foreach (var q in WorldPoints(b))
                {
                    lo = new Vec3(Math.Min(lo.X, q.X), Math.Min(lo.Y, q.Y), Math.Min(lo.Z, q.Z));
                    hi = new Vec3(Math.Max(hi.X, q.X), Math.Max(hi.Y, q.Y), Math.Max(hi.Z, q.Z));
                }

            return (lo, hi);
        }

        /// <summary>The signed distance (m, negative inside) from a body-frame point to the body's surface.</summary>
        private static double Distance(CollisionShape s, Vec3 l)
        {
            switch (s.Kind)
            {
                case ShapeKind.Box:
                {
                    var h = s.HalfExtents;
                    double qx = Math.Abs(l.X) - h.X, qy = Math.Abs(l.Y) - h.Y, qz = Math.Abs(l.Z) - h.Z;
                    double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), oz = Math.Max(qz, 0);
                    return Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0);
                }
                case ShapeKind.Sphere:
                    return l.Length - s.Radius;
                case ShapeKind.Cylinder:
                {
                    double dr = Math.Sqrt(l.X * l.X + l.Y * l.Y) - s.Radius, dz = Math.Abs(l.Z) - s.HalfHeight;
                    double ox = Math.Max(dr, 0), oz = Math.Max(dz, 0);
                    return Math.Sqrt(ox * ox + oz * oz) + Math.Min(Math.Max(dr, dz), 0);
                }
                case ShapeKind.Mesh:
                    return double.PositiveInfinity;
                default:
                {
                    if (s.Planes.Length == 0) return double.PositiveInfinity;
                    double d = double.NegativeInfinity;
                    foreach (var pl in s.Planes) d = Math.Max(d, pl.Normal.Dot(l) - pl.Offset);
                    return d;   // exact inside and across a face; an underestimate off a corner
                }
            }
        }

        /// <summary>
        /// Lays the part's pieces out in the box as they are now: each cell's signed distance to the nearest piece (the
        /// links' true wall positions), the solid cells with their piece's velocity there. A cell the part has just left is
        /// air again with its neighbours' density and the velocity the surface had there.
        /// </summary>
        private static void LayOut(AirBox a)
        {
            var lbm = a.Lbm;
            int n = lbm.Nx;
            var solid = lbm.Solid;
            var wall = lbm.WallVelocity!;
            var owner = lbm.Owner!;
            var dist = lbm.WallDistance ??= new float[solid.Length];
            Array.Fill(dist, 1e3f);
            Array.Fill(owner, -1);
            var next = a.Was;
            Array.Clear(next, 0, next.Length);
            double toLat = a.Dt / a.Dx;
            for (int k = 0; k < a.Pieces.Length; k++)
            {
                var b = a.Pieces[k];
                var (lo, hi) = Bounds(new[] { b });
                int x0 = Math.Max(0, (int)Math.Floor((lo.X - a.Origin.X) / a.Dx) - 2), x1 = Math.Min(n - 1, (int)Math.Ceiling((hi.X - a.Origin.X) / a.Dx) + 2);
                int y0 = Math.Max(0, (int)Math.Floor((lo.Y - a.Origin.Y) / a.Dx) - 2), y1 = Math.Min(n - 1, (int)Math.Ceiling((hi.Y - a.Origin.Y) / a.Dx) + 2);
                int z0 = Math.Max(0, (int)Math.Floor((lo.Z - a.Origin.Z) / a.Dx) - 2), z1 = Math.Min(n - 1, (int)Math.Ceiling((hi.Z - a.Origin.Z) / a.Dx) + 2);
                for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var w = a.Origin + new Vec3(x + 0.5, y + 0.5, z + 0.5) * a.Dx;
                    double d = Distance(b.Shape, b.Orientation.InverseRotate(w - b.Position)) / a.Dx;
                    int i = lbm.Index(x, y, z);
                    if (d < dist[i]) dist[i] = (float)d;
                    if (d >= 0) continue;
                    next[i] = true;
                    owner[i] = k;
                    var v = b.PointVelocity(w) * toLat;
                    wall[3 * i] = (float)v.X;
                    wall[3 * i + 1] = (float)v.Y;
                    wall[3 * i + 2] = (float)v.Z;
                }
            }

            for (int i = 0; i < solid.Length; i++)
            {
                if (solid[i] == next[i]) continue;
                if (!next[i]) lbm.Uncover(i, wall[3 * i], wall[3 * i + 1], wall[3 * i + 2]);
                solid[i] = next[i];
            }
        }

        /// <summary>The air steps as far as the world's step reaches; its mean force and moment push each piece.</summary>
        private void StepAir3D()
        {
            if (_airBoxes == null) return;
            foreach (var a in _airBoxes)
            {
                var lbm = a.Lbm;
                int pieces = a.Pieces.Length;
                var f = new double[pieces * 6];
                int steps = 0;
                // the room's wind now, at the faces the air enters through
                double half = lbm.Nx * a.Dx / 2;
                var wind = Scene.WindAt(a.Origin + new Vec3(half, half, half)) * (a.Dt / a.Dx);
                if (!a.Started)
                {
                    a.Started = true;
                    for (int i = 0; i < lbm.Solid.Length; i++)
                        if (!lbm.Solid[i]) lbm.SetCell(i % lbm.Nx, i / lbm.Nx % lbm.Ny, i / (lbm.Nx * lbm.Ny), wind.X, wind.Y, wind.Z);
                }

                lbm.AmbientX = wind.X;
                lbm.AmbientY = wind.Y;
                lbm.AmbientZ = wind.Z;
                a.Pending += Step;
                while (a.Pending >= a.Dt)
                {
                    a.Pending -= a.Dt;
                    Follow(a);
                    LayOut(a);
                    lbm.Step();
                    var pf = lbm.PieceForce;
                    for (int k = 0; k < Math.Min(pf.Length, f.Length); k++) f[k] += pf[k];
                    steps++;
                }

                if (steps > 0)
                {
                    // lattice → SI: force ρ·dx⁴/dt², moment ρ·dx⁵/dt² (the moment about the lattice origin, cells from it)
                    double rho = Scene.AirDensity > 0 ? Scene.AirDensity : 1.204;
                    double fs = rho * Math.Pow(a.Dx, 4) / (a.Dt * a.Dt) / steps, ms = fs * a.Dx;
                    for (int k = 0; k < pieces; k++)
                    {
                        a.Force[k] = new Vec3(f[6 * k], f[6 * k + 1], f[6 * k + 2]) * fs;
                        a.Moment[k] = new Vec3(f[6 * k + 3], f[6 * k + 4], f[6 * k + 5]) * ms;
                    }

                    a.Steps += steps;
                }

                var total = Vec3.Zero;
                for (int k = 0; k < pieces; k++)
                {
                    var b = a.Pieces[k];
                    total += a.Force[k];
                    if (b.IsStatic) continue;
                    b.AddForce(a.Force[k]);
                    b.AddTorque(a.Moment[k] - (b.Position - a.Origin).Cross(a.Force[k]));
                }

                a.LastForce = total;
            }
        }

        /// <summary>Moves the box by whole cells when the part has drifted more than two from its middle.</summary>
        private static void Follow(AirBox a)
        {
            var (lo, hi) = Bounds(a.Pieces);
            var c = (lo + hi) * 0.5;
            double half = a.Lbm.Nx * a.Dx / 2;
            var off = (c - (a.Origin + new Vec3(half, half, half))) * (1 / a.Dx);
            int sx = Math.Abs(off.X) > 2 ? (int)Math.Round(off.X) : 0, sy = Math.Abs(off.Y) > 2 ? (int)Math.Round(off.Y) : 0, sz = Math.Abs(off.Z) > 2 ? (int)Math.Round(off.Z) : 0;
            if (sx == 0 && sy == 0 && sz == 0) return;
            a.Lbm.Shift(sx, sy, sz);
            a.Origin += new Vec3(sx, sy, sz) * a.Dx;
        }

        /// <summary>
        /// [d3-8] The 3D air's force on a part now (N, world), its air steps so far, the cells it fills in its box and its
        /// pieces; null when the part has no 3D air.
        /// </summary>
        public (Vec3 Force, int Steps, int Cells, int Pieces)? AirForce(string objectId)
        {
            var a = _airBoxes?.FirstOrDefault(x => string.Equals(x.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase));
            return a == null ? null : (a.LastForce, a.Steps, a.Lbm.Solid.Count(c => c), a.Pieces.Length);
        }
    }
}
