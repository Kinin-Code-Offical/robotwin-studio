using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [air-follow] The render's real air goes with an assembly that travels far for its size: a box around it moves with it
    /// by whole cells while the air stays where it is in the world, so its cells can be fine where a box over its whole path
    /// was coarse.
    /// </summary>
    [Collection("Lbm3D")]   // [per-takim] the flow solvers one after another, each with the whole work team, beside the other tests
    public class AirFollowTests
    {
        private readonly ITestOutputHelper _out;

        public AirFollowTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// The lattice moved by whole cells: every cell takes the air that was that many cells on (it keeps its place in the
        /// world), and the cells the box enters are the undisturbed ambient air.
        /// </summary>
        [Fact]
        public void TheLatticeShiftsItsAirByWholeCells()
        {
            var lbm = new Lbm3D(8, 6, 5, 0.6, 0) { AmbientX = 0.01 };
            lbm.SetCell(5, 3, 2, 0.05, 0, 0);
            lbm.Step();
            lbm.Step();
            double before = lbm.Ux[lbm.Index(5, 3, 2)];
            lbm.Solid[lbm.Index(6, 1, 1)] = true;
            lbm.Shift(2, 1, 0);
            Assert.Equal(before, lbm.Ux[lbm.Index(3, 2, 2)], 6);   // the air's place in the world kept
            Assert.True(lbm.Solid[lbm.Index(4, 0, 1)]);
            Assert.False(lbm.Solid[lbm.Index(6, 1, 1)]);
            Assert.Equal(0.01, lbm.Ux[lbm.Index(7, 3, 2)], 6);    // entered: the ambient air
            Assert.Equal(1.0, lbm.Rho[lbm.Index(6, 5, 4)], 6);
            lbm.Step();
            Assert.True(lbm.Rho.All(r => float.IsFinite(r)));
        }

        /// <summary>
        /// [hava-cerceve] The air seen from a box that goes faster: still air becomes a wind, the same everywhere and for as long as it blows, and a
        /// wake keeps its eddies and their stress: seen from a faster box and from the first again it goes on as if nobody had looked.
        /// </summary>
        [Fact]
        public void TheAirSeenFromAFasterBoxIsTheSameAir()
        {
            const int nx = 40, ny = 24, nz = 24;
            const double u = 0.05;
            var still = new Lbm3D(nx, ny, nz, 0.53, 0) { WorldBox = true };
            still.Step();
            still.Boost(u, 0, -0.4 * u);
            (still.AmbientX, still.AmbientZ) = (u, -0.4 * u);
            still.Step(40);
            Assert.All(still.Ux, x => Assert.Equal(u, x, 5));
            Assert.All(still.Uz, z => Assert.Equal(-0.4 * u, z, 5));
            Assert.All(still.Rho, d => Assert.Equal(1.0, d, 5));

            Lbm3D Wake()
            {
                var l = new Lbm3D(nx, ny, nz, 0.53, 0) { WorldBox = true, AmbientX = u, Smagorinsky = 0.1 };
                for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    l.SetCell(x, y, z, u, 0, 0);
                    l.Solid[l.Index(x, y, z)] = x >= 12 && x < 18 && y >= 9 && y < 15 && z >= 9 && z < 15;
                }

                l.Step(150);
                return l;
            }

            var (left, looked) = (Wake(), Wake());
            looked.Boost(-u, 0.3 * u, 0);
            Assert.Equal(left.Ux[left.Index(22, 12, 12)] - u, looked.Ux[left.Index(22, 12, 12)], 6);
            looked.Boost(u, -0.3 * u, 0);
            left.Step(30);
            looked.Step(30);
            double off = 0;
            for (int i = 0; i < left.Solid.Length; i++)
                if (!left.Solid[i]) off = Math.Max(off, Math.Abs(looked.Ux[i] - left.Ux[i]));
            _out.WriteLine($"30 steps on the wake is the same within {off / u:E1} of the wind; force {left.BodyFx:E5} and {looked.BodyFx:E5}");
            Assert.InRange(off, 0, 1e-3 * u);
            Assert.InRange(looked.BodyFx / left.BodyFx, 0.999, 1.001);
        }

        /// <summary>
        /// [zemin-yasasi] A floor drags the air over it as a long flat plate does: c_f = 0.0592·Re_x^(−1/5) at its place along it, and the air is slow over
        /// as few cells as there (0.37·x·Re_x^(−1/5)), whether a wind blows over it or it goes under still air.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFloorDragsTheAirAsALongPlateDoes(bool wind)
        {
            const int nx = 96, ny = 48, nz = 24, n = nx * ny * nz;
            const double u = 0.08, nu = 2e-4;
            (double Friction, double Slow, double Board) Run(bool law)
            {
                var l = new Lbm3D(nx, ny, nz, 0.5 + 3 * nu, 0)
                {
                    WorldBox = true, AmbientX = wind ? u : 0, Smagorinsky = Lbm3D.Eddies, Sponge = 6, SpongeBottom = false, WallVelocity = new float[3 * n], Owner = new int[n], Pieces = 1, Floor = law ? new bool[n] : null
                };
                for (int i = 0; i < n; i++)
                {
                    int x = i % nx, y = i / nx % ny, z = i / (nx * ny);
                    l.SetCell(x, y, z, l.AmbientX, 0, 0);
                    l.Owner[i] = z == 0 && x >= 60 && x < 72 && y >= 18 && y < 30 ? 0 : -1;   // a patch in the middle, away from the open sides
                    if (z > 0) continue;
                    l.Solid[i] = true;
                    if (law) l.Floor![i] = true;
                    if (!wind) l.WallVelocity[3 * i] = (float)-u;
                }

                l.Step(1800);
                double drag = 0, slow = 0, board = 0;
                const int steps = 900;
                double[] one = new double[10], two = new double[10];
                for (int s = 0; s < steps; s++)
                {
                    l.Step();
                    drag += Math.Abs(l.PieceForce[0]) / steps;
                    slow += (l.Ux[l.Index(66, ny / 2, 2)] + (wind ? 0 : u)) / u / steps;
                    for (int k = 0; k < one.Length; k++)
                    {
                        // [dama] what changes sign at every step, in the second cell off the floor
                        double now = l.Ux[l.Index(60 + k, ny / 2, 2)];
                        if (s > 1) board += Math.Abs(now - 2 * one[k] + two[k]) / 4 / u / one.Length / steps;
                        (two[k], one[k]) = (one[k], now);
                    }
                }

                return (drag / (12 * 12 * 0.5 * u * u), slow, board);
            }

            double at = wind ? u * 66 / nu : u * 66 / nu, plate = 0.0592 * Math.Pow(at, -0.2);
            var (friction, along, _) = Run(true);
            var held = Run(false);
            _out.WriteLine($"{(wind ? "a wind over the floor" : "the floor under still air")}, Re_x {at:F0}: c_f {friction:F4}, a plate's {plate:F4}; a cell and a half up the air goes at {along:F2} of it, held still by the cells {held.Slow:F2}; what changes sign there at every step {held.Board * 100:F2} % of it");
            if (wind) ValidationRecord.Row("cfd.floor", plate, friction, "", 4, 0);
            Assert.InRange(friction / plate, 0.7, 1.4);
            if (!wind)
            {
                // [dama] a chequerboard 3 to 12 % high by a wall that moves and holds the air, which drove it backwards (1.5 here)
                Assert.InRange(held.Board, 0, 0.002);
                Assert.InRange(held.Slow, 0.5, 0.85);
            }

            Assert.True(along > 0.8 && held.Slow < along - 0.1, "the slow air is a few cells high, not as high as what stands on the floor");
        }

        /// <summary>
        /// [dama] A cube going through the lattice's still air, its walls crossing the cells, takes the drag it has standing in the same wind (a chequerboard
        /// of velocities beside its walls took 0.3 of it away here, and half of it on 24 cells).
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ACubeCrossingTheCellsTakesTheDragItHasStanding()
        {
            const int d = 16, nx = 7 * d, ny = 4 * d, nz = 4 * d, n = nx * ny * nz;
            const double u = 0.05, nu = u * d / 1e4;
            double Run(bool goes)
            {
                var l = new Lbm3D(nx, ny, nz, 0.5 + 3 * nu, 0)
                {
                    WorldBox = true, Smagorinsky = Lbm3D.Eddies, Sponge = d / 3, AmbientX = goes ? 0 : -u, WallVelocity = new float[3 * n], WallDistance = new float[n], ForceMask = new bool[n]
                };
                Array.Fill(l.WallDistance, 100f);
                for (int i = 0; i < n; i++) l.SetCell(i % nx, i / nx % ny, i / (nx * ny), l.AmbientX, 0, 0);
                double at = 5 * d + 0.37, h = d / 2.0, push = 0;
                int steps = (int)(9 * d / u), counted = 0;
                var left = new System.Collections.Generic.List<int>();
                for (int s = 0; s < steps; s++)
                {
                    double swept = 0;
                    if (goes) at += u;
                    if (at > 5 * d + 2)
                    {
                        l.Shift(1, 0, 0);
                        at -= 1;
                    }

                    left.Clear();
                    for (int z = ny / 2 - d; z < ny / 2 + d; z++)
                    for (int y = ny / 2 - d; y < ny / 2 + d; y++)
                    for (int x = (int)(at - h) - 4; x <= (int)(at + h) + 4; x++)
                    {
                        int i = l.Index(x, y, z);
                        double qx = Math.Abs(x + 0.5 - at) - h, qy = Math.Abs(y + 0.5 - ny / 2.0) - h, qz = Math.Abs(z + 0.5 - nz / 2.0) - h;
                        double out2 = Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2) + Math.Pow(Math.Max(qz, 0), 2), far = Math.Sqrt(out2) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0);
                        l.WallDistance[i] = (float)far;
                        if (far < 0) (l.WallVelocity[3 * i], l.ForceMask[i]) = (goes ? (float)u : 0, true);
                        if (l.Solid[i] == far < 0) continue;
                        if (far >= 0) left.Add(i);
                        else
                        {
                            swept += l.Rho[i] * l.Ux[i];
                            l.Solid[i] = true;
                        }
                    }

                    foreach (int i in left)
                    {
                        l.Uncover(i, u, 0, 0);
                        swept -= l.Rho[i] * l.Ux[i];
                    }

                    foreach (int i in left) l.Solid[i] = false;
                    l.Step();
                    if (s < steps / 2) continue;
                    push += l.BodyFx + swept;
                    counted++;
                }

                return -push / counted / (0.5 * u * u * d * d);
            }

            double stands = Run(false), goes = Run(true);
            _out.WriteLine($"a cube on {d} cells: C_d {stands:F2} standing in the wind, {goes:F2} crossing the cells of still air");
            ValidationRecord.Row("cfd.crossing", stands, goes, "", 2, 0);
            Assert.InRange(goes / stands, 0.92, 1.08);
        }

        private static (CfdResult Last, CfdResult First, string Note) Fall(double size, int resolution, bool follow)
        {
            var world = new WorldDocument();
            world.AddBody("box", size, 0.75 * size, 0.5 * size, new WorldPose { Z = 0.25 }, "PLA");
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = resolution, AeroFollow = follow
            };
            var r = AnalysisRun.Run(world, s);
            Assert.DoesNotContain(r.Log, l => l.Contains("kararsız"));
            Assert.NotEmpty(r.AeroFrames);
            return (r.AeroFrames[^1], r.AeroFrames[0], r.AeroFrames[0].Notes[0]);
        }

        /// <summary>
        /// A 40 × 30 × 20 mm block falling 0.2 m (five times its size): its box goes with it, the box's corner following it
        /// down, and the air's drag on it is a box's ½ρv²·Cd·A
        /// (Cd ≈ 1.05 face-on). (Cells a part had filled kept no speed when the box moved on: still air there kicked the block
        /// at every shift and its drag came out 2.3 times.)
        /// </summary>
        [Fact]
        public void TheAirGoesWithAFallingBlock()
        {
            var moving = Fall(0.04, 12, true);
            var fixedBox = Fall(0.04, 12, false);
            double v = 9.81 * moving.Last.Time, drag = 0.5 * 1.2 * v * v * 1.05 * 0.04 * 0.03;
            _out.WriteLine($"followed: cell {moving.Last.Dx * 1000:F2} mm, {moving.Last.Nx}×{moving.Last.Ny}×{moving.Last.Nz}, drag {moving.Last.Force.Z * 1000:F2} mN; corner z {moving.First.Origin.Z:F3} → {moving.Last.Origin.Z:F3} m");
            _out.WriteLine($"fixed: cell {fixedBox.Last.Dx * 1000:F2} mm, {fixedBox.Last.Nx}×{fixedBox.Last.Ny}×{fixedBox.Last.Nz}, drag {fixedBox.Last.Force.Z * 1000:F2} mN; expected {drag * 1000:F2} mN at {v:F2} m/s");
            _out.WriteLine(moving.Note);
            Assert.StartsWith("Gerçek hava, zamanla: uçanla giden", moving.Note);
            Assert.StartsWith("Gerçek hava, zamanla: dünyaya sabit", fixedBox.Note);
            double Room(CfdResult f) => f.Nx * f.Ny * f.Nz * Math.Pow(f.Dx, 3);
            Assert.True(Room(moving.Last) < 1.05 * Room(fixedBox.Last));   // the room round it is most of both; a farther fall's gain is AFarFall…'s
            double fell = 0.5 * 9.81 * moving.Last.Time * moving.Last.Time;
            Assert.InRange(moving.First.Origin.Z - moving.Last.Origin.Z, fell - 2 * moving.Last.Dx, fell + 2 * moving.Last.Dx);
            Assert.Equal(fixedBox.First.Origin.Z, fixedBox.Last.Origin.Z, 9);
            Assert.InRange(moving.Last.Force.Z, 0.75 * drag, 1.25 * drag);
        }

        /// <summary>
        /// [hava-kutusu] [hava-sabit] A 50 mm cube fixed in a 5 m/s wind takes ½ρv²·Cd·A, Cd 1.05 (Hoerner): the air has two of its
        /// lengths on every side to go round it in (with half of one the force was 1.9 times), and is solved though nothing
        /// moves. A plate thinner than a cell stands in the wind as well, and takes a plate's force.
        /// </summary>
        [Theory]
        [InlineData(0.05, 0.05, 0.05, 1.05)]
        [InlineData(0.003, 0.08, 0.08, 1.17)]
        public void WhatStandsInTheWindTakesItsDrag(double x, double y, double z, double cd)
        {
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            w.AddBody("box", x, y, z, new WorldPose { Z = 0.5 }, "ÇELİK").IsStatic = true;
            var r = AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false, Aero = true, Aero3D = true, AeroResolution = 18
            });
            Assert.NotEmpty(r.AeroFrames);
            double theory = 0.5 * 1.2 * 25 * cd * y * z, taken = r.AeroFrames.Skip(r.AeroFrames.Count / 2).Average(f => f.Force.X);
            _out.WriteLine($"{x * 1000} × {y * 1000} × {z * 1000} mm: {taken * 1000:F1} mN, by its Cd {theory * 1000:F1}; cell {r.AeroFrames[^1].Dx * 1000:F1} mm");
            if (x == y) ValidationRecord.Row("cfd.render-cube", theory * 1000, taken * 1000, "mN", 1, 0);
            Assert.InRange(taken / theory, x == y ? 0.85 : 0.72, 1.25);   // the solver's own plate is a fifth under Hoerner's (cfd.plate)
        }

        /// <summary>
        /// [hava-cerceve] A block going through still air, its box with it, is pushed as one standing in the same wind: its air is solved as it meets
        /// it. (Its walls crossing the cells, the cube took half of the wind's push on 24 cells, and the block as much as it only on 15.)
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Theory]
        [InlineData(0.02, 0.03, 0.04, 2, AccuracyPreset.Fast)]
        [InlineData(0.06, 0.06, 0.06, 2.65, AccuracyPreset.Standard)]
        public void GoingThroughTheAirIsStandingInTheWind(double x, double y, double z, double speed, AccuracyPreset accuracy)
        {
            double Push(bool goes)
            {
                var w = new WorldDocument();
                var o = w.AddBody("box", x, y, z, new WorldPose { Z = 0.5 }, "ÇELİK");
                w.Environment.Gravity = 0;
                if (goes) o.Parameters["launch"] = speed.ToString(System.Globalization.CultureInfo.InvariantCulture);
                else
                {
                    o.IsStatic = true;
                    w.Environment.WindX = -speed;
                }

                var r = AnalysisRun.Run(w, new AnalysisSettings
                {
                    Preset = AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Accuracy = accuracy, Firmware = false, Aero = true, Aero3D = true, AeroResolution = 12, AeroFollow = true
                });
                return -r.AeroFrames.Skip(r.AeroFrames.Count / 2).Average(f => f.Force.X);
            }

            double stands = Push(false), goes = Push(true);
            _out.WriteLine($"{x * 1000} × {y * 1000} × {z * 1000} mm at {speed} m/s: standing in the wind {stands * 1000:F2} mN, going through still air {goes * 1000:F2} mN");
            if (x == y) ValidationRecord.Row("cfd.render-moving", stands * 1000, goes * 1000, "mN", 2, 0);
            Assert.InRange(goes / stands, 0.92, 1.08);
        }

        /// <summary>
        /// [hava-ince] The finer box's air is kept beside the whole box's and read where it lies: finer by the parts, the larger one's away from
        /// them, no jump where one passes into the other, and the same from a saved recording.
        /// </summary>
        [Fact]
        public void TheFinerAirIsKeptAndReadByTheParts()
        {
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.5 }, "ÇELİK").IsStatic = true;
            var r = AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.1, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false, Aero = true, Aero3D = true, AeroResolution = 12
            });
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rw-hava-{Guid.NewGuid():N}.rwanalysis");
            try
            {
                r.Save(path);
                var frame = r.AeroFrames[^1];
                var (field, saved) = (AirField.Of(frame)!, AirField.Of(AnalysisResult.Load(path).AeroFrames[^1])!);
                var near = frame.Near!;
                Assert.Equal(frame.Dx / 2, near.Dx, 12);
                Vec3 side = new Vec3(0, 0.035, 0.5), away = frame.Origin + new Vec3(1, 1, 1) * (2 * frame.Dx);
                Assert.True(field.ScaleAt(side) < 0.75 * field.Scale);
                Assert.Equal(field.Scale, field.ScaleAt(away), 12);
                double edge = near.Origin.X + near.Nx * near.Dx, jump = 0, was = double.NaN;
                for (int k = -40; k <= 40; k++)
                {
                    var at = new Vec3(edge + k * 1e-3, 0.03, 0.5);
                    if (!field.TrySample(at, out var v, out double p, out _)) continue;
                    Assert.True(saved.TrySample(at, out var kept, out double q, out _));
                    Assert.Equal(v.X, kept.X, 6);
                    Assert.Equal(p, q, 4);
                    if (!double.IsNaN(was)) jump = Math.Max(jump, Math.Abs(v.X - was));
                    was = v.X;
                }

                _out.WriteLine($"cell {frame.Dx * 1000:F1} and {near.Dx * 1000:F1} mm, kept at {field.Scale * 1000:F1} and {field.ScaleAt(side) * 1000:F1} mm; largest step across the finer box's face {jump:F2} m/s a millimetre");
                Assert.True(jump < 0.5, $"{jump}");
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// [hava-cerceve] What stands on the ground is pushed by the air over the ambient pressure, though it has no air under it: a wheel and a box on
        /// the floor in a 2 m/s wind feel along it and up no more than a few times ½ρv²·A, not the weight of the atmosphere on what they cover.
        /// </summary>
        [Theory]
        [InlineData("cylinder", 0.066, 0.066, 0.052, 90)]
        [InlineData("box", 0.1, 0.06, 0.04, 0)]
        public void WhatStandsOnTheGroundIsNotPressedIntoIt(string shape, double x, double y, double z, double roll)
        {
            var w = new WorldDocument();
            w.Environment.WindX = 2;
            w.AddBody(shape, x, y, z, new WorldPose { Z = roll > 0 ? x / 2 : 0, Roll = roll }, "ÇELİK").IsStatic = true;
            var r = AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.4, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false, Aero = true, Aero3D = true
            });
            Assert.Contains(r.AeroFrames[0].Notes, n => n.Contains("yarı boy hücreli"));
            var f = r.AeroFrames.Skip(r.AeroFrames.Count / 2).ToList();
            double push = 0.5 * 1.2 * 4 * (roll > 0 ? x * z : y * z), along = f.Average(a => a.Force.X) / push, up = f.Average(a => a.Force.Z) / (0.5 * 1.2 * 4 * x * (roll > 0 ? z : y));
            _out.WriteLine($"{shape} on the floor: along the wind {along:F2}, up {up:F2} of ½ρv²·A");
            Assert.InRange(along, 0.7, 1.2);   // (the box in one grid as fine as the finer one all over: 0.85)
            Assert.InRange(up, -0.5, 1.5);
        }

        /// <summary>
        /// [hava-ince] Round bodies in the same wind: a 50 mm ball (Cd 0.45) and an upright 20 × 100 mm cylinder (Cd 0.74, five diameters
        /// long). Cells half as large round the part in half the steps, for the same work: in one box of equal cells the ball took
        /// 1.7 times its drag and the cylinder 1.9 times.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Theory]
        [InlineData("sphere", 0.05, 0.05, 0.05, 0.45, 0.0019635)]
        [InlineData("cylinder", 0.02, 0.02, 0.1, 0.74, 0.002)]
        public void RoundBodiesTakeTheirDragInTheFinerBox(string shape, double x, double y, double z, double cd, double area)
        {
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            w.AddBody(shape, x, y, z, new WorldPose { Z = 0.5 }, "ÇELİK").IsStatic = true;
            var r = AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = AccuracyPreset.Standard, Firmware = false, Aero = true, Aero3D = true
            });
            Assert.NotEmpty(r.AeroFrames);
            double theory = 0.5 * 1.2 * 25 * cd * area, taken = r.AeroFrames.Skip(r.AeroFrames.Count / 2).Average(f => f.Force.X);
            _out.WriteLine($"{shape}: {taken * 1000:F1} mN, by its Cd {theory * 1000:F1}; cell {r.AeroFrames[^1].Dx * 1000:F1} mm");
            Assert.Contains(r.AeroFrames[0].Notes, n => n.Contains("yarı boy hücreli"));
            Assert.InRange(taken / theory, 0.8, 1.45);   // (the cylinder, five of the finer cells across, the farther off)
        }

        /// <summary>
        /// A 10 mm block falling 0.2 m, twenty times its size, asked for at 40 cells across: the render's budget coarsens a box
        /// over its whole fall, while the box that goes with it keeps finer cells.
        /// </summary>
        [Fact]
        public void AFarFallKeepsFinerCellsInTheFollowedBox()
        {
            var moving = Fall(0.01, 40, true);
            var fixedBox = Fall(0.01, 40, false);
            _out.WriteLine($"followed: cell {moving.Last.Dx * 1000:F2} mm, {moving.Last.Nx}×{moving.Last.Ny}×{moving.Last.Nz}, drag {moving.Last.Force.Z * 1000:F3} mN");
            _out.WriteLine($"fixed: cell {fixedBox.Last.Dx * 1000:F2} mm, {fixedBox.Last.Nx}×{fixedBox.Last.Ny}×{fixedBox.Last.Nz}, drag {fixedBox.Last.Force.Z * 1000:F3} mN");
            Assert.True(moving.Last.Dx < 0.8 * fixedBox.Last.Dx, "finer cells in the box that goes with it");
            Assert.True(moving.Last.Force.Z > 0, "the air pushes up against the fall");
        }

        /// <summary>
        /// [air-disk] A propeller is its disc to the render's air: an 8520 motor on a stand half a metre up, at full throttle with
        /// its 55 mm prop, pushes the air through the disc with its recorded thrust (200 mN), and through the disc the air runs at
        /// actuator-disc theory's induced speed v_i = √(T/(2ρA)), 5.9 m/s (5.4 measured, a quarter-diameter off the hub all
        /// round). The air stays stable: its spinning blades as a wall had set a 90 m/s step for a plane's whole flight and
        /// overflowed it; the air its slipstream draws in through the box's faces comes from the still air outside (fed back the
        /// edge's own inflow, it ran away there); and the box leaves the disc room, two diameters along its axis.
        /// </summary>
        [Fact]
        public void APropellerPushesTheAirAsItsDisc()
        {
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var w = new WorldDocument();
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = -0.05 });
            bat.IsStatic = true;   // on the floor, out of the way: the box is the motor's and its disc's
            var stand = w.AddBody("box", 0.03, 0.03, 0.6, new WorldPose(), "AHŞAP");   // a stand half a metre up: the slipstream free of the floor
            stand.IsStatic = true;
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { Z = 0.6 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var g = new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 24);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 24);
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.6, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = 24
            };
            var r = AnalysisRun.Run(w, s);
            foreach (var l in r.Log.Where(l => l.StartsWith("Hava"))) _out.WriteLine(l);
            Assert.DoesNotContain(r.Log, l => l.Contains("kararsız"));
            Assert.NotEmpty(r.AeroFrames);
            foreach (var n in r.AeroFrames[0].Notes) _out.WriteLine("  " + n);
            Assert.Contains(r.AeroFrames[0].Notes, n => n.StartsWith("Pervaneler havaya itki diski"));
            var last = r.AeroFrames[^1];
            int k = r.Channels.Count - 1;
            double thrust = Math.Abs(r.Channels.Find("prop/" + prop.Id + "/thrust")![k]);
            var hub = new Vec3(r.Channels.Find("pose/" + prop.Id + "/px")![k], r.Channels.Find("pose/" + prop.Id + "/py")![k], r.Channels.Find("pose/" + prop.Id + "/pz")![k]);
            double dia = 0.055, area = Math.PI * dia * dia / 4, vi = Math.Sqrt(thrust / (2 * 1.2 * area));
            var field = AirField.Of(last)!;
            double Speed(Vec3 at) => field.TrySample(at, out var u, out _, out double air) && air > 0.5 ? u.Length : 0;
            // through the disc a quarter-diameter off its hub, all round: the induced speed v_i
            var ring = new[] { new Vec3(1, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, -1, 0) }.Select(d => Speed(hub + d * (dia / 4))).ToArray();
            double through = ring.Average();
            double above = Speed(hub + new Vec3(dia / 4, 0, 2 * dia));
            _out.WriteLine($"thrust {thrust * 1000:F0} mN: v_i {vi:F2} m/s by the theory; through the disc {string.Join(", ", ring.Select(v => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))} m/s (mean {through:F2}); two diameters above it {above:F2} m/s; cell {last.Dx * 1000:F1} mm");
            Assert.True(thrust > 0.05, "the prop pulls");
            Assert.InRange(through, 0.6 * vi, 1.5 * vi);
        }

        /// <summary>
        /// [e-render-fizik] A propeller near the ground: the 8520 with its 55 mm prop on a stand that puts its disc about a
        /// diameter above the floor. Its slipstream strikes the floor, spreads and is drawn back toward the disc; the air
        /// stays stable (no run-away cell), the slipstream turns along the floor, and through the disc the air still runs
        /// at about the induced speed.
        /// </summary>
        [Fact]
        public void APropellerNearTheGroundKeepsItsAirStable()
        {
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var w = new WorldDocument();
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = -0.12 });
            bat.IsStatic = true;
            var stand = w.AddBody("box", 0.03, 0.03, 0.04, new WorldPose(), "AHŞAP");
            stand.IsStatic = true;
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { Z = 0.04 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var g = new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 24);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 24);
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.6, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = 24
            };
            var r = AnalysisRun.Run(w, s);
            foreach (var l in r.Log.Where(l => l.StartsWith("Hava"))) _out.WriteLine(l);
            Assert.DoesNotContain(r.Log, l => l.Contains("kararsız"));
            Assert.NotEmpty(r.AeroFrames);
            var last = r.AeroFrames[^1];
            int k = r.Channels.Count - 1;
            double thrust = Math.Abs(r.Channels.Find("prop/" + prop.Id + "/thrust")![k]);
            var hub = new Vec3(r.Channels.Find("pose/" + prop.Id + "/px")![k], r.Channels.Find("pose/" + prop.Id + "/py")![k], r.Channels.Find("pose/" + prop.Id + "/pz")![k]);
            double dia = 0.055, area = Math.PI * dia * dia / 4, vi = Math.Sqrt(thrust / (2 * 1.2 * area));
            var field = AirField.Of(last)!;
            double Speed(Vec3 at) => field.TrySample(at, out var u, out _, out double air) && air > 0.5 ? u.Length : 0;
            var ring = new[] { new Vec3(1, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, -1, 0) }.Select(d => Speed(hub + d * (dia / 4))).ToArray();
            double through = ring.Average();
            // along the floor a diameter out from under the disc, a few millimetres up: the slipstream turned outward
            double floor = new[] { new Vec3(1, 0, 0), new Vec3(-1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, -1, 0) }.Select(d => Speed(new Vec3(hub.X, hub.Y, 0.006) + d * dia)).Average();
            _out.WriteLine($"disc {hub.Z * 1000:F0} mm over the floor, thrust {thrust * 1000:F0} mN: v_i {vi:F2} m/s; through the disc {through:F2} m/s; along the floor a diameter out {floor:F2} m/s; {r.AeroFrames.Count} frames, cell {last.Dx * 1000:F1} mm");
            Assert.True(last.Time > 0.5, "the air ran to the end");
            ValidationRecord.Row("cfd.prop-ground", vi, through, "m/s", 2, 0);   // [d21-1b]
            Assert.InRange(through, 0.5 * vi, 1.6 * vi);
            Assert.True(floor > 0.2 * vi, "the slipstream does not spread along the floor");
        }

        /// <summary>
        /// A faster fall stays stable: the 40 mm block falling 1.2 m in 0.5 s, to 4.9 m/s, in either box, its drag the box's
        /// ½ρv²·Cd·A within a fifth (16.6 mN fixed, 19.9 followed, 18.2 by the formula). It overflowed at 0.2 s in both while
        /// the box's faces fed their own inflow back.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFasterFallStaysStable(bool follow)
        {
            var world = new WorldDocument();
            world.AddBody("box", 0.04, 0.03, 0.02, new WorldPose { Z = 1.5 }, "PLA");
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.5, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = 12, AeroFollow = follow
            };
            var r = AnalysisRun.Run(world, s);
            Assert.DoesNotContain(r.Log, l => l.Contains("kararsız"));
            var last = r.AeroFrames[^1];
            double v = 9.81 * last.Time, drag = 0.5 * 1.2 * v * v * 1.05 * 0.04 * 0.03;
            _out.WriteLine($"{(follow ? "followed" : "fixed")}: {r.AeroFrames.Count} frames to t {last.Time:F2} s, cell {last.Dx * 1000:F1} mm, drag {last.Force.Z * 1000:F1} mN, expected {drag * 1000:F1}");
            Assert.True(last.Time > 0.45);
            Assert.InRange(last.Force.Z, 0.75 * drag, 1.25 * drag);
        }
    }
}
