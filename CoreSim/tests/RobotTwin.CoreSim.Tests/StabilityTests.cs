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
    /// [kaldirma-merkezi] Where a floating part is held up: a box barge at half the water's density in open water, its centre
    /// of buoyancy half its draft down and its metacentric heights KB + B²/(12T) − KG about its long axis and its short one;
    /// the side wall of a tank of still particle water, its push acting a third of the depth up (the hydrostatic triangle's
    /// centroid).
    /// </summary>
    public class StabilityTests
    {
        private readonly ITestOutputHelper _out;

        public StabilityTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        [Fact]
        public void ABoxBargesMetacentricHeightsAreTheirClosedForms()
        {
            const double Lx = 0.4, By = 0.3, Hz = 0.1, Ratio = 0.5, Surface = 1.0;
            var w = new WorldDocument();
            var lake = w.AddBody("box", 4, 4, Surface, new WorldPose(), "PLA");
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            lake.IsStatic = true;
            var barge = w.AddBody("box", Lx, By, Hz, new WorldPose { Z = Surface - Ratio * Hz }, "wood");
            barge.MassKg = Ratio * 998.2 * Lx * By * Hz;
            var p = WorldPhysics.Build(w, Geometry, null);
            p.Advance(1e-3, null);
            var s = p.WaterStability(barge.Id)!.Value;
            double t = s.Volume / (Lx * By);   // its draft
            double kb = t / 2, kg = Hz / 2;
            double gmX = kb + By * By / (12 * t) - kg, gmY = kb + Lx * Lx / (12 * t) - kg;
            double keel = s.Waterline - t;
            _out.WriteLine($"draft {t * 1000:F2} mm; B {(s.Buoyancy.Z - keel) * 1000:F2} mm above its keel (T/2 {kb * 1000:F2}); GM about its long axis {s.GmAboutX * 1000:F2} mm ({gmX * 1000:F2}), about its short one {s.GmAboutY * 1000:F2} mm ({gmY * 1000:F2})");
            ValidationRecord.Row("water.barge-gm", gmX * 1000, s.GmAboutX * 1000, "mm", 2, 2);
            Assert.InRange(s.Buoyancy.Z - keel, kb * 0.999, kb * 1.001);
            Assert.InRange(s.GmAboutX, gmX * 0.99, gmX * 1.01);
            Assert.InRange(s.GmAboutY, gmY * 0.99, gmY * 1.01);
        }

        [Fact]
        public void StillWatersPushOnASideWallActsAThirdOfItsDepthUp()
        {
            var scene = new PhysicsScene();
            double L = 0.06, t = 0.01, H = 0.10, D = 0.06, sp = 0.004;
            SceneBody Wall(Vec3 c, Vec3 size)
            {
                var b = new SceneBody { Shape = CollisionShape.Box(size), Position = c, IsStatic = true };
                scene.AddBody(b);
                return b;
            }

            var side = Wall(new Vec3(-L / 2 - t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(new Vec3(L / 2 + t / 2, 0, H / 2), new Vec3(t, L + 2 * t, H));
            Wall(new Vec3(0, -L / 2 - t / 2, H / 2), new Vec3(L, t, H));
            Wall(new Vec3(0, L / 2 + t / 2, H / 2), new Vec3(L, t, H));
            var water = new LiquidBody("w", LiquidKind.Water, sp);
            water.Add(LiquidBody.Lattice(new Vec3(-L / 2, -L / 2, 0), new Vec3(L / 2, L / 2, D), sp, _ => true));
            var heights = new List<double>();
            for (int i = 0; i < 1500; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i < 1000 || !water.LastForces.TryGetValue(side, out var f) || !water.LastTorques.TryGetValue(side, out var m)) continue;
                heights.Add((side.Position + WorldPhysics.CentreOfPressure(f, m)).Z);
            }

            double at = heights.Average(), surface = water.TotalMass / water.RestDensity / (L * L);
            _out.WriteLine($"the push acts {at * 1000:F2} mm up; a third of the water's {surface * 1000:F2} mm depth {surface / 3 * 1000:F2} mm");
            ValidationRecord.Row("liq.centre-of-pressure", surface / 3 * 1000, at * 1000, "mm", 2, 1);
            Assert.InRange(at, surface / 3 - 0.002, surface / 3 + 0.002);   // within half a particle
        }
    }
}
