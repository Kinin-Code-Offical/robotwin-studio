using System;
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
    /// [robust] A world that holds values no part can have (a NaN or 1e308 size, mass or place, NaN angles, a NaN joint
    /// anchor, a NaN or 1e308 gravity, zero or negative sizes and masses) builds and runs: nothing is thrown, no body's motion
    /// turns NaN, a sound part beside the bad one falls as it would alone, and what was replaced is listed (YOL_HARITASI d19-9).
    /// A NaN size or mass used to throw from the build, a NaN anchor or gravity made every body NaN, a 1e308 mass its own.
    /// </summary>
    public class DegenerateInputTests
    {
        private readonly ITestOutputHelper _out;

        public DegenerateInputTests(ITestOutputHelper output) => _out = output;

        /// <summary>[d21-1b] The cases, in the row's order.</summary>
        private static readonly string[] Cases = new[] { "size zero", "size NaN", "size huge", "size negative", "size tiny", "mass NaN", "mass negative", "mass huge", "mass tiny", "pose NaN", "pose huge", "yaw NaN", "material unknown", "temperature NaN", "temperature huge", "cylinder zero", "sphere zero", "static size NaN", "hinge axis zero", "hinge anchor NaN", "hinge axis NaN", "ambient NaN", "gravity NaN", "gravity huge", "liquid zero", "liquid NaN" };

        [Theory]
        [InlineData("size zero", false)]
        [InlineData("size NaN", true)]
        [InlineData("size huge", true)]
        [InlineData("size negative", false)]
        [InlineData("size tiny", false)]
        [InlineData("mass NaN", true)]
        [InlineData("mass negative", true)]
        [InlineData("mass huge", true)]
        [InlineData("mass tiny", false)]
        [InlineData("pose NaN", true)]
        [InlineData("pose huge", true)]
        [InlineData("yaw NaN", true)]
        [InlineData("material unknown", false)]
        [InlineData("temperature NaN", false)]
        [InlineData("temperature huge", false)]
        [InlineData("cylinder zero", false)]
        [InlineData("sphere zero", false)]
        [InlineData("static size NaN", true)]
        [InlineData("hinge axis zero", false)]
        [InlineData("hinge anchor NaN", true)]
        [InlineData("hinge axis NaN", true)]
        [InlineData("ambient NaN", false)]
        [InlineData("gravity NaN", true)]
        [InlineData("gravity huge", true)]
        [InlineData("liquid zero", false)]
        [InlineData("liquid NaN", false)]
        public void AWorldWithImpossibleValuesBuildsAndRuns(string which, bool listed)
        {
            var w = new WorldDocument();
            // beside the bad one in y too: a "size huge" bar clamped to 1000 m runs along x under x = 0.3, and the block rests on
            // it there (it fell through it while crossing box faces met nowhere)
            var good = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.3, Y = 0.3, Z = 0.2 }, "PLA");
            string shape = which.StartsWith("cylinder") ? "cylinder" : which.StartsWith("sphere") ? "sphere" : "box";
            var bad = w.AddBody(shape, 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "PLA");
            bool joined = which.StartsWith("hinge");
            switch (which)
            {
                case "size zero": bad.SizeX = bad.SizeY = bad.SizeZ = 0; break;
                case "size NaN": bad.SizeX = double.NaN; break;
                case "size huge": bad.SizeX = 1e308; break;
                case "size negative": bad.SizeX = -0.04; break;
                case "size tiny": bad.SizeX = bad.SizeY = bad.SizeZ = 1e-9; break;
                case "mass NaN": bad.MassKg = double.NaN; break;
                case "mass negative": bad.MassKg = -1; break;
                case "mass huge": bad.MassKg = 1e308; break;
                case "mass tiny": bad.MassKg = 1e-300; break;
                case "pose NaN": bad.Pose.X = double.NaN; break;
                case "pose huge": bad.Pose.Z = 1e308; break;
                case "yaw NaN": bad.Pose.Yaw = double.NaN; break;
                case "material unknown": bad.Material = "unobtainium"; break;
                case "temperature NaN": bad.Parameters["temperature"] = "NaN"; break;
                case "temperature huge": bad.Parameters["temperature"] = "1e308"; break;
                case "cylinder zero": bad.SizeX = bad.SizeY = 0; break;
                case "sphere zero": bad.SizeX = bad.SizeY = bad.SizeZ = 0; break;
                case "static size NaN": bad.IsStatic = true; bad.SizeZ = double.NaN; break;
                case "hinge axis zero": w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = bad.Id, ObjectB = good.Id, AnchorX = 0.1, AnchorZ = 0.1 }); break;
                case "hinge anchor NaN": w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = bad.Id, ObjectB = good.Id, AnchorX = double.NaN, AxisZ = 1 }); break;
                case "hinge axis NaN": w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = bad.Id, ObjectB = good.Id, AnchorX = 0.1, AnchorZ = 0.1, AxisY = double.NaN }); break;
                case "ambient NaN": w.Environment.AmbientC = double.NaN; break;
                case "gravity NaN": w.Environment.Gravity = double.NaN; break;
                case "gravity huge": w.Environment.Gravity = 1e308; break;
                case "liquid zero": bad.Parameters["liquid"] = "water"; bad.SizeX = bad.SizeY = bad.SizeZ = 0; break;
                case "liquid NaN": bad.Parameters["liquid"] = "water"; bad.SizeZ = double.NaN; break;
            }

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            var sound = p.Scene.Bodies.Single(b => b.Id == good.Id);
            var nonFinite = p.Scene.Bodies.Where(b => !double.IsFinite(b.Position.X + b.Position.Y + b.Position.Z + b.Velocity.X + b.Velocity.Y + b.Velocity.Z)).Select(b => b.Id).ToList();
            _out.WriteLine($"{which}: the sound block at z {sound.Position.Z * 1000:F1} mm; listed: {string.Join(" | ", p.InputIssues)}");
            bool onFloor = joined || which.StartsWith("gravity") || (sound.Position.Z >= 0.02 && sound.Position.Z <= 0.07);
            ValidationRecord.Gather("mech.invalid", Array.IndexOf(Cases, which), Cases.Length, (NaN: nonFinite.Count, Floor: onFloor), r =>   // [d21-1b] all the cases
                ValidationRecord.Cells("mech.invalid", ValidationRecord.Cell.Of("0 / 0 / bozulmaz", "0 / 0 / unaffected"),
                    ValidationRecord.Text("0 / {0} / {1}", "0 / {0} / {1}", (r.Sum(x => x.NaN).ToString(), r.Sum(x => x.NaN).ToString()),
                        r.All(x => x.Floor) ? ("aynı", "the same") : ("farklı", "different")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—")));
            Assert.Empty(nonFinite);
            if (!joined && !which.StartsWith("gravity")) Assert.InRange(sound.Position.Z, 0.02, 0.07);   // it fell onto the floor as it would alone
            Assert.Equal(listed, p.InputIssues.Count > 0);
            Assert.Equal(which == "gravity NaN" ? 9.81 : which == "gravity huge" ? MathExt.Gravity1000g : w.Environment.Gravity, -p.Scene.Gravity.Z, 6);
        }

        /// <summary>
        /// [robust] A mass of 0 is automatic, as the inspector says and the physics menu's reset writes: the part weighs what its
        /// shape and material make it, as with no mass set (it used to weigh 0.1 g).
        /// </summary>
        [Fact]
        public void AZeroMassIsTheAutomaticOne()
        {
            double MassWith(double? kg)
            {
                var w = new WorldDocument();
                var o = w.AddBody("box", 0.05, 0.04, 0.03, new WorldPose { Z = 0.1 }, "steel");
                o.MassKg = kg;
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                return p.Scene.Bodies.Single(b => b.Id == o.Id).Mass;
            }

            double auto = MassWith(null), zero = MassWith(0), given = MassWith(0.25);
            _out.WriteLine($"unset {auto * 1000:F1} g, 0 {zero * 1000:F1} g, 250 g given {given * 1000:F1} g");
            Assert.InRange(auto, 0.3, 0.6);   // 60 cm³ of steel: 471 g
            Assert.Equal(auto, zero);
            Assert.Equal(0.25, given, 9);
        }

        private static class MathExt
        {
            public const double Gravity1000g = WorldSpec.MaxGravity;
        }
    }
}
