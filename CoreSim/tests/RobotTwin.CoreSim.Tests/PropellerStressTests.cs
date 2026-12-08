using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>A propeller's strength is its blades', not the disc it sweeps for the physics.</summary>
    public class PropellerStressTests
    {
        [Fact]
        public void APropellerIsSolvedAsABarAcrossItsHub()
        {
            var w = new WorldDocument();
            var prop = ReadyParts.Add(w, "prop-8045-ccw", new WorldPose { Z = 0.2 });
            var spec = ReadyParts.Of(prop)!;
            var physics = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            Assert.Equal(ShapeKind.Cylinder, physics.Scene.FindBody(prop.Id)!.EffectiveShape!.Kind);   // a disc to the physics

            var part = AnalysisRun.PartOf(w, physics.Scene, prop.Id, physics)!;
            Assert.Equal("box", part.Shape);
            Assert.Equal(spec.Diameter / 2, part.Size.X, 9);   // a blade's length either side of the hub
            double chord = 2 * part.Size.Y;
            Assert.InRange(chord, 0.004, 0.05);                // an 8" blade's mean chord, not the disc's width
            Assert.True(2 * part.Size.Z < chord / 4);          // thin
            var b = part.Solid.Bounds.Size;
            Assert.True(b.X / b.Y >= 6, "slender: the beam model takes it");
        }
    }
}
