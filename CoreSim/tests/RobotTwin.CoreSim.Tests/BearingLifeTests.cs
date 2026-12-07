using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rulman-asinma] A rolling bearing's life in the world (ISO 281): the equivalent load from the radial and axial loads by
    /// the deep groove ball bearing's X/Y table, L10 = (C/P)³ million revolutions, a varying load summed by Palmgren–Miner
    /// to the cube mean ISO 281 takes for it, and a shaft standing in a 608 (SKF: C 3.45 kN, C0 1.37 kN) turning under its
    /// own weight.
    /// </summary>
    public class BearingLifeTests
    {
        private readonly ITestOutputHelper _out;

        public BearingLifeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheEquivalentLoadFollowsTheDeepGrooveTable()
        {
            Assert.Equal(1000, BearingLife.EquivalentLoad(1000, 0, 1370));
            Assert.Equal(1000, BearingLife.EquivalentLoad(1000, 100, 1370));   // F_a/C0 0.073: e 0.27, F_a/F_r 0.1 under it
            // F_a/C0 = 500/1370 = 0.365, between 0.28 (e 0.38, Y 1.15) and 0.42 (e 0.42, Y 1.04); F_a/F_r 0.5 past e
            double t = (500.0 / 1370 - 0.28) / 0.14, y = 1.15 + t * (1.04 - 1.15);
            Assert.Equal(0.56 * 1000 + y * 500, BearingLife.EquivalentLoad(1000, 500, 1370), 9);
            Assert.Equal(2.30 * 10, BearingLife.EquivalentLoad(0, 10, 1370), 9);   // a thrust alone, light: Y at its largest
            Assert.Equal(Math.Max(1000, 0.6 * 1000 + 0.5 * 500), BearingLife.StaticLoad(1000, 500));
        }

        [Fact]
        public void AVaryingLoadUsesTheLifeAsItsCubeMean()
        {
            const double C = 3450, C0 = 1370;
            var b = new BearingLife("J", "B", "608", C, C0, null!);
            for (int k = 0; k < 1000; k++) b.Add(500, 0, 2 * Math.PI, 0.01);    // 1000 revolutions at 500 N
            for (int k = 0; k < 3000; k++) b.Add(1000, 0, 2 * Math.PI, 0.01);   // 3000 at 1000 N
            double mean = Math.Cbrt((Math.Pow(500, 3) * 1000 + Math.Pow(1000, 3) * 3000) / 4000);
            _out.WriteLine($"mean load {b.MeanLoad:0.000} N (cube mean {mean:0.000}), L10 {b.LifeRevolutions / 1e6:0.0000} million revolutions, {b.LifeHours:0.00} h at 100 rev/s");
            Assert.Equal(mean, b.MeanLoad, 6);
            Assert.Equal(Math.Pow(C / mean, 3) * 1e6, b.LifeRevolutions, 0);
            Assert.Equal(Math.Pow(C / mean, 3) * 1e6 / 100 / 3600, b.LifeHours, 6);   // 100 rev/s
            Assert.Equal(4000 / (Math.Pow(C / mean, 3) * 1e6), b.Damage, 15);
        }

        /// <summary>
        /// [rulman-asinma] An LM8UU driven along a level rod (ISO 14728-1, Misumi's C 265 N for 50 km): the load across the rod is
        /// its own weight, its travel the drive's, and its life 50 km·(C/P)³.
        /// </summary>
        [Fact]
        public void ALinearBearingRunsItsLifeAlongItsRod()
        {
            var w = new WorldDocument();
            var rod = DriveParts.Add(w, "shaft-8-300", new WorldPose { Z = 0.05, Pitch = 90 });
            rod.IsStatic = true;
            var lm = DriveParts.Add(w, "lm8uu", new WorldPose { Z = 0.05, Pitch = 90 });
            DriveAssembly.Assemble(w);
            _out.WriteLine(string.Join("; ", w.Joints.Select(j => j.Kind + " " + j.ObjectA + "–" + j.ObjectB)));
            var slider = w.Joints.Single(j => j.Kind == WorldJointKind.Slider);
            slider.Drive = WorldJoint.DriveSpeedMode;
            slider.DriveTarget = 0.05;   // m/s
            slider.DriveForce = 5;
            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
            while (runner.Time < 1 - 1e-6) runner.Step(0.01);

            var life = runner.Physics!.LinearBearingLives.Single();
            double weight = runner.Physics.Scene.Bodies.Single(x => x.Id == lm.Id).Mass * 9.80665;
            _out.WriteLine($"load {life.Load:0.0000} N (m·g {weight:0.0000} N), travel {life.Travel * 1000:0.0} mm, damage {life.Damage:E4}, L10 {life.LifeTravel / 1000:E4} km");
            Assert.Equal((265.0, 380.0), (life.DynamicRating, life.StaticRating));
            Assert.InRange(life.Load / weight, 0.99, 1.01);
            Assert.InRange(life.Travel, 0.045, 0.0501);   // 50 mm/s for a second, from rest
            Assert.InRange(life.LifeTravel / (Math.Pow(265 / weight, 3) * 50_000), 0.97, 1.03);
        }

        [Fact]
        public void AShaftStandingInA608UsesItsLifeUnderItsWeight()
        {
            var w = new WorldDocument();
            var shaft = DriveParts.Add(w, "shaft-8-100", new WorldPose { Z = 0.02 });
            var bearing = DriveParts.Add(w, "bearing-608zz", new WorldPose { Z = 0.025 });
            bearing.IsStatic = true;
            DriveAssembly.Assemble(w);
            var hinge = w.Joints.Single(j => j.Kind == WorldJointKind.Hinge);
            hinge.Drive = WorldJoint.DriveSpeedMode;
            hinge.DriveTarget = 3600;   // °/s: 600 rpm
            hinge.DriveForce = 1;
            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
            while (runner.Time < 1 - 1e-6) runner.Step(0.01);

            var life = runner.Physics!.BearingLives.Single();
            double mass = runner.Physics.Scene.Bodies.Single(x => x.Id == shaft.Id).Mass, weight = mass * 9.80665;
            double p = 2.30 * weight;   // an axial load far under C0: F_a/C0 under 0.014, Y = 2.30, X·F_r nothing
            _out.WriteLine($"shaft {mass * 1e3:0.0} g: load {life.Load:0.0000} N (Y·m·g {p:0.0000} N), {life.Revolutions:0.00} revolutions, damage {life.Damage:E4}, L10 {life.LifeRevolutions:E4} revolutions, {life.LifeHours:E3} h");
            Assert.Equal(("608ZZ", 3450.0, 1370.0), (life.Name, life.DynamicRating, life.StaticRating));
            Assert.InRange(life.Load / p, 0.99, 1.01);
            Assert.InRange(life.Revolutions, 9.3, 10.01);   // 600 rpm for a second, from rest
            Assert.InRange(life.LifeRevolutions / (Math.Pow(3450 / p, 3) * 1e6), 0.97, 1.03);

            using var s = new ApiSession();
            JsonNode Ok(string method, string args = "{}")
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bearing-life-" + Guid.NewGuid().ToString("N") + ".rwworld");
            try
            {
                w.Save(path);
                Ok("world.load", "{\"path\":" + JsonValue.Create(path).ToJsonString() + "}");
                Ok("sim.step", "{\"dt\":0.01,\"steps\":100}");
                var b = Ok("world.life")["bearings"]![0]!;
                _out.WriteLine(b.ToJsonString());
                Assert.Equal(3450, (double)b["c_n"]!);
                Assert.True((double)b["damage"]! > 0);
                Assert.InRange((double)b["mean_load_n"]! / p, 0.95, 1.05);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void LewissFormFactorFollowsItsTable()
        {
            Assert.Equal(0.322, GearToothLife.LewisFactor(20), 12);
            Assert.Equal(0.337 + 0.5 * (0.346 - 0.337), GearToothLife.LewisFactor(25), 12);
            Assert.Equal(0.245, GearToothLife.LewisFactor(10), 12);   // under the table: its first row
            Assert.Equal(0.485, GearToothLife.LewisFactor(1000), 12);   // a rack
        }

        /// <summary>
        /// [yorulma-omur] A z20 driving a z40 (module 1, 8 mm wide, POM) braked by 0.5 N·m: the teeth carry about 25 N, each
        /// tooth's root bends to Lewis's F_t/(b·m·Y) once a revolution of its gear, and its life is the material's S-N line at
        /// the pulsating load's Goodman equivalent; the pinion's teeth (smaller Y, twice the turns) wear first.
        /// </summary>
        [Fact]
        public void AGearsTeethTireAtLewissRootStress()
        {
            static WorldObject Put(WorldDocument w, string id, double x, double z, bool frame = false)
            {
                var o = DriveParts.Add(w, id, new WorldPose { X = x, Z = z });
                o.IsStatic = frame;
                return o;
            }

            var world = new WorldDocument();
            var a = Put(world, "shaft-8-100", 0, 0.02);
            Put(world, "bearing-608zz", 0, 0.025, true);
            Put(world, "bearing-608zz", 0, 0.105, true);
            var pinion = Put(world, "gear-m1-z20-b8", 0, 0.06);
            var b = Put(world, "shaft-8-100", 0.03, 0.02);
            Put(world, "bearing-608zz", 0.03, 0.025, true);
            Put(world, "bearing-608zz", 0.03, 0.105, true);
            var wheel = Put(world, "gear-m1-z40-b8", 0.03, 0.06);
            DriveAssembly.Assemble(world);
            var drive = world.Joints.First(j => j.ObjectA == a.Id && j.Kind == WorldJointKind.Hinge);
            drive.Drive = WorldJoint.DriveSpeedMode;
            drive.DriveTarget = 360;
            drive.DriveForce = 5;
            world.Joints.First(j => j.ObjectA == b.Id && j.Kind == WorldJointKind.Hinge).Friction = 0.5;
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            while (runner.Time < 2 - 1e-6) runner.Step(0.01);

            var lives = runner.Physics!.GearLives;
            var p = lives.Single(g => g.Part == pinion.Id);
            var w = lives.Single(g => g.Part == wheel.Id);
            double ft = runner.Physics.GearContact(world.Couplings!.Single().Id)!.Value.TangentialForce;
            foreach (var g in new[] { p, w })
            {
                double sigma = ft / (g.FaceWidth * g.Module * GearToothLife.LewisFactor(g.Teeth));
                double n = RobotTwin.CoreSim.Analysis.Fem.Fatigue.CyclesToFailure(g.Material, RobotTwin.CoreSim.Analysis.Fem.Fatigue.EquivalentAmplitude(g.Material, sigma, 1, true));
                _out.WriteLine($"z{g.Teeth} {g.Material.Name}: F_t {ft:0.00} N, root {g.RootStress / 1e6:0.000} MPa (Lewis {sigma / 1e6:0.000}), {g.Revolutions:0.00} rev, N {n:E3}, damage {g.Damage:E3}, life {g.LifeHours:0.0} h");
                Assert.Equal(sigma, g.RootStress, 6);
                Assert.InRange(g.Damage / (g.Revolutions / n), 0.9, 1.1);   // the force settles in the first steps
            }

            Assert.Equal(20, p.Teeth);
            Assert.InRange(p.Revolutions / w.Revolutions, 1.99, 2.01);
            Assert.True(p.Damage > w.Damage);
            Assert.InRange(ft, 24, 26.5);
        }

        [Fact]
        public void TheOilsViscosityFollowsWalther()
        {
            Assert.Equal(68, BushLife.Walther(40), 9);
            Assert.Equal(8.6, BushLife.Walther(100), 9);
            double hot = BushLife.Walther(75), cold = BushLife.Walther(-15);
            _out.WriteLine($"VG 68: {cold:0} cSt at −15 °C, {BushLife.Walther(20):0.0} at 20 °C, {hot:0.0} at 75 °C");
            Assert.InRange(BushLife.Walther(20), 150, 250);   // a VG 68 at room temperature: about three times its 40 °C value
            Assert.True(cold > 1000 && hot < 25);
        }

        /// <summary>
        /// [rulman-asinma] A horizontal shaft hanging in one bush by its own weight, turning at 600 rpm: in a POM bush it wears
        /// k·F·s (k 1·10⁻⁵ mm³/(N·m)); in an oiled bronze bush Petroff's film friction is 2π²·(μN/P)·(r/c).
        /// </summary>
        [Theory]
        [InlineData("plastic")]
        [InlineData("bronze")]
        public void ABushWearsOrRunsOnItsOil(string kind)
        {
            var w = new WorldDocument();
            var shaft = DriveParts.Add(w, "shaft-8-100", new WorldPose { Z = 0.05, Pitch = 90 });
            var bearing = DriveParts.Add(w, "bearing-608zz", new WorldPose { X = 0.005, Z = 0.05, Pitch = 90 });
            bearing.IsStatic = true;
            DriveAssembly.Assemble(w);
            var hinge = w.Joints.Single(j => j.Kind == WorldJointKind.Hinge);
            hinge.Bearing = kind;
            hinge.BearingBore = 8;
            hinge.Drive = WorldJoint.DriveSpeedMode;
            hinge.DriveTarget = 3600;
            hinge.DriveForce = 1;
            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
            while (runner.Time < 1 - 1e-6) runner.Step(0.01);
            var bush = runner.Physics!.BushLives.Single();
            double weight = runner.Physics.Scene.Bodies.Single(x => x.Id == shaft.Id).Mass * 9.80665;
            _out.WriteLine($"{kind}: load {bush.Load:0.0000} N (m·g {weight:0.0000}), slid {bush.SlidingDistance:0.0000} m, worn {bush.WornVolume * 1e9:E3} mm³ ({bush.WornDepth * 1e6:E3} µm), oil {bush.OilViscosity * 1e6:0.0} cSt, Hersey {bush.Hersey:E3}, Petroff μ {bush.PetroffFriction:0.0000}");
            Assert.InRange(bush.Load / weight, 0.98, 1.02);
            Assert.InRange(bush.SlidingDistance, 0.98 * 10 * Math.PI * 0.008, 1.001 * 10 * Math.PI * 0.008);   // ten turns at the bore
            if (kind == "plastic")
            {
                Assert.InRange(bush.WornVolume / (BushLife.PomWearRate * weight * bush.SlidingDistance), 0.97, 1.03);
                Assert.True(double.IsNaN(bush.PetroffFriction));
            }
            else
            {
                Assert.Equal(0, bush.WornVolume);
                double mu = BushLife.Walther(bush.TemperatureC) * 1e-6 * 870, p = bush.Load / (0.008 * 0.008);
                Assert.Equal(2 * Math.PI * Math.PI * mu * 10 / p / BushLife.ClearanceRatio, bush.PetroffFriction, 3);
            }
        }
    }
}
