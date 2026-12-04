using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [f-islak-surtunme] Water between two surfaces lubricates them: a wet contact's friction is its pair's wet share of
    /// the dry (Mechanics/Materials.cs), for as long as the film is there. A steel block on a glass ramp at 20° holds dry
    /// (μs 0.60 against tan 20° = 0.36), slides wetted (μk 0.40 × 0.49) at g·(sin θ − μk·cos θ), and stops again on dry
    /// glass (its kinetic 0.40 over the slope's 0.36).
    /// </summary>
    public class WetFrictionTests
    {
        private readonly ITestOutputHelper _out;

        public WetFrictionTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ASteelBlockOnAGlassRampSlidesWhenItIsWetAndStopsWhenItDries()
        {
            const double Angle = 20 * Math.PI / 180;
            bool wet = false;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Wetting = (_, _, _, _) => wet ? (1e-3, 1e-4) : null };
            var tilt = Quat.FromAxisAngle(Vec3.UnitY, Angle);
            var normal = tilt.Rotate(Vec3.UnitZ);
            var down = (s.Gravity - normal * s.Gravity.Dot(normal)).Normalized();   // down the slope
            var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(2, 0.3, 0.02), 10, new Vec3(0, 0, 1), "glass"));
            ramp.Orientation = tilt;
            ramp.IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 1) - down * 0.7 + normal * 0.0351, "steel"));
            block.Orientation = tilt;
            var pair = Materials.Pair("steel", "glass");
            double Along() => (block.Position - new Vec3(0, 0, 1)).Dot(down);   // how far down the slope it is

            for (int i = 0; i < 300; i++) s.Step(1e-3);   // dry: it settles and holds
            double held = Along();
            double drySlip = Math.Abs(held + 0.7);

            wet = true;
            double x0 = Along();
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            double slid = Along() - x0, muWet = pair.KineticFriction * pair.WetFactor;
            double theory = 0.5 * 9.81 * (Math.Sin(Angle) - muWet * Math.Cos(Angle)) * 0.09;

            wet = false;
            for (int i = 0; i < 2000; i++) s.Step(1e-3);   // braking at g·(μk·cos θ − sin θ), 0.33 m/s²
            double speed = block.Velocity.Length;
            _out.WriteLine($"dry: crept {drySlip * 1000:F3} mm in 0.3 s; wet (μk {muWet:F3}): slid {slid * 1000:F2} mm in 0.3 s against {theory * 1000:F2} mm; dried: {speed * 1000:F3} mm/s after 2 s, {Along() * 1000:F0} mm down");
            ValidationRecord.Cells("mech.wet-glass", ValidationRecord.Text("0; {0} mm; 0", "0; {0} mm; 0", ValidationRecord.Num(theory * 1000, "0.00")),   // [d21-1b]
                ValidationRecord.Text("{0} mm; {1} mm; {2} mm/s", "{0} mm; {1} mm; {2} mm/s", ValidationRecord.Num(drySlip * 1000, "0.000"), ValidationRecord.Num(slid * 1000, "0.00"), ValidationRecord.Num(speed * 1000, "0.000")),
                new ValidationRecord.Cell((slid - theory) * 1000, "+0.00", "mm"),
                ValidationRecord.Text("{0} (5 mm/s yapışma hızının altındaki ilk 8 ms'si ıslak statik sürtünmede)", "{0} (its first 8 ms under the 5 mm/s stick speed, at the wet static friction)",
                    ValidationRecord.Pct((slid / theory - 1) * 100, "+0.0")));
            Assert.True(drySlip < 1e-3, "dry, it holds on the slope");
            // its first 8 ms under the 5 mm/s stick speed go at the wet static friction (0.29): 2 mm short of the kinetic's
            Assert.InRange(slid, 0.96 * theory, 1.0 * theory);
            Assert.True(speed < 1e-3, "dry again, it stops");
        }
    }
}
