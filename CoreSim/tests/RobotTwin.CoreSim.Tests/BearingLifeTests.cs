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
    }
}
