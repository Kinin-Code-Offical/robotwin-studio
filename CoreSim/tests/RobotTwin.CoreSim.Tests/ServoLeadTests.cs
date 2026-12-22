using System;
using System.Globalization;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [servo-kablo] A servo's own lead is a parameter of the part (mm, case to plug). A micro servo's came 55 mm long
    /// whatever the build: its plug stood 82 mm from the servo's middle, outside a 1:20 car's body. The plug's pins follow
    /// the lead set on the object, in the core as in the app's model (whose own self-test holds the two together): at 0 the
    /// plug sits at the case, and the cables plugged into it are the whole lead.
    /// </summary>
    public class ServoLeadTests
    {
        private readonly ITestOutputHelper _out;

        public ServoLeadTests(ITestOutputHelper output) => _out = output;

        /// <summary>The plug's SIG pin on the body the app's model has for the part (mm along x, from the servo's middle).</summary>
        private static double PlugX(string preset, string? lead)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var servo = w.AddComponent(lib, preset, new WorldPose());
            if (lead != null) servo.Parameters[ServoLeads.Key] = lead;
            var entry = PinTable.Find(servo)!;
            var body = new WorldBodyGeometry { Min = entry.Min, Max = entry.Max };
            return PinTable.PlaceOn(servo, "SIG", body, lib)!.Value.X * 1000;
        }

        [Theory]
        [InlineData("servo-sg90", null, -82.03)]      // as it comes: 13 mm to the case's wall, 55 mm of lead, 14.03 mm of plug
        [InlineData("servo-sg90", "55", -82.03)]
        [InlineData("servo-sg90", "0", -27.03)]       // the plug at the case
        [InlineData("servo-sg90", "20", -47.03)]
        [InlineData("servo-sg90", "150", -177.03)]    // a real servo's whole lead
        [InlineData("servo-sg90", "9999", -527.03)]   // no longer than half a metre
        [InlineData("servo-mg996r", null, 94.38)]     // a standard-size servo's leaves its +x end, 60 mm long as it comes
        [InlineData("servo-mg996r", "0", 34.38)]
        [InlineData("servo-mg996r", "100", 134.38)]
        public void AServosPlugStandsWhereItsLeadEnds(string preset, string? lead, double expected)
        {
            double x = PlugX(preset, lead);
            _out.WriteLine($"{preset}, lead {lead ?? "(as it comes)"} mm: the SIG pin {x.ToString("0.00", CultureInfo.InvariantCulture)} mm from the servo's middle (expected {expected.ToString("0.00", CultureInfo.InvariantCulture)})");
            Assert.Equal(expected, x, 2);
        }

        [Fact]
        public void ACableToAServoStartsAtItsShortenedLeadInARun()
        {
            // the world's own geometry (what a headless run lays its cables on): the cable's servo end moves in with the lead
            var lib = PartLibrary.Default;
            double[] reach = new double[2];
            for (int k = 0; k < 2; k++)
            {
                var w = new WorldDocument();
                var servo = w.AddComponent(lib, "servo-sg90", new WorldPose { Z = 0.01 });
                var cell = w.AddComponent(lib, "bat-9v", new WorldPose { X = 0.1, Z = 0.01 });
                if (k == 1) servo.Parameters[ServoLeads.Key] = "0";
                var cable = w.Connect(new CableEnd { ObjectId = servo.Id, Pin = "V+" }, new CableEnd { ObjectId = cell.Id, Pin = "+" });
                var geometry = new ApproximateGeometry(w, lib) { Pins = true };
                reach[k] = Math.Abs(geometry.PinsOf(cable)!.Value.A.X) * 1000;
            }

            _out.WriteLine($"the cable's end on the servo: {reach[0]:F1} mm from its middle as it comes, {reach[1]:F1} mm with the lead at 0");
            Assert.True(reach[1] < reach[0] - 30, "a servo whose lead is 0 has its cables start at its case");
            Assert.InRange(reach[1], 26.9, 27.1);   // the app's place for it: its plug against its case, 15.7 mm from its middle
        }

        [Fact]
        public void OnlyAServosLeadMovesItsPins()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var led = w.AddComponent(lib, "led5-red", new WorldPose());
            var plain = PinTable.Find(led)!;
            var body = new WorldBodyGeometry { Min = plain.Min, Max = plain.Max };
            var before = PinTable.PlaceOn(led, "A", body, lib)!.Value;
            led.Parameters[ServoLeads.Key] = "0";
            var after = PinTable.PlaceOn(led, "A", body, lib)!.Value;
            Assert.Equal(0, ServoLeads.Shift(led, lib));
            Assert.True((after - before).Length < 1e-12);
        }
    }
}
