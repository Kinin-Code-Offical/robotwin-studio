using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [surtunme-ayrinti] A pair's own static and kinetic friction and Stribeck curve: a block holds on a slope until
    /// tan θ = μs, slides to a stop over v²/(2·μk·g), sticks and slips on a belt against a spring as the Coulomb closed
    /// form says, and its contact's friction follows μ(v) = μk + (μs − μk)·e^(−(v/v_s)^δ) + σv·v.
    /// </summary>
    public class FrictionCurveTests
    {
        private const double G = 9.81, Us = 0.5, Uk = 0.3;
        private readonly ITestOutputHelper _out;

        public FrictionCurveTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Floor, SceneBody Block) Bench(Vec3 gravity, double stribeck = 0, double viscous = 0)
        {
            var scene = new PhysicsScene { Gravity = gravity, GroundEnabled = false };   // the floor is the box (it carries the belt), not the scene's own ground
            var floor = SceneBody.Box("floor", new Vec3(4, 1, 0.1), 1, new Vec3(0, 0, -0.05));
            floor.IsStatic = true;
            scene.AddBody(floor);
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 0.025)));
            var table = Materials.Pair(Materials.Default, Materials.Default);
            scene.SetPair(Materials.Default, Materials.Default, new ContactProperties(Us, Uk, 0, 0, table.Stiffness).WithStribeck(stribeck, 2, viscous));
            return (scene, floor, block);
        }

        [Fact]
        public void ABlockHoldsOnASlopeUntilTanThetaIsMuS()
        {
            double Slide(double tan)
            {
                double th = Math.Atan(tan);
                var (scene, _, block) = Bench(new Vec3(G * Math.Sin(th), 0, -G * Math.Cos(th)));
                for (int i = 0; i < 200; i++) scene.Step(1e-3);   // settle
                double x0 = block.Position.X;
                for (int i = 0; i < 1000; i++) scene.Step(1e-3);
                return block.Position.X - x0;
            }

            double below = Slide(Us * 0.96), above = Slide(Us * 1.04);
            _out.WriteLine($"tan θ = 0.48: moved {below * 1000:F4} mm in 1 s; tan θ = 0.52: {above * 1000:F1} mm");
            Assert.InRange(Math.Abs(below), 0, 1e-4);
            Assert.True(above > 0.01, "past tan θ = μs it slides");

            // the slope it lets go at, halved down to 0.0001
            double holds = Us * 0.96, slides = Us * 1.04;
            while (slides - holds > 1e-4)
            {
                double mid = (holds + slides) / 2;
                if (Math.Abs(Slide(mid)) < 1e-3) holds = mid;
                else slides = mid;
            }

            double found = (holds + slides) / 2;
            _out.WriteLine($"lets go at tan θ = {found:F4}");
            ValidationRecord.Row("fric.incline", Us, found, "", 4);
            Assert.InRange(found, Us * 0.99, Us * 1.01);
        }

        [Fact]
        public void ASlidingBlockStopsOverItsKineticFriction()
        {
            var (scene, _, block) = Bench(new Vec3(0, 0, -G));
            for (int i = 0; i < 200; i++) scene.Step(1e-3);
            block.Velocity = new Vec3(1, 0, 0);
            double x0 = block.Position.X;
            for (int i = 0; i < 1000 && block.Velocity.Length > 1e-6; i++) scene.Step(1e-3);
            for (int i = 0; i < 100; i++) scene.Step(1e-3);
            double run = block.Position.X - x0, theory = 1 / (2 * Uk * G);
            _out.WriteLine($"stopped after {run * 1000:F2} mm, v²/(2·μk·g) {theory * 1000:F2} mm");
            ValidationRecord.Row("fric.stop", theory * 1000, run * 1000, "mm", 2, 2);
            Assert.InRange(run / theory, 0.99, 1.01);
        }

        [Fact]
        public void ABlockOnABeltSticksAndSlipsAsTheCoulombClosedFormSays()
        {
            // 1 kg on a belt at 10 mm/s, held back by a 200 N/m spring: it rides the belt until the spring pulls μs·m·g,
            // slips back past μk·m·g by as much again (with the belt's speed: √(Δ² + (v_b/ω)²)), and sticks again
            const double k = 200, vb = 0.01;
            var (scene, floor, block) = Bench(new Vec3(0, 0, -G), stribeck: 1e-4);
            floor.SurfaceVelocity = new Vec3(vb, 0, 0);
            for (int i = 0; i < 100; i++) scene.Step(1e-3);
            double x0 = block.Position.X, top = double.MinValue, bottom = double.MaxValue;
            for (int i = 0; i < 6000; i++)
            {
                block.AddForce(new Vec3(-k * (block.Position.X - x0), 0, 0));
                scene.Step(1e-3);
                if (i < 1500) continue;   // past the first slip
                double f = k * (block.Position.X - x0);
                top = Math.Max(top, f);
                bottom = Math.Min(bottom, f);
            }

            double fs = Us * G, delta = (Us - Uk) * G / k, omega = Math.Sqrt(k);
            double low = Uk * G - k * Math.Sqrt(delta * delta + vb * vb / (omega * omega));
            _out.WriteLine($"spring {bottom:F3}…{top:F3} N; Coulomb {low:F3}…{fs:F3} N");
            ValidationRecord.Cells("fric.stick-slip", ValidationRecord.Nums("0.000", "N", "…", low, fs), ValidationRecord.Nums("0.000", "N", "…", bottom, top),
                ValidationRecord.Text("{0} / {1} N", "{0} / {1} N", ValidationRecord.Num(bottom - low, "+0.000"), ValidationRecord.Num(top - fs, "+0.000")),
                new ValidationRecord.Cell((top - fs) / fs * 100, "+0.0", "", true));
            Assert.InRange(top / fs, 0.98, 1.02);
            Assert.InRange(bottom - low, -0.1, 0.1);
        }

        [Fact]
        public void AContactsFrictionFollowsItsStribeckCurve()
        {
            // a block held by a stiff spring on a belt: it slides at the belt's speed, its friction μ(v)
            const double vs = 0.01, sigma = 0.5;
            double MuAt(double v)
            {
                var (scene, floor, block) = Bench(new Vec3(0, 0, -G), stribeck: vs, viscous: sigma);
                floor.SurfaceVelocity = new Vec3(v, 0, 0);
                double x0 = block.Position.X;
                var samples = new List<ContactSample>();
                double sum = 0;
                int n = 0;
                for (int i = 0; i < 600; i++)
                {
                    block.AddForce(new Vec3(-2e5 * (block.Position.X - x0) - 400 * block.Velocity.X, 0, 0));
                    scene.Step(1e-3);
                    if (i < 300) continue;
                    samples.Clear();
                    scene.CopyContacts(samples);
                    double fn = samples.Sum(c => c.NormalForce), ft = samples.Sum(c => c.FrictionForce);
                    if (fn > 0)
                    {
                        sum += ft / fn;
                        n++;
                    }
                }

                return sum / n;
            }

            var curve = new ContactProperties(Us, Uk, 0, 0, 1e5).WithStribeck(vs, 2, sigma);
            foreach (double v in new[] { vs, 0.1 })
            {
                double sim = MuAt(v), theory = curve.FrictionAt(v, double.NaN);
                _out.WriteLine($"v {v * 1000:F0} mm/s: μ {sim:F4}, curve {theory:F4}");
                if (v == vs) ValidationRecord.Row("fric.stribeck", theory, sim, "μ", 4, 2);
                Assert.InRange(sim / theory, 0.98, 1.02);
            }
        }

        [Fact]
        public void AWorldsOwnPairReachesItsContacts()
        {
            var w = new WorldDocument
            {
                FrictionPairs = new() { new FrictionPair { A = "ÇELİK", B = "AHŞAP", StaticFriction = 0.9, KineticFriction = 0.7, StribeckSpeed = 0.002, Viscous = 0.1 } }
            };
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose(), "ÇELİK");
            var p = WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            var pair = p.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("wood"));
            var other = p.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("glass"));
            Assert.Equal((0.9, 0.7, 0.002, 0.1), (pair.StaticFriction, pair.KineticFriction, pair.StribeckSpeed, pair.ViscousFriction));
            Assert.Equal(Materials.Pair("steel", "glass").StaticFriction, other.StaticFriction);   // the rest as the table has them
        }

        private static System.Text.Json.Nodes.JsonNode Ok(RobotTwin.CoreSim.Automation.ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AnAgentSetsAPairsFrictionThroughTheApi()
        {
            using var s = new RobotTwin.CoreSim.Automation.ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"friction_pair\",\"a\":\"ÇELİK\",\"b\":\"AHŞAP\",\"static\":0.8,\"kinetic\":0.6,\"stribeck_speed\":0.003,\"viscous\":0.2}]}");
            var physics = ((RobotTwin.CoreSim.Automation.WorldRunner)s.Runner!).Physics!;
            var pair = physics.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("wood"));
            Assert.Equal((0.8, 0.6, 0.003, 0.2), (pair.StaticFriction, pair.KineticFriction, pair.StribeckSpeed, pair.ViscousFriction));
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"friction_pair\",\"a\":\"AHŞAP\",\"b\":\"ÇELİK\",\"remove\":true}]}");
            physics = ((RobotTwin.CoreSim.Automation.WorldRunner)s.Runner!).Physics!;
            Assert.Equal(Materials.Pair("steel", "wood").StaticFriction, physics.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("wood")).StaticFriction);
        }

        [Fact]
        public void AnExplicitZeroIsFrictionlessAndALeftOutValueKeepsTheTable()
        {
            // [dr-sifir-surtunme] a pair's 0 fell back to the table: a frictionless 20° incline slid at 0.59 m/s², not 3.35
            var table = Materials.Pair("steel", "wood");
            var zero = new FrictionPair { A = "ÇELİK", B = "AHŞAP", StaticFriction = 0, KineticFriction = 0 }.Over(table);
            Assert.Equal((0.0, 0.0), (zero.StaticFriction, zero.KineticFriction));
            var unset = new FrictionPair { A = "ÇELİK", B = "AHŞAP", StribeckSpeed = 0.003 }.Over(table);
            Assert.Equal((table.StaticFriction, table.KineticFriction), (unset.StaticFriction, unset.KineticFriction));
            var onlyStatic = new FrictionPair { A = "ÇELİK", B = "AHŞAP", StaticFriction = 0.1 }.Over(table);
            Assert.Equal((0.1, Math.Min(table.KineticFriction, 0.1)), (onlyStatic.StaticFriction, onlyStatic.KineticFriction));

            double th = 20 * Math.PI / 180;
            var scene = new PhysicsScene { Gravity = new Vec3(G * Math.Sin(th), 0, -G * Math.Cos(th)), GroundEnabled = false };
            var floor = SceneBody.Box("floor", new Vec3(20, 1, 0.1), 1, new Vec3(0, 0, -0.05));
            floor.IsStatic = true;
            scene.AddBody(floor);
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(-8, 0, 0.025)));
            scene.SetPair(Materials.Default, Materials.Default, zero);
            for (int i = 0; i < 100; i++) scene.Step(1e-3);
            double v0 = block.Velocity.X;
            for (int i = 0; i < 1000; i++) scene.Step(1e-3);
            double a = block.Velocity.X - v0, expected = G * Math.Sin(th);
            _out.WriteLine($"frictionless 20° incline: {a:F4} m/s² (g·sin θ {expected:F4})");
            Assert.InRange(a, 0.99 * expected, 1.01 * expected);
        }

        [Fact]
        public void TheApiTellsZeroFromLeftOutAndAZeroFloorIsFrictionless()
        {
            using var s = new RobotTwin.CoreSim.Automation.ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"friction_pair\",\"a\":\"ÇELİK\",\"b\":\"AHŞAP\",\"static\":0,\"kinetic\":0}]}");
            var pair = ((RobotTwin.CoreSim.Automation.WorldRunner)s.Runner!).Physics!.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("wood"));
            Assert.Equal((0.0, 0.0), (pair.StaticFriction, pair.KineticFriction));
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"friction_pair\",\"a\":\"ÇELİK\",\"b\":\"AHŞAP\",\"viscous\":0.1}]}");
            pair = ((RobotTwin.CoreSim.Automation.WorldRunner)s.Runner!).Physics!.Scene.PairOf(Materials.IndexOf("steel"), Materials.IndexOf("wood"));
            Assert.Equal(Materials.Pair("steel", "wood").StaticFriction, pair.StaticFriction);

            var w = new WorldDocument();
            w.Environment.Friction = 0;
            var p = WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            Assert.Equal(0.0, p.Scene.GroundGrip);
        }
    }
}
