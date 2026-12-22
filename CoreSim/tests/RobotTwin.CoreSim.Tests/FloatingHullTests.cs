using System;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [liquid] A hollow hull in a tank of water (YOL_HARITASI d20-3): a 100 × 60 × 40 mm open PLA box with 2 mm walls,
    /// carrying a 100 g block. It floats as deep as Archimedes says, m / (ρ·L·B); tipped 10° with the block on its floor it
    /// rights itself (its metacentre is above its centre of mass); with the block raised on a post above the metacentre it
    /// capsizes.
    /// </summary>
    public class FloatingHullTests
    {
        private readonly ITestOutputHelper _out;

        public FloatingHullTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.10, B = 0.06, H = 0.04, Wall = 0.002, Load = 0.1, Level = 0.055;

        private static (WorldDocument World, WorldObject Hull, WorldObject Block, WorldObject Tank) Tank(double loadHeight, double tilt, double spacing = 0.005)
        {
            var w = new WorldDocument();
            var tank = w.AddBody("box", 0.26, 0.26, 0.10, new WorldPose(), "PLA");
            tank.IsStatic = true;
            tank.Parameters["shell"] = "true";
            tank.Parameters["wall"] = "0.005";
            var water = w.AddBody("box", 0.248, 0.248, Level - 0.005, new WorldPose { Z = 0.005 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["liquid.spacing"] = spacing.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var hull = w.AddBody("box", L, B, H, new WorldPose { Z = Level + 0.002, Roll = tilt }, "PLA");
            hull.Parameters["shell"] = "true";
            hull.Parameters["wall"] = Wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // the load: a 20 mm cube, on the floor or on a post, glued to the hull so it turns with it
            var off = hull.Pose.Orientation.Rotate(new Vec3(0, 0, Wall + loadHeight));   // on its middle line, tipped with it
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = off.X, Y = off.Y, Z = hull.Pose.Z + off.Z, Roll = tilt }, "steel");
            block.MassKg = Load;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = block.Id, ObjectB = hull.Id });
            return (w, hull, block, tank);
        }

        private (double Draft, double Tilt, double Mass) Float(double loadHeight, double tilt, double seconds, double spacing = 0.005)
        {
            var (w, hull, block, _) = Tank(loadHeight, tilt, spacing);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var water = p.Liquids.Single().Body;
            double mass = p.Scene.FindBody(hull.Id)!.Mass;
            var watch = Stopwatch.StartNew();
            var trace = new System.Text.StringBuilder();
            int steps = (int)(seconds / 1e-3), samples = 0;
            double level = 0, bottom = 0;
            for (int i = 0; i < steps; i++)
            {
                p.Advance(1e-3, null);
                if (i >= steps - 500 && i % 10 == 9)   // over its last heave (about half a second): it still goes up and down
                {
                    // the water's level away from the hull, past 80 mm from the middle: as far over its middle as the tank's floor is under it (its top
                    // particles alone tell the surface to a fifth of a spacing); a body's origin is its bottom centre
                    level += 2 * Enumerable.Range(0, water.Count).Select(water.Position).Where(x => Math.Abs(x.X) > 0.08 || Math.Abs(x.Y) > 0.08).Average(x => x.Z) - 0.005;
                    bottom += p.PoseOf(hull.Id)!.Value.Position.Z;
                    samples++;
                }

                if (i % 100 == 99)
                {
                    var q = p.PoseOf(hull.Id)!.Value;
                    var u = q.Orientation.Rotate(Vec3.UnitZ);
                    trace.Append($" {Math.Atan2(u.Y, u.Z) * 180 / Math.PI:F1}°/{Math.Atan2(-u.X, u.Z) * 180 / Math.PI:F1}°@{q.Position.Z * 1000:F0}");
                }
            }

            _out.WriteLine("roll/pitch: " + trace);
            var pose = p.PoseOf(hull.Id)!.Value;
            (level, bottom) = (level / samples, bottom / samples);
            var up = pose.Orientation.Rotate(Vec3.UnitZ);
            double angle = Math.Acos(Math.Min(1, up.Z)) * 180 / Math.PI;
            _out.WriteLine($"{water.Count} particles, {seconds} s in {watch.Elapsed.TotalSeconds:F1} s: the water at {level * 1000:F1} mm, the hull's bottom at {bottom * 1000:F1} mm, tilted {angle:F1}°");
            return (level - bottom, angle, mass);
        }

        [Fact]
        public void AHullCarryingALoadFloatsAsDeepAsArchimedesSays()
        {
            var (draft, angle, _) = Float(0, 0, 2);
            double hullMass = 1240 * (L * B * H - (L - 2 * Wall) * (B - 2 * Wall) * (H - Wall)), total = hullMass + Load;
            double theory = total / (998.2 * L * B);
            _out.WriteLine($"draft {draft * 1000:F2} mm, Archimedes {theory * 1000:F2} mm ({(draft / theory - 1) * 100:+0.0;-0.0} %) for {total * 1000:F0} g");
            ValidationRecord.Cells("liq.hull-draft", new ValidationRecord.Cell(theory * 1000, "0.00", "mm"), new ValidationRecord.Cell(draft * 1000, "0.00", "mm"),   // [d21-1b]
                new ValidationRecord.Cell((draft - theory) * 1000, "+0.0", "mm"), new ValidationRecord.Cell((draft / theory - 1) * 100, "+0.0", "", true));
            Assert.InRange(draft, theory - 0.001, theory + 0.001);   // a fifth of a particle's spacing
            Assert.True(angle < 3, "it floats level");
        }

        [Fact]
        public void TippedWithItsLoadLowItRightsItselfAndWithItHighItCapsizes()
        {
            // [ci] 7 mm particles: righting or capsizing does not hang on the resolution (at 5 mm, 6 min on Linux)
            var (_, low, _) = Float(0, 10, 1.2, 0.007);
            var (_, high, _) = Float(0.06, 10, 1.2, 0.007);
            _out.WriteLine($"tipped 10°: with the block on the floor it lies at {low:F1}°, with it on a 60 mm post at {high:F1}°");
            ValidationRecord.Cells("liq.hull-tip", ValidationRecord.Cell.Of("doğrulur / alabora", "rights itself / capsizes"),   // [d21-1b]
                ValidationRecord.Text("{0}° / {1}°", "{0}° / {1}°", ValidationRecord.Num(low, "0.0"), ValidationRecord.Num(high, "0")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(low < 4, "with its load low it rights itself");
            Assert.True(high > 45, "with its load high it capsizes");
        }
    }
}
