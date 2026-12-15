using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [air] The real air around the assembly over the whole recording, solved in time: one 3D lattice-Boltzmann run in a
    /// world-fixed box. The parts move through it exactly as they were recorded and push and drag the air with their own
    /// surface velocity; the world's wind (with its gusts) blows in at the faces; the ground is a wall. Nothing else
    /// drives the air: with still air and parts that do not move, there is no flow. Smoke particles carried by the air
    /// show it in 3D.
    /// </summary>
    public static partial class AnalysisRun
    {
        private sealed class AirPart
        {
            public PartGeometry Part = null!;
            public Vec3[] C = null!;
            public Quat[] Q = null!;
            public Aabb Local;
            public double Radius;
            public bool Thin;
            public double Fastest, FastestAt;
            public Vec3 Cn, V, W, LastC;
            public Quat Qn = Quat.Identity, LastQ = Quat.Identity;
            public int X0 = 1, X1, Y0, Y1, Z0, Z1;   // cell box of the last voxelisation (X1 < X0: none)
        }

        /// <summary>
        /// [air-disk] The lattice speed at which the air has run away (Mach 0.6 of the lattice's sound speed 1/√3): the run stops
        /// there. Frames before it whose fastest cell was past <see cref="SuspectLattice"/> (Mach 0.43; the air is meant to stay
        /// near 0.08) had already begun to and are dropped with it.
        /// </summary>
        public const double RunawayLattice = 0.35, SuspectLattice = 0.25;

        /// <summary>Lattice cell updates a render may spend on the air, by accuracy (the cell size grows to fit).</summary>
        public static double AirBudget(AccuracyPreset a) => a switch
        {
            AccuracyPreset.Fast => 4e8,
            AccuracyPreset.Standard => 1.5e9,
            AccuracyPreset.Reference => 2e10,
            _ => 5e9
        };

        public static List<CfdResult> AirFlow(WorldDocument world, PhysicsScene? scene, AnalysisResult r, AnalysisSettings s,
            CancellationToken cancel, Action<double>? progress = null, WorldPhysics? physics = null)
        {
            var frames = new List<CfdResult>();
            var store = r.Channels;
            int ns = store.Count;
            if (scene == null || ns < 2) return frames;
            double t0 = store.Time(0), duration = store.Duration;
            if (duration <= 0) return frames;

            // ---------------------------------------------------------------- the parts and their recorded motion
            var moving = new List<AirPart>();
            var still = new List<AirPart>();
            var fixedSolids = new List<Solid>();
            var fixedParts = new List<(PartGeometry Part, Solid Placed)>();   // [cht] the fixed parts by name, for their heat transfer
            foreach (var o in world.Objects)
            {
                if (WorldPhysics.IsLiquid(o)) continue;
                var p = PartOf(world, scene, o.Id, physics);
                if (p == null) continue;
                if (p.IsStatic)
                {
                    var placed = p.Solid.Transformed(p.Position, p.Orientation);
                    fixedSolids.Add(placed);
                    fixedParts.Add((p, placed));
                    continue;
                }

                var ap = new AirPart { Part = p, C = new Vec3[ns], Q = new Quat[ns], Local = p.Solid.Bounds };
                for (int i = 0; i < ns; i++)
                {
                    if (RecordedPose(store, p.ObjectId, i) is { } pose)
                    {
                        ap.C[i] = BodyCentre(p, pose.Position, pose.Orientation);
                        ap.Q[i] = (pose.Orientation * p.BodyTurn).Normalized();
                    }
                    else
                    {
                        ap.C[i] = p.Position;
                        ap.Q[i] = p.Orientation;
                    }
                }

                var b = ap.Local;
                ap.Radius = Math.Sqrt(Math.Max(b.Max.X * b.Max.X, b.Min.X * b.Min.X) + Math.Max(b.Max.Y * b.Max.Y, b.Min.Y * b.Min.Y) + Math.Max(b.Max.Z * b.Max.Z, b.Min.Z * b.Min.Z));
                moving.Add(ap);
            }

            // [air-disk] A propeller is no spinning wall to this lattice (a 203 mm prop's tips at 90 m/s on 6 cm cells set the
            // step for the whole flight and overflowed the air): it is its disc, its recorded thrust pushing the air through it.
            var disks = new List<(AirPart Part, Vec3 Axis, double Diameter, Channel? Thrust)>();
            for (int k = moving.Count - 1; k >= 0; k--)
            {
                var ap = moving[k];
                if (physics?.PropDisk(ap.Part.ObjectId) is not { } disk) continue;
                disks.Add((ap, disk.AxisInBody, disk.Diameter, store.Find("prop/" + ap.Part.ObjectId + "/thrust")));
                moving.RemoveAt(k);
            }

            var standing = new Dictionary<AirPart, Solid>();
            // Parts that do not move over the recording (a board lying on the floor, a free base that stays put) are fixed
            // solids at their recorded pose: the box is fitted around what really moves.
            for (int k = moving.Count - 1; k >= 0; k--)
            {
                var ap = moving[k];
                double reach = 0;
                for (int i = 1; i < ns; i++)
                {
                    var dq = (ap.Q[i] * ap.Q[0].Conjugate).Normalized();
                    double angle = 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W)));
                    reach = Math.Max(reach, (ap.C[i] - ap.C[0]).Length + angle * ap.Radius);
                }

                if (reach > 5e-4) continue;
                fixedSolids.Add(standing[ap] = ap.Part.Solid.Transformed(ap.C[0], ap.Q[0]));
                still.Add(ap);
                moving.RemoveAt(k);
            }

            // With nothing moving only the wind can stir the air: then the box is fitted around the parts that stand in it.
            var shaped = moving.Count > 0 ? moving : still;
            if (shaped.Count == 0 && disks.Count > 0) shaped = disks.Select(dd => dd.Part).ToList();   // [air-disk] a prop on a stand
            // [hava-sabit] and where everything stands fixed (a mast, a wall, a wing on its mount), round that: the air of such a world was
            // left unsolved, without a word
            if (shaped.Count == 0 && fixedParts.Count > 0)
            {
                foreach (var (part, placed) in fixedParts)
                {
                    var ap = new AirPart { Part = part, C = Enumerable.Repeat(part.Position, ns).ToArray(), Q = Enumerable.Repeat(part.Orientation, ns).ToArray(), Local = part.Solid.Bounds };
                    var b = ap.Local;
                    ap.Radius = Math.Sqrt(Math.Max(b.Max.X * b.Max.X, b.Min.X * b.Min.X) + Math.Max(b.Max.Y * b.Max.Y, b.Min.Y * b.Min.Y) + Math.Max(b.Max.Z * b.Max.Z, b.Min.Z * b.Min.Z));
                    standing[ap] = placed;
                    still.Add(ap);
                }

                fixedParts.Clear();
                shaped = still;
            }

            if (shaped.Count == 0) return frames;

            // Region swept by the parts, the assembly's size and the fastest surface speed.
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            var lo0 = lo;
            var hi0 = hi;
            int stride = Math.Max(1, ns / 400);
            double partSpeed = 0;
            double finest = double.MaxValue;   // the smallest part's middle extent: the cell must resolve it
            string finestName = string.Empty;
            var middle = new Dictionary<AirPart, double>();
            foreach (var ap in shaped)
            {
                var b = ap.Local;
                var ext3 = new[] { b.Max.X - b.Min.X, b.Max.Y - b.Min.Y, b.Max.Z - b.Min.Z };
                Array.Sort(ext3);
                middle[ap] = ext3[1];
                if (ext3[1] < finest)
                {
                    finest = ext3[1];
                    finestName = ap.Part.Name;
                }

                for (int i = 0; i < ns; i++)
                {
                    if (i > 0)
                    {
                        double dt = store.Time(i) - store.Time(i - 1);
                        if (dt > 0)
                        {
                            var (v, w) = Rates(ap, i - 1, i, dt);
                            double sp = v.Length + w.Length * ap.Radius;
                            partSpeed = Math.Max(partSpeed, sp);
                            if (sp > ap.Fastest)
                            {
                                ap.Fastest = sp;
                                ap.FastestAt = store.Time(i) - t0;
                            }
                        }
                    }

                    if (i % stride != 0 && i != ns - 1) continue;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = ap.C[i] + ap.Q[i].Rotate(new Vec3((c & 1) != 0 ? b.Max.X : b.Min.X, (c & 2) != 0 ? b.Max.Y : b.Min.Y, (c & 4) != 0 ? b.Max.Z : b.Min.Z));
                        lo = Vec3.Min(lo, corner);
                        hi = Vec3.Max(hi, corner);
                        if (i == 0)
                        {
                            lo0 = Vec3.Min(lo0, corner);
                            hi0 = Vec3.Max(hi0, corner);
                        }
                    }
                }
            }

            var partsSize = hi0 - lo0;   // without the discs' reach
            double across = Math.Max(partsSize.X, Math.Max(partsSize.Y, partsSize.Z));
            // [air-disk] a disc draws its air from ahead and throws its slipstream behind: room for both, two diameters along its
            // axis each way and one across (a prop at the box's edge drew its air through the open face and overflowed it)
            IEnumerable<Vec3> DiskReach(Vec3 c, Quat q, Vec3 axisBody, double diameter)
            {
                var ax = q.Rotate(axisBody).Normalized();
                var u1 = ax.AnyPerpendicular().Normalized();
                var u2 = ax.Cross(u1);
                yield return c + ax * (2 * diameter);
                yield return c - ax * (2 * diameter);
                yield return c + u1 * diameter;
                yield return c - u1 * diameter;
                yield return c + u2 * diameter;
                yield return c - u2 * diameter;
            }

            foreach (var (ap, axisBody, diameter, _) in disks)
                for (int i = 0; i < ns; i++)
                {
                    if (i % stride != 0 && i != ns - 1) continue;
                    foreach (var pt in DiskReach(ap.C[i], ap.Q[i], axisBody, diameter))
                    {
                        lo = Vec3.Min(lo, pt);
                        hi = Vec3.Max(hi, pt);
                        if (i == 0)
                        {
                            lo0 = Vec3.Min(lo0, pt);
                            hi0 = Vec3.Max(hi0, pt);
                        }
                    }
                }

            var size0 = hi0 - lo0;
            double d = Math.Max(0.02, Math.Max(size0.X, Math.Max(size0.Y, size0.Z)));
            var mid = (lo + hi) * 0.5;
            Vec3 meanWind = Vec3.Zero;
            double windSpeed = 0;
            int windSamples = 0;
            for (int i = 0; i < ns; i += stride)
            {
                var wnd = scene.WindAt(mid, store.Time(i));
                meanWind += wnd;
                windSpeed = Math.Max(windSpeed, wnd.Length);
                windSamples++;
            }

            meanWind /= Math.Max(1, windSamples);
            // [air-disk] the fastest air a disc makes: its far wake, twice the induced speed √(T/(2ρA))
            double airRho = world.Environment.AirDensity ?? 1.2, slip = 0;
            foreach (var (_, _, diameter, thrust) in disks)
                if (thrust != null)
                    for (int i = 0; i < thrust.Count; i++)
                        if (double.IsFinite(thrust[i]))
                            slip = Math.Max(slip, 2 * Math.Sqrt(Math.Abs(thrust[i]) / (2 * airRho * Math.PI * diameter * diameter / 4)));
            double speed = Math.Max(Math.Max(partSpeed, windSpeed), slip + (disks.Count > 0 ? partSpeed : 0));
            if (speed < 0.01)
            {
                r.Note(moving.Count == 0
                    ? "Hava akışı yok: dünyada rüzgâr yok ve kayıt boyunca hiçbir parça hareket etmiyor."
                    : $"Hava akışı yok: dünyada rüzgâr yok ve parçaların en hızlı yüzeyi {partSpeed * 1000:0.#} mm/s ile havayı fark edilir biçimde itmiyor.");
                return frames;
            }

            // ---------------------------------------------------------------- [air-follow] a box that goes with what flies
            // An assembly that travels far over the recording and stays together (a plane taking off, a car driving away) is
            // followed: the box is fitted around it, not around its whole path, and moves with its middle by whole cells, the
            // air staying where it is in the world. A plane's 7 s flight swept a 42 m box of 19 cm cells, a cell to its chord.
            var centroid = new Vec3[ns];
            for (int i = 0; i < ns; i++)
            {
                var c = Vec3.Zero;
                foreach (var ap in shaped) c += ap.C[i];
                centroid[i] = c / shaped.Count;
            }

            var relLo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var relHi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            var pathLo = relLo;
            var pathHi = relHi;
            for (int i = 0; i < ns; i++)
            {
                if (i % stride != 0 && i != ns - 1) continue;
                pathLo = Vec3.Min(pathLo, centroid[i]);
                pathHi = Vec3.Max(pathHi, centroid[i]);
                foreach (var ap in shaped)
                {
                    var b = ap.Local;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = ap.C[i] + ap.Q[i].Rotate(new Vec3((c & 1) != 0 ? b.Max.X : b.Min.X, (c & 2) != 0 ? b.Max.Y : b.Min.Y, (c & 4) != 0 ? b.Max.Z : b.Min.Z));
                        relLo = Vec3.Min(relLo, corner - centroid[i]);
                        relHi = Vec3.Max(relHi, corner - centroid[i]);
                    }
                }

                foreach (var (ap, axisBody, diameter, _) in disks)
                    foreach (var pt in DiskReach(ap.C[i], ap.Q[i], axisBody, diameter))
                    {
                        relLo = Vec3.Min(relLo, pt - centroid[i]);
                        relHi = Vec3.Max(relHi, pt - centroid[i]);
                    }
            }

            var pathExt = pathHi - pathLo;
            var relExt = relHi - relLo;
            double travel = Math.Max(pathExt.X, Math.Max(pathExt.Y, pathExt.Z));
            bool follow = s.AeroFollow && moving.Count > 0 && travel > 3 * d && Math.Max(relExt.X, Math.Max(relExt.Y, relExt.Z)) < 2.5 * d;

            // ---------------------------------------------------------------- the box and the lattice
            // [hava-kutusu] Two of the parts' lengths of air on every side and four more behind them: the air has to go round them. With half a
            // length, its edge held at the wind's speed, a cube in a 5 m/s wind took 76 mN for its 39, a ball and a plate twice
            // theirs as well; with two it takes 38, with three the same.
            double margin = Math.Max(Math.Max(0.5 * d, 2 * across), 0.03);
            var through = (centroid[ns - 1] - centroid[0]) - meanWind * duration;   // [air-follow] how it moved through the air
            if (follow)
            {
                lo = relLo;   // about its middle
                hi = relHi;
            }

            lo -= new Vec3(margin, margin, margin);
            hi += new Vec3(margin, margin, margin);
            // Room for the wake: downstream of the assembly in the wind, behind it where it flies.
            var wake = follow ? (through.Length > 1e-6 ? -through.Normalized() : Vec3.Zero) : meanWind.Length > 0.05 ? meanWind.Normalized() : Vec3.Zero;
            if (wake.LengthSquared > 0)
            {
                var dn = wake * Math.Max(1.5 * d, 4 * across);
                lo = Vec3.Min(lo, lo + dn);
                hi = Vec3.Max(hi, hi + dn);
            }

            int res = Math.Max(10, Math.Min(40, s.AeroResolution));
            // A quarter of the smallest moving part's width (an 18 mm servo arm: 4.5 mm), unless the budget says coarser.
            double dx = Math.Max(1e-3, Math.Min(d / res, finest / 4));
            double dxWanted = dx;
            const double u = 0.08;   // lattice speed of the fastest air: Mach 0.14
            var ext = hi - lo;
            double volume = ext.X * ext.Y * ext.Z;
            double work = volume * duration * speed / (u * Math.Pow(dx, 4));
            double budget = AirBudget(s.AirAccuracy ?? s.Accuracy);
            if (work > budget) dx *= Math.Pow(work / budget, 0.25);
            if (volume / (dx * dx * dx) > 3e6) dx = Math.Pow(volume / 3e6, 1.0 / 3);
            bool floor = !follow && lo.Z < 0;
            if (floor) lo = new Vec3(lo.X, lo.Y, -2 * dx);
            bool ground = floor || (follow && scene.GroundEnabled);   // [air-follow] the box may reach under the ground anywhere on the path
            ext = hi - lo;
            int nx = Math.Max(8, (int)Math.Ceiling(ext.X / dx)), ny = Math.Max(8, (int)Math.Ceiling(ext.Y / dx)), nz = Math.Max(8, (int)Math.Ceiling(ext.Z / dx));
            int n = nx * ny * nz;
            var origin = follow ? centroid[0] + lo : lo;
            double dtL = u * dx / speed;
            int steps = (int)Math.Ceiling(duration / dtL);
            double nuLat = AirViscosity * dtL / (dx * dx);
            double tau = 3 * nuLat + 0.5;
            double re = speed * d / AirViscosity;
            double rho = world.Environment.AirDensity ?? 1.2;
            int sponge = Math.Max(3, (int)Math.Round(0.4 * margin / dx));

            var lbm = new Lbm3D(nx, ny, nz, tau, 0)
            {
                WorldBox = true,
                FarField = LbmFarField.Open,
                Smagorinsky = s.AeroSmagorinsky,
                Sponge = sponge
            };
            // [per-gpu] on the GPU when there is one (Settings → Hesap, the API's device), freed when this returns
            using var onGpu = lbm.OnGpu(s.Device, out string gpuProblem);
            r.ComputeDevice = lbm.Device;
            if (gpuProblem.Length > 0) r.Note($"Hava akışı CPU'da hesaplandı ({gpuProblem}).");
            var wv = new float[3 * n];
            var dist = new float[n];
            var mask = new bool[n];
            var owner = new int[n];
            lbm.WallVelocity = wv;
            lbm.WallDistance = dist;
            lbm.ForceMask = mask;
            double toLat = dtL / dx;   // m/s → lattice
            var amb0 = scene.WindAt(mid, t0) * toLat;
            if (amb0.Length > 0)
                for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    lbm.SetCell(x, y, z, amb0.X, amb0.Y, amb0.Z);

            Vec3 Centre(int i) => origin + new Vec3((i % nx + 0.5) * dx, (i / nx % ny + 0.5) * dx, (i / (nx * ny) + 0.5) * dx);

            // Fixed parts and the ground, once.
            var staticDist = new float[n];
            var staticSolid = new bool[n];
            var near = new List<(Solid Solid, bool Thin)>();
            var thinSolids = new HashSet<Solid>();
            bool ThinPart(PartGeometry p) => 2 * Math.Min(p.Size.X, Math.Min(p.Size.Y, p.Size.Z)) < 2 * dx;
            foreach (var ap in still)
                if (ThinPart(ap.Part) && standing.TryGetValue(ap, out var its)) thinSolids.Add(its);
            foreach (var (part, placed) in fixedParts)
                if (ThinPart(part)) thinSolids.Add(placed);
            var reachLo = follow ? pathLo + lo : lo;
            var reachHi = follow ? pathHi + hi : hi;
            foreach (var so in fixedSolids)
            {
                var b = so.Bounds;
                if (b.Max.X < reachLo.X - 2 * dx || b.Min.X > reachHi.X + 2 * dx || b.Max.Y < reachLo.Y - 2 * dx || b.Min.Y > reachHi.Y + 2 * dx || b.Max.Z < reachLo.Z - 2 * dx || b.Min.Z > reachHi.Z + 2 * dx) continue;
                near.Add((so, thinSolids.Contains(so)));
            }

            void Statics() => Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int i = (z * ny + y) * nx + x;
                    var w = Centre(i);
                    double best = ground ? w.Z / dx : 1e9;
                    foreach (var (so, thin) in near)
                    {
                        var b = so.Bounds;
                        double ox = Math.Max(0, Math.Max(b.Min.X - w.X, w.X - b.Max.X));
                        double oy = Math.Max(0, Math.Max(b.Min.Y - w.Y, w.Y - b.Max.Y));
                        double oz = Math.Max(0, Math.Max(b.Min.Z - w.Z, w.Z - b.Max.Z));
                        double boxDist = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                        double dk = (boxDist > 2 * dx ? boxDist : so.Distance(w)) / dx;
                        if (thin && dk > 0 && dk < 0.5) dk = -1e-3;   // [hava-sabit] as a moving one: a sheet between two cells' middles would let the wind through
                        if (dk < best) best = dk;
                    }

                    staticDist[i] = (float)best;
                    staticSolid[i] = best < 0;
                }
            });
            Statics();
            var next = (bool[])staticSolid.Clone();
            Array.Copy(staticDist, dist, n);
            Array.Copy(staticSolid, lbm.Solid, n);
            for (int i = 0; i < n; i++) owner[i] = -1;
            foreach (var ap in moving) ap.Thin = 2 * Math.Min(ap.Part.Size.X, Math.Min(ap.Part.Size.Y, ap.Part.Size.Z)) < 2 * dx;
            // [hava-sabit] with nothing moving the air's force is the one on the parts that stand in the wind (it was said to be nothing)
            if (moving.Count == 0)
                foreach (var ap in still)
                {
                    (ap.Cn, ap.Qn) = (ap.C[0], ap.Q[0]);
                    var placed = ap.Part.Solid.Transformed(ap.Cn, ap.Qn);
                    Box(ap, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
                    ForBox(x0, x1, y0, y1, z0, z1, i =>
                    {
                        if (lbm.Solid[i] && placed.Distance(Centre(i)) < 0.5 * dx) mask[i] = true;
                    });
                }


            // ---------------------------------------------------------------- motion of the parts through the lattice
            int sample = 0;
            double poseFraction = 0;
            void Pose(double t)
            {
                while (sample < ns - 2 && store.Time(sample + 1) - t0 <= t) sample++;
                double ta = store.Time(sample) - t0, tb = store.Time(sample + 1) - t0, span = tb - ta;
                double f = span > 0 ? Math.Max(0, Math.Min(1, (t - ta) / span)) : 0;
                poseFraction = f;
                foreach (var ap in moving.Concat(disks.Select(dd => dd.Part)))
                {
                    ap.Cn = ap.C[sample] + (ap.C[sample + 1] - ap.C[sample]) * f;
                    var qa = ap.Q[sample];
                    var qb = ap.Q[sample + 1];
                    if (qa.W * qb.W + qa.X * qb.X + qa.Y * qb.Y + qa.Z * qb.Z < 0) qb = new Quat(-qb.W, -qb.X, -qb.Y, -qb.Z);
                    ap.Qn = new Quat(qa.W + (qb.W - qa.W) * f, qa.X + (qb.X - qa.X) * f, qa.Y + (qb.Y - qa.Y) * f, qa.Z + (qb.Z - qa.Z) * f).Normalized();
                    (ap.V, ap.W) = span > 0 ? Rates(ap, sample, sample + 1, span) : (Vec3.Zero, Vec3.Zero);
                }
            }

            void Box(AirPart ap, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1)
            {
                var b = ap.Local;
                var blo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var bhi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                for (int c = 0; c < 8; c++)
                {
                    var corner = ap.Cn + ap.Qn.Rotate(new Vec3((c & 1) != 0 ? b.Max.X : b.Min.X, (c & 2) != 0 ? b.Max.Y : b.Min.Y, (c & 4) != 0 ? b.Max.Z : b.Min.Z));
                    blo = Vec3.Min(blo, corner);
                    bhi = Vec3.Max(bhi, corner);
                }

                x0 = Math.Max(0, (int)Math.Floor((blo.X - origin.X) / dx) - 2);
                y0 = Math.Max(0, (int)Math.Floor((blo.Y - origin.Y) / dx) - 2);
                z0 = Math.Max(0, (int)Math.Floor((blo.Z - origin.Z) / dx) - 2);
                x1 = Math.Min(nx - 1, (int)Math.Ceiling((bhi.X - origin.X) / dx) + 2);
                y1 = Math.Min(ny - 1, (int)Math.Ceiling((bhi.Y - origin.Y) / dx) + 2);
                z1 = Math.Min(nz - 1, (int)Math.Ceiling((bhi.Z - origin.Z) / dx) + 2);
            }

            void ForBox(int x0, int x1, int y0, int y1, int z0, int z1, Action<int> body)
            {
                if (x1 < x0 || y1 < y0 || z1 < z0) return;
                Parallel.For(z0, z1 + 1, z =>
                {
                    for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        body((z * ny + y) * nx + x);
                });
            }

            void ForBoxInOrder(int x0, int x1, int y0, int y1, int z0, int z1, Action<int> body)
            {
                for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    body((z * ny + y) * nx + x);
            }

            int revoxels = 0, uncovered = 0, shifts = 0;
            Vec3 Middle()
            {
                var c = Vec3.Zero;
                foreach (var ap in moving) c += ap.Cn;
                return c / Math.Max(1, moving.Count);
            }

            void Voxelize()
            {
                revoxels++;
                // Back to the fixed geometry where the parts were …
                foreach (var ap in moving)
                    ForBox(ap.X0, ap.X1, ap.Y0, ap.Y1, ap.Z0, ap.Z1, i =>
                    {
                        next[i] = staticSolid[i];
                        dist[i] = staticDist[i];
                        owner[i] = -1;
                        mask[i] = false;
                        if (staticSolid[i]) wv[3 * i] = wv[3 * i + 1] = wv[3 * i + 2] = 0;   // the ground and fixed parts stand still
                    });
                var old = new (int, int, int, int, int, int)[moving.Count];
                for (int k = 0; k < moving.Count; k++)
                {
                    var ap = moving[k];
                    old[k] = (ap.X0, ap.X1, ap.Y0, ap.Y1, ap.Z0, ap.Z1);
                    Box(ap, out ap.X0, out ap.X1, out ap.Y0, out ap.Y1, out ap.Z0, out ap.Z1);
                    ap.LastC = ap.Cn;
                    ap.LastQ = ap.Qn;
                }

                // … then every part where it is now.
                for (int k = 0; k < moving.Count; k++)
                {
                    var ap = moving[k];
                    var solid = ap.Part.Solid.Transformed(ap.Cn, ap.Qn);
                    bool thin = ap.Thin;
                    int kk = k;
                    ForBox(ap.X0, ap.X1, ap.Y0, ap.Y1, ap.Z0, ap.Z1, i =>
                    {
                        double dk = solid.Distance(Centre(i)) / dx;
                        if (dk < dist[i]) dist[i] = (float)dk;
                        if (dk < 0 || (thin && dk < 0.5))
                        {
                            next[i] = true;
                            owner[i] = kk;
                            mask[i] = true;
                        }
                    });
                }

                // Cells a part has left become air with the wall's velocity; cells it entered become solid.
                for (int k = 0; k < moving.Count; k++)
                {
                    var (ox0, ox1, oy0, oy1, oz0, oz1) = old[k];
                    var ap = moving[k];
                    // In order, not in parallel: a cell that becomes air takes its neighbours' density (deterministic).
                    ForBoxInOrder(ox0, ox1, oy0, oy1, oz0, oz1, Settle);
                    ForBoxInOrder(ap.X0, ap.X1, ap.Y0, ap.Y1, ap.Z0, ap.Z1, Settle);
                }
            }

            void Settle(int i)
            {
                bool now = next[i];
                if (lbm.Solid[i] == now) return;
                if (!now)
                {
                    lbm.Uncover(i, wv[3 * i], wv[3 * i + 1], wv[3 * i + 2]);
                    uncovered++;
                }

                lbm.Solid[i] = now;
            }

            void WallVelocities()
            {
                for (int k = 0; k < moving.Count; k++)
                {
                    var ap = moving[k];
                    int kk = k;
                    ForBox(ap.X0, ap.X1, ap.Y0, ap.Y1, ap.Z0, ap.Z1, i =>
                    {
                        if (owner[i] != kk) return;
                        var v = (ap.V + ap.W.Cross(Centre(i) - ap.Cn)) * toLat;
                        wv[3 * i] = (float)v.X;
                        wv[3 * i + 1] = (float)v.Y;
                        wv[3 * i + 2] = (float)v.Z;
                    });
                }
            }

            // ---------------------------------------------------------------- smoke
            var rng = new Random(s.Seed ^ 0x5A17);
            int inner0 = sponge;
            double spanX = nx - 1 - 2 * inner0, spanY = ny - 1 - 2 * inner0, spanZ = nz - 1 - 2 * inner0;
            bool hasInterior = spanX > 2 && spanY > 2 && spanZ > 2;
            int nt = hasInterior ? Math.Min(8000, Math.Max(500, n / 8)) : 0;
            var tx = new double[nt];
            var ty = new double[nt];
            var tz = new double[nt];

            void SpawnInside(int k)
            {
                for (int tries = 0; tries < 20; tries++)
                {
                    tx[k] = inner0 + rng.NextDouble() * spanX;
                    ty[k] = inner0 + rng.NextDouble() * spanY;
                    tz[k] = inner0 + rng.NextDouble() * spanZ;
                    if (!lbm.Solid[lbm.Index((int)Math.Round(tx[k]), (int)Math.Round(ty[k]), (int)Math.Round(tz[k]))]) return;
                }
            }

            void SpawnUpwind(int k, Vec3 amb)
            {
                // On a face the ambient air blows in through, chosen in proportion to the air it lets in.
                double fx = Math.Abs(amb.X) * spanY * spanZ, fy = Math.Abs(amb.Y) * spanX * spanZ, fz = Math.Abs(amb.Z) * spanX * spanY;
                double pick = rng.NextDouble() * (fx + fy + fz);
                SpawnInside(k);
                if (pick < fx) tx[k] = amb.X > 0 ? inner0 + 0.5 : nx - 1 - inner0 - 0.5;
                else if (pick < fx + fy) ty[k] = amb.Y > 0 ? inner0 + 0.5 : ny - 1 - inner0 - 0.5;
                else tz[k] = amb.Z > 0 ? inner0 + 0.5 : nz - 1 - inner0 - 0.5;
            }

            Vec3 AirAtCell(double x, double y, double z)
            {
                int i0 = Math.Max(0, Math.Min(nx - 2, (int)x)), j0 = Math.Max(0, Math.Min(ny - 2, (int)y)), k0 = Math.Max(0, Math.Min(nz - 2, (int)z));
                double fx = x - i0, fy = y - j0, fz = z - k0;
                double vx = 0, vy = 0, vz = 0;
                for (int c = 0; c < 8; c++)
                {
                    int ii = i0 + (c & 1), jj = j0 + ((c >> 1) & 1), kk = k0 + ((c >> 2) & 1);
                    double w = ((c & 1) != 0 ? fx : 1 - fx) * (((c >> 1) & 1) != 0 ? fy : 1 - fy) * (((c >> 2) & 1) != 0 ? fz : 1 - fz);
                    int m = (kk * ny + jj) * nx + ii;
                    if (lbm.Solid[m])
                    {
                        // Inside a part the smoke goes with the part's surface.
                        vx += w * wv[3 * m];
                        vy += w * wv[3 * m + 1];
                        vz += w * wv[3 * m + 2];
                    }
                    else
                    {
                        vx += w * lbm.Ux[m];
                        vy += w * lbm.Uy[m];
                        vz += w * lbm.Uz[m];
                    }
                }

                return new Vec3(vx, vy, vz);
            }

            for (int k = 0; k < nt; k++) SpawnInside(k);

            // ---------------------------------------------------------------- run
            double frameDt = Math.Max(1.0 / 30, duration / 300);
            double nextFrame = 0;
            double forceScale = rho * Math.Pow(dx, 4) / (dtL * dtL);   // lattice force → N
            Vec3 forceAcc = Vec3.Zero;
            int forceCount = 0;
            // [air-follow] when the assembly's middle has gone a cell from the box's, the box goes after it by whole cells: the
            // air shifts in the lattice, the fixed parts and the ground are laid out where the box is now, the parts again,
            // and every cell that changed between air and solid settles (one step of the run)
            bool Follow(double t)
            {
                var want = Middle() + lo;
                int sx = (int)Math.Round((want.X - origin.X) / dx), sy = (int)Math.Round((want.Y - origin.Y) / dx), sz = (int)Math.Round((want.Z - origin.Z) / dx);
                if (sx == 0 && sy == 0 && sz == 0) return false;
                var amb = scene.WindAt(Middle(), t0 + t) * toLat;
                lbm.AmbientX = amb.X;
                lbm.AmbientY = amb.Y;
                lbm.AmbientZ = amb.Z;
                lbm.Shift(sx, sy, sz);
                origin += new Vec3(sx, sy, sz) * dx;
                shifts++;
                for (int k = 0; k < nt; k++)
                {
                    tx[k] -= sx;
                    ty[k] -= sy;
                    tz[k] -= sz;
                }

                Statics();
                Array.Copy(staticSolid, next, n);
                Array.Copy(staticDist, dist, n);
                Array.Clear(mask, 0, n);
                Array.Clear(wv, 0, wv.Length);
                // the cells the parts filled, moved with the air, keep the parts' own speed: one they have left becomes air
                // moving as its wall did (still air there gave the falling block a kick at every shift, its drag 2.3 times)
                foreach (var ap in moving)
                {
                    Box(ap, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
                    var part = ap;
                    ForBox(Math.Max(0, x0 - 3), Math.Min(nx - 1, x1 + 3), Math.Max(0, y0 - 3), Math.Min(ny - 1, y1 + 3), Math.Max(0, z0 - 3), Math.Min(nz - 1, z1 + 3), i =>
                    {
                        if (!lbm.Solid[i] || staticSolid[i]) return;
                        var v = (part.V + part.W.Cross(Centre(i) - part.Cn)) * toLat;
                        wv[3 * i] = (float)v.X;
                        wv[3 * i + 1] = (float)v.Y;
                        wv[3 * i + 2] = (float)v.Z;
                    });
                }

                for (int i = 0; i < n; i++) owner[i] = -1;
                foreach (var ap in moving)
                {
                    ap.X0 = 1;
                    ap.X1 = 0;
                }

                Voxelize();
                for (int i = 0; i < n; i++) Settle(i);
                WallVelocities();
                PushDisks();
                lbm.Step();
                forceAcc += new Vec3(lbm.BodyFx, lbm.BodyFy, lbm.BodyFz);
                forceCount++;
                return true;
            }

            double slow = 0.03 * speed;
            var notes = new List<string>
            {
                follow
                    ? $"Gerçek hava, zamanla: uçanla giden {nx}×{ny}×{nz} kutu ({nx * dx:0.##} × {ny * dx:0.##} × {nz * dx:0.##} m; topluluk kayıtta {travel:0.#} m yol alıyor), hücre {dx * 1000:0.#} mm, adım {dtL * 1e6:0.#} µs ({steps} adım). Kutu topluluğun ortasıyla hücre hücre kayar; hava dünyada yerinde kalır, kutunun önünden dokunulmamış hava girer, iz arkasından çıkar{(ground ? ", zemin duvardır" : string.Empty)}."
                    : $"Gerçek hava, zamanla: dünyaya sabit {nx}×{ny}×{nz} kutu, hücre {dx * 1000:0.#} mm, adım {dtL * 1e6:0.#} µs ({steps} adım). Parçalar kayıttaki gibi hareket eder ve havayı kendi yüzey hızlarıyla iter; rüzgâr kutunun yüzlerinden girer{(floor ? ", zemin duvardır" : string.Empty)}.",
                $"En hızlı hava {speed:0.##} m/s (parçalar {partSpeed:0.##} m/s, rüzgâr {windSpeed:0.##} m/s), Re ≈ {re:0}; düzenlenmiş çarpışma + Smagorinsky LES, eğri ve hareketli duvar.",
                "Havayı en hızlı iten parçalar: " + string.Join(", ", moving.OrderByDescending(a => a.Fastest).Take(3).Select(a => $"{a.Part.Name} {a.Fastest:0.##} m/s (t = {a.FastestAt:0.###} s)")) + "."
            };

            // [air] d3-2: how well the lattice resolves the parts and their boundary layer, as the wind tunnel says it
            notes.Add($"Izgara: hücre {dx * 1000:0.#} mm; en küçük parça ({finestName}, {finest * 1000:0.#} mm) {finest / dx:0.#} hücre, topluluk boyda {d / dx:0} hücre.");
            if (finest / dx < 4)
            {
                notes.Add($"En küçük parça dört hücreden az ({finest / dx:0.#}): çevresindeki girdaplar ve iz çözülmüyor, ona etkiyen hava kuvveti yaklaşıktır.");
                if (dx > 1.001 * dxWanted) notes.Add("Hücre, kaydın süresine ve doğruluğa göre büyütüldü: daha ince ızgara için doğruluğu artırın ya da kaydı kısaltın.");
            }

            // the boundary layer of the part that pushes the air hardest (or of the assembly in the wind), along its middle extent
            var lead = moving.OrderByDescending(a => a.Fastest).FirstOrDefault();
            bool byWind = lead == null || windSpeed > lead.Fastest;
            double blSpeed = byWind ? windSpeed : lead!.Fastest, blLength = byWind ? d : middle[lead!];
            string blName = byWind ? "rüzgârda topluluk" : lead!.Part.Name;
            double reL = Math.Max(1, blSpeed * blLength / AirViscosity);
            bool turbulentBl = reL > 5e5;
            double delta = turbulentBl ? 0.37 * blLength * Math.Pow(reL, -0.2) : 5 * blLength / Math.Sqrt(reL);
            double cf = turbulentBl ? 0.0576 * Math.Pow(reL, -0.2) : 0.664 / Math.Sqrt(reL);
            double yPlus = 0.5 * dx * blSpeed * Math.Sqrt(cf / 2) / AirViscosity;
            notes.Add(delta < 2 * dx
                ? $"Sınır tabaka ({blName}, {blSpeed:0.##} m/s, {blLength * 1000:0.#} mm boyunca) ≈ {delta * 1000:0.##} mm, hücre {dx * 1000:0.#} mm (y+ ≈ {yPlus:0}): sınır tabaka çözülmüyor; yüzey sürtünmesi eksik, basınç kuvvetleri geçerlidir."
                : $"Sınır tabaka ({blName}, {blSpeed:0.##} m/s, {blLength * 1000:0.#} mm boyunca) ≈ {delta * 1000:0.##} mm, en az iki hücre (y+ ≈ {yPlus:0}).");
            bool unstable = false;
            double unstableAt = double.NaN;
            int dropped = 0;
            var frameFastest = new List<double>();
            var diskWeights = new List<(int Cell, double W)>();
            void PushDisks()
            {
                if (disks.Count == 0) return;
                foreach (var (ap, axisBody, diameter, thrust) in disks)
                {
                    if (thrust == null || sample >= thrust.Count) continue;
                    double ta = thrust[sample], tb = sample + 1 < thrust.Count ? thrust[sample + 1] : ta;
                    double force = ta + (tb - ta) * poseFraction;
                    if (!double.IsFinite(force) || force == 0) continue;
                    var axis = ap.Qn.Rotate(axisBody).Normalized();
                    double r = diameter / 2;
                    // the disc's cells: within its radius, a cell thick along its axis (weighted so it never falls between planes)
                    diskWeights.Clear();
                    double total = 0;
                    int reach = (int)Math.Ceiling(r / dx) + 1;
                    int cx = (int)Math.Floor((ap.Cn.X - origin.X) / dx), cy = (int)Math.Floor((ap.Cn.Y - origin.Y) / dx), cz = (int)Math.Floor((ap.Cn.Z - origin.Z) / dx);
                    for (int z = Math.Max(0, cz - reach); z <= Math.Min(nz - 1, cz + reach); z++)
                    for (int y = Math.Max(0, cy - reach); y <= Math.Min(ny - 1, cy + reach); y++)
                    for (int x = Math.Max(0, cx - reach); x <= Math.Min(nx - 1, cx + reach); x++)
                    {
                        int i = (z * ny + y) * nx + x;
                        if (lbm.Solid[i]) continue;
                        var d3 = Centre(i) - ap.Cn;
                        double along = d3.Dot(axis), radial = (d3 - axis * along).Length;
                        if (radial > r || Math.Abs(along) >= dx) continue;
                        double w = 1 - Math.Abs(along) / dx;
                        diskWeights.Add((i, w));
                        total += w;
                    }

                    if (!(total > 0)) continue;
                    // its thrust along its axis pushes the air back the other way: Δu = F·dt²/(ρ·dx⁴) per cell in lattice units
                    double perWeight = force * dtL * dtL / (rho * Math.Pow(dx, 4) * total);
                    foreach (var (i, w) in diskWeights) lbm.AddMomentum(i, -axis.X * perWeight * w, -axis.Y * perWeight * w, -axis.Z * perWeight * w);
                }
            }

            Pose(0);
            Voxelize();
            WallVelocities();
            for (int step = 0; step <= steps; step++)
            {
                if (cancel.IsCancellationRequested) break;
                double t = step * dtL;
                if (t >= nextFrame - 1e-12)
                {
                    var f = forceCount > 0 ? forceAcc / forceCount * forceScale : Vec3.Zero;
                    // [air-disk] the air runs away before it overflows: its fastest cell nears the lattice's speed of sound
                    // (the overflowed frames were drawn as flow, red streamlines every way)
                    double fastestCell = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (lbm.Solid[i]) continue;
                        double u2 = lbm.Ux[i] * lbm.Ux[i] + lbm.Uy[i] * lbm.Uy[i] + lbm.Uz[i] * lbm.Uz[i];
                        if (!(u2 <= fastestCell)) fastestCell = double.IsFinite(u2) ? u2 : double.PositiveInfinity;
                    }

                    fastestCell = Math.Sqrt(fastestCell);
                    if (double.IsNaN(f.X) || double.IsInfinity(f.X) || !(fastestCell < RunawayLattice))
                    {
                        unstable = true;
                        unstableAt = t;
                        // the frames before it that had already run away go with it
                        while (frames.Count > 0 && frameFastest.Count > 0 && frameFastest[^1] > SuspectLattice)
                        {
                            frames.RemoveAt(frames.Count - 1);
                            frameFastest.RemoveAt(frameFastest.Count - 1);
                            dropped++;
                        }

                        break;
                    }

                    frameFastest.Add(fastestCell);

                    forceAcc = Vec3.Zero;
                    forceCount = 0;
                    var smoke = new List<float>(nt);
                    for (int k = 0; k < nt; k++)
                    {
                        var v = AirAtCell(tx[k], ty[k], tz[k]) / toLat;
                        if (v.Length < slow) continue;
                        if (lbm.Solid[lbm.Index((int)Math.Round(tx[k]), (int)Math.Round(ty[k]), (int)Math.Round(tz[k]))]) continue;
                        smoke.Add((float)(origin.X + (tx[k] + 0.5) * dx));
                        smoke.Add((float)(origin.Y + (ty[k] + 0.5) * dx));
                        smoke.Add((float)(origin.Z + (tz[k] + 0.5) * dx));
                        smoke.Add((float)v.X);
                        smoke.Add((float)v.Y);
                        smoke.Add((float)v.Z);
                    }

                    var frame = new CfdResult
                    {
                        Name = "Hava (gerçek, zamanla)",
                        Is3D = true,
                        Time = t,
                        Nx = nx,
                        Ny = ny,
                        Nz = nz,
                        Dx = dx,
                        Speed = speed,
                        ReferenceLength = d,
                        ReynoldsPhysical = re,
                        ReynoldsLattice = re,
                        Tau = tau,
                        LatticeSpeed = u,
                        AirDensity = rho,
                        TimeStep = dtL,
                        WallYPlus = yPlus,
                        Origin = origin,
                        Force = f,
                        Converged = true,
                        Tracers = smoke.ToArray()
                    };
                    if (frames.Count == 0) frame.Notes.AddRange(notes);
                    // [render] the whole field (coarsened) for streamlines and sections: the lattice's velocity over its scale,
                    // and its density's excess as pressure, (ρ − 1)·c_s² in lattice units
                    frame.KeepField((x, y, z) =>
                    {
                        int i = lbm.Index(x, y, z);
                        return (new Vec3(lbm.Ux[i], lbm.Uy[i], lbm.Uz[i]) / toLat, (lbm.Rho[i] - 1) / 3 * rho / (toLat * toLat), lbm.Solid[i]);
                    });
                    frames.Add(frame);
                    nextFrame += frameDt;
                }

                if (step == steps) break;
                Pose(t);
                if (follow && Follow(t)) continue;
                bool moved = false;
                foreach (var ap in moving)
                {
                    var dq = (ap.Qn * ap.LastQ.Conjugate).Normalized();
                    double angle = 2 * Math.Acos(Math.Min(1, Math.Abs(dq.W)));
                    if ((ap.Cn - ap.LastC).Length + angle * ap.Radius > 0.35 * dx) moved = true;
                }

                if (moved) Voxelize();
                WallVelocities();
                var amb = scene.WindAt(follow ? Middle() : mid, t0 + t) * toLat;
                lbm.AmbientX = amb.X;
                lbm.AmbientY = amb.Y;
                lbm.AmbientZ = amb.Z;
                PushDisks();
                lbm.Step();
                forceAcc += new Vec3(lbm.BodyFx, lbm.BodyFy, lbm.BodyFz);
                forceCount++;

                // Smoke moves with the air; what leaves the box comes back in with the wind (or anywhere in still air).
                if (follow)
                {
                    // the air comes at a followed box from ahead of the assembly
                    var v = Vec3.Zero;
                    foreach (var ap in moving) v += ap.V;
                    amb -= v / Math.Max(1, moving.Count) * toLat;
                }

                bool wind = amb.Length > 1e-5;
                for (int k = 0; k < nt; k++)
                {
                    var v = AirAtCell(tx[k], ty[k], tz[k]);
                    tx[k] += v.X;
                    ty[k] += v.Y;
                    tz[k] += v.Z;
                    if (tx[k] < inner0 || ty[k] < inner0 || tz[k] < inner0 || tx[k] > nx - 1 - inner0 || ty[k] > ny - 1 - inner0 || tz[k] > nz - 1 - inner0
                        || double.IsNaN(tx[k]))
                    {
                        if (wind) SpawnUpwind(k, amb);
                        else SpawnInside(k);
                    }
                }

                if ((step & 31) == 0) progress?.Invoke((double)step / steps);
            }

            if (unstable)
            {
                r.Note($"Hava akışı t = {unstableAt:0.00} s'de kararsız oldu ve durduruldu (en hızlı hücresi kafesin ses hızına yaklaştı); taşmaya başlamış {dropped} kare atıldı, {frames.Count} sağlam kare kaldı. Daha düşük doğrulukla ya da daha kısa sürede deneyin.");
                return frames;
            }

            if (frames.Count > 0)
            {
                if (disks.Count > 0)
                    frames[0].Notes.Add("Pervaneler havaya itki diski olarak verildi (kayıttaki itkileri diskin hücrelerine momentum olarak eklenir; dönen kanatları çözülmez): " +
                        string.Join(", ", disks.Select(dd => $"{dd.Part.Part.Name} Ø{dd.Diameter * 1000:0} mm")) + $"; en hızlı iz {slip:0.#} m/s.");
                frames[0].Notes.Add($"Parçalar ızgarada {revoxels} kez yeniden yerleştirildi; geride bıraktıkları {uncovered} hücre duvar hızıyla havaya katıldı. Duman: {nt} parçacık, en hızlı havanın %3'ünden yavaş olanlar çizilmez." +
                    (follow ? $" Kutu topluluğun ardından {shifts} kez kaydı." : string.Empty));
            }

            // [cht] The air's heat transfer to each part: the last field frozen, the steady temperature around the parts held
            // warm solved implicitly on the same cells (the wall law across their surfaces, the boundary layer being finer than a
            // cell), and each part's heat out over its wetted faces as h. A part under eight cells across is no shape to the grid:
            // its h is its shape's correlation at the air coming at it, taken a diameter and a half ahead of it.
            if (s.Thermal && frames.Count > 0 && !cancel.IsCancellationRequested)
            {
                var bodies = moving.Select(ap => (ap.Part, Placed: ap.Part.Solid.Transformed(ap.Cn, ap.Qn), Turn: ap.Qn, ap.V)).ToList();
                var label = (int[])owner.Clone();
                // the parts that stand still, fixed or not, where they are
                var placedParts = still.Select(sp => (sp.Part, Placed: sp.Part.Solid.Transformed(sp.C[0], sp.Q[0]), Turn: sp.Q[0]))
                    .Concat(fixedParts.Select(fp => (fp.Part, fp.Placed, Turn: fp.Part.Orientation))).ToList();
                foreach (var (part, placed, turn) in placedParts)
                {
                    var b = placed.Bounds;
                    int bx0 = Math.Max(0, (int)Math.Floor((b.Min.X - origin.X) / dx) - 1), bx1 = Math.Min(nx - 1, (int)Math.Ceiling((b.Max.X - origin.X) / dx) + 1);
                    int by0 = Math.Max(0, (int)Math.Floor((b.Min.Y - origin.Y) / dx) - 1), by1 = Math.Min(ny - 1, (int)Math.Ceiling((b.Max.Y - origin.Y) / dx) + 1);
                    int bz0 = Math.Max(0, (int)Math.Floor((b.Min.Z - origin.Z) / dx) - 1), bz1 = Math.Min(nz - 1, (int)Math.Ceiling((b.Max.Z - origin.Z) / dx) + 1);
                    if (bx1 < bx0 || by1 < by0 || bz1 < bz0) continue;   // outside the box
                    int kk = bodies.Count;
                    bodies.Add((part, placed, turn, Vec3.Zero));
                    ForBox(bx0, bx1, by0, by1, bz0, bz1, i =>
                    {
                        if (lbm.Solid[i] && label[i] < 0 && placed.Distance(Centre(i)) < 0) label[i] = kk;
                    });
                }

                // the parts' frame: a box that goes with the assembly sees the air come at it
                var frameV = Vec3.Zero;
                if (follow && moving.Count > 0)
                {
                    foreach (var ap in moving) frameV += ap.V;
                    frameV = frameV / moving.Count * toLat;
                }

                var heat = new SteadyHeat3D(nx, ny, nz) { WallViscosity = nuLat, Prandtl = AirPrandtl, WallDistance = dist, WallVelocity = wv };
                double alphaLat = nuLat / AirPrandtl;
                for (int i = 0; i < n; i++)
                {
                    heat.Diffusivity[i] = alphaLat;
                    if (lbm.Solid[i])
                    {
                        heat.Held[i] = true;
                        heat.Temperature[i] = label[i] >= 0 ? 1 : 0;   // the parts warm, the ground and fixed structure at the air's
                        continue;
                    }

                    heat.Ux[i] = (float)(lbm.Ux[i] - frameV.X);
                    heat.Uy[i] = (float)(lbm.Uy[i] - frameV.Y);
                    heat.Uz[i] = (float)(lbm.Uz[i] - frameV.Z);
                }

                // each face of the box: open where the air leaves through it, held at the air's temperature where it comes in
                for (int f = 0; f < 6; f++)
                {
                    double flux = 0;
                    int axis = f / 2, sign = f % 2 == 0 ? -1 : 1, layer = sign < 0 ? 0 : (axis == 0 ? nx : axis == 1 ? ny : nz) - 1;
                    for (int a = 0; a < (axis == 0 ? ny : nx); a++)
                        for (int b = 0; b < (axis == 2 ? ny : nz); b++)
                        {
                            int i = axis == 0 ? lbm.Index(layer, a, b) : axis == 1 ? lbm.Index(a, layer, b) : lbm.Index(a, b, layer);
                            flux += sign * (axis == 0 ? heat.Ux[i] : axis == 1 ? heat.Uy[i] : heat.Uz[i]);
                        }

                    heat.Sides[f] = flux > 0 ? ThermalSide.Outflow : ThermalSide.Fixed;
                }

                heat.Solve(1e-7, 4000, cancel);
                var (q, wet) = heat.HeatOut(label, bodies.Count);
                // the mean air (m/s, relative to a part moving at v) over the fluid cells in a box
                (Vec3 Air, int Cells) AirIn(Vec3 lo, Vec3 hi, Vec3 v)
                {
                    int x0 = Math.Max(0, (int)Math.Floor((lo.X - origin.X) / dx)), x1 = Math.Min(nx - 1, (int)Math.Floor((hi.X - origin.X) / dx));
                    int y0 = Math.Max(0, (int)Math.Floor((lo.Y - origin.Y) / dx)), y1 = Math.Min(ny - 1, (int)Math.Floor((hi.Y - origin.Y) / dx));
                    int z0 = Math.Max(0, (int)Math.Floor((lo.Z - origin.Z) / dx)), z1 = Math.Min(nz - 1, (int)Math.Floor((hi.Z - origin.Z) / dx));
                    var sum = Vec3.Zero;
                    int count = 0;
                    for (int z = z0; z <= z1; z++)
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                int i = lbm.Index(x, y, z);
                                if (lbm.Solid[i]) continue;
                                sum += new Vec3(lbm.Ux[i], lbm.Uy[i], lbm.Uz[i]) / toLat - v;
                                count++;
                            }

                    return (count > 0 ? sum / count : Vec3.Zero, count);
                }

                var hs = new List<string>();
                for (int k = 0; k < bodies.Count; k++)
                {
                    var (part, placed, turn, v) = bodies[k];
                    if (wet[k] == 0) continue;
                    double hk = rho * AirSpecificHeat * q[k] * dx / (dtL * wet[k]);   // lattice α·ΔT per face → W/m²K
                    string law = string.Empty;
                    var hsz = part.Size;
                    double a3 = Math.Abs(hsz.X), b3 = Math.Abs(hsz.Y), c3 = Math.Abs(hsz.Z);
                    double width = 2 * Math.Max(Math.Min(a3, b3), Math.Min(Math.Max(a3, b3), c3));
                    if (width > 0 && width < 8 * dx)
                    {
                        // the air's direction round it, then the air a diameter and a half ahead of it on that line
                        var bb = placed.Bounds;
                        var pad = new Vec3(width, width, width);
                        var (round, cells) = AirIn(bb.Min - pad, bb.Max + pad, v);
                        if (cells > 0 && round.Length > 1e-6)
                        {
                            var centre = (bb.Min + bb.Max) * 0.5;
                            var ahead = centre - round.Normalized() * ((bb.Max - bb.Min).Length / 2 + 1.5 * width);
                            var span = new Vec3(dx, dx, dx);
                            var (approach, n2) = AirIn(ahead - span, ahead + span, v);
                            if (n2 == 0) approach = round;
                            var (hc, name) = ForcedConvection.Part(part.Shape, hsz, turn, approach, AirViscosity, AirConductivity, AirPrandtl);
                            if (hc > 0)
                            {
                                hk = hc;
                                law = $" ({name}, {approach.Length:0.0} m/s)";
                            }
                        }
                    }

                    if (!double.IsFinite(hk) || hk <= 0) continue;
                    r.FlowConvection[part.ObjectId] = hk;
                    hs.Add($"{part.Name} {hk:0.#}{law}");
                }

                if (hs.Count > 0)
                    frames[0].Notes.Add($"Akıştan ısı taşınımı (son alan donduruldu, kararlı sıcaklık örtük çözüldü, {heat.Iterations} yineleme; yüzeylerde duvar yasası, sekiz hücreden dar parçalarda biçiminin bağıntısı), h W/m²K: " + string.Join(", ", hs) + ".");
            }

            return frames;
        }

        /// <summary>Linear and angular velocity of a part between two recorded samples.</summary>
        private static (Vec3 V, Vec3 W) Rates(AirPart ap, int a, int b, double dt)
        {
            var v = (ap.C[b] - ap.C[a]) / dt;
            var dq = (ap.Q[b] * ap.Q[a].Conjugate).Normalized();
            if (dq.W < 0) dq = new Quat(-dq.W, -dq.X, -dq.Y, -dq.Z);
            var axis = new Vec3(dq.X, dq.Y, dq.Z);
            double sin = axis.Length;
            if (sin < 1e-12) return (v, Vec3.Zero);
            double angle = 2 * Math.Atan2(sin, dq.W);
            return (v, axis / sin * (angle / dt));
        }
    }
}
