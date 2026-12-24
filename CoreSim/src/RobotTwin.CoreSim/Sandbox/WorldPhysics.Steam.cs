using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    // [buhar-hava] Where a liquid steams, the air round it is solved (Mechanics/AirFlow.cs): what leaves the liquid goes into the
    // cells over its surface, the air carries it up, round a lid and out of an open side, and each cell's temperature, vapour
    // and mist follow from the water and the heat in it. The parts stand in it as they are: they shut its faces, warm and cool
    // it, and take the water that condenses on them. What leaves the box goes on as puffs (WorldPhysics.Vapour.cs). The air is
    // taken on from one heat step to the next on a core of its own, beside the rest of the physics, and is read when the next
    // heat step begins: the same numbers whenever it finishes. Design: docs/gelistirici/tasarim/buhar-hava.md.
    public sealed partial class WorldPhysics
    {
        /// <summary>[buhar-hava] The air round a steaming liquid at one moment: what a picture, a probe or a recording reads.</summary>
        public sealed class SteamView
        {
            internal SteamView(AirFlow flow)
            {
                (FacesX, FacesY, FacesZ) = (flow.FacesX, flow.FacesY, flow.FacesZ);
                int n = Nx * Ny * Nz;
                (Mist, Vapour, Temperature, Eddy) = (new float[n], new float[n], new float[n], new float[n]);
                Velocity = new float[3 * n];
                (Shut, Cut) = (new byte[n], new byte[n]);
            }

            internal SteamView(double[] facesX, double[] facesY, double[] facesZ, float[] mist, float[] vapour, float[] temperature, float[] eddy, float[] velocity, byte[] shut, byte[] cut) =>
                (FacesX, FacesY, FacesZ, Mist, Vapour, Temperature, Eddy, Velocity, Shut, Cut) = (facesX, facesY, facesZ, mist, vapour, temperature, eddy, velocity, shut, cut);

            /// <summary>When (s of simulated time).</summary>
            public double Time { get; internal set; }

            /// <summary>The cells' faces along each axis (m).</summary>
            public double[] FacesX { get; }

            public double[] FacesY { get; }
            public double[] FacesZ { get; }

            public int Nx => FacesX.Length - 1;
            public int Ny => FacesY.Length - 1;
            public int Nz => FacesZ.Length - 1;

            /// <summary>Each cell's droplets and its vapour over the room's (kg/m³), temperature (°C), the speed of its eddies (m/s) and its velocity (m/s, three numbers a cell), x first, then y, then z.</summary>
            public float[] Mist { get; }

            public float[] Vapour { get; }
            public float[] Temperature { get; }
            public float[] Eddy { get; }
            public float[] Velocity { get; }

            /// <summary>Which of a cell's lower faces along x (1), y (2) and z (4) are shut by a surface, and whether it is <see cref="Solid"/>.</summary>
            public byte[] Shut { get; }

            /// <summary>Which eighths of a cell (bit 1 for the upper half along x, 2 along y, 4 along z) a surface cuts off from its middle: what it holds is not there.</summary>
            public byte[] Cut { get; }

            /// <summary>A cell in a part or a liquid.</summary>
            public const byte Solid = 8;

            /// <summary>The size of the largest eddies in it (m): as wide as the surface it rises from.</summary>
            public double Grain { get; internal set; }

            /// <summary>What most of it carries ("water").</summary>
            public string Species { get; internal set; } = "water";

            /// <summary>The cell a point is in, or −1.</summary>
            public int CellAt(Vec3 p)
            {
                int i = AirFlow.Find(FacesX, p.X), j = AirFlow.Find(FacesY, p.Y), k = AirFlow.Find(FacesZ, p.Z);
                return i == 0 || j == 0 || k == 0 ? -1 : i - 1 + Nx * (j - 1 + Ny * (k - 1));
            }
        }

        private sealed class SteamAir
        {
            public AirFlow Flow = null!;
            public readonly List<LiquidItem> Sources = new List<LiquidItem>();
            public readonly List<string> Species = new List<string>();     // each source's
            public double[] Booked = Array.Empty<double>();                // each source's water in the box (kg), to the last bit
            public float[] Temperature = Array.Empty<float>(), Mist = Array.Empty<float>(), Was = Array.Empty<float>();
            public double MistKg;                                          // the droplets in the box (kg)
            public double[] Gone = new double[0];                          // what left it in the step, by source (kg)
            public readonly List<(Vec3 At, Vec3 Velocity, double Volume, double Heat, double[] Kg)> Out = new List<(Vec3, Vec3, double, double, double[])>();
            public readonly Dictionary<SceneBody, Stood> Solids = new Dictionary<SceneBody, Stood>();
            public readonly List<Patch> Patches = new List<Patch>();
            public byte[] Cut = Array.Empty<byte>();                       // which eighths of each cell the parts cut off
            public int[] Level = Array.Empty<int>();                       // for each column: the highest cell its liquid fills (0: none)
            public int[] Floor = Array.Empty<int>();                       // and its lowest
            public HashSet<(int, int)>? Shut;                              // the faces surfaces cross, when they have changed
            public bool Lost;                                              // its numbers are no longer numbers: it starts afresh
            public Task? Running;
            public double Quiet;                                           // how long nothing has steamed (s)
            public Vec3 Centre;
            public double Radius;
            public Vec3 Drift;
            public uint Seed = 2463534242;
            public readonly SteamView?[] Views = new SteamView?[4];
            public int View;
            public SteamView? Shown;
            public SteamView? Ready;                                       // the step under way's, shown when it is read
            public List<VapourParcel> Blocks = new List<VapourParcel>(), NextBlocks = new List<VapourParcel>();
            public double[] After = Array.Empty<double>();                 // the books as the step under way leaves them
            public VapourTable[] Tables = Array.Empty<VapourTable>();
            public double Room;                                            // the room's temperature the box was built in

            /// <summary>Waits for the step under way.</summary>
            public void Join()
            {
                var run = Running;
                Running = null;
                run?.GetAwaiter().GetResult();
            }

            public double Dice()
            {
                Seed ^= Seed << 13;
                Seed ^= Seed >> 17;
                Seed ^= Seed << 5;
                return (Seed & 0xFFFFFF) / (double)0x1000000;
            }
        }

        /// <summary>A part as it stands in the box: the cells in it, the faces it shuts, the surface beside the air.</summary>
        private sealed class Stood
        {
            public Vec3 Position;
            public Quat Orientation;
            public CollisionShape? Shape;
            public readonly List<int> Cells = new List<int>();
            public readonly List<(int Axis, int Cell)> Faces = new List<(int, int)>();
            public readonly List<Patch> Patches = new List<Patch>();
            public readonly List<(int Cell, byte Eighths)> Cuts = new List<(int, byte)>();
        }

        /// <summary>A piece of a part's surface beside a cell: how big, where, and which way it faces.</summary>
        private readonly struct Patch
        {
            public Patch(SceneBody body, int cell, double area, Vec3 at, Vec3 normal, double gap) => (Body, Cell, Area, At, Normal, Gap) = (body, cell, area, at, normal, gap);

            public readonly SceneBody Body;
            public readonly int Cell;
            public readonly double Area, Gap;
            public readonly Vec3 At, Normal;
        }

        /// <summary>A vapour's saturation density and latent heat, a quarter of a kelvin apart from −60 to 190 °C: asked in every cell.</summary>
        private sealed class VapourTable
        {
            private const double Low = -60, Step = 0.25;
            private readonly double[] _density = new double[1001], _latent = new double[1001];

            public VapourTable(LiquidKind kind)
            {
                for (int i = 0; i < _density.Length; i++) (_density[i], _latent[i]) = (kind.VapourDensity(Low + i * Step), kind.LatentHeatAt(Low + i * Step));
            }

            public double Density(double t, out double slope)
            {
                double x = (Math.Max(Low, Math.Min(189, t)) - Low) / Step;
                int i = (int)x;
                slope = (_density[i + 1] - _density[i]) / Step;
                return _density[i] + (x - i) * Step * slope;
            }

            public double Latent(double t)
            {
                double x = (Math.Max(Low, Math.Min(189, t)) - Low) / Step;
                int i = (int)x;
                return _latent[i] + (x - i) * (_latent[i + 1] - _latent[i]);
            }
        }

        private static readonly Dictionary<string, VapourTable> VapourTables = new Dictionary<string, VapourTable>(StringComparer.Ordinal);

        private static VapourTable TableOf(string species)
        {
            lock (VapourTables)
            {
                if (!VapourTables.TryGetValue(species, out var t)) VapourTables[species] = t = new VapourTable(PureOf(species));
                return t;
            }
        }

        private readonly List<SteamAir> _steam = new List<SteamAir>();
        private readonly List<VapourParcel> _shownVapour = new List<VapourParcel>();

        /// <summary>[buhar-hava] The air round each steaming liquid as the last heat step left it.</summary>
        public IReadOnlyList<SteamView> Steam
        {
            get
            {
                var list = new List<SteamView>(_steam.Count);
                foreach (var a in _steam)
                    if (a.Shown != null) list.Add(a.Shown);
                return list;
            }
        }

        /// <summary>[buhar-hava] What the solved air has cost so far (s): on the world's own core, and on the air's.</summary>
        internal (double World, double Air) SteamCost => (_steamBeside, _steamWork);

        private double _steamBeside, _steamWork;
        /// <summary>[buhar-hava] Off: every liquid's vapour rises as puffs alone (for comparison).</summary>
        public bool SolveSteam { get; set; } = true;

        /// <summary>[buhar-hava] The air over a liquid is solved while its steam shows: mixed with the room's, the air over it would hold this much mist (kg/m³) and more.</summary>
        private const double ShownMist = 4e-4;

        /// <summary>[buhar-hava] A cubic metre of the room's air warmed a kelvin (J).</summary>
        private double AirHeat => RobotTwin.CoreSim.Sdk.Atmosphere.Density(_ambient, _pressure, _humidity) * 1006;

        /// <summary>
        /// [buhar-hava] The most mist that mixing a liquid's air, saturated at its temperature, with the room's makes (kg/m³):
        /// along the line between the two.
        /// </summary>
        private double MistOf(LiquidItem l)
        {
            if (l.Body.Kind.Vapour is not { } species || double.IsNaN(l.T) || l.T <= _ambient + 1) return 0;
            var table = TableOf(species);
            double hot = table.Density(l.T, out _), room = RoomVapour(species), most = 0, heat = AirHeat;
            for (int i = 1; i < 20; i++)
            {
                double x = i / 20.0, t = _ambient + x * (l.T - _ambient), over = room + x * (hot - room) - table.Density(t, out double slope);
                if (over > 0) most = Math.Max(most, over / (1 + table.Latent(t) * slope / heat));
            }

            return most;
        }

        /// <summary>[buhar-hava] The air a liquid steams into, made when it begins to; null while it only dries.</summary>
        private SteamAir? AirOver(LiquidItem l)
        {
            foreach (var a in _steam)
                if (a.Sources.Contains(l)) return a;
            if (!SolveSteam || l.VapourRate < 1e-7 || !(l.Surface > 0) || MistOf(l) < ShownMist) return null;
            if (!SurfaceOf(l, out var centre, out double radius)) return null;
            // beside another that steams: one air for both
            foreach (var a in _steam)
            {
                double near = 4 * Math.Max(a.Radius, radius) + a.Radius + radius;
                if ((a.Centre - centre).Length > near || a.Sources.Count >= 4) continue;
                a.Join();
                var both = new List<LiquidItem>(a.Sources) { l };
                var wider = BoxRound(both);
                if (wider == null) continue;
                MoveAir(a, wider);
                _steam[_steam.IndexOf(a)] = wider;
                return wider;
            }

            var made = BoxRound(new List<LiquidItem> { l });
            if (made != null) _steam.Add(made);
            return made;
        }

        /// <summary>[buhar-hava] A liquid's free surface: its middle and the radius of as much area.</summary>
        private static bool SurfaceOf(LiquidItem l, out Vec3 centre, out double radius)
        {
            centre = default;
            radius = 0;
            var pool = l.Body.Pools();
            double x = 0, y = 0, top = double.MinValue;
            int n = 0;
            for (int i = 0; i < l.Body.Count; i++)
            {
                if (!pool[i]) continue;
                var q = l.Body.Position(i);
                x += q.X;
                y += q.Y;
                top = Math.Max(top, q.Z);
                n++;
            }

            if (n == 0) return false;
            centre = new Vec3(x / n, y / n, top);
            radius = Math.Sqrt(Math.Max(l.Surface, l.Body.Spacing * l.Body.Spacing) / Math.PI);
            return true;
        }

        /// <summary>
        /// [buhar-hava] A box of air for the liquids: cells a fifth of the surface's radius over it, wider outward and upward, its
        /// lines on the vessel's rim and on what hangs over it; as high as the steam shows.
        /// </summary>
        private SteamAir? BoxRound(List<LiquidItem> sources)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = x0, y1 = x1, z0 = x0, z1 = x1, r = 0, rate = 0, mist = 0;
            foreach (var l in sources)
            {
                if (!SurfaceOf(l, out var c, out double radius)) return null;
                (x0, x1) = (Math.Min(x0, c.X - radius), Math.Max(x1, c.X + radius));
                (y0, y1) = (Math.Min(y0, c.Y - radius), Math.Max(y1, c.Y + radius));
                (z0, z1) = (Math.Min(z0, c.Z), Math.Max(z1, c.Z + Math.Max(0, l.Column)));
                r = Math.Max(r, radius);
                rate += l.VapourRate;
                mist = Math.Max(mist, MistOf(l));
            }

            double h = Math.Max(0.002, Math.Min(0.04, r / 5)) / Math.Max(0.5, Math.Min(4, Liquid.AirCells)), middleX = (x0 + x1) / 2, middleY = (y0 + y1) / 2;
            // how far up it shows: a plume takes in air as z^(5/3) (Morton, Taylor and Turner), a strong one (boiling) goes higher
            double tall = Math.Max(8 * r, Math.Min(1.0, 8 * r + 0.75 * Math.Pow(rate / 3e-4, 0.4)));
            double wide = 4 * r + 0.16 * tall;
            double top = z1 + tall, bottom = z0 - 3 * h;

            // the lines that matter along z: rims, and the undersides and tops of what stands over the liquid
            var marks = new List<double>();
            foreach (var b in Scene.Bodies)
            {
                if (!b.Collides || b.EffectiveShape is not { HasSolid: true } shape) continue;
                var box = shape.WorldBounds(b.Position, b.Orientation);
                if (box.Max.X < x0 - r || box.Min.X > x1 + r || box.Max.Y < y0 - r || box.Min.Y > y1 + r) continue;
                foreach (double z in new[] { box.Min.Z, box.Max.Z })
                    if (z > z0 + h && z < z1 + 10 * r) marks.Add(z);
            }

            var flow = new AirFlow(CellLines(middleX - (x1 - x0) / 2 - wide + r, x0, x1, middleX + (x1 - x0) / 2 + wide - r, h, 3.5, 1.18),
                CellLines(middleY - (y1 - y0) / 2 - wide + r, y0, y1, middleY + (y1 - y0) / 2 + wide - r, h, 3.5, 1.18),
                CellLines(bottom, bottom, z1 + 2 * h, top, h, 2.5, 1.09, marks), sources.Count + 2)
            {
                Gravity = Scene.Gravity,
                Diffusivity = PureOf(sources[0].Body.Kind.Vapour ?? "water").VapourDiffusivity
            };
            var air = new SteamAir
            {
                Flow = flow,
                Centre = new Vec3(middleX, middleY, z0),
                Radius = Math.Max(x1 - x0, y1 - y0) / 2,
                Booked = new double[sources.Count],
                Gone = new double[sources.Count],
                After = new double[sources.Count],
                Temperature = new float[flow.Length],
                Mist = new float[flow.Length],
                Was = new float[flow.Length],
                Cut = new byte[flow.Length],
                Level = new int[flow.StrideZ],
                Floor = new int[flow.StrideZ],
                Room = _ambient
            };
            foreach (var l in sources)
            {
                air.Sources.Add(l);
                air.Species.Add(l.Body.Kind.Vapour ?? "water");
            }

            air.Tables = air.Species.Select(TableOf).ToArray();
            for (int c = 0; c < flow.Length; c++) air.Temperature[c] = (float)_ambient;
            flow.Tells[0] = (float)(0.1 * AirHeat);
            for (int s = 1; s <= sources.Count; s++) flow.Tells[s] = 3e-5f;
            PlaceParts(air);
            PlaceLiquids(air);
            ShutCells(air, 0);
            flow.Shut((axis, c) => air.Shut!.Contains((axis, c)));
            air.Shut = null;
            flow.Fill(Scene.WindAt(air.Centre));
            return air;
        }

        /// <summary>
        /// [buhar-hava] Faces along an axis: <paramref name="h"/> apart between <paramref name="from"/> and <paramref name="to"/>,
        /// then growing by <paramref name="growth"/> up to <paramref name="most"/> times as wide, on the lines in
        /// <paramref name="marks"/> where there are any.
        /// </summary>
        private static double[] CellLines(double low, double from, double to, double high, double h, double most, double growth, List<double>? marks = null)
        {
            // even cells first, on the marks
            var keys = new List<double> { from };
            if (marks != null)
                foreach (double m in marks.OrderBy(v => v))
                {
                    if (m <= from + 0.5 * h || m >= high - 0.5 * h) continue;
                    // a plate thinner than half a cell: one line in its middle
                    if (m - keys[keys.Count - 1] < 0.5 * h && keys.Count > 1) keys[keys.Count - 1] = 0.5 * (keys[keys.Count - 1] + m);
                    else keys.Add(m);
                }

            if (keys[keys.Count - 1] < to - 0.5 * h) keys.Add(to);
            var lines = new List<double> { keys[0] };
            for (int i = 1; i < keys.Count; i++)
            {
                double gap = keys[i] - keys[i - 1];
                int n = Math.Max(1, (int)Math.Ceiling(gap / h - 0.2));
                for (int k = 1; k <= n; k++) lines.Add(keys[i - 1] + gap * k / n);
            }

            List<double> Grow(double start, double end)
            {
                var steps = new List<double>();
                double w = h, at = 0, length = Math.Abs(end - start);
                while (at < length)
                {
                    w = Math.Min(most * h, w * growth);
                    steps.Add(w);
                    at += w;
                }

                var result = new List<double>();
                double stretch = at > 0 ? length / at : 0, x = 0;
                foreach (double s in steps)
                {
                    x += s * stretch;
                    result.Add(start + Math.Sign(end - start) * x);
                }

                return result;
            }

            if (high > lines[lines.Count - 1] + 0.5 * h) lines.AddRange(Grow(lines[lines.Count - 1], high));
            if (low < lines[0] - 0.5 * h)
            {
                var down = Grow(lines[0], low);
                down.Reverse();
                lines.InsertRange(0, down);
            }

            return lines.ToArray();
        }

        /// <summary>[buhar-hava] Where each part stands in the box now; true when one has moved since.</summary>
        private bool PlaceParts(SteamAir air)
        {
            var f = air.Flow;
            bool changed = false;
            double small = Math.Min(f.Dx.Skip(1).Take(f.Nx).Min(), f.Dz.Skip(1).Take(f.Nz).Min());
            var low = new Vec3(f.FacesX[0], f.FacesY[0], f.FacesZ[0]);
            var high = new Vec3(f.FacesX[f.Nx], f.FacesY[f.Ny], f.FacesZ[f.Nz]);
            var here = new HashSet<SceneBody>();
            var one = new SceneBody[1];
            foreach (var b in Scene.Bodies)
            {
                if (!b.Collides || b.WireShape is not { HasSolid: true } shape) continue;   // [acik-kabuk-sivi] an open model's surface, not its hull
                var box = shape.WorldBounds(b.Position, b.Orientation);
                if (box.Max.X < low.X || box.Min.X > high.X || box.Max.Y < low.Y || box.Min.Y > high.Y || box.Max.Z < low.Z || box.Min.Z > high.Z) continue;
                here.Add(b);
                if (air.Solids.TryGetValue(b, out var was) && ReferenceEquals(was.Shape, shape))
                {
                    double turned = 2 * Math.Sqrt(Math.Max(0, 1 - Math.Pow(Math.Min(1, Math.Abs(was.Orientation.W * b.Orientation.W + was.Orientation.X * b.Orientation.X + was.Orientation.Y * b.Orientation.Y + was.Orientation.Z * b.Orientation.Z)), 2))) * shape.BoundingRadius;
                    if ((was.Position - b.Position).Length + turned < 0.15 * small) continue;
                }

                changed = true;
                var s = new Stood { Position = b.Position, Orientation = b.Orientation, Shape = shape };
                air.Solids[b] = s;
                one[0] = b;
                static int Cell(double[] faces, double x) => Math.Max(1, Math.Min(faces.Length - 1, AirFlow.Find(faces, Math.Max(faces[0], Math.Min(faces[faces.Length - 1] - 1e-9, x)))));
                int i0 = Math.Max(1, Cell(f.FacesX, box.Min.X) - 1), i1 = Math.Min(f.Nx, Cell(f.FacesX, box.Max.X) + 1);
                int j0 = Math.Max(1, Cell(f.FacesY, box.Min.Y) - 1), j1 = Math.Min(f.Ny, Cell(f.FacesY, box.Max.Y) + 1);
                int k0 = Math.Max(1, Cell(f.FacesZ, box.Min.Z) - 1), k1 = Math.Min(f.Nz, Cell(f.FacesZ, box.Max.Z) + 1);
                int w = i1 - i0 + 1, d = j1 - j0 + 1;
                // how far each middle is from it (negative inside), as far as the next one
                var far = new double[w * d * (k1 - k0 + 1)];
                var facing = new Vec3[far.Length];
                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            int q = i - i0 + w * (j - j0 + d * (k - k0));
                            double reach = 1.8 * Math.Max(f.Dx[i], Math.Max(f.Dy[j], f.Dz[k]));
                            far[q] = double.MaxValue;
                            if (!b.SignedDistanceSolid(shape, b.Orientation.InverseRotate(f.Middle(i, j, k) - b.Position), reach, out double away, out var n)) continue;
                            far[q] = away;
                            facing[q] = b.Orientation.Rotate(n);
                            if (away < 0) s.Cells.Add(f.At(i, j, k));
                        }

                var sizes = new Dictionary<int, double>();
                var axes = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ };
                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            int q = i - i0 + w * (j - j0 + d * (k - k0)), c = f.At(i, j, k);
                            for (int axis = 0; axis < 3; axis++)
                            {
                                int before = axis == 0 ? 1 : axis == 1 ? w : w * d;
                                if (axis == 0 && i == i0 || axis == 1 && j == j0 || axis == 2 && k == k0) continue;
                                double a = far[q - before], e = far[q];
                                if (a == double.MaxValue && e == double.MaxValue) continue;
                                if (a < 0 && e < 0) continue;
                                int below = axis == 0 ? c - 1 : axis == 1 ? c - f.StrideY : c - f.StrideZ;
                                double across = axis == 0 ? f.Dy[j] * f.Dz[k] : axis == 1 ? f.Dx[i] * f.Dz[k] : f.Dx[i] * f.Dy[j];
                                bool shut = a < 0 || e < 0;
                                if (!shut)
                                {
                                    // both in the air: a wall thinner than the cells may lie between
                                    var m0 = axis == 0 ? f.Middle(i - 1, j, k) : axis == 1 ? f.Middle(i, j - 1, k) : f.Middle(i, j, k - 1);
                                    var m1 = f.Middle(i, j, k);
                                    double length = (m1 - m0).Length;
                                    if (Math.Min(a, e) > 0.5 * length) continue;
                                    shut = shape.TwoSided
                                        ? b.RaycastSolid(shape, b.Orientation.InverseRotate(m0 - b.Position), b.Orientation.InverseRotate(axes[axis]), length, out _, out _)
                                        : Scene.RaycastAmong(m0, axes[axis], length, out _, one, ground: false);
                                }

                                if (!shut) continue;
                                s.Faces.Add((axis, c));
                                // a slanted surface is a staircase of faces: each counts as much as it looks that way
                                if (a >= 0) sizes[below] = (sizes.TryGetValue(below, out double s0) ? s0 : 0) + across * Math.Abs(PartAlong(facing[q - before], axis));
                                if (e >= 0) sizes[c] = (sizes.TryGetValue(c, out double s1) ? s1 : 0) + across * Math.Abs(PartAlong(facing[q], axis));
                            }
                        }

                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            int c = f.At(i, j, k);
                            int eighths = 0;
                            if (far[i - i0 + w * (j - j0 + d * (k - k0))] is var away && away >= 0 && away < 0.5 * Math.Sqrt(f.Dx[i] * f.Dx[i] + f.Dy[j] * f.Dy[j] + f.Dz[k] * f.Dz[k]))
                                for (int e = 0; e < 8; e++)
                                {
                                    var to = new Vec3(((e & 1) - 0.5) * 0.5 * f.Dx[i], ((e >> 1 & 1) - 0.5) * 0.5 * f.Dy[j], ((e >> 2) - 0.5) * 0.5 * f.Dz[k]);
                                    if (Scene.RaycastAmong(f.Middle(i, j, k), to, to.Length, out _, one, ground: false)) eighths |= 1 << e;
                                }

                            if (eighths != 0) s.Cuts.Add((c, (byte)eighths));
                            if (!sizes.TryGetValue(c, out double area) || !(area > 0)) continue;
                            int q = i - i0 + w * (j - j0 + d * (k - k0));
                            if (far[q] == double.MaxValue) continue;
                            s.Patches.Add(new Patch(b, c, area, f.Middle(i, j, k) - facing[q] * far[q], facing[q], far[q]));
                        }
            }

            foreach (var gone in air.Solids.Keys.Where(b => !here.Contains(b)).ToList())
            {
                air.Solids.Remove(gone);
                changed = true;
            }

            if (!changed) return false;
            Array.Clear(air.Cut, 0, air.Cut.Length);
            foreach (var s in air.Solids.Values)
            {
                foreach (var (c, eighths) in s.Cuts) air.Cut[c] |= eighths;
                foreach (int c in s.Cells) air.Cut[c] = 255;
            }

            return true;
        }

        private static double PartAlong(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        /// <summary>[buhar-hava] How high each column's liquid stands in the box now; true when a cell has filled or emptied.</summary>
        private bool PlaceLiquids(SteamAir air)
        {
            var f = air.Flow;
            var top = new double[f.StrideZ];
            var bottom = new double[f.StrideZ];
            for (int q = 0; q < top.Length; q++) (top[q], bottom[q]) = (double.MinValue, double.MaxValue);
            var walls = air.Solids.Keys.Where(b => b.IsStatic || b.Pieces != null).ToList();
            foreach (var l in _liquids)
            {
                var pool = l.Body.Pools();
                double r = l.Body.Radius;
                for (int n = 0; n < l.Body.Count; n++)
                {
                    if (!pool[n]) continue;
                    var p = l.Body.Position(n);
                    int i = AirFlow.Find(f.FacesX, p.X), j = AirFlow.Find(f.FacesY, p.Y);
                    if (i == 0 || j == 0) continue;
                    // (what is past a wall from the cell's middle is not the cell's: water at the foot of a pot's wall is not the air's outside it)
                    int k = AirFlow.Find(f.FacesZ, p.Z);
                    if (k > 0 && air.Cut[f.At(i, j, k)] is var cut && cut != 0)
                    {
                        var to = p - f.Middle(i, j, k);
                        if (cut == 255 || Scene.RaycastAmong(p - to, to, to.Length, out _, walls, ground: false)) continue;
                    }

                    int q = i + j * f.StrideY;
                    top[q] = Math.Max(top[q], p.Z + r);
                    bottom[q] = Math.Min(bottom[q], p.Z - r);
                }
            }

            bool changed = false;
            for (int j = 1; j <= f.Ny; j++)
                for (int i = 1; i <= f.Nx; i++)
                {
                    int q = i + j * f.StrideY, had = air.Level[q];
                    int level = 0, floor = 0;
                    if (top[q] > f.FacesZ[0])
                    {
                        // full to the middle of a cell and more; a surface that only ripples changes nothing
                        double z = top[q];
                        level = had;
                        while (level < f.Nz && z > f.FacesZ[level] + (level >= had ? 0.8 : 0.5) * f.Dz[level + 1]) level++;
                        while (level > 0 && z < f.FacesZ[level - 1] + 0.2 * f.Dz[level]) level--;
                        floor = Math.Max(1, AirFlow.Find(f.FacesZ, Math.Max(f.FacesZ[0], Math.Min(bottom[q], f.FacesZ[f.Nz] - 1e-9))));
                    }

                    if (level != had) changed = true;
                    (air.Level[q], air.Floor[q]) = (level, floor);
                }

            return changed;
        }

        /// <summary>
        /// [buhar-hava] Puts the parts and the liquids into the box: their cells hold no air, the faces they cross are shut. What
        /// was in a cell they have come into they push into the nearest air over it, over the next step.
        /// </summary>
        private void ShutCells(SteamAir air, double h)
        {
            var f = air.Flow;
            var was = air.Was;
            Array.Copy(f.Air, was, f.Length);
            for (int k = 1; k <= f.Nz; k++)
                for (int j = 1; j <= f.Ny; j++)
                    for (int i = 1; i <= f.Nx; i++)
                    {
                        int c = f.At(i, j, k), q = i + j * f.StrideY;
                        bool liquid = air.Level[q] >= k && air.Floor[q] <= k;
                        var m = f.Middle(i, j, k);
                        bool ground = Scene.GroundEnabled && m.Z < Scene.GroundHeight(m.X, m.Y);
                        f.Air[c] = liquid || ground ? 0 : 1;
                    }

            var shut = new HashSet<(int, int)>();
            foreach (var s in air.Solids.Values)
            {
                foreach (int c in s.Cells) f.Air[c] = 0;
                foreach (var face in s.Faces) shut.Add(face);
            }

            for (int k = f.Nz; k >= 1; k--)
                for (int j = 1; j <= f.Ny; j++)
                    for (int i = 1; i <= f.Nx; i++)
                    {
                        int c = f.At(i, j, k);
                        if (f.Air[c] > 0 == was[c] > 0) continue;
                        if (f.Air[c] > 0)
                        {
                            // it has drawn back from here: the air round it comes in
                            if (h > 0) f.Draw(c, -f.Volume[c] / h);
                            continue;
                        }

                        int to = c;
                        for (int up = k + 1; up <= f.Nz && f.Air[to] == 0; up++) to = f.At(i, j, up);
                        if (f.Air[to] == 0)
                            for (int down = k - 1; down >= 1 && f.Air[to] == 0; down--) to = f.At(i, j, down);
                        if (f.Air[to] > 0 && h > 0)
                        {
                            // it pushes the air out of its way, and what is in it
                            f.Draw(to, f.Volume[c] / h);
                            for (int q = 0; q < f.Fields.Length; q++) f.Feed(to, q, f.Fields[q][c] * f.Volume[c] / f.Volume[to] / h);
                        }

                        foreach (var field in f.Fields) field[c] = 0;
                        air.Mist[c] = 0;
                        f.Lightness[c] = 0;
                        air.Temperature[c] = (float)_ambient;
                    }

            air.Shut = shut;   // (the faces are shut on the air's own core, before its next step)
            air.Patches.Clear();
            Array.Clear(f.Near, 0, f.Length);
            foreach (var s in air.Solids.Values)
                foreach (var p in s.Patches)
                {
                    if (f.Air[p.Cell] == 0) continue;
                    air.Patches.Add(p);
                    f.Near[p.Cell] = (float)Math.Max(1e-4, f.Near[p.Cell] > 0 ? Math.Min(f.Near[p.Cell], p.Gap) : p.Gap);
                }
        }

        /// <summary>[buhar-hava] What a box held goes into another that takes its place.</summary>
        private static void MoveAir(SteamAir from, SteamAir to)
        {
            var (f, t) = (from.Flow, to.Flow);
            for (int n = 0; n < from.Sources.Count; n++)
            {
                int at = to.Sources.IndexOf(from.Sources[n]);
                if (at >= 0) to.Booked[at] += from.Booked[n];
            }

            to.MistKg = from.MistKg;
            (to.Seed, to.Drift) = (from.Seed, from.Drift);
            for (int k = 1; k <= f.Nz; k++)
                for (int j = 1; j <= f.Ny; j++)
                    for (int i = 1; i <= f.Nx; i++)
                    {
                        int c = f.At(i, j, k);
                        if (f.Air[c] == 0) continue;
                        int a = t.CellAt(f.Middle(i, j, k));
                        if (a == 0 || t.Air[a] == 0) continue;   // (what finds no cell is evened out over the rest: the books hold it)
                        double share = f.Volume[c] / (double)t.Volume[a];
                        t.Fields[0][a] += (float)(f.Fields[0][c] * share);
                        t.Fields[t.Fields.Length - 1][a] += (float)(f.Fields[f.Fields.Length - 1][c] * share);
                        for (int n = 0; n < from.Sources.Count; n++)
                        {
                            int at = to.Sources.IndexOf(from.Sources[n]);
                            if (at >= 0) t.Fields[1 + at][a] += (float)(f.Fields[1 + n][c] * share);
                        }
                    }
        }

        /// <summary>
        /// [buhar-hava] A step's vapour off a liquid (kg) goes into the air over its surface: what makes room for itself (the
        /// vapour's own volume, all of it when the liquid boils) comes in as volume, and it all warms the air as the saturated
        /// air it rises as would.
        /// </summary>
        private void FeedAir(SteamAir air, LiquidItem l, double kg, double h)
        {
            var f = air.Flow;
            int at = air.Sources.IndexOf(l);
            var pure = PureOf(air.Species[at]);
            double rich = Math.Max(1e-6, pure.VapourDensity(l.T) - SamePressure(RoomVapour(air.Species[at]), _ambient, l.T));
            double own = _pressure * Math.Max(1e-3, pure.MolarMass) / (8.314462 * (l.T + 273.15));
            double warmth = AirHeat * (l.T - _ambient) / rich;   // with each kilogram
            // the columns the liquid's surface has, each with the first air over it
            var columns = new List<(int I, int J, int K, double Area, double Share)>();
            double all = 0;
            for (int j = 1; j <= f.Ny; j++)
                for (int i = 1; i <= f.Nx; i++)
                {
                    int k = air.Level[i + j * f.StrideY] + 1;
                    if (k == 1 || k > f.Nz || f.Air[f.At(i, j, k)] == 0) continue;
                    if (air.Sources.Count > 1 && !OverLiquid(l, 0.5 * (f.FacesX[i - 1] + f.FacesX[i]), 0.5 * (f.FacesY[j - 1] + f.FacesY[j]))) continue;
                    // (it does not rise evenly: bubbles break here and there, and cells of warm air lift off a still surface)
                    double share = f.Dx[i] * f.Dy[j] * (0.4 + 1.2 * air.Dice());
                    columns.Add((i, j, k, f.Dx[i] * f.Dy[j], share));
                    all += share;
                }

            air.Booked[at] += kg;
            if (columns.Count == 0 || !(all > 0)) return;   // (a surface out of the box: evened out over it, as the books say)
            foreach (var (i, j, k0, area, share) in columns)
            {
                double left = kg * share / all;
                for (int k = k0; k <= f.Nz && left > 0; k++)
                {
                    int c = f.At(i, j, k);
                    if (f.Air[c] == 0) break;
                    double holds = f.Volume[c] * rich, has = 0;
                    for (int n = 0; n < air.Sources.Count; n++) has += f.Fields[1 + n][c] * f.Volume[c];
                    has = Math.Max(has, holds * f.Fields[0][c] / (AirHeat * Math.Max(1, l.T - _ambient)));   // (as warm as that already)
                    // a cell takes what it can hold, the next one up the rest; the vapour that pushes air out of its way always fits
                    double room = Math.Max(0, holds - has) + holds * Math.Min(1, left / (own * f.Volume[c]));
                    double put = k == f.Nz || f.Air[f.At(i, j, k + 1)] == 0 ? left : Math.Min(left, Math.Max(0.1 * holds, room));
                    left -= put;
                    f.Draw(c, put / own / h);
                    f.Feed(c, 0, put * warmth / f.Volume[c] / h);
                    f.Feed(c, 1 + at, put / f.Volume[c] / h);
                }
            }
        }

        private static bool OverLiquid(LiquidItem l, double x, double y)
        {
            double near = l.Body.Spacing * 1.5;
            for (int n = 0; n < l.Body.Count; n++)
            {
                var p = l.Body.Position(n);
                if ((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) < near * near) return true;
            }

            return false;
        }

        /// <summary>[buhar-hava] The heat step begins: what the air did since the last one is read, and the box follows what stands in it.</summary>
        private void ReadSteam(double h)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int n = _steam.Count - 1; n >= 0; n--)
            {
                var air = _steam[n];
                air.Join();
                if (air.Lost)
                {
                    // what it held has gone into the room; the liquid's next vapour starts another
                    for (int s = 0; s < air.Sources.Count; s++)
                    {
                        _vapourTotals.TryGetValue(air.Species[s], out var t);
                        _vapourTotals[air.Species[s]] = (t.Mixed + air.Booked[s], t.Condensed);
                    }

                    Phase(air.Species[0]).MistEvaporated.Add(air.MistKg, PureOf(air.Species[0]).LatentHeatAt(_ambient) * air.MistKg);
                    SteamRestarts++;
                    _steam.RemoveAt(n);
                    continue;
                }

                ReadAir(air, h);
                double rate = air.Sources.Sum(l => _liquids.Contains(l) ? l.VapourRate : 0), mist = air.Sources.Max(MistOf);
                air.Quiet = rate < 5e-8 || mist < 0.5 * ShownMist ? air.Quiet + h : 0;
                bool room = Math.Abs(_ambient - air.Room) > 0.5;   // (its heat is over the room's: another room, another box)
                if (air.Quiet > 3 || room || !SolveSteam)
                {
                    EvenBooks(air);
                    _vapour.AddRange(air.Blocks);
                    _steam.RemoveAt(n);
                    continue;
                }

                // a surface that has gone elsewhere (poured, drained) takes its box along
                if (SurfaceElsewhere(air) && BoxRound(air.Sources) is { } moved)
                {
                    MoveAir(air, moved);
                    (moved.Blocks, moved.Shown) = (air.Blocks, air.Shown);
                    _steam[n] = air = moved;
                }

                bool stood = PlaceParts(air);
                bool wet = PlaceLiquids(air);
                if (stood || wet) ShutCells(air, h);
            }

            _steamBeside += (System.Diagnostics.Stopwatch.GetTimestamp() - began) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>[buhar-hava] The puffs a box is read as add up to its books: what the step has fed and taken since they were made is spread over them.</summary>
        private void EvenBooks(SteamAir air)
        {
            double mist = air.Blocks.Sum(b => b.Mist), wet = mist > 0 ? air.MistKg / mist : 0;
            for (int s = 0; s < air.Sources.Count; s++)
            {
                double total = air.Booked[s], had = 0;
                VapourParcel? biggest = null;
                foreach (var b in air.Blocks)
                    if (ReferenceEquals(b.Source, air.Sources[s]))
                    {
                        had += b.Vapour + b.Mist;
                        if (biggest == null || b.Vapour + b.Mist > biggest.Vapour + biggest.Mist) biggest = b;
                    }

                if (biggest == null)
                {
                    if (total > 0) air.Blocks.Add(new VapourParcel { Source = air.Sources[s], Species = air.Species[s], Position = air.Centre + Vec3.UnitZ * (0.5 * air.Radius), Radius = air.Radius, Vapour = total, Temperature = _ambient });
                    continue;
                }

                double share = had > 0 ? total / had : 0, sum = 0;
                foreach (var b in air.Blocks)
                {
                    if (!ReferenceEquals(b.Source, air.Sources[s])) continue;
                    double all = (b.Vapour + b.Mist) * share;
                    b.Mist = Math.Min(all, b.Mist * wet);
                    b.Vapour = all - b.Mist;
                    sum += b.Vapour + b.Mist;
                }

                biggest.Vapour += total - sum;
            }
        }

        /// <summary>[buhar-hava] All the vapour in the air as puffs: the solved air's blocks and the puffs on their own.</summary>
        private void ShowVapour()
        {
            SolvedVapour = 0;
            _shownVapour.Clear();
            foreach (var air in _steam)
            {
                EvenBooks(air);
                _shownVapour.AddRange(air.Blocks);
            }

            SolvedVapour = _shownVapour.Count;
            _shownVapour.AddRange(_vapour);
        }

        /// <summary>[buhar-hava] How many of <see cref="Vapour"/>, the first ones, are the solved air's blocks; the rest are puffs on their own.</summary>
        public int SolvedVapour { get; private set; }

        private static bool SurfaceElsewhere(SteamAir air)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = x0, y1 = x1, z0 = x0;
            foreach (var l in air.Sources)
            {
                if (!SurfaceOf(l, out var c, out double radius)) continue;
                (x0, x1) = (Math.Min(x0, c.X - radius), Math.Max(x1, c.X + radius));
                (y0, y1) = (Math.Min(y0, c.Y - radius), Math.Max(y1, c.Y + radius));
                z0 = Math.Min(z0, c.Z);
            }

            if (x0 > x1) return false;
            double r = Math.Max(x1 - x0, y1 - y0) / 2;
            var off = new Vec3((x0 + x1) / 2, (y0 + y1) / 2, z0) - air.Centre;
            return Math.Max(Math.Abs(off.X), Math.Abs(off.Y)) > 0.6 * air.Radius || Math.Abs(off.Z) > 1.2 * air.Radius || r > 1.6 * air.Radius || r < 0.5 * air.Radius;
        }

        /// <summary>[buhar-hava] Sets the air off on the next heat step, beside the rest of the physics.</summary>
        private void SendSteam(double h)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var air in _steam)
            {
                MeetAir(air, h);
                // the still room's own eddies, larger than the plume and slower: it sways in them
                double keep = Math.Exp(-h / 2.5), kick = Math.Sqrt((1 - keep * keep) * 2.0 / 3 * air.Flow.RoomEnergy) * Math.Sqrt(12);
                air.Drift = new Vec3(air.Drift.X * keep + kick * (air.Dice() - 0.5), air.Drift.Y * keep + kick * (air.Dice() - 0.5), 0);
                air.Flow.Wind = Scene.WindAt(air.Centre) + air.Drift;
                air.Flow.Gravity = Scene.Gravity;
                double time = Scene.Time;
                var act = new Action(() => RunAir(air, h, time));
                if (SteamBeside) air.Running = Task.Run(act);
                else act();
            }

            _steamBeside += (System.Diagnostics.Stopwatch.GetTimestamp() - began) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>[buhar-bekle] Waits for the air still being solved beside the step: for whoever reads the run's whole state now.</summary>
        internal void WaitSteam()
        {
            foreach (var air in _steam) air.Join();
        }

        /// <summary>[buhar-hava] How often the air had to be started afresh because its numbers were lost: never, if all is well.</summary>
        internal int SteamRestarts { get; private set; }

        /// <summary>[buhar-hava] Off: the air is taken on within the heat step, not beside it (the numbers are the same).</summary>
        internal bool SteamBeside { get; set; } = true;

        /// <summary>[buhar-hava] The air's own work, on its own core: it touches nothing of the world's.</summary>
        private void RunAir(SteamAir air, double h, double time)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            var f = air.Flow;
            int n = air.Sources.Count;
            if (air.Shut is { } shut)
            {
                f.Shut(shut.Count > 0 ? (axis, c) => shut.Contains((axis, c)) : (Func<int, int, bool>?)null);
                air.Shut = null;
            }

            f.Step(h, () => ReactAir(air));
            for (int s = 0; s < f.Fields.Length && !air.Lost; s++) air.Lost = !double.IsFinite(f.Total(f.Fields[s]));
            air.Lost |= !double.IsFinite(f.Error);
            if (air.Lost) return;
            // the cells' numbers are short, the books are not: what rounding left over is spread evenly over what is there
            Array.Clear(air.Gone, 0, n);
            for (int s = 0; s < n; s++)
                for (int side = 0; side < 6; side++) air.Gone[s] += f.Left[1 + s, side];
            LeaveAir(air, h);
            for (int s = 0; s < n; s++)
            {
                air.Gone[s] = Math.Max(0, Math.Min(air.Booked[s], air.Gone[s]));
                air.After[s] = air.Booked[s] - air.Gone[s];
                double sum = f.Total(f.Fields[1 + s]);
                if (sum > 1e-15 && Math.Abs(air.After[s] / sum - 1) > 1e-9) f.Scale(1 + s, (float)(air.After[s] / sum));
            }

            f.Age(n + 1, n, h);
            ReactAir(air);
            f.Fed();
            ShowAir(air, time + h);
            _steamWork += (System.Diagnostics.Stopwatch.GetTimestamp() - began) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>
        /// [buhar-hava] Each cell's temperature and mist from the heat and the water in it (what is more than saturates it is
        /// mist, which gave it its latent heat), and how light that makes its air.
        /// </summary>
        private void ReactAir(SteamAir air)
        {
            var f = air.Flow;
            int n = air.Sources.Count;
            double heat = AirHeat, room = _ambient, tk0 = room + 273.15, dry = 0.028965 / 8.314462;
            bool one = air.Species.Distinct().Count() == 1;
            var rooms = air.Species.Select(RoomVapour).ToArray();
            var molar = air.Species.Select(s => 8.314462 / Math.Max(1e-3, PureOf(s).MolarMass)).ToArray();
            double still = _pressure * dry / tk0;
            // (the room's own moisture is in every cell: counted once for each species)
            for (int s = 0; s < n; s++)
                if (s == 0 || !one) still += rooms[s] * (1 - molar[s] * dry);
            f.EachBusy(c =>
            {
                double e = f.Fields[0][c], t = room + e / heat, mist = 0, rho = 0;
                if (one)
                {
                    double water = rooms[0];
                    for (int s = 0; s < n; s++) water += f.Fields[1 + s][c];
                    var table = air.Tables[0];
                    if (water > table.Density(t, out double slope))
                    {
                        // ρ·c_p·(T − T_room) − L(T)·(water − ρ_sat(T)) = e: Newton, held between where it has been too low and too high
                        double lo = t, hi = 190;
                        for (int it = 0; it < 30; it++)
                        {
                            double over = water - table.Density(t, out slope), latent = table.Latent(t);
                            double off = heat * (t - room) - latent * Math.Max(0, over) - e;
                            if (off > 0) hi = t;
                            else lo = t;
                            double next = t - off / (heat + (over > 0 ? latent * slope : 0));
                            if (!(next > lo && next < hi)) next = 0.5 * (lo + hi);
                            double step = next - t;
                            t = next;
                            if (Math.Abs(step) < 1e-4) break;
                        }

                        mist = Math.Max(0, water - table.Density(t, out _));
                    }

                    double vapour = water - mist;
                    rho = _pressure * dry / (t + 273.15) + vapour * (1 - molar[0] * dry) + mist;
                }
                else
                {
                    // several liquids' vapours: each against its own saturation, at the one temperature
                    double lo = room - 60, hi = 160;
                    for (int it = 0; it < 24; it++)
                    {
                        t = 0.5 * (lo + hi);
                        double off = heat * (t - room) - e;
                        for (int s = 0; s < n; s++) off -= air.Tables[s].Latent(t) * Math.Max(0, rooms[s] + f.Fields[1 + s][c] - air.Tables[s].Density(t, out _));
                        if (off > 0) hi = t;
                        else lo = t;
                    }

                    rho = _pressure * dry / (t + 273.15);
                    for (int s = 0; s < n; s++)
                    {
                        double water = rooms[s] + f.Fields[1 + s][c], m = Math.Max(0, water - air.Tables[s].Density(t, out _));
                        mist += m;
                        rho += (water - m) * (1 - molar[s] * dry) + m;
                    }
                }

                air.Temperature[c] = (float)t;
                air.Mist[c] = (float)mist;
                f.Lightness[c] = (float)((still - rho) / still);
            });
        }

        /// <summary>[buhar-hava] What left through the box's sides in the step, side by side: where, how fast, how much air and what in it.</summary>
        private static void LeaveAir(SteamAir air, double h)
        {
            var f = air.Flow;
            int n = air.Sources.Count;
            air.Out.Clear();
            for (int side = 0; side < 6; side++)
            {
                double gone = 0;
                for (int s = 0; s < n; s++) gone += Math.Max(0, f.Left[1 + s, side]);
                if (!(gone > 1e-12)) continue;
                double through = 0, rich = 0;
                Vec3 at = default, speed = default;
                f.EachAtSide(side, (c, middle, flow) =>
                {
                    double w = 0;
                    for (int s = 0; s < n; s++) w += f.Fields[1 + s][c];
                    if (!(w > 0)) return;
                    through += flow * w;
                    rich += flow * w * w;
                    at += middle * (flow * w);
                    speed += f.VelocityIn(c) * (flow * w);
                });
                if (!(through > 0) || !(rich > 0)) continue;
                var kg = new double[n];
                for (int s = 0; s < n; s++) kg[s] = Math.Max(0, f.Left[1 + s, side]);
                air.Out.Add((at / through, speed / through, gone / (rich / through), f.Left[0, side], kg));
            }
        }

        /// <summary>[buhar-hava] The last step's results, on the world's own time: what left goes on as puffs, the mist is booked.</summary>
        private void ReadAir(SteamAir air, double h)
        {
            double heat = AirHeat;
            if (air.Ready != null)
            {
                (air.Shown, air.Ready) = (air.Ready, null);
                (air.Blocks, air.NextBlocks) = (air.NextBlocks, air.Blocks);
                for (int s = 0; s < air.Booked.Length; s++) air.Booked[s] = air.After[s];
            }

            foreach (var (at, speed, volume, warmth, kg) in air.Out)
                for (int s = 0; s < kg.Length; s++)
                {
                    if (!(kg[s] > 0)) continue;
                    double share = kg[s] / kg.Sum(), v = Math.Max(1e-9, volume * share);
                    string species = air.Species[s];
                    double tell = 0.01 * Math.Max(1e-3, PureOf(species).VapourDensity(_ambient));
                    if (kg[s] / v < tell || _vapour.Count >= MaxVapourParcels)
                    {
                        _vapourTotals.TryGetValue(species, out var t);
                        _vapourTotals[species] = (t.Mixed + air.Gone[s], t.Condensed);
                        air.Gone[s] = 0;
                        continue;
                    }

                    // (the books' kilograms: the last side takes what rounding left)
                    double take = Math.Min(air.Gone[s], kg[s]);
                    air.Gone[s] -= take;
                    _vapour.Add(new VapourParcel
                    {
                        Source = air.Sources[s],
                        Species = species,
                        Position = at + speed * (0.5 * h),
                        Velocity = speed,
                        Radius = Math.Pow(3 * v / (4 * Math.PI), 1.0 / 3),
                        Vapour = take,
                        Temperature = _ambient + warmth * share / (heat * v)
                    });
                }

            air.Out.Clear();
            for (int s = 0; s < air.Gone.Length; s++)
            {
                if (!(air.Gone[s] > 0)) continue;
                _vapourTotals.TryGetValue(air.Species[s], out var t);
                _vapourTotals[air.Species[s]] = (t.Mixed + air.Gone[s], t.Condensed);
                air.Gone[s] = 0;
            }

            BookMist(air);
        }

        /// <summary>[faz-degisim-izleme] The droplets that formed or dried since they were last counted.</summary>
        private void BookMist(SteamAir air)
        {
            double now = air.Flow.Total(air.Mist), change = now - air.MistKg, latent = PureOf(air.Species[0]).LatentHeatAt(_ambient);
            if (change > 0) Phase(air.Species[0]).MistFormed.Add(change, latent * change);
            else Phase(air.Species[0]).MistEvaporated.Add(-change, -latent * change);
            air.MistKg = now;
        }

        /// <summary>
        /// [buhar-hava] The parts and the air beside them over a heat step. The air warms (and cools) a part as the heat passes
        /// at its speed there, h·A·(T_air − T_room) on top of what the part already gives the room; on a surface under its dew
        /// point its vapour condenses by the heat–mass analogy, h/(ρ·c_p·Le^⅔), quickened by its own flow to the surface where
        /// vapour is most of the air (Stefan: ln((P − e_surface)/(P − e_air))), with its latent heat into the part; its droplets
        /// settle on what faces up.
        /// </summary>
        private void MeetAir(SteamAir air, double h)
        {
            var f = air.Flow;
            int n = air.Sources.Count;
            double heat = AirHeat, rhoRoom = heat / 1006, up = Scene.Gravity.Length;
            var lift = up > 0 ? -Scene.Gravity / up : Vec3.UnitZ;
            Array.Clear(f.Drag, 0, f.Length);
            double settled = 0, reach = Math.Max(0.01, air.Radius);
            foreach (var p in air.Patches)
            {
                int c = p.Cell;
                double volume = f.Volume[c], t = air.Temperature[c], speed = f.VelocityIn(c).Length;
                // along a surface as long as the liquid's is wide: a plate's laminar layer (Nu = 0.664·Re^½·Pr^⅓) and, in still air, its own rise
                double along = 0.0154 * Math.Sqrt(speed / (1.55e-5 * reach)), hc = Math.Pow(91 + along * along * along, 1.0 / 3);
                // the same rubbing that passes heat slows the air (Reynolds' analogy)
                f.Drag[c] += (float)(hc * p.Area / (heat * volume) * 0.8);
                _thermalByBody.TryGetValue(p.Body, out var node);
                double ts = node != null ? TempAt(node, p.Body, p.At) : _ambient;
                double passes = 1 - Math.Exp(-hc * p.Area * h / (heat * volume));
                double water = 0;
                for (int s = 0; s < n; s++) water += f.Fields[1 + s][c];
                bool wet = water > 1e-6;
                if (Math.Abs(t - ts) > 0.05 && (wet || Math.Abs(ts - _ambient) > 1 || Math.Abs(t - _ambient) > 0.2))
                {
                    double given = heat * volume * (t - _ambient) * passes;
                    if (node != null && Math.Abs(given) > 1e-9)
                    {
                        DepositHeat(node, p.Body, p.At, given);
                        Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, given, "yoğuşma");
                    }

                    f.Fields[0][c] += (float)(heat * (ts - t) * passes);
                }

                if (!wet) continue;
                _steamed.Add(p.Body);
                for (int s = 0; s < n; s++)
                {
                    double own = f.Fields[1 + s][c];
                    if (!(own > 1e-7)) continue;
                    var pure = PureOf(air.Species[s]);
                    double mist = air.Mist[c] * own / water, room = RoomVapour(air.Species[s]);
                    double gas = 8.314462 * (ts + 273.15) / Math.Max(1e-3, pure.MolarMass);   // a density there to its pressure
                    double e = Math.Min(0.985 * _pressure, SamePressure(room + own - mist, t, ts) * gas), es = pure.VapourDensity(ts) * gas;
                    double er = Math.Min(0.985 * _pressure, SamePressure(room, _ambient, ts) * gas);
                    double kg = 0;
                    if (e > es && e > er)
                    {
                        double alpha = (0.0241 + 7.6e-5 * ts) / heat;
                        double hm = hc / (heat * Math.Pow(alpha / pure.VapourDiffusivity, 2.0 / 3));
                        // (what the room's own moisture does there is the dew's, counted with the part's heat)
                        double from = Math.Max(es, er);
                        kg = hm * p.Area * h * _pressure / gas * Math.Log((_pressure - from) / (_pressure - e));
                        double can = Math.Max(0, Math.Min(own - mist, SamePressure((e - from) / gas, ts, t))) * volume;
                        kg = can > 0 ? can * (1 - Math.Exp(-kg / can)) : 0;
                    }

                    double fall = mist * Math.Min(0.5, 0.003 * Math.Max(0, p.Normal.Dot(lift)) * p.Area * h / volume) * volume;
                    if (!(kg + fall > 1e-13)) continue;
                    double latent = pure.LatentHeatAt(ts);
                    if (kg > 0)
                    {
                        // the room it took is drawn full again by the air round it; its own warmth goes into the part with it
                        double dense = Math.Max(own - mist, Math.Max(1e-3, pure.MolarMass) * _pressure / (8.314462 * (t + 273.15)));
                        double gone = Math.Min(0.9, kg / (dense * volume)), warm = heat * (t - _ambient) * gone;
                        f.Draw(c, -gone * volume / h);
                        f.Fields[0][c] -= (float)warm;
                        if (node != null)
                        {
                            DepositHeat(node, p.Body, p.At, warm * volume);
                            Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, warm * volume, "yoğuşma");
                        }

                        Phase(air.Species[s]).CondensedOnParts.Add(kg, latent * kg);   // [faz-degisim-izleme]
                        if (node != null)
                        {
                            DepositHeat(node, p.Body, p.At, latent * kg);
                            Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, latent * kg, "yoğuşma");
                        }
                    }

                    f.Fields[1 + s][c] = (float)Math.Max(0, own - (kg + fall) / volume);
                    // (a droplet gave its latent heat to the air when it formed, and takes none of it along)
                    f.Fields[0][c] += (float)(air.Tables[s].Latent(t) * fall / volume);
                    air.Mist[c] = (float)Math.Max(0, air.Mist[c] - fall / volume);
                    settled += fall;
                    air.Booked[s] -= kg + fall;
                    Condense(p.Body, p.At, p.Normal, kg + fall, ts, air.Sources[s], air.Species[s]);
                }
            }

            air.MistKg -= settled;
            // puffs from outside (another liquid's, one that drifted back) join the air they are in
            for (int i = _vapour.Count - 1; i >= 0; i--)
            {
                var v = _vapour[i];
                int at = air.Sources.IndexOf(v.Source), c = at < 0 ? 0 : f.CellAt(v.Position);
                if (c == 0 || !(v.Vapour + v.Mist > 0)) continue;
                if (f.Air[c] == 0 && (c = NearestAir(f, c)) == 0) continue;
                Phase(v.Species).MistEvaporated.Add(v.Mist, PureOf(v.Species).LatentHeatAt(v.Temperature) * v.Mist);
                f.Fields[1 + at][c] += (float)((v.Vapour + v.Mist) / f.Volume[c]);
                f.Fields[0][c] += (float)((heat * v.Volume * (v.Temperature - _ambient) - air.Tables[at].Latent(v.Temperature) * v.Mist) / f.Volume[c]);
                air.Booked[at] += v.Vapour + v.Mist;
                _vapour.RemoveAt(i);
            }
        }

        /// <summary>
        /// [buhar-hava] The air nearest to a cell of a part or a liquid: a puff whose middle is in one (pressed against a wall, or
        /// given off as the water splashed) is in the air beside it. 0 when there is none within four cells.
        /// </summary>
        private static int NearestAir(AirFlow f, int c)
        {
            int i0 = c % f.StrideY, j0 = c % f.StrideZ / f.StrideY, k0 = c / f.StrideZ, best = 0;
            double near = double.MaxValue;
            var from = f.Middle(i0, j0, k0);
            for (int k = Math.Max(1, k0 - 4); k <= Math.Min(f.Nz, k0 + 4); k++)
                for (int j = Math.Max(1, j0 - 4); j <= Math.Min(f.Ny, j0 + 4); j++)
                    for (int i = Math.Max(1, i0 - 4); i <= Math.Min(f.Nx, i0 + 4); i++)
                    {
                        int q = f.At(i, j, k);
                        if (f.Air[q] == 0) continue;
                        double d = (f.Middle(i, j, k) - from).LengthSquared;
                        if (d < near) (near, best) = (d, q);
                    }

            return best;
        }

        /// <summary>[buhar-hava] A liquid's vapour (its species') in a headspace's air (kg), from the cells in it.</summary>
        private double SteamIn(Headspace hs, string species)
        {
            double kg = 0;
            foreach (var air in _steam)
            {
                if (air.Shown is not { } v || !string.Equals(v.Species, species, StringComparison.OrdinalIgnoreCase)) continue;
                for (int k = 0, at = 0; k < v.Nz; k++)
                {
                    double z = 0.5 * (v.FacesZ[k] + v.FacesZ[k + 1]), dz = v.FacesZ[k + 1] - v.FacesZ[k];
                    if (z < hs.Bottom || z > hs.Top)
                    {
                        at += v.Nx * v.Ny;
                        continue;
                    }

                    for (int j = 0; j < v.Ny; j++)
                        for (int i = 0; i < v.Nx; i++, at++)
                            if (v.Vapour[at] > 0 && hs.Holds(new Vec3(0.5 * (v.FacesX[i] + v.FacesX[i + 1]), 0.5 * (v.FacesY[j] + v.FacesY[j + 1]), z)))
                                kg += v.Vapour[at] * dz * (v.FacesX[i + 1] - v.FacesX[i]) * (v.FacesY[j + 1] - v.FacesY[j]);
                }
            }

            return kg;
        }

        /// <summary>[buhar-hava] The step's picture of the air, and its puffs for those who read it as puffs: blocks of cells.</summary>
        private void ShowAir(SteamAir air, double time)
        {
            var f = air.Flow;
            int n = air.Sources.Count;
            air.View = (air.View + 1) % air.Views.Length;
            var view = air.Views[air.View] ??= new SteamView(f);
            view.Time = time;
            view.Species = air.Species[0];
            view.Grain = Math.Max(0.01, 1.1 * air.Radius);
            for (int k = 1, at = 0; k <= f.Nz; k++)
                for (int j = 1; j <= f.Ny; j++)
                {
                    int row = f.At(0, j, k);
                    for (int i = 1; i <= f.Nx; i++, at++)
                    {
                        int c = row + i;
                        float water = 0;
                        for (int s = 0; s < n; s++) water += f.Fields[1 + s][c];
                        view.Mist[at] = air.Mist[c];
                        view.Vapour[at] = water - air.Mist[c];
                        view.Temperature[at] = air.Temperature[c];
                        view.Eddy[at] = (float)Math.Sqrt(Math.Max(0, 2.0 / 3 * f.EddyEnergy[c]));
                        view.Shut[at] = (byte)((f.OpenX[c] > 0 ? 0 : 1) | (f.OpenY[c] > 0 ? 0 : 2) | (f.OpenZ[c] > 0 ? 0 : 4) | (f.Air[c] > 0 ? 0 : SteamView.Solid));
                        view.Cut[at] = air.Cut[c];
                        var moves = f.VelocityIn(c);
                        (view.Velocity[3 * at], view.Velocity[3 * at + 1], view.Velocity[3 * at + 2]) = ((float)moves.X, (float)moves.Y, (float)moves.Z);
                    }
                }

            // blocks of 4 × 4 × 4 cells, each as a puff of as much air as the steam in it fills
            air.NextBlocks.Clear();
            const int size = 4;
            for (int s = 0; s < n; s++)
            {
                double small = 1e-4 * air.After[s];
                for (int k0 = 1; k0 <= f.Nz; k0 += size)
                    for (int j0 = 1; j0 <= f.Ny; j0 += size)
                        for (int i0 = 1; i0 <= f.Nx; i0 += size)
                        {
                            double kg = 0, mist = 0, square = 0, warm = 0, age = 0;
                            Vec3 at = default, speed = default;
                            for (int k = k0; k < Math.Min(f.Nz + 1, k0 + size); k++)
                                for (int j = j0; j < Math.Min(f.Ny + 1, j0 + size); j++)
                                    for (int i = i0; i < Math.Min(f.Nx + 1, i0 + size); i++)
                                    {
                                        int c = f.At(i, j, k);
                                        double w = f.Fields[1 + s][c];
                                        if (!(w > 0)) continue;
                                        double v = f.Volume[c], m = w * v, share = n == 1 ? 1 : w / Math.Max(1e-30, Enumerable.Range(0, n).Sum(q => (double)f.Fields[1 + q][c]));
                                        kg += m;
                                        mist += air.Mist[c] * share * v;
                                        square += w * m;
                                        warm += m * air.Temperature[c];
                                        age += f.Fields[n + 1][c] * share * v;
                                        at += f.Middle(i, j, k) * m;
                                        speed += f.VelocityIn(c) * m;
                                    }

                            if (!(kg > small) || !(square > 0)) continue;
                            mist = Math.Min(mist, kg);
                            air.NextBlocks.Add(new VapourParcel
                            {
                                Source = air.Sources[s],
                                Species = air.Species[s],
                                Position = at / kg,
                                Velocity = speed / kg,
                                Radius = Math.Pow(3 * kg * kg / square / (4 * Math.PI), 1.0 / 3),
                                Vapour = kg - mist,
                                Mist = mist,
                                Temperature = warm / kg,
                                Age = age / kg
                            });
                        }
            }

            air.Ready = view;
        }
    }
}
