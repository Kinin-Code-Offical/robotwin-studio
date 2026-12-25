using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[liquid] Particle liquid against hydrostatics, a dynamic container, the dam-break experiment and a real pour.</summary>
    public class LiquidTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Wall(PhysicsScene scene, Vec3 centre, Vec3 size)
        {
            var b = new SceneBody { Shape = CollisionShape.Box(size), Position = centre, IsStatic = true };
            scene.AddBody(b);
            return b;
        }

        /// <summary>[numara-kaymasi] Water taken out of a glass, or dried off, leaves the rest with the pressures they had: the numbers closed up, and each took over another's.</summary>
        [Fact]
        public void WhatIsLeftKeepsItsOwnPressure()
        {
            const double s = 0.004, side = 8 * s;
            var scene = new PhysicsScene { GroundEnabled = false };
            Wall(scene, new Vec3(side / 2, side / 2, -0.01), new Vec3(1, 1, 0.02));
            foreach (int at in new[] { 0, 1 })
            {
                Wall(scene, new Vec3(at * (side + 0.02) - 0.01, side / 2, 0.05), new Vec3(0.02, side + 0.04, 0.1));
                Wall(scene, new Vec3(side / 2, at * (side + 0.02) - 0.01, 0.05), new Vec3(side, 0.02, 0.1));
            }

            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(side + 1e-9, side + 1e-9, side + 1e-9), s, _ => true));
            for (int i = 0; i < 30; i++) water.Step(scene, 1e-3);
            T Its<T>(string field) => (T)typeof(LiquidBody).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(water)!;
            Dictionary<Vec3, double> Known()
            {
                int[] number = Its<int[]>("_id");
                double[] x = Its<double[]>("_x"), pushes = Its<double[]>("_lastLam");
                return Enumerable.Range(0, water.Count).ToDictionary(i => new Vec3(x[3 * i], x[3 * i + 1], x[3 * i + 2]), i => pushes[number[i]]);
            }

            var before = Known();
            Assert.True(before.Values.Distinct().Count() > 100);
            int taken = water.Take(new Vec3(side / 2, side / 2, side / 2), side, 37, 9.81, out _);
            var after = Known();
            Assert.Equal(before.Count - taken, after.Count);
            Assert.True(taken > 0);
            Assert.All(after, p => Assert.Equal(before[p.Key], p.Value));
        }

        [Fact]
        public void ALiquidIsAsManyLayersDeepWhereverItLies()
        {
            // 12 mm at 4 mm are three layers; laid at 17 mm, (29 − 17) / 4 came to 2.9999999 and two of them carried the mass of three
            int short1 = 0;
            for (int um = 0; um < 40000; um += 50)
            {
                double z = um * 1e-6;
                int n = LiquidBody.Lattice(new Vec3(0, 0, z), new Vec3(0.04, 0.04, z + 0.012), 0.004, _ => true).Count;
                if (n != 300) short1++;
            }

            Assert.Equal(0, short1);
        }

        [Fact]
        public void WaterAtRestPressesOnTheWallWithItsHydrostaticForce()
        {
            // 6 cm of water in a 6 × 6 cm tank: on one side wall F = ρ g D² L / 2.
            var scene = new PhysicsScene();
            double L = 0.06, t = 0.01, H = 0.10, D = 0.06, s = 0.004;
            var side = Wall(scene, new Vec3(-L / 2 - t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(L / 2 + t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(0, -L / 2 - t / 2, H / 2), new Vec3(L, t, H));
            Wall(scene, new Vec3(0, L / 2 + t / 2, H / 2), new Vec3(L, t, H));
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2, L / 2, D), s, _ => true));
            double expectedMass = 998.2 * L * L * D;
            var watch = Stopwatch.StartNew();
            var force = new List<double>();
            for (int i = 0; i < 1500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i >= 1000 && water.LastForces.TryGetValue(side, out var f)) force.Add(f.X);
            }

            double fx = force.Average(), exact = -998.2 * 9.81 * D * D * L / 2;
            _out.WriteLine($"{water.Count} particles ({water.TotalMass * 1000:F1} g, exact {expectedMass * 1000:F1} g) in {watch.Elapsed.TotalSeconds:F1} s: side force {fx:F4} N, hydrostatic {exact:F4} N ({(fx / exact - 1) * 100:+0.0;-0.0} %); interior ρ {water.MeanInteriorDensity:F1} kg/m³, max compression {water.MaxCompression * 100:F2} %");
            ValidationRecord.Row("liq.wall-force", Math.Abs(exact), Math.Abs(fx), "N", 4, 1);   // [d21-1b]
            ValidationRecord.Row("liq.density", 998.2, water.MeanInteriorDensity, "kg/m³", 1, 2);
            ValidationRecord.Cells("liq.compression", ValidationRecord.Cell.Of("0"), new ValidationRecord.Cell(water.MaxCompression * 100, "0.00", "", percentFirst: true), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(water.TotalMass / expectedMass, 0.999, 1.001);
            Assert.InRange(fx / exact, 0.95, 1.05);
            Assert.InRange(water.MeanInteriorDensity / 998.2, 0.99, 1.01);
            Assert.True(water.MaxCompression < 0.03, "the liquid stays incompressible within 3 %");
        }

        /// <summary>
        /// [kenar-gorus] Still water pushes what is held in it by the weight of what it displaces, and evenly. A neighbour round an edge was seen whole or not at all, and a particle's image in
        /// a face went out at an angle: each that came or went threw a particle off the body, and the push went up and down by a third, by over a half in a precise render's steps.
        /// </summary>
        [Theory]
        [InlineData("box", false)]
        [InlineData("cylinder", false)]
        [InlineData("box", true)]
        public void StillWaterPushesWhatIsHeldInItEvenly(string shape, bool precise)
        {
            const double s = 0.0045, L = 0.072, H = 0.045, wide = 0.027, tall = 0.018;
            var scene = new PhysicsScene { GroundEnabled = false };
            Wall(scene, new Vec3(0, 0, -0.005), new Vec3(L + 0.02, L + 0.02, 0.01));
            foreach (int at in new[] { -1, 1 })
            {
                Wall(scene, new Vec3(at * (L / 2 + 0.005), 0, 0.05), new Vec3(0.01, L + 0.02, 0.1));
                Wall(scene, new Vec3(0, at * (L / 2 + 0.005), 0.05), new Vec3(L, 0.01, 0.1));
            }

            var middle = new Vec3(0.001, 0.0007, 0.022);
            var held = new SceneBody { Shape = shape == "box" ? CollisionShape.Box(new Vec3(wide, wide, tall)) : CollisionShape.Cylinder(wide / 2, tall), Position = middle, IsStatic = true };
            scene.AddBody(held);
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false };
            if (precise) (water.CompressionTolerance, water.MaxStep, water.Iterations) = (0.01, 5e-4, 6);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2, L / 2, H), s, x => Math.Max(Math.Abs(x.X), Math.Abs(x.Y)) > wide / 2 + 0.002 || Math.Abs(x.Z - middle.Z) > tall / 2 + 0.002));
            var pushes = new List<double>();
            for (int i = 0; i < 900; i++)
            {
                water.Step(scene, 1e-3);
                if (i >= 500) pushes.Add(water.LastForces.TryGetValue(held, out var f) ? f.Z : 0);
            }

            double due = 998.2 * 9.81 * wide * wide * tall * (shape == "box" ? 1 : Math.PI / 4), mean = pushes.Average(), swing = Math.Sqrt(pushes.Average(f => (f - mean) * (f - mean)));
            _out.WriteLine($"{shape}{(precise ? ", precise" : "")}: pushed by {mean / due:0.000} of the displaced water's weight, ± {swing / due:0.000} from step to step");
            Assert.InRange(mean / due, 0.93, 1.09);
            Assert.InRange(swing / due, 0, precise ? 0.12 : 0.03);
        }

        /// <summary>
        /// [render] How water at rest presses on its tank's wall cell by cell (what the render colours a wetted surface with):
        /// the cells together carry the wall's whole force (1.09 N, hydrostatic 1.058), and the pressure grows with depth as
        /// ρ·g·d does: from 4 % under it to 13 % over in the lower two thirds (and its middle presses harder than its corners, where two walls'
        /// density maps overlap). The lowest cells, 2 to 10 mm over the floor, hold the lowest particles' push too, whose centres
        /// lie at 2 mm: the water's down to the floor. [sivi-yonsuz-basinc] Before the solver's pressure was the same every way
        /// the cells over them read 3–11 % too much and these 11 % too little.
        /// </summary>
        [Fact]
        public void TheWallsPressureMapIsHydrostatic()
        {
            var scene = new PhysicsScene();
            double L = 0.06, t = 0.01, H = 0.10, D = 0.06, s = 0.004;
            var side = Wall(scene, new Vec3(-L / 2 - t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(L / 2 + t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(0, -L / 2 - t / 2, H / 2), new Vec3(L, t, H));
            Wall(scene, new Vec3(0, L / 2 + t / 2, H / 2), new Vec3(L, t, H));
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2, L / 2, D), s, _ => true));
            var sums = new Dictionary<int, (double Push, double Area, double High)>();
            double total = 0, force = 0;
            int samples = 0;
            for (int i = 0; i < 1500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i < 1000 || i % 10 != 0) continue;
                samples++;
                force += water.LastForces.TryGetValue(side, out var f) ? f.X : 0;
                foreach (var c in water.PressureOn(side))
                {
                    total += c.Pressure * c.Area;
                    // the wall's face by depth, its whole width: each row of cells (binned from the wall's centre) its push over
                    // the area it wets, at that area's middle (a row of particles on the line between two rows of cells goes with either)
                    if (c.Normal.X < 0.7) continue;
                    int band = (int)Math.Floor((c.Position.Z - H / 2) / (2 * s));
                    sums.TryGetValue(band, out var b);
                    sums[band] = (b.Push + c.Pressure * c.Area * c.Normal.X, b.Area + c.Area, b.High + c.Area * c.Position.Z);
                }
            }

            total /= samples;
            force /= samples;
            _out.WriteLine($"the map's cells together {total:F4} N, the wall's force {Math.Abs(force):F4} N, hydrostatic {998.2 * 9.81 * D * D * L / 2:F4} N");
            var bands = new System.Collections.Generic.List<(double P, double Rgd)>();   // [d21-1b]
            double above = double.MaxValue;
            foreach (var kv in sums.OrderBy(k => k.Key))
            {
                double z = kv.Value.High / kv.Value.Area, p = kv.Value.Push / kv.Value.Area, rgd = 998.2 * 9.81 * Math.Max(0, D - z);
                _out.WriteLine($"  z {z * 1000:F1} mm: {p:F0} Pa (ρ·g·d {rgd:F0} Pa)");
                if (z > 0.003 && z < 0.04) bands.Add((p, rgd));
                if (z > 0.003 && z < 0.04) Assert.InRange(p, 0.85 * rgd, 1.15 * rgd);
                if (z > 0.003 && z < 0.05) Assert.True(p < above, "deeper presses harder");
                above = p;
            }

            {
                var ps = ValidationRecord.Nums("0", "Pa", " / ", bands.Select(b => b.P).ToArray());
                var rel = ValidationRecord.Nums("+0", "%", " / ", bands.Select(b => (b.P / b.Rgd - 1) * 100).ToArray());
                var (t1, t2) = (ValidationRecord.Num(total, "0.0000"), ValidationRecord.Num(Math.Abs(force), "0.0000"));
                var r0 = ValidationRecord.Num((total / Math.Abs(force) - 1) * 100, "+0");
                ValidationRecord.Cells("liq.wall-map", ValidationRecord.Cell.Of("duvarınki; ρ·g·d", "the wall's; ρ·g·d"),
                    ValidationRecord.Cell.Of($"{t1.Tr} / {t2.Tr} N; {ps.Text}", $"{t1.En} / {t2.En} N; {ps.English ?? ps.Text}"),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of($"{r0.Tr}; {rel.Text}", $"{r0.En}; {rel.English ?? rel.Text}"));
            }

            Assert.InRange(total, 0.99 * Math.Abs(force), 1.01 * Math.Abs(force));   // every push is on the map
        }

        /// <summary>
        /// [render] A glass of water at rest: its cells' push together carries the water's weight (to 0.2 %, under six nudges
        /// of a ten-millionth of a metre too), its floor presses ρ·g·H all across, in its middle as at its rim against the wall
        /// (296 and 286 Pa for 294), and a saved render keeps the map frame by frame. Each cell keeps the liquid's whole push:
        /// with only its part along the cell's normal kept, the corner's upward share was lost and the cells carried 96.98 %
        /// of the weight on Linux, under the 97 % this test then allowed. The middle once read 480–520 Pa: the map's cell key gave mirrored cells one key and booked their
        /// pushes as one; the rim read 186 Pa, its partly dry cells taken as wet all over.
        /// </summary>
        [Fact]
        public void AGlassFloorCarriesItsWaterAsItsPressureMapSaysAndARenderKeepsIt()
        {
            var w = new WorldDocument();
            const double ro = 0.035, height = 0.10, ri = ro - 0.0025 - 0.0005, depth = 0.03;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, depth, new WorldPose { Z = 0.0065 }, "PLA");
            water.Parameters["liquid"] = "water";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var l = p.Liquids.Single();
            var track = new RobotTwin.CoreSim.Analysis.PressureTrack();
            double floorP = 0, floorF = 0, load = 0;
            double middleF = 0, middleA = 0, rimF = 0, rimA = 0;
            int samples = 0;
            for (int i = 1; i <= 800; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 == 0) track.Add(i * 1e-3, p.LiquidPressures());
                if (i < 500 || i % 10 != 0) continue;
                samples++;
                var cells = p.LiquidPressureOn(glass.Id);
                load += cells.Sum(c => c.Pressure * c.Area * c.Normal.Z);   // what holds the water up
                // the floor's cells by place (6 mm up): in its corner with the wall they are pressed up and out at once
                var floor = cells.Where(c => c.Position.Z < 0.008 && c.Normal.Z > 0.5).ToList();   // (the wall's foot is the wall's)
                double up = floor.Sum(c => c.Pressure * c.Area * c.Normal.Z);
                floorF += up;
                floorP += up / (Math.PI * ri * ri);
                foreach (var c in floor)
                {
                    double rc = Math.Sqrt(c.Position.X * c.Position.X + c.Position.Y * c.Position.Y);
                    if (rc < 0.01)
                    {
                        middleF += c.Pressure * c.Area * c.Normal.Z;   // what the floor carries there
                        middleA += c.Area;
                    }
                    else if (rc > 0.025)
                    {
                        rimF += c.Pressure * c.Area * c.Normal.Z;
                        rimA += c.Area;
                    }
                }
            }

            floorP /= samples;
            floorF /= samples;
            load /= samples;
            double middleP = middleF / middleA, rimP = rimF / rimA;
            double weight = l.Body.TotalMass * 9.81, rgh = 998.2 * 9.81 * depth;
            _out.WriteLine($"floor's mean {floorP:F0} Pa (ρ·g·H {rgh:F0} Pa), its middle {middleP:F0} Pa, its rim {rimP:F0} Pa; the floor's cells {floorF:F3} N, all the cells' upward push {load:F3} N (the water's weight {weight:F3} N)");
            ValidationRecord.Cells("liq.glass-load", ValidationRecord.Text("{0} N; {1} Pa", "{0} N; {1} Pa", ValidationRecord.Num(weight, "0.000"), ValidationRecord.Num(rgh, "0")),   // [d21-1b]
                ValidationRecord.Text("{0} N; {1} Pa", "{0} N; {1} Pa", ValidationRecord.Num(load, "0.000"), ValidationRecord.Num(floorP, "0")),
                ValidationRecord.Text("{0} N; {1} Pa", "{0} N; {1} Pa", ValidationRecord.Num(load - weight, "+0.000"), ValidationRecord.Num(floorP - rgh, "+0")),
                ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((load / weight - 1) * 100, "+0.0"), ValidationRecord.Num((floorP / rgh - 1) * 100, "+0.0")));
            ValidationRecord.Cells("liq.glass-floor", ValidationRecord.Text("{0} Pa; {0} Pa", "{0} Pa; {0} Pa", ValidationRecord.Num(rgh, "0")),
                ValidationRecord.Text("{0} Pa; {1} Pa", "{0} Pa; {1} Pa", ValidationRecord.Num(middleP, "0"), ValidationRecord.Num(rimP, "0")),
                ValidationRecord.Text("{0} Pa; {1} Pa", "{0} Pa; {1} Pa", ValidationRecord.Num(middleP - rgh, "+0"), ValidationRecord.Num(rimP - rgh, "+0")),
                ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((middleP / rgh - 1) * 100, "+0.0"), ValidationRecord.Num((rimP / rgh - 1) * 100, "+0.0")));
            Assert.InRange(load, 0.99 * weight, 1.01 * weight);
            Assert.InRange(floorP, 0.9 * rgh, 1.1 * rgh);
            Assert.InRange(middleP, 0.92 * rgh, 1.08 * rgh);   // the floor presses evenly: ρ·g·H in its middle
            Assert.InRange(rimP, 0.92 * rgh, 1.08 * rgh);   // and at its rim, where it meets the wall

            var r = new RobotTwin.CoreSim.Analysis.AnalysisResult { Pressure = track };
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-pressure-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = RobotTwin.CoreSim.Analysis.AnalysisResult.Load(path).Pressure!;
                Assert.Equal(track.Times, back.Times);
                for (int f = 0; f < track.Frames.Count; f++)
                {
                    Assert.Equal(track.Frames[f].Length, back.Frames[f].Length);
                    for (int k = 0; k < track.Frames[f].Length; k++)
                    {
                        Assert.Equal(track.Frames[f][k].ObjectId, back.Frames[f][k].ObjectId);
                        Assert.Equal(track.Frames[f][k].Pressure, back.Frames[f][k].Pressure);
                        Assert.True((track.Frames[f][k].Position - back.Frames[f][k].Position).Length < 1e-6);
                    }
                }

                Assert.Equal(glass.Id, back.Frames[^1][0].ObjectId);
                Assert.Equal(3, back.FrameAt(0.45));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// [liquid] A minute of a liquid: a column of water let go in one half of a closed tank sloshes and settles, and through
        /// it every particle stays (its mass exact), none leaves the tank, its interior stays at its rest density and, at rest
        /// again, it stands as high as its volume over the tank's floor.
        /// </summary>
        [Fact]
        public void AMinuteOfSloshingKeepsTheWatersMassAndVolume()
        {
            var scene = new PhysicsScene();
            double L = 0.08, t = 0.01, H = 0.12, s = 0.004;
            Wall(scene, new Vec3(-L / 2 - t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(L / 2 + t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(scene, new Vec3(0, -L / 2 - t / 2, H / 2), new Vec3(L, t, H));
            Wall(scene, new Vec3(0, L / 2 + t / 2, H / 2), new Vec3(L, t, H));
            Wall(scene, new Vec3(0, 0, H + t / 2), new Vec3(L + 2 * t, L + 2 * t, t));   // a lid: a closed tank
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(0, L / 2, 0.06), s, _ => true));   // a 6 cm column in one half
            int count = water.Count;
            double mass = water.TotalMass, volume = mass / 998.2;
            var watch = Stopwatch.StartNew();
            double worstDensity = 0, sloshed = 0;
            for (int i = 1; i <= 60000; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 1000 != 0) continue;
                if (i > 5000) worstDensity = Math.Max(worstDensity, Math.Abs(water.MeanInteriorDensity / 998.2 - 1));
                sloshed = Math.Max(sloshed, water.KineticEnergy());
            }

            var (lo, hi) = water.Bounds();
            // the surface at rest: the highest particles of the middle columns, half a spacing over their centres
            var heights = new List<double>();
            for (int i = 0; i < water.Count; i++)
            {
                var q = water.Position(i);
                if (Math.Abs(q.X) < L / 4 && Math.Abs(q.Y) < L / 4) heights.Add(q.Z);
            }

            heights.Sort();
            double surface = heights.Skip(heights.Count - 20).Average() + s / 2, level = volume / (L * L);
            _out.WriteLine($"60 s in {watch.Elapsed.TotalSeconds:F0} s: {water.Count} of {count} particles, {water.TotalMass * 1000:F2} of {mass * 1000:F2} g; inside the tank {lo.X * 1000:F1}…{hi.X * 1000:F1} × {lo.Y * 1000:F1}…{hi.Y * 1000:F1} × {lo.Z * 1000:F1}…{hi.Z * 1000:F1} mm; " +
                           $"interior density off by {worstDensity * 100:F2} % at most after 5 s; at rest the surface {surface * 1000:F1} mm (its volume over the floor {level * 1000:F1} mm); kinetic energy now {water.KineticEnergy():E1} J (sloshing {sloshed:E1})");
            Assert.Equal(count, water.Count);
            Assert.Equal(mass, water.TotalMass, 12);
            Assert.True(lo.X > -L / 2 - 1e-3 && hi.X < L / 2 + 1e-3 && lo.Y > -L / 2 - 1e-3 && hi.Y < L / 2 + 1e-3 && hi.Z < H, "none left the tank");
            Assert.True(worstDensity < 0.01, "its interior stays at its rest density");
            Assert.InRange(surface, 0.97 * level, 1.03 * level);
            ValidationRecord.Cells("liq.slosh", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text(water.TotalMass == mass ? "{0} / {1}; kesin; en çok {2}; {3} mm" : "{0} / {1}; kütle değişti; en çok {2}; {3} mm",
                    water.TotalMass == mass ? "{0} / {1}; exact; {2} at most; {3} mm" : "{0} / {1}; mass changed; {2} at most; {3} mm",
                    ValidationRecord.Num(water.Count, "0"), ValidationRecord.Num(count, "0"), ValidationRecord.Pct(worstDensity * 100, "0.00"), ValidationRecord.Num(surface * 1000, "0.0")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((surface / level - 1) * 100, "+0.0", "", true));
            Assert.True(water.KineticEnergy() < 1e-3 * sloshed, "and it has come to rest");
        }

        /// <summary>
        /// [liquid] A minute of a liquid kept moving: a closed tank rocked 10 mm either way once a second sloshes its water all
        /// the time, and through it every particle stays in the tank, its interior at its rest density; stopped, it settles
        /// as high as its volume over the floor.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void AMinuteOfRockingKeepsTheWatersMassAndVolume()
        {
            var scene = new PhysicsScene();
            // [ci] 8 mm particles: what it checks is the whole minute, not the resolution (at 5 mm, 8 min on Linux)
            double L = 0.08, t = 0.01, H = 0.12, s = 0.008, amp = 0.01, w = 2 * Math.PI;
            var walls = new List<SceneBody>
            {
                Wall(scene, new Vec3(-L / 2 - t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H)),
                Wall(scene, new Vec3(L / 2 + t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H)),
                Wall(scene, new Vec3(0, -L / 2 - t / 2, H / 2), new Vec3(L, t, H)),
                Wall(scene, new Vec3(0, L / 2 + t / 2, H / 2), new Vec3(L, t, H)),
                Wall(scene, new Vec3(0, 0, H + t / 2), new Vec3(L + 2 * t, L + 2 * t, t)),
            };
            foreach (var b in walls) b.IsKinematic = true;
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2, L / 2, 0.03), s, _ => true));
            int count = water.Count;
            double mass = water.TotalMass, volume = mass / 998.2;
            var watch = Stopwatch.StartNew();
            double worstDensity = 0, slowest = double.MaxValue, offset = 0;
            for (int i = 1; i <= 70000; i++)
            {
                double time = i * 1e-3, v = i <= 60000 ? amp * w * Math.Cos(w * time) : 0;
                foreach (var b in walls) b.Velocity = new Vec3(v, 0, 0);
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                offset = walls[0].Position.X + L / 2 + t / 2;
                if (i % 1000 != 0 || i > 60000) continue;
                worstDensity = Math.Max(worstDensity, Math.Abs(water.MeanInteriorDensity / 998.2 - 1));
                if (i > 2000) slowest = Math.Min(slowest, water.KineticEnergy());
                var (lo, hi) = water.Bounds();
                Assert.True(lo.X > -L / 2 + offset - 1e-3 && hi.X < L / 2 + offset + 1e-3 && hi.Z < H, $"none left the tank at {time:F0} s");
            }

            var heights = new List<double>();
            for (int i = 0; i < water.Count; i++)
            {
                var q = water.Position(i);
                if (Math.Abs(q.X - offset) < L / 4 && Math.Abs(q.Y) < L / 4) heights.Add(q.Z);
            }

            heights.Sort();
            // twice as high as its middle: of three layers of particles the topmost alone tell the surface to a fifth of a spacing
            double surface = 2 * Enumerable.Range(0, water.Count).Average(i => water.Position(i).Z), level = volume / (L * L);
            _out.WriteLine($"60 s rocking + 10 s still, in {watch.Elapsed.TotalSeconds:F0} s: {water.Count} of {count} particles; interior density off by {worstDensity * 100:F2} % at most; " +
                           $"never still (the least kinetic energy while rocked {slowest:E1} J); at rest the surface {surface * 1000:F1} mm by its middle, {(heights.Skip(heights.Count - 20).Average() + s / 2) * 1000:F1} by its topmost particles (its volume over the floor {level * 1000:F1} mm); the tank {offset * 1000:F2} mm off where it began");
            Assert.Equal(count, water.Count);
            Assert.Equal(mass, water.TotalMass, 12);
            Assert.True(worstDensity < 0.01, "its interior stays at its rest density while it sloshes");
            ValidationRecord.Cells("liq.rock", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1}; en çok {2}; {3} mm", "{0} / {1}; {2} at most; {3} mm",
                    ValidationRecord.Num(water.Count, "0"), ValidationRecord.Num(count, "0"), ValidationRecord.Pct(worstDensity * 100, "0.00"), ValidationRecord.Num(surface * 1000, "0.0")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((surface / level - 1) * 100, "+0.0", "", true));
            Assert.True(slowest > 1e-7, "it sloshed the whole minute");
            Assert.InRange(surface, 0.97 * level, 1.03 * level);
        }

        [Fact]
        public void AFreeTankFeelsTheWeightOfItsWaterAndStaysPut()
        {
            var scene = new PhysicsScene();
            double L = 0.06, t = 0.005, H = 0.08, s = 0.004;
            CollisionShape Piece(Vec3 c, Vec3 size)
            {
                var h = size * 0.5;
                var pts = new List<Vec3>();
                foreach (double x in new[] { -h.X, h.X })
                foreach (double y in new[] { -h.Y, h.Y })
                foreach (double z in new[] { -h.Z, h.Z })
                    pts.Add(c + new Vec3(x, y, z));
                return CollisionShape.ConvexHull(pts, 8);
            }

            var tank = new SceneBody { Shape = CollisionShape.Box(new Vec3(L + 2 * t, L + 2 * t, H)), Position = new Vec3(0, 0, H / 2), Mass = 0.15 };
            tank.Pieces = new[]
            {
                Piece(new Vec3(0, 0, -H / 2 + t / 2), new Vec3(L + 2 * t, L + 2 * t, t)),
                Piece(new Vec3(-L / 2 - t / 2, 0, t / 2), new Vec3(t, L + 2 * t, H - t)),
                Piece(new Vec3(L / 2 + t / 2, 0, t / 2), new Vec3(t, L + 2 * t, H - t)),
                Piece(new Vec3(0, -L / 2 - t / 2, t / 2), new Vec3(L, t, H - t)),
                Piece(new Vec3(0, L / 2 + t / 2, t / 2), new Vec3(L, t, H - t))
            };
            scene.AddBody(tank);
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, t), new Vec3(L / 2, L / 2, t + 0.05), s, _ => true));
            var fz = new List<double>();
            for (int i = 0; i < 1500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i >= 1000 && water.LastForces.TryGetValue(tank, out var f)) fz.Add(f.Z);
            }

            double weight = water.TotalMass * 9.81, mean = -fz.Average();
            _out.WriteLine($"force of the water on the tank {mean:F4} N, its weight {weight:F4} N ({(mean / weight - 1) * 100:+0.0;-0.0} %); tank moved {Math.Abs(tank.Position.Z - H / 2) * 1000:F3} mm");
            ValidationRecord.Row("liq.free-tank", weight, mean, "N", 4, 1);   // [d21-1b]
            Assert.InRange(mean / weight, 0.99, 1.01);   // [sivi-uyku-itis]
            Assert.True(Math.Abs(tank.Position.Z - H / 2) < 0.001, "the tank stays on the floor");
            Assert.True(tank.Velocity.Length < 0.01);
        }

        [Fact]
        public void AFreeTankOfWaterAtRestFallsAsleepAndWakesWhenPushed()
        {
            // A position-based liquid at rest quivers by about g·h² a step, a "speed" of ~10 mm/s that never dies away:
            // rest is judged by where the particles stay, and the tank's floor corners no longer push a still particle
            // a different way every step.
            var scene = new PhysicsScene { SleepEnabled = true };
            double L = 0.06, t = 0.005, H = 0.08, s = 0.004;
            CollisionShape Piece(Vec3 c, Vec3 size)
            {
                var h = size * 0.5;
                var pts = new List<Vec3>();
                foreach (double x in new[] { -h.X, h.X })
                foreach (double y in new[] { -h.Y, h.Y })
                foreach (double z in new[] { -h.Z, h.Z })
                    pts.Add(c + new Vec3(x, y, z));
                return CollisionShape.ConvexHull(pts, 8);
            }

            var tank = new SceneBody { Shape = CollisionShape.Box(new Vec3(L + 2 * t, L + 2 * t, H)), Position = new Vec3(0, 0, H / 2), Mass = 0.15 };
            tank.Pieces = new[]
            {
                Piece(new Vec3(0, 0, -H / 2 + t / 2), new Vec3(L + 2 * t, L + 2 * t, t)),
                Piece(new Vec3(-L / 2 - t / 2, 0, t / 2), new Vec3(t, L + 2 * t, H - t)),
                Piece(new Vec3(L / 2 + t / 2, 0, t / 2), new Vec3(t, L + 2 * t, H - t)),
                Piece(new Vec3(0, -L / 2 - t / 2, t / 2), new Vec3(L, t, H - t)),
                Piece(new Vec3(0, L / 2 + t / 2, t / 2), new Vec3(L, t, H - t))
            };
            scene.AddBody(tank);
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, t), new Vec3(L / 2, L / 2, t + 0.05), s, _ => true));
            LiquidBody.SettleTrace = (k, worst, mean) => _out.WriteLine($"  {k} steps: most {worst * 1000:F3} mm, mean {mean * 1000:F4} mm");
            water.Settle(scene);
            LiquidBody.SettleTrace = null;
            _out.WriteLine($"settled in {water.LastSettleSeconds:F3} s");
            Assert.True(water.LastSettleSeconds < 0.39, "a still tank of water lies still before the 0.4 s limit (the rest is judged by where the particles went)");
            int asleepAt = -1;
            for (int i = 0; i < 4000 && asleepAt < 0; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 250 == 0) _out.WriteLine($"{i * 1e-3:F2} s  fastest particle {water.LastMaxSpeed * 1000:F1} mm/s, tank asleep {scene.IsSleeping(tank)}, liquid asleep {water.Asleep}");
                if (water.Asleep && scene.IsSleeping(tank)) asleepAt = i;
            }

            _out.WriteLine($"liquid and tank asleep after {asleepAt * 1e-3:F2} s");
            Assert.True(asleepAt > 0, "a tank of water left alone falls asleep, liquid and all");
            // Asleep, the tank still carries the water's weight.
            double weight = water.TotalMass * 9.81, fz = -water.LastForces[tank].Z;
            _out.WriteLine($"push on the tank while asleep {fz:F4} N, the water's weight {weight:F4} N");
            Assert.InRange(fz / weight, 0.97, 1.03);
            for (int i = 0; i < 200; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }

            Assert.True(water.Asleep, "and it stays asleep");
            // A container quivering by a micrometre (a servo holding it) leaves it asleep.
            var home = tank.Position;
            for (int i = 0; i < 100; i++)
            {
                tank.Position = home + new Vec3((i % 2 == 0 ? 1 : -1) * 1e-6, 0, 0);
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }

            Assert.True(water.Asleep, "a micrometre's quiver of its container leaves it asleep");
            // Pushed, it wakes and moves with the tank.
            scene.Wake(tank);
            tank.Velocity = new Vec3(0.2, 0, 0);
            scene.Step(1e-3);
            water.Step(scene, 1e-3);
            scene.Step(1e-3);
            water.Step(scene, 1e-3);
            _out.WriteLine($"after the push: liquid asleep {water.Asleep}, {water.LastSubsteps} substeps");
            Assert.False(water.Asleep);
        }

        [Fact]
        public void ADamBreakFrontRunsLikeMartinAndMoyce()
        {
            // Martin & Moyce (1952), column a wide and 2a high: front Z = x/a against T = t·√(2g/a).
            var scene = new PhysicsScene();
            double a = 0.05715, W = 0.03, t = 0.01, Lc = 0.4, H = 0.2, s = 0.004;
            Wall(scene, new Vec3(-t / 2, W / 2, H / 2), new Vec3(t, W + 2 * t, H));
            Wall(scene, new Vec3(Lc + t / 2, W / 2, H / 2), new Vec3(t, W + 2 * t, H));
            Wall(scene, new Vec3(Lc / 2, -t / 2, H / 2), new Vec3(Lc, t, H));
            Wall(scene, new Vec3(Lc / 2, W + t / 2, H / 2), new Vec3(Lc, t, H));
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(Vec3.Zero, new Vec3(a, W, 2 * a), s, _ => true));
            double[] refT = { 0.84, 1.43, 1.98, 2.51, 2.98 };
            double[] refZ = { 1.22, 1.67, 2.33, 3.00, 3.67 };
            double scale = Math.Sqrt(2 * 9.81 / a);
            var fronts = new System.Collections.Generic.List<double>();   // [d21-1b]
            int next = 0;
            double worst = 0;
            for (int i = 0; i < 400 && next < refT.Length; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if ((i + 1) * 1e-3 * scale < refT[next]) continue;
                var xs = Enumerable.Range(0, water.Count).Select(water.Position).Where(p => p.Z < 0.02).Select(p => p.X).OrderBy(x => x).ToList();
                double front = (xs[xs.Count - 3] + s / 2) / a;
                double dev = front / refZ[next] - 1;
                worst = Math.Max(worst, Math.Abs(dev));
                fronts.Add(front);
                _out.WriteLine($"T {refT[next]:F2}: Z {front:F2}, Martin & Moyce {refZ[next]:F2} ({dev * 100:+0.0;-0.0} %)");
                next++;
            }

            if (fronts.Count == refZ.Length)
            {
                var devs = fronts.Select((f, k) => (f / refZ[k] - 1) * 100).ToArray();
                ValidationRecord.Cells("liq.dam-break", ValidationRecord.Text("{0} … {1}", "{0} … {1}", ValidationRecord.Num(refZ[0], "0.00"), ValidationRecord.Num(refZ[^1], "0.00")),
                    ValidationRecord.Text("{0} … {1}", "{0} … {1}", ValidationRecord.Num(fronts[0], "0.00"), ValidationRecord.Num(fronts[^1], "0.00")), ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Text("{0} … {1} %", "{0} … {1} %", ValidationRecord.Num(devs.Min(), "+0.0"), ValidationRecord.Num(devs.Max(), "+0.0")));
            }

            Assert.Equal(refT.Length, next);
            Assert.True(worst < 0.12, "the surge front within 12 % of the experiment (its gate was pulled, not removed at once)");
        }

        /// <summary>
        /// [liquid] A steel block let go on the surface of a glass of water sinks to its floor and stays in the glass, and the
        /// water it lands on stays in it too. The particles caught between the block and the floor were pushed out of one into
        /// the other each substep, and each push-out became speed and a push back: one left at 27 m/s and the block leapt out.
        /// The water squeezed out from under it then surged up the glass's wall and left it (to 151 mm on Linux, 200 mm in one
        /// of eight runs nudged by 10⁻⁷ m) until the sub-particle turbulence spread the jet into the water round it. The film
        /// it lands on, thinner than a particle, now holds it back as water does ([f-sikisma-filmi]), and a particle the face
        /// swept past and put back in front of it pushes only with what stops it: it bounces 0.0 mm. [sivi-genis-cekim] The hollow it leaves in the water
        /// closes over it and throws up a drop or two from the middle, at 1.6–4 m/s to 90–110 mm, now and then over the rim.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ABlockSinkingOntoTheFloorOfAGlassStaysInIt()
        {
            // [malzeme-sicaklik] Four runs nudged by 10⁻⁷ m, each judged, the median recorded. A particle caught under the
            // landing block used to push it with its whole move back in front of the face: in 32 such runs it bounced 0–5 mm,
            // but 20.2 mm once and 43.6 mm once, its water 846 mm up at 9.2 m/s (the block sent back up at 1 m/s after landing
            // at 0.5). Only what stops the particle is a push now: in the same 32 runs it bounced 0.0 mm, its water at most
            // 85 mm up, at most 3.6 m/s.
            var runs = new (double Bounce, double Highest, double Fastest)[4];
            for (int k = 0; k < runs.Length; k++)
            {
                var w = new WorldDocument();
                const double ro = 0.035, height = 0.10, ri = ro - 0.0025 - 0.0005;
                var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
                glass.IsStatic = true;
                glass.Parameters["tube.wall"] = "0.0025";
                glass.Parameters["tube.bottom"] = "0.006";
                var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.05, new WorldPose { Z = 0.0065 }, "PLA");
                water.Parameters["liquid"] = "water";
                var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.065, X = 1e-7 * k }, "steel");
                block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                var l = p.Liquids.Single().Body;
                double highest = 0, fastest = 0, bounce = 0, landed = double.NaN;
                int all = l.Count;
                for (int i = 0; i < 800; i++)
                {
                    p.Advance(1e-3, null);
                    var at = p.PoseOf(block.Id)!.Value.Position;
                    Assert.True(Math.Abs(at.X) < ri && Math.Abs(at.Y) < ri, "the block stays in the glass");
                    if (double.IsNaN(landed) && at.Z < 0.012) landed = at.Z;
                    if (!double.IsNaN(landed)) bounce = Math.Max(bounce, at.Z - landed);
                    for (int j = 0; j < l.Count; j++)
                    {
                        highest = Math.Max(highest, l.Position(j).Z);
                        if (i > 50) fastest = Math.Max(fastest, l.Velocity(j).Length);
                    }
                }

                _out.WriteLine($"nudge {k}: landed at {landed * 1000:F1} mm, bounced {bounce * 1000:F1} mm; water at most {highest * 1000:F0} mm up, fastest {fastest:F2} m/s");
                Assert.False(double.IsNaN(landed), "the block reaches the floor");
                Assert.True(fastest < 5, "a splash squeezed out from under it, not a shot");
                int inside = Enumerable.Range(0, l.Count).Count(j => l.Position(j) is var q && q.Z < height && Math.Sqrt(q.X * q.X + q.Y * q.Y) < ro);
                Assert.True(inside >= all - 2, $"the water stays in the glass but for a drop thrown over its rim: {inside} of {all}");
                Assert.True(highest < 2 * height, "a drop thrown up where the water closes over it, not a shot");
                Assert.True(bounce < 0.001, "the water under it takes its landing");
                runs[k] = (bounce, highest, fastest);
            }

            var median = runs.OrderBy(r => r.Bounce + r.Highest).ElementAt(1);
            ValidationRecord.Cells("liq.block-glass", ValidationRecord.Cell.Of("bardakta kalır", "stays in the glass"),   // [d21-1b]
                ValidationRecord.Text("{0} mm / {1} m/s / {2} mm (10⁻⁷ m dürtülmüş dört koşunun ortancası)", "{0} mm / {1} m/s / {2} mm (the median of four runs nudged by 10⁻⁷ m)",
                    ValidationRecord.Num(median.Bounce * 1000, "0.0"), ValidationRecord.Num(median.Fastest, "0.0"), ValidationRecord.Num(median.Highest * 1000, "0")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
        }

        [Fact]
        public void ALiquidStartsAtRestWithItsExactMass()
        {
            var w = WorldExamples.GlassPour(PartLibrary.Default);
            var physics = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var water = physics.Liquids.Single();
            double exact = water.Body.Kind.DensityAt(w.Environment.AmbientC) * WorldPhysics.LiquidVolume(water.Object);   // [shared] at the room's temperature (25 °C: 997.0 kg/m³)
            _out.WriteLine($"{water.Body.Count} particles, {water.Body.TotalMass * 1000:F2} g (ρV = {exact * 1000:F2} g), kinetic energy {water.Body.KineticEnergy():E2} J");
            ValidationRecord.Row("liq.start-mass", exact * 1000, water.Body.TotalMass * 1000, "g", 2, 0);   // [d21-1b]
            Assert.InRange(water.Body.TotalMass / exact, 0.9999, 1.0001);
            Assert.Equal(0, water.Body.KineticEnergy());
            for (int i = 0; i < 200; i++) physics.Advance(1e-3, null);
            double vrms = Math.Sqrt(2 * water.Body.KineticEnergy() / water.Body.TotalMass);
            double vmax = Enumerable.Range(0, water.Body.Count).Max(i => water.Body.Velocity(i).Length);
            _out.WriteLine($"after 0.2 s: rms speed {vrms * 1000:F1} mm/s, fastest particle {vmax * 1000:F1} mm/s, max compression {water.Body.MaxCompression * 100:F2} %");
            // The glass hangs on an unpowered servo here: what is left is a gentle slosh, not the splash of water poured in
            // at the start; the water stays at its density and in the glass.
            ValidationRecord.Cells("liq.start-rest", ValidationRecord.Cell.Of("0 / 0"),   // [d21-1b]
                ValidationRecord.Text("{0} mm/s / {1}", "{0} mm/s / {1}", ValidationRecord.Num(vrms * 1000, "0.0"), ValidationRecord.Pct(water.Body.MaxCompression * 100, "0.00")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(vrms < 0.03, "no splash when the world starts: the water was poured to rest beforehand");
            Assert.True(water.Body.MaxCompression < 0.02, "and it is not squeezed");
            var (lo, hi) = water.Body.Bounds();
            Assert.True(hi.Z - lo.Z < 0.075 && lo.Z > 0.08, "all of it still in the glass");
        }

        [Esp32Fact]
        public void TheGlassOfWaterIsPouredIntoTheBowl()
        {
            var w = WorldExamples.GlassPour(PartLibrary.Default);
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-glass-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var r = new WorldRunner(w, options);
            var liquid = r.Physics!.Liquids.Single().Body;
            var glass = w.Objects.First(o => o.Name == "Bardak");
            var bowl = w.Objects.First(o => o.Name == "Kâse");
            int start = liquid.Count;
            double mass = liquid.TotalMass;
            var watch = Stopwatch.StartNew();
            double maxTilt = 0;
            for (int i = 0; i < 110; i++)
            {
                r.Step(0.1);
                r.TryGetBody(glass.Id, out var g);
                double tilt = Math.Acos(Math.Max(-1, Math.Min(1, g.Orientation.Rotate(Vec3.UnitZ).Z))) * 180 / Math.PI;
                maxTilt = Math.Max(maxTilt, tilt);
                if (i % 10 == 9)
                {
                    var com = liquid.CentreOfMass();
                    _out.WriteLine($"t {(i + 1) * 0.1:F1} s: glass tilted {tilt:F0}°, water centre ({com.X * 1000:F0}, {com.Y * 1000:F0}, {com.Z * 1000:F0}) mm, {liquid.LastSubsteps} substeps, {watch.Elapsed.TotalSeconds:F0} s");
                }
            }

            r.TryGetBody(bowl.Id, out var b);
            double rb = 0.075 - 0.003;
            int inBowl = Enumerable.Range(0, liquid.Count).Select(liquid.Position).Count(p =>
                Math.Sqrt((p.X - b.Position.X) * (p.X - b.Position.X) + (p.Y - b.Position.Y) * (p.Y - b.Position.Y)) < rb && p.Z < b.Position.Z + 0.02 + 0.01);
            string serial = string.Concat(r.ReadSerial(null, false).Values);
            _out.WriteLine($"{inBowl} of {start} particles in the bowl ({inBowl * 100.0 / start:F0} %), mass kept {liquid.TotalMass / mass * 100:F1} %, largest tilt {maxTilt:F0}°; serial: {serial.Replace("\n", " | ")}");
            Assert.Contains("Bitti", serial);
            Assert.True(maxTilt > 75, "the servo tips the glass");
            Assert.Equal(start, liquid.Count);
            ValidationRecord.Cells("liq.pour", ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell(inBowl * 100.0 / start, "0", "", percentFirst: true), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.True(inBowl > 0.6 * start, "most of the water ends up in the bowl");
        }
    }
}
