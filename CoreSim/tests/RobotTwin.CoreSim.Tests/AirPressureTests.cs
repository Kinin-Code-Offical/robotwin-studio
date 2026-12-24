using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hava-basinci] A world 3,000 m up has 69 % of the sea's air pressure for everything in it: a barometer, a vacuum cup, a
    /// cylinder and its compressor, a gas bottle and a wet joint. Gauges read from the air they stand in.
    /// </summary>
    public class AirPressureTests
    {
        private const double Height = 3000;

        private readonly ITestOutputHelper _out;

        public AirPressureTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>The troposphere's pressure at that height, from the hydrostatic law: p₀·(1 − L·z/T₀)^(g·M/(R·L)).</summary>
        private static double Thin => 101325 * Math.Pow(1 - 0.0065 * Height / 288.15, 9.80665 * 0.0289644 / (8.314462 * 0.0065));

        private static WorldDocument Up(WorldDocument w, double altitude)
        {
            w.Sdk.Atmosphere.AltitudeM = altitude;
            return w;
        }

        private static WorldRunner Run(WorldDocument w) => new WorldRunner(w, new RunnerOptions { Firmware = false });

        [Fact]
        public void AVacuumCupHoldsByTheAirRoundIt()
        {
            double Hold(double altitude)
            {
                using var r = Run(Up(WorldCatalog.Build("factory-cell", Lib)!, altitude));
                var tool = r.Physics!.Tools.First(t => t.IsVacuum);
                for (int i = 0; i < 1500 && !tool.Holding; i++) r.Step(0.01);
                r.Step(0.5);
                return tool.HoldForce;
            }

            double sea = Hold(0), up = Hold(Height);
            _out.WriteLine($"holds {sea:0.0} N at the sea, {up:0.0} N at {Height} m ({up / sea:0.0000}; the air {Thin / 101325:0.0000})");
            Assert.InRange(up / sea, Thin / 101325 - 0.002, Thin / 101325 + 0.002);
        }

        private static (WorldDocument World, WorldObject Cylinder, WorldObject Compressor) Rig(double altitude)
        {
            var w = Up(new WorldDocument(), altitude);
            var cy = w.AddComponent(Lib, "cylinder-32x200", new WorldPose { Z = 0.05 });
            cy.IsStatic = true;
            var io = w.AddComponent(Lib, "modbus-io-8di8do", new WorldPose { X = -0.4, Y = 0.3 });
            io.Parameters["port"] = "0";
            var kmp = w.AddComponent(Lib, "compressor-6l", new WorldPose { X = 0.6 });
            kmp.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "DO1" }, new CableEnd { ObjectId = cy.Id, Pin = "SOL" });
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "GND" }, new CableEnd { ObjectId = cy.Id, Pin = "GND" });
            return (w, cy, kmp);
        }

        /// <summary>A stroke fills the cap end from the air's own pressure to 6 bar above it: 6 bar of the swept volume and its end space.</summary>
        [Fact]
        public void ACylinderPushesByItsGaugePressureAndExhaustsIntoTheAir()
        {
            (double Force, double Air, double A, double B) Stroke(double altitude, double celsius)
            {
                var (w, part, _) = Rig(altitude);
                w.Environment.AmbientC = celsius;
                using var r = Run(w);
                var cy = r.Physics!.CylinderOf(part.Id)!;
                var read = MachineQuantities.Of(r.Physics, w).Where(q => q.Object.Id == part.Id).ToDictionary(q => q.Key, q => q);
                Assert.Equal((0.0, 0.0), (Math.Round(read["pa"].Read(), 9), Math.Round(read["pb"].Read(), 9)));   // both ends open to the air
                r.Step(1);
                double before = cy.AirUsed;
                lock (r.Physics.ModbusDevices.Single().Image.Gate) r.Physics.ModbusDevices.Single().Image.Coils[0] = true;
                r.Step(3);
                Assert.True(cy.Extended);
                return (cy.Force, cy.AirUsed - before, read["pa"].Read(), read["pb"].Read());
            }

            var sea = Stroke(0, 20);
            var up = Stroke(Height, 20);
            var cold = Stroke(0, -20);
            double sweep = Math.PI / 4 * 0.032 * 0.032 * 0.2, dead = Math.PI / 4 * 0.032 * 0.032 * 0.004 + 1.5e-6;
            // normal litres at 1.013 bar and 20 °C: what fills the cap end, less the room's air already in its end space
            double Litres(double p) => ((p + 6e5) * (sweep + dead) - p * dead) / 101325 * 1000;
            _out.WriteLine($"sea {sea.Force:0.0} N {sea.Air:0.0000} NL ({Litres(101325):0.0000}); up {up.Force:0.0} N {up.Air:0.0000} NL ({Litres(Thin):0.0000}); A {up.A:0.000} B {up.B:0.000} bar");
            Assert.InRange(up.Force / sea.Force, 0.999, 1.001);
            Assert.InRange(up.A, 5.99, 6.01);
            Assert.InRange(up.B, -0.01, 0.01);
            Assert.InRange(sea.Air / Litres(101325), 0.99, 1.01);
            Assert.InRange(up.Air / Litres(Thin), 0.99, 1.01);
            Assert.InRange(cold.Air / (Litres(101325) * 293.15 / 253.15), 0.99, 1.01);   // cold air is denser: 16 % more of it in the same stroke
            Assert.InRange(cold.Force / sea.Force, 0.999, 1.001);
        }

        [Fact]
        public void ACompressorTakesInTheAirItStandsIn()
        {
            double Seconds(double altitude)
            {
                var (w, _, part) = Rig(altitude);
                part.Parameters["start"] = "5.9";
                using var r = Run(w);
                var c = r.Physics!.CompressorOf(part.Id)!;
                double p0 = c.Pressure;
                r.Step(4);
                Assert.True(c.Running);
                Assert.InRange(MachineQuantities.Of(r.Physics, w).Single(q => q.Object.Id == part.Id && q.Key == "p").Read(), 5.9, 8);
                Assert.Equal(c.Pressure - r.Physics.AirPressure, new RunnerEngine(r).CompressorOf(part.Id)!.Gauge, 6);   // what the app shows
                return (c.Pressure - p0) / 4;
            }

            double sea = Seconds(0), up = Seconds(Height);
            _out.WriteLine($"fills {sea / 1e5:0.0000} bar/s at the sea, {up / 1e5:0.0000} up there ({up / sea:0.000})");
            Assert.InRange(up / sea, Thin / 101325 - 0.01, Thin / 101325 + 0.01);
        }

        [Fact]
        public void AGasBottlesGaugeReadsFromTheAirItStandsIn()
        {
            var w = Up(new WorldDocument(), Height);
            w.Sdk.Atmosphere.PressureHPa = 990;
            var tank = w.AddBody("cylinder", 0.1, 0.1, 0.2, new WorldPose(), "ÇELİK");
            tank.IsStatic = true;
            foreach (var (key, value) in new[] { ("vessel", "true"), ("volume", "1.0"), ("pressure", "6"), ("nozzle", "2") }) tank.Parameters[key] = value;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            double air = Thin * 990 / 1013.25;
            Assert.InRange(p.AirPressure, air - 20, air + 20);
            Assert.InRange(p.Scene.AmbientPressure, air - 20, air + 20);
            Assert.InRange(p.GasOf(tank.Id)!.GaugePressure, 5.999e5, 6.001e5);
            double mass = p.GasOf(tank.Id)!.GasMass;
            // m = pV/RT with the bottle's absolute pressure
            Assert.InRange(mass / ((air + 6e5) * 1e-3 / (287.05 * (w.Environment.AmbientC + 273.15))), 0.99, 1.01);
        }

        /// <summary>A hydraulic unit nobody has started is as warm as the room, and stays so.</summary>
        [Fact]
        public void AHydraulicUnitsOilIsAsWarmAsItsRoom()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 5;
            var part = w.AddComponent(Lib, "hydraulic-unit-8cc", new WorldPose());
            using var r = Run(w);
            var unit = r.Physics!.HydraulicUnitOf(part.Id)!;
            Assert.Equal(5, unit.OilTemperature, 9);
            unit.Running = false;
            r.Step(1);
            Assert.InRange(unit.OilTemperature, 5, 5.2);
        }

        /// <summary>A sketch's altimeter in a world 1,000 m up reads 1,000 m; at 990 hPa by the sea it reads as many metres as the drop is worth.</summary>
        [Theory]
        [InlineData(0, 1013.25, 0)]
        [InlineData(1000, 1013.25, 1000)]
        [InlineData(0, 990, 195)]
        public void ABarometerReadsTheWorldsAir(double altitude, double hPa, double shown)
        {
            var w = Up(new WorldDocument(), altitude);
            w.Sdk.Atmosphere.PressureHPa = hPa;
            var bmp = w.AddComponent(Lib, "bmp280", new WorldPose());
            using var r = Run(w);
            double pa = r.PressureOf(bmp.Id);
            double metres = 44330 * (1 - Math.Pow(pa / 101325, 0.1903));   // what the sensor's libraries work out
            _out.WriteLine($"{pa:0} Pa, {metres:0.0} m");
            Assert.InRange(metres, shown - 3, shown + 3);
        }
    }
}
