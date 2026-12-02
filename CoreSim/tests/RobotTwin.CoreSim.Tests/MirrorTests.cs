using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d11-7] A mirror turns a range finder's beam as light is turned: at 45° the beam goes on at right angles and the
    /// range read is the whole path to what it meets (the wall seen "behind" the mirror); square on, the mirror sends it
    /// straight back and is measured itself. A matt surface stops it.
    /// </summary>
    public class MirrorTests
    {
        private readonly ITestOutputHelper _out;

        public MirrorTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void AMirrorTurnsTheBeamAndTheRangeIsTheWholePath()
        {
            var s = new PhysicsScene { GroundEnabled = false };
            var mirror = s.AddBody(SceneBody.Box("mirror", new Vec3(0.002, 0.2, 0.2), 1, new Vec3(1, 0, 0)));
            mirror.IsStatic = true;
            mirror.Reflectance = 0.9;
            mirror.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 4);   // its face at 45° to the beam
            var wall = s.AddBody(SceneBody.Box("wall", new Vec3(2, 0.02, 2), 1, new Vec3(1, -0.8, 0)));
            wall.IsStatic = true;
            s.Step(1e-3);

            Assert.True(s.RaycastOptical(Vec3.Zero, Vec3.UnitX, 5, out var hit, out double through, ground: false, returnAngle: Optics.ReturnAngle));
            double expected = 1 - 0.001 * Math.Sqrt(2) + 0.79;   // to the mirror's face, then across to the wall's face (0.8 − 0.01)
            _out.WriteLine($"oblique: hit {hit.Body?.Id} at {hit.Distance:F4} m (path {expected:F4} m), {through:F2} of the light");
            Assert.Same(wall, hit.Body);
            Assert.InRange(hit.Distance, expected - 0.002, expected + 0.002);
            Assert.Equal(0.9, through, 6);

            mirror.Orientation = Quat.Identity;   // square on: straight back
            s.Step(1e-3);
            Assert.True(s.RaycastOptical(Vec3.Zero, Vec3.UnitX, 5, out hit, out _, ground: false, returnAngle: Optics.ReturnAngle));
            _out.WriteLine($"square on: hit {hit.Body?.Id} at {hit.Distance:F4} m");
            Assert.Same(mirror, hit.Body);
            Assert.InRange(hit.Distance, 0.998, 1.0);

            mirror.Reflectance = 0;   // matt
            mirror.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 4);
            s.Step(1e-3);
            Assert.True(s.RaycastOptical(Vec3.Zero, Vec3.UnitX, 5, out hit, out _, ground: false, returnAngle: Optics.ReturnAngle));
            Assert.Same(mirror, hit.Body);
        }
    }
}
