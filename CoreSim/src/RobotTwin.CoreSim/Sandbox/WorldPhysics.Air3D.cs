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
    /// The part's generic drag and its strip aerodynamics give way to the 3D air. Options: "air3d.box" (the box's side in the part's
    /// largest size, 10), "air3d.cells" (how many of the part's cells go along that side, 128: only a box of a quarter of it round the part
    /// has cells that small, the larger ones round it have them two and four times as large), "air3d.speed" (the fastest air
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

        /// <summary>
        /// [hava-kutusu] The box's side (in the part's largest size) and the cells along it: as set, else 10 and 128. With only one of them set the other goes with it,
        /// so that the part keeps its 12.8 cells: a box of 4 has 51, and 40 cells, a world's own from before, are a box of 4.
        /// </summary>
        public static (double Box, int Cells) Air3DSizes(Dictionary<string, string> parameters)
        {
            const double each = 12.8;
            double cells = Read(parameters, Air3DCellsKey, 0), box = Read(parameters, Air3DBoxKey, 0);
            if (!(box > 0)) box = cells > 0 ? Math.Max(4, Math.Min(10, cells / each)) : 10;
            box = Math.Max(1.5, box);
            if (!(cells > 0)) cells = Math.Min(128, Math.Round(each * box));
            return (box, Math.Max(16, Math.Min(512, (int)cells)));
        }

        /// <summary>[hava-kutusu] One of the boxes of air round a part, in one another, each with half the size, the cells and the steps of the one round it.</summary>
        private sealed class AirCells
        {
            public Lbm3D Lbm = null!;
            public double Dx, Dt;
            public Vec3 Offset;   // its corner from the outermost box's
            public bool[] Was = Array.Empty<bool>();
            public int[] Left = Array.Empty<int>();   // whose each cell was before it was laid out again
            public double[] Swept = Array.Empty<double>();   // [hava-suprulen] 6 per piece, lattice units, about the lattice origin
            public double Pending;   // how far behind the world the end of its step is
        }

        private sealed class AirBox
        {
            public Item Item = null!;
            public AirCells[] Boxes = Array.Empty<AirCells>();   // the outermost first
            public LbmNest? Nest;
            public Vec3 Origin;   // the world point of the outermost lattice's (0, 0, 0) corner
            public SceneBody[] Pieces = Array.Empty<SceneBody>();
            public double[] Sum = Array.Empty<double>();   // the pieces' forces and moments, over the finest box's steps
            public int Summed;
            public double Pending;
            public Vec3 Frame, Held;   // [hava-cerceve] the box's own speed (m/s), and where its part stood in it as it was built
            public Vec3[] Force = Array.Empty<Vec3>(), Moment = Array.Empty<Vec3>();   // world, per piece, about the lattice origin (N, N·m)
            public int Steps;
            public Vec3 LastForce;
            public double Stirred;   // [iz-uyanis] the speed (m/s) its air was met at as the last gusts were laid in it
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
                // [hava-kutusu] a box of four of the part's sizes pressed the air on it, and one of ten with cells as small takes thirty times the
                // work: boxes in one another, each half as wide with cells half as large, as long as the part has three quarters of its size round it
                var (across, cells) = Air3DSizes(p);
                int boxes = 1;
                while (across / (1 << boxes) >= 2.5 - 1e-9 && cells >> boxes >= 24) boxes++;
                cells >>= boxes - 1;
                if (boxes > 1) cells = (cells + 2) / 4 * 4;   // the box within lies in the middle
                var seat = new CellSeat(across * size / cells / (1 << (boxes - 1)), boxes);   // [goz-oturma]
                foreach (var b in pieces) seat.Add(b.Shape!, b.Position, b.Orientation);
                double dx = seat.Fit() * (1 << (boxes - 1));
                double speed = Math.Max(0.1, Read(p, Air3DSpeedKey, 10)), dt = Air3DLattice * dx / speed;
                var corner = (lo + hi) * 0.5 - new Vec3(1, 1, 1) * (dx * cells / 2);
                var box = new AirBox
                {
                    Item = it, Origin = new Vec3(seat.Corner(0, corner.X), seat.Corner(1, corner.Y), seat.Corner(2, corner.Z)), Pieces = pieces, Boxes = new AirCells[boxes],
                    Sum = new double[6 * pieces.Length], Force = new Vec3[pieces.Length], Moment = new Vec3[pieces.Length]
                };
                LbmNest? round = null;
                for (int k = 0; k < boxes; k++, dx /= 2, dt /= 2)
                {
                    Lbm3D lbm;
                    if (k == 0) lbm = new Lbm3D(cells, cells, cells, 3 * 1.5e-5 * dt / (dx * dx) + 0.5, 0) { WorldBox = true, Smagorinsky = Lbm3D.Eddies, Sponge = Math.Max(2, cells / 10), FarField = LbmFarField.Open };
                    else
                    {
                        var nest = new LbmNest(box.Boxes[k - 1].Lbm, cells / 4, cells / 4, cells / 4, cells / 2, cells / 2, cells / 2);
                        if (round == null) box.Nest = nest;
                        else round.Within = nest;
                        (round, lbm) = (nest, nest.Fine);
                    }

                    int n = cells * cells * cells;
                    (lbm.WallVelocity, lbm.Owner, lbm.Pieces) = (new float[3 * n], new int[n], pieces.Length);
                    var g = box.Boxes[k] = new AirCells
                    {
                        Lbm = lbm, Dx = dx, Dt = dt, Offset = k == 0 ? Vec3.Zero : box.Boxes[k - 1].Offset + new Vec3(1, 1, 1) * (cells / 4 * 2 * dx),
                        Was = new bool[n], Left = new int[n], Swept = new double[6 * pieces.Length]
                    };
                    if (k > 0)
                    {
                        var outer = box.Boxes[k - 1];
                        round!.Before = left =>
                        {
                            g.Pending = outer.Pending + left * outer.Dt;
                            LayOut(box, g);
                        };
                    }
                }

                if (round != null) round.After = () => AddUp(box);
                // the 3D air replaces the generic drag and the strips
                foreach (var b in pieces) b.DragArea = Vec3.Zero;
                _wings.RemoveAll(w => ReferenceEquals(w.Item, it));
                (_airBoxes ??= new List<AirBox>()).Add(box);
                foreach (var b in pieces) box.Held += (b.Position - box.Origin) / pieces.Length;
                foreach (var g in box.Boxes) LayOut(box, g);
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
        /// air again, as its neighbours are. [hava-suprulen] The momentum a
        /// piece takes from the air of the cells it goes into, less what it gives those it leaves, is as much a push on it as what
        /// bounces off it (Aidun, Lu and Ding 1998): without it a block going through still air felt 0.85 of what a wind puts on it.
        /// </summary>
        private static void LayOut(AirBox a, AirCells g)
        {
            // where the box is at the end of its step
            var origin = a.Origin + g.Offset - a.Frame * (g.Pending - a.Pending);
            // [hava-suprulen] the pieces where they were at this air step: the world's step holds many of them, and a piece standing through
            // them all to jump a cell at once took 0.73 of its drag on 88 cells, 1.12 on 40
            var poses = new (Vec3 At, Quat Turn)[a.Pieces.Length];
            for (int k = 0; k < poses.Length; k++)
            {
                var b = a.Pieces[k];
                double turned = b.AngularVelocity.Length * g.Pending;
                poses[k] = (b.Position - b.Velocity * g.Pending, turned > 1e-12 ? (Quat.FromAxisAngle(b.AngularVelocity.Normalized(), -turned) * b.Orientation).Normalized() : b.Orientation);
            }

            Vec3 Speed(int k, Vec3 w) => a.Pieces[k].Velocity - a.Frame + a.Pieces[k].AngularVelocity.Cross(w - poses[k].At);
            var lbm = g.Lbm;
            int n = lbm.Nx;
            var solid = lbm.Solid;
            var wall = lbm.WallVelocity!;
            var owner = lbm.Owner!;
            var dist = lbm.WallDistance ??= new float[solid.Length];
            Array.Copy(owner, g.Left, owner.Length);
            Array.Clear(g.Swept, 0, g.Swept.Length);
            Array.Fill(dist, 1e3f);
            Array.Fill(owner, -1);
            var next = g.Was;
            Array.Clear(next, 0, next.Length);
            double toLat = g.Dt / g.Dx;
            for (int k = 0; k < a.Pieces.Length; k++)
            {
                var b = a.Pieces[k];
                var (at, turn) = poses[k];
                Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo;
                foreach (var corner in WorldPoints(b))
                {
                    var c = at + turn.Rotate(b.Orientation.InverseRotate(corner - b.Position));
                    (lo, hi) = (Vec3.Min(lo, c), Vec3.Max(hi, c));
                }

                int x0 = Math.Max(0, (int)Math.Floor((lo.X - origin.X) / g.Dx) - 2), x1 = Math.Min(n - 1, (int)Math.Ceiling((hi.X - origin.X) / g.Dx) + 2);
                int y0 = Math.Max(0, (int)Math.Floor((lo.Y - origin.Y) / g.Dx) - 2), y1 = Math.Min(n - 1, (int)Math.Ceiling((hi.Y - origin.Y) / g.Dx) + 2);
                int z0 = Math.Max(0, (int)Math.Floor((lo.Z - origin.Z) / g.Dx) - 2), z1 = Math.Min(n - 1, (int)Math.Ceiling((hi.Z - origin.Z) / g.Dx) + 2);
                for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var w = origin + new Vec3(x + 0.5, y + 0.5, z + 0.5) * g.Dx;
                    double d = Distance(b.Shape, turn.InverseRotate(w + new Vec3(1, 1, 1) * (Lbm3D.Aside * g.Dx) - at)) / g.Dx;   // [yuzey-hucre]
                    int i = lbm.Index(x, y, z);
                    if (d < dist[i]) dist[i] = (float)d;
                    if (d >= 0) continue;
                    next[i] = true;
                    owner[i] = k;
                    var v = Speed(k, w) * toLat;
                    wall[3 * i] = (float)v.X;
                    wall[3 * i + 1] = (float)v.Y;
                    wall[3 * i + 2] = (float)v.Z;
                }
            }

            for (int i = 0; i < solid.Length; i++)
            {
                if (solid[i] || !next[i]) continue;
                Sweep(owner[i], i, 1);
                solid[i] = true;
            }

            // the cells left are filled together, from the air round them, before any of them is air
            for (int i = 0; i < solid.Length; i++)
                if (solid[i] && !next[i])
                {
                    var v = g.Left[i] < 0 ? Vec3.Zero : Speed(g.Left[i], origin + new Vec3(i % n + 0.5, i / n % n + 0.5, i / (n * n) + 0.5) * g.Dx) * toLat;
                    lbm.Uncover(i, v.X, v.Y, v.Z);
                    Sweep(g.Left[i], i, -1);
                }

            for (int i = 0; i < solid.Length; i++) solid[i] = next[i];

            void Sweep(int k, int i, int sign)
            {
                if (k < 0) return;
                var m = new Vec3(lbm.Ux[i], lbm.Uy[i], lbm.Uz[i]) * (sign * lbm.Rho[i]);
                var about = new Vec3(i % n + 0.5, i / n % n + 0.5, i / (n * n) + 0.5).Cross(m);
                g.Swept[6 * k] += m.X;
                g.Swept[6 * k + 1] += m.Y;
                g.Swept[6 * k + 2] += m.Z;
                g.Swept[6 * k + 3] += about.X;
                g.Swept[6 * k + 4] += about.Y;
                g.Swept[6 * k + 5] += about.Z;
            }
        }

        /// <summary>The air steps as far as the world's step reaches; its mean force and moment push each piece.</summary>
        private void StepAir3D()
        {
            if (_airBoxes == null) return;
            foreach (var a in _airBoxes)
            {
                var (outer, fine) = (a.Boxes[0], a.Boxes[a.Boxes.Length - 1]);
                int pieces = a.Pieces.Length;
                Array.Clear(a.Sum, 0, a.Sum.Length);
                a.Summed = 0;
                // the room's wind now, at the faces the air enters through
                double half = outer.Lbm.Nx * outer.Dx / 2;
                var wind = Scene.WindAt(a.Origin + new Vec3(half, half, half)) * (outer.Dt / outer.Dx);
                if (!a.Started)
                {
                    a.Started = true;
                    foreach (var lbm in a.Boxes.Select(g => g.Lbm))
                        for (int i = 0; i < lbm.Solid.Length; i++)
                            if (!lbm.Solid[i]) lbm.SetCell(i % lbm.Nx, i / lbm.Nx % lbm.Ny, i / (lbm.Nx * lbm.Ny), wind.X, wind.Y, wind.Z);
                }

                a.Pending += Step;
                while (a.Pending >= outer.Dt)
                {
                    a.Pending -= outer.Dt;
                    Go(a, wind);
                    Wake(a);
                    a.Origin += a.Frame * outer.Dt;
                    outer.Pending = a.Pending;
                    LayOut(a, outer);
                    if (a.Nest != null) a.Nest.Step();
                    else
                    {
                        outer.Lbm.Step();
                        AddUp(a);
                    }
                }

                if (a.Summed > 0)
                {
                    // lattice → SI: force ρ·dx⁴/dt², moment ρ·dx⁵/dt² (the moment about the lattice origin, cells from it)
                    double rho = Scene.AirDensity > 0 ? Scene.AirDensity : 1.204;
                    double fs = rho * Math.Pow(fine.Dx, 4) / (fine.Dt * fine.Dt) / a.Summed, ms = fs * fine.Dx;
                    var f = a.Sum;
                    for (int k = 0; k < pieces; k++)
                    {
                        a.Force[k] = new Vec3(f[6 * k], f[6 * k + 1], f[6 * k + 2]) * fs;
                        a.Moment[k] = new Vec3(f[6 * k + 3], f[6 * k + 4], f[6 * k + 5]) * ms;
                    }

                    a.Steps += a.Summed;
                }

                var total = Vec3.Zero;
                for (int k = 0; k < pieces; k++)
                {
                    var b = a.Pieces[k];
                    total += a.Force[k];
                    if (b.IsStatic) continue;
                    b.AddForce(a.Force[k]);
                    b.AddTorque(a.Moment[k] - (b.Position - a.Origin - fine.Offset).Cross(a.Force[k]));
                }

                a.LastForce = total;
            }
        }

        /// <summary>The finest box's push on each piece, a step of it over.</summary>
        private static void AddUp(AirBox a)
        {
            var g = a.Boxes[a.Boxes.Length - 1];
            var pf = g.Lbm.PieceForce;
            for (int k = 0; k < Math.Min(pf.Length, a.Sum.Length); k++) a.Sum[k] += pf[k] + g.Swept[k];
            a.Summed++;
        }

        /// <summary>
        /// [hava-cerceve] The box goes with its part, at the pieces' mean speed and what is left of their way taken up slowly, its air solved as
        /// the part meets it (<see cref="Lbm3D.Boost"/>): a part going straight stands in its cells, as in a wind tunnel.
        /// </summary>
        private static void Go(AirBox a, Vec3 wind)
        {
            Vec3 want = Vec3.Zero, middle = Vec3.Zero;
            foreach (var b in a.Pieces)
            {
                want += b.Velocity;
                middle += b.Position - b.Velocity * a.Pending;
            }

            var outer = a.Boxes[0];
            double toLat = outer.Dt / outer.Dx;
            want = want / a.Pieces.Length + (middle / a.Pieces.Length - a.Origin - a.Frame * outer.Dt - a.Held) / (400 * outer.Dt);
            var slower = (a.Frame - want) * toLat;
            if (slower.Length >= 5e-4)
            {
                if (a.Nest != null) a.Nest.Boost(slower.X, slower.Y, slower.Z);
                else outer.Lbm.Boost(slower.X, slower.Y, slower.Z);
                a.Frame = want;
            }

            (outer.Lbm.AmbientX, outer.Lbm.AmbientY, outer.Lbm.AmbientZ) = (wind.X - a.Frame.X * toLat, wind.Y - a.Frame.Y * toLat, wind.Z - a.Frame.Z * toLat);
        }

        /// <summary>
        /// [iz-uyanis] The air's first gusts, as the part begins to meet it and again whenever it meets it twice as fast (<see cref="Lbm3D.Gust"/>): those laid before are too weak by then to wake its wake, or gone.
        /// </summary>
        private static void Wake(AirBox a)
        {
            var outer = a.Boxes[0];
            double met = new Vec3(outer.Lbm.AmbientX, outer.Lbm.AmbientY, outer.Lbm.AmbientZ).Length * outer.Dx / outer.Dt;
            if (met < a.Stirred / 4) a.Stirred = 2 * met;
            if (met < 0.05 || met < 2 * a.Stirred) return;
            a.Stirred = met;
            foreach (var g in a.Boxes) g.Lbm.Stir(met * g.Dt / g.Dx, g.Offset, g.Dx, outer.Lbm.Nx * outer.Dx);
        }

        /// <summary>
        /// [d3-8] The 3D air's force on a part now (N, world), its air steps so far, the cells it fills in its box and its
        /// pieces; null when the part has no 3D air.
        /// </summary>
        public (Vec3 Force, int Steps, int Cells, int Pieces)? AirForce(string objectId)
        {
            var a = _airBoxes?.FirstOrDefault(x => string.Equals(x.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase));
            return a == null ? null : (a.LastForce, a.Steps, a.Boxes[a.Boxes.Length - 1].Lbm.Solid.Count(c => c), a.Pieces.Length);
        }
    }
}
