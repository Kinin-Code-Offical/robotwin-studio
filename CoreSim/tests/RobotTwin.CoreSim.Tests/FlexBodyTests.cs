using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [flex] A flexible body in the world against beam theory: a steel ruler clamped at one end sags under its own weight as
    /// q·L⁴/(8·E·I) says and swings at its first bending frequency (1.875²/2π)·√(E·I/(μ·L⁴)).
    /// </summary>
    public class FlexBodyTests
    {
        private readonly ITestOutputHelper _out;

        public FlexBodyTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.30, B = 0.025, H = 0.001;   // a 300 mm × 25 mm × 1 mm steel ruler

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static (WorldDocument World, WorldObject Ruler, double Mass) Ruler(double damping)
        {
            var w = new WorldDocument();
            var steel = StructuralMaterial.For("steel");
            var ruler = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, "steel");
            double mass = steel.Density * L * B * H;
            ruler.MassKg = mass;
            ruler.IsStatic = true;   // clamped at its -x end
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            ruler.Parameters[WorldPhysics.FlexDampingKey] = damping.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (w, ruler, mass);
        }

        [Fact]
        public void AClampedRulerSagsAndSwingsAsBeamTheorySays()
        {
            var (w, ruler, mass) = Ruler(0.005);
            var steel = StructuralMaterial.For("steel");
            double ei = steel.E * B * H * H * H / 12, mu = mass / L;
            double sag = mu * 9.81 * Math.Pow(L, 4) / (8 * ei);
            double f1 = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(ei / (mu * Math.Pow(L, 4)));

            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.NotNull(p.FlexPieces(ruler.Id));
            double z0 = p.FlexTip(ruler.Id)!.Value.Z;
            var tip = new List<(double T, double Z)>();
            for (int i = 1; i <= 3000; i++)
            {
                p.Advance(1e-3, null);
                tip.Add((i * 1e-3, p.FlexTip(ruler.Id)!.Value.Z - z0));
            }

            // the swing: released straight, it oscillates about its sag
            var late = tip.Where(s => s.T > 1.0).ToList();
            double mean = late.Average(s => s.Z);
            var ups = new List<double>();
            for (int i = 1; i < late.Count; i++)
                if (late[i - 1].Z < mean && late[i].Z >= mean) ups.Add(late[i].T);
            double f = (ups.Count - 1) / (ups[^1] - ups[0]);
            _out.WriteLine($"sag {-mean * 1000:F3} mm (theory {sag * 1000:F3}), f1 {f:F2} Hz (theory {f1:F2})");
            Assert.InRange(-mean, sag * 0.97, sag * 1.03);
            Assert.InRange(f, f1 * 0.97, f1 * 1.03);
        }

        /// <summary>RW_FLEX_WORLD_SAVE=&lt;file.rwworld&gt;: a 0.5 m steel strip held at one end with a weight at its tip, to run in the app.</summary>
        [Fact]
        public void AWorldWithAFlexibleStripCanBeSaved()
        {
            var w = new WorldDocument();
            var strip = w.AddBody("box", 0.5, 0.025, 0.001, new WorldPose { Z = 0.3 }, "steel");
            strip.Name = "Çelik şerit";
            strip.IsStatic = true;
            strip.MassKg = 7850 * 0.5 * 0.025 * 0.001;
            strip.Parameters[WorldPhysics.FlexKey] = "true";
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = "16";
            var weight = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.24, Z = 0.3 - 0.0205 }, "steel");
            weight.MassKg = 0.05;
            w.Joints.Add(new WorldJoint { Id = "uc", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = strip.Id, AnchorX = 0.24, AnchorZ = 0.3 });
            var again = WorldDocument.FromJson(w.ToJson());
            Assert.Equal("true", again.Find(strip.Id)!.Parameters[WorldPhysics.FlexKey]);
            if (Environment.GetEnvironmentVariable("RW_FLEX_WORLD_SAVE") is { Length: > 0 } save) w.Save(save);
        }

        [Fact]
        public void TheRootStaysClampedAndAHangingMassPullsTheTip()
        {
            var (w, ruler, mass) = Ruler(0.3);
            // 20 g hung at the tip by a fixed joint: the tip load F·L³/(3·E·I) adds to the sag
            var weight = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = L / 2 - 0.005, Z = 0.5 - 0.0105 }, "steel");
            weight.MassKg = 0.020;
            w.Joints.Add(new WorldJoint { Id = "j1", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = ruler.Id, AnchorX = L / 2 - 0.005, AnchorZ = 0.5 });
            var steel = StructuralMaterial.For("steel");
            double ei = steel.E * B * H * H * H / 12, mu = mass / L;
            double expected = mu * 9.81 * Math.Pow(L, 4) / (8 * ei) + 0.020 * 9.81 * Math.Pow(L - 0.005, 2) * (3 * L - (L - 0.005)) / (6 * ei);

            var p = WorldPhysics.Build(w, Geometry, null);
            double z0 = p.FlexTip(ruler.Id)!.Value.Z;
            var root = p.PoseOf(ruler.Id)!.Value.Position;
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            double sag = z0 - p.FlexTip(ruler.Id)!.Value.Z;
            _out.WriteLine($"tip sag with 20 g: {sag * 1000:F2} mm (theory {expected * 1000:F2})");
            Assert.True((p.PoseOf(ruler.Id)!.Value.Position - root).Length < 1e-6, "the clamped end stays");
            Assert.InRange(sag, expected * 0.95, expected * 1.05);
        }
    }
}
