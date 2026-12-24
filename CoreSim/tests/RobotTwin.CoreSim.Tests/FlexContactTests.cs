using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-10] A flexible body against rigid ones: a ruler laid on two knife edges sags between them as a simply supported
    /// beam does, q·L²·(5L² − 24a²)/(384·E·I) with its overhangs a; on a wooden slope it holds below its static friction's
    /// angle and slides above its kinetic one's; a strip hanging between two rubber jaws holds while 2·μ·N carries its
    /// weight and slips when it does not.
    /// </summary>
    public class FlexContactTests
    {
        private readonly ITestOutputHelper _out;

        public FlexContactTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static WorldObject Flexible(WorldDocument w, double sx, double sy, double sz, WorldPose pose, string material = "steel")
        {
            var m = StructuralMaterial.For(material);
            var o = w.AddBody("box", sx, sy, sz, pose, material);
            o.MassKg = m.Density * sx * sy * sz;
            o.Parameters[WorldPhysics.FlexKey] = "true";
            o.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            o.Parameters[WorldPhysics.FlexSegmentsKey] = "20";
            return o;
        }

        /// <summary>The beam's centre line height at <paramref name="x"/>, between its pieces.</summary>
        private static double HeightAt(WorldPhysics p, string id, double x)
        {
            var pieces = p.FlexPieces(id)!.Select(q => q.Position).OrderBy(q => q.X).ToList();
            for (int i = 0; i + 1 < pieces.Count; i++)
                if (pieces[i].X <= x && x <= pieces[i + 1].X)
                {
                    double t = (x - pieces[i].X) / (pieces[i + 1].X - pieces[i].X);
                    return pieces[i].Z + t * (pieces[i + 1].Z - pieces[i].Z);
                }

            return double.NaN;
        }

        [Fact]
        public void ARulerOnTwoKnifeEdgesSagsAsASimplySupportedBeam()
        {
            const double Length = 0.4, B = 0.025, H = 0.001, Span = 0.38, Edge = 0.004, Top = 0.5;
            var w = new WorldDocument();
            foreach (double x in new[] { -Span / 2, Span / 2 })
            {
                var edge = w.AddBody("box", Edge, 0.06, Top, new WorldPose { X = x + Math.Sign(x) * Edge / 2 }, "steel");   // (sagging, it lies on their inner sides)
                edge.IsStatic = true;
            }

            var ruler = Flexible(w, Length, B, H, new WorldPose { Z = Top + 0.0002 });
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 2500; i++) p.Advance(1e-3, null);
            var steel = StructuralMaterial.For("steel");
            double q = steel.Density * B * H * 9.81, ei = steel.E * B * H * H * H / 12, a = (Length - Span) / 2;
            double theory = q * Span * Span * (5 * Span * Span - 24 * a * a) / (384 * ei);
            double sag = (HeightAt(p, ruler.Id, -Span / 2) + HeightAt(p, ruler.Id, Span / 2)) / 2 - HeightAt(p, ruler.Id, 0);
            _out.WriteLine($"sag between the edges {sag * 1000:F3} mm (simply supported beam {theory * 1000:F3} mm)");
            ValidationRecord.Row("flex.simply-supported", theory * 1000, sag * 1000, "mm", 3, 1);
            Assert.InRange(sag, 0.95 * theory, 1.05 * theory);
        }

        [Theory]
        [InlineData(0.7, false)]
        [InlineData(1.3, true)]
        public void ARulerOnASlopeHoldsOrSlidesByItsFriction(double share, bool slides)
        {
            var pair = Materials.Pair("steel", "wood");
            double mu = slides ? pair.KineticFriction : pair.StaticFriction, angle = Math.Atan(share * mu);
            var w = new WorldDocument();
            var tilt = new WorldPose { Z = 0.3, Pitch = -angle * 180 / Math.PI };
            var slope = w.AddBody("box", 0.6, 0.2, 0.02, tilt, "wood");
            slope.IsStatic = true;
            var at = tilt.ToWorld(new Vec3(0, 0, 0.0201));
            var ruler = Flexible(w, 0.2, 0.025, 0.002, new WorldPose { X = at.X, Y = at.Y, Z = at.Z, Pitch = -angle * 180 / Math.PI });
            ruler.Parameters[WorldPhysics.FlexSegmentsKey] = "10";
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 100; i++) p.Advance(1e-3, null);
            var start = p.FlexTip(ruler.Id)!.Value;
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            double moved = (p.FlexTip(ruler.Id)!.Value - start).Length;
            _out.WriteLine($"steel on wood μs {pair.StaticFriction}, μk {pair.KineticFriction}: at {angle * 180 / Math.PI:F1}° the ruler moved {moved * 1000:F1} mm in 1 s");
            if (slides) Assert.True(moved > 0.05, "it slides down");
            else Assert.True(moved < 0.002, "it holds");
        }

        [Theory]
        [InlineData(2.0, false)]
        [InlineData(0.5, true)]
        public void AStripBetweenTwoJawsHoldsWhileTheirFrictionCarriesIt(double share, bool slips)
        {
            const double L = 0.2, B = 0.025, H = 0.003, Top = 0.6;
            var w = new WorldDocument();
            var strip = Flexible(w, H, B, L, new WorldPose { Z = Top - L });
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = "10";
            var fixedJaw = w.AddBody("box", 0.01, 0.04, 0.02, new WorldPose { X = -H / 2 - 0.005, Z = Top - 0.022 }, "rubber");
            fixedJaw.IsStatic = true;
            var jaw = w.AddBody("box", 0.01, 0.04, 0.02, new WorldPose { X = H / 2 + 0.005, Z = Top - 0.022 }, "rubber");
            jaw.MassKg = 0.05;
            w.Joints.Add(new WorldJoint { Id = "rail", Kind = WorldJointKind.Slider, ObjectA = jaw.Id, ObjectB = null, AnchorX = H / 2 + 0.005, AnchorZ = Top - 0.012, AxisX = 1, AxisY = 0, AxisZ = 0 });
            var p = WorldPhysics.Build(w, Geometry, null);
            var pair = Materials.Pair("steel", "rubber");
            double weight = strip.MassKg!.Value * 9.81, mu = slips ? pair.KineticFriction : pair.StaticFriction;
            double press = share * weight / (2 * mu);
            var body = p.Scene.Bodies.First(b => b.Id == jaw.Id);
            double z0 = 0;
            for (int i = 0; i < 1300; i++)
            {
                body.AddForceAtPoint(new Vec3(-press, 0, 0), body.Position);
                p.Advance(1e-3, null);
                if (i == 299) z0 = p.FlexTip(strip.Id)!.Value.Z;
            }

            double drop = z0 - p.FlexTip(strip.Id)!.Value.Z;
            _out.WriteLine($"steel strip {weight:F3} N between rubber jaws (μs {pair.StaticFriction}, μk {pair.KineticFriction}) pressed with {press:F3} N: it dropped {drop * 1000:F1} mm in 1 s");
            if (slips) Assert.True(drop > 0.05, "it slips out");
            else Assert.True(drop < 0.002, "the jaws hold it");
        }
    }
}
