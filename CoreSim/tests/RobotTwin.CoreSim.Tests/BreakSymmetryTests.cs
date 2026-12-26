using System;
using System.Collections.Generic;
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
    /// [kirilma-bakisim] What must not matter to a blow does not: the order the bodies were added in, which side of a joint a part is on, and where the whole
    /// scene stands and which way it is turned. The same part gives at the same place, under the same stress.
    /// </summary>
    public class BreakSymmetryTests
    {
        private readonly ITestOutputHelper _out;

        public BreakSymmetryTests(ITestOutputHelper output) => _out = output;

        private static readonly Vec3 Up = new Vec3(0, 0, 1);   // clear of the ground

        private sealed class Thing
        {
            public string Name = string.Empty, Shape = "box", Material = "ÇELİK", Grain = string.Empty;
            public Vec3 Size, Middle, Speed;
            public bool Stands;
            public double Mass;
        }

        private static (List<Thing> Things, List<(string A, string B, Vec3 At, string Glue)> Joints) Scene(string what)
        {
            var things = new List<Thing>();
            var joints = new List<(string, string, Vec3, string)>();
            void Add(string name, Vec3 size, Vec3 middle, string material, double speed = 0, double mass = 0, bool stands = false, string shape = "box", string grain = "") =>
                things.Add(new Thing { Name = name, Size = size, Middle = middle, Material = material, Speed = new Vec3(0, 0, -speed), Mass = mass, Stands = stands, Shape = shape, Grain = grain });
            void Wall() => Add("wall", new Vec3(0.05, 0.06, 0.06), new Vec3(-0.025, 0, 0), "ÇELİK", stands: true);
            void Ball(double d, double x, double thick, double speed, double mass = 0) => Add("ball", new Vec3(d, d, d), new Vec3(x, 0.001, thick / 2 + d / 2 + 0.003), "ÇELİK", speed, mass, shape: "sphere");
            switch (what)
            {
                case "glass":
                    Wall();
                    Add("bar", new Vec3(0.1, 0.012, 0.006), new Vec3(0.05, 0, 0), "CAM");
                    joints.Add(("bar", "wall", Vec3.Zero, ""));
                    Ball(0.02, 0.09, 0.006, 4);
                    break;
                case "layers":
                    Wall();
                    Add("bar", new Vec3(0.15, 0.02, 0.004), new Vec3(0.075, 0, 0), "PLA", grain: "x");
                    joints.Add(("bar", "wall", new Vec3(0, 0, -0.002), ""));
                    Ball(0.03, 0.135, 0.004, 4);
                    break;
                case "flying":
                    Add("bar", new Vec3(0.2, 0.02, 0.015), new Vec3(0, 0, 0), "BETON");
                    Ball(0.04, 0.01, 0.015, 6);
                    break;
                case "glued":
                    Wall();
                    Add("bar", new Vec3(0.12, 0.02, 0.01), new Vec3(0.06, 0, 0), "ALÜMİNYUM");
                    joints.Add(("bar", "wall", Vec3.Zero, "siyanoakrilat"));
                    Ball(0.03, 0.1, 0.01, 6);
                    break;
                case "cracked":
                    Wall();
                    Add("bar", new Vec3(0.1, 0.01, 0.012), new Vec3(0.05, 0, 0), "BETON");
                    joints.Add(("bar", "wall", Vec3.Zero, ""));
                    Add("ball", new Vec3(0.01, 0.01, 0.01), new Vec3(0.095, 0, 0.0115), "ÇELİK", 0.22, 0.2);
                    break;
                case "bent":
                    Wall();
                    Add("bar", new Vec3(0.15, 0.02, 0.002), new Vec3(0.075, 0, 0), "ÇELİK");
                    joints.Add(("bar", "wall", Vec3.Zero, ""));
                    Ball(0.03, 0.13, 0.002, 12, 0.3);
                    break;
                default:   // "between": held at both ends, struck off its middle
                    Wall();
                    Add("post", new Vec3(0.05, 0.06, 0.06), new Vec3(0.225, 0, 0), "ÇELİK", stands: true);
                    Add("bar", new Vec3(0.2, 0.02, 0.008), new Vec3(0.1, 0, 0), "CAM");
                    joints.Add(("bar", "wall", Vec3.Zero, ""));
                    joints.Add(("bar", "post", new Vec3(0.2, 0, 0), ""));
                    Ball(0.03, 0.08, 0.008, 5);
                    break;
            }

            return (things, joints);
        }

        private sealed class Told
        {
            public int Breaks, Bends, Cracks, Parted;
            public string First = string.Empty;
            public Vec3 At;
            public double When, Stress, Area, Energy, Bent, Share;

            public override string ToString() => $"{Breaks} breaks, {Bends} bends ({Bent * 180 / Math.PI:F2}°), {Cracks} cracks ({Share:F4}), {Parted} joints gone; first {First} at ({At.X * 1e3:F3}, {At.Y * 1e3:F3}, {At.Z * 1e3:F3}) mm, {When * 1e3:F4} ms, {Stress / 1e6:F3} MPa over {Area * 1e6:F3} mm², {Energy * 1e3:F3} mJ";
        }

        private static Told Run(string what, bool backwards, bool swapped, (double Yaw, double Pitch, double Roll) turn, Vec3 shift)
        {
            var (things, joints) = Scene(what);
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, true, false);
            var frame = new WorldPose { X = shift.X, Y = shift.Y, Z = shift.Z, Yaw = turn.Yaw, Pitch = turn.Pitch, Roll = turn.Roll };
            var made = new Dictionary<string, WorldObject>();
            foreach (var t in backwards ? Enumerable.Reverse(things) : things)
            {
                var foot = frame.ToWorld(t.Middle - new Vec3(0, 0, t.Size.Z / 2));   // (a box stands on its own origin)
                var o = made[t.Name] = w.AddBody(t.Shape, t.Size.X, t.Size.Y, t.Size.Z, new WorldPose { X = foot.X, Y = foot.Y, Z = foot.Z, Yaw = turn.Yaw, Pitch = turn.Pitch, Roll = turn.Roll }, t.Material);
                o.IsStatic = t.Stands;
                if (t.Mass > 0) o.MassKg = t.Mass;
                if (t.Grain.Length > 0) o.Parameters[WorldPhysics.GrainKey] = t.Grain;
            }

            foreach (var (a, b, at, glue) in joints)
            {
                var p = frame.ToWorld(at);
                var j = new WorldJoint { Id = "J" + (w.Joints.Count + 1), Kind = WorldJointKind.Fixed, ObjectA = made[swapped ? b : a].Id, ObjectB = made[swapped ? a : b].Id, AnchorX = p.X, AnchorY = p.Y, AnchorZ = p.Z };
                if (glue.Length > 0) j.Fastening = glue;
                w.Joints.Add(j);
            }

            var run = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            run.Scene.AirDensity = 0;
            foreach (var b in run.Scene.Bodies)
            {
                b.LinearDrag = b.AngularDrag = 0;
                if (things.Find(t => ReferenceEquals(made[t.Name], b.Tag)) is { Speed: var v } && v.Length > 0) b.Velocity = frame.Orientation.Rotate(v);
            }

            // (what the ball does among the pieces hangs on the last digits: the first break is what is judged)
            while (run.Scene.Time < 0.05 && (run.Breaks.Count == 0 || what == "bent")) run.Advance(run.Step, null);
            var told = new Told { Breaks = run.Breaks.Count, Bends = run.Bends.Count, Cracks = run.StoppedCracks.Count, Parted = run.Scene.Joints.Count(j => j.Broken) };
            if (run.Bends.Count > 0) told.Bent = run.Bends.Sum(b => Math.Abs(b.Angle));
            if (run.StoppedCracks.Count > 0) told.Share = run.StoppedCracks.Max(c => c.Share);
            if (run.Breaks.Count > 0)
            {
                var b = run.Breaks[0];
                (told.First, told.At, told.When, told.Stress, told.Area, told.Energy) = (made.First(m => m.Value.Id == b.ObjectId).Key, frame.Orientation.InverseRotate(b.Point - shift), b.Time, b.Stress, b.Area, b.Energy);
            }

            return told;
        }

        [Theory]
        [InlineData("glass")]
        [InlineData("layers")]
        [InlineData("flying")]
        [InlineData("glued")]
        [InlineData("cracked")]
        [InlineData("bent")]
        [InlineData("between")]
        public void OrderSideAndPlaceChangeNothing(string what)
        {
            var one = Run(what, false, false, default, Up);
            _out.WriteLine($"{what}: {one}");
            foreach (var (name, told) in new (string, Told)[]
            {
                ("bodies backwards", Run(what, true, false, default, Up)),
                ("joints the other way", Run(what, false, true, default, Up)),
                ("both", Run(what, true, true, default, Up)),
                ("somewhere else", Run(what, false, false, default, new Vec3(3.1, -2.3, 1.7))),
                ("a quarter turn", Run(what, false, false, (90, 0, 0), Up)),
                ("upside down", Run(what, false, false, (0, 0, 180), Up)),
                ("turned anyhow", Run(what, true, true, (37, 21, -64), new Vec3(-0.7, 0.4, 2))),
            })
            {
                _out.WriteLine($"  {name}: {told}");
                Assert.Equal((one.Bends, one.Parted, one.First, one.Breaks > 0), (told.Bends, told.Parted, told.First, told.Breaks > 0));
                Assert.InRange((told.At - one.At).Length, 0, 1e-5);
                Assert.InRange(told.Bent, one.Bent * 0.99 - 1e-9, one.Bent * 1.01 + 1e-9);
                if (one.Breaks == 0)
                {
                    Assert.Equal(one.Cracks, told.Cracks);
                    Assert.InRange(told.Share, one.Share - 0.002, one.Share + 0.002);
                    continue;
                }

                Assert.Equal(one.When, told.When, 9);
                Assert.InRange(told.Area / one.Area, 0.9999, 1.0001);
                Assert.InRange(told.Energy / one.Energy, 0.9999, 1.0001);
                Assert.InRange(told.Stress / one.Stress, 0.95, 1.05);   // (as far past its strength as the step it gave in took it)
            }

            Assert.True(one.Breaks + one.Bends + one.Cracks + one.Parted > 0, "nothing happened to it");
        }
    }
}
