using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cekim-isi] Warm air rises by the world's gravity: on the Moon it takes less from a hot part, in weightlessness only what it conducts.</summary>
    public class GravityConvectionTests
    {
        private readonly ITestOutputHelper _out;

        public GravityConvectionTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.1 };

        /// <summary>Churchill and Chu's still air over a cube of side a under a gravity, written out here on its own; never under the 2 W/m²K of a room.</summary>
        private static double Still(double a, double surfaceC, double airC, double gravity)
        {
            double tf = (surfaceC + airC) / 2, rho = Sdk.Atmosphere.Density(tf, 101325, 0), k = 0.0241 + 7.6e-5 * tf;
            double nu = Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006), pr = nu / alpha;
            double ra = gravity * Math.Abs(surfaceC - airC) / (tf + 273.15) * a * a * a / (nu * alpha);
            double root = 0.6 + 0.387 * Math.Pow(ra, 1.0 / 6) / Math.Pow(1 + Math.Pow(0.559 / pr, 9.0 / 16), 8.0 / 27);
            return Math.Max(2, (root * root - 0.36 + ConvectionReference.CubeAtRest) * k / a);
        }

        [Theory]
        [InlineData(9.81)]
        [InlineData(1.62)]
        [InlineData(0)]
        public void AHotCubeCoolsByTheAirItsGravityMoves(double gravity)
        {
            const double Side = 0.05, Dt = 1e-3, Sigma = 5.670374419e-8;
            var w = new WorldDocument();
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            var cube = w.AddBody("box", Side, Side, Side, new WorldPose { Z = 0.5 }, "steel");
            cube.MassKg = 7850 * Side * Side * Side;
            cube.IsStatic = true;
            cube.Parameters["temperature"] = "120";
            var p = WorldPhysics.Build(w, Geometry, null);
            var steel = StructuralMaterial.For("steel");
            double c = cube.MassKg.Value * steel.SpecificHeat, area = 6 * Side * Side, t = 120, earth = 120;
            double Cooled(double at, double g)
            {
                double tk = at + 273.15, ta = 293.15;
                return (Still(Side, at, 20, g) + steel.Emissivity * Sigma * (tk * tk + ta * ta) * (tk + ta)) * area * (at - 20) * Dt / (c * steel.SpecificHeatAt(at) / steel.SpecificHeat);
            }

            for (int i = 0; i < 20000; i++)
            {
                p.Advance(Dt, null);
                t -= Cooled(t, gravity);
                earth -= Cooled(earth, 9.81);
            }

            double model = p.TemperatureOf(cube.Id);
            _out.WriteLine($"g {gravity}: {model:F4} °C after 20 s, the balance {t:F4}, on the Earth {earth:F4}; h {Still(Side, 120, 20, gravity):F2} W/m²K");
            Assert.InRange((120 - model) / (120 - t), 0.99, 1.01);
        }

        /// <summary>A wire's loss to still air: Ra goes with g and with the square of the pressure; without either only conduction and radiation are left.</summary>
        [Fact]
        public void AWiresStillAirIsItsWorldsAir()
        {
            var wire = new HeatedWire("W1", 0, 1, WireMaterial.Nichrome, 0.4e-3, 0.1);
            double Air(double g, double p)
            {
                (wire.Gravity, wire.AirPressure) = (g, p);
                double all = wire.SurfaceLoss(300, 20);
                wire.InVacuum = true;
                double rad = wire.SurfaceLoss(300, 20);
                wire.InVacuum = false;
                return all - rad;
            }

            double Root(double watts) => Math.Sqrt(watts) - Math.Sqrt(Air(0, 101325));   // √Nu − 0.6 goes with Ra^⅙
            double earth = Root(Air(9.81, 101325));
            _out.WriteLine($"{Air(9.81, 101325):F3} W on the Earth, {Air(1.62, 101325):F3} on the Moon, {Air(0, 101325):F3} weightless, {Air(9.81, 60000):F3} at 600 hPa");
            Assert.Equal(Math.Pow(1.62 / 9.81, 1.0 / 6), Root(Air(1.62, 101325)) / earth, 6);
            Assert.Equal(Math.Pow(60000.0 / 101325, 1.0 / 3), Root(Air(9.81, 60000)) / earth, 6);
            // what is left without a pull: Nu = 0.36 of an endless cylinder's
            double film = (300 + 20) / 2.0 + 273.15, k = 0.0241 * Math.Pow(film / 273.15, 0.81);
            Assert.Equal(0.36 * k * Math.PI * 0.1 * 280, Air(0, 101325), 6);
        }

        /// <summary>The wires of a world's circuit stand in its air.</summary>
        [Fact]
        public void ACableInAWorldTakesItsGravityAndItsAir()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 1.62;
            w.Sdk.Atmosphere.AltitudeM = 3000;
            var a = w.AddComponent(PartLibrary.Default, "signal-generator", new WorldPose());
            var b = w.AddComponent(PartLibrary.Default, "resistor", new WorldPose { X = 0.2 });
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = "+" }, new CableEnd { ObjectId = b.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = b.Id, Pin = "B" }, new CableEnd { ObjectId = a.Id, Pin = "-" }, 26);
            using var r = new Automation.WorldRunner(w, new Automation.RunnerOptions { Firmware = false });
            r.Step(0.05);
            var wires = r.Compiled!.Circuit.Devices.OfType<HeatedWire>().ToList();
            _out.WriteLine($"{wires.Count} wires");
            Assert.NotEmpty(wires);
            Assert.All(wires, x => Assert.Equal((1.62, r.Physics!.AirPressure), (x.Gravity, x.AirPressure)));
        }

        /// <summary>A rover's MPU-6050 at rest reads what the ground holds it up with, and nothing while it falls.</summary>
        [Theory]
        [InlineData(9.81)]
        [InlineData(1.62)]
        public void AVehiclesAccelerometerReadsItsArenasGravity(double gravity)
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"))) dir = dir.Parent;
            if (dir == null) return;   // repository layout not available
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            var board = sch.Parts.First(p => lib.Get(p.PartId).Symbol == SymbolKind.Board);
            var imu = sch.AddPart(lib, "gy-521", new GridPoint(200, 200));
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5") })
            {
                VehicleTemplates.Tie(sch, lib, imu, pin, "IMU_" + pin);
                VehicleTemplates.Tie(sch, lib, board, at, "IMU_" + pin);
            }

            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = 4, Depth = 4, Gravity = gravity };
            var options = new Automation.RunnerOptions();
            options.FirmwareSearchPath.Add(System.IO.Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware"));
            using var r = new Automation.VehicleRunner(sch, null, options);
            var chip = Assert.IsType<Firmware.Devices.Mpu6050>(r.I2cDevice(imu.RefDes));
            r.Step(1);
            var stood = new Vec3(chip.AccelX, chip.AccelY, chip.AccelZ);
            var body = r.Mechanics!.Body;
            body.Position += new Vec3(0, 0, 0.5);
            r.Step(0.1);
            // [arac-mpu] falling, a chip reads its own zero, 40 mg off as a real one's: what it read more at rest is the gravity
            var falling = new Vec3(chip.AccelX, chip.AccelY, chip.AccelZ);
            double rest = (stood - falling).Length;
            _out.WriteLine($"g {gravity}: {stood.Z:F3} m/s² at rest, its zero {falling.Length:F3}: {rest:F3}");
            Assert.InRange(rest, gravity - 0.15, gravity + 0.15);
            Assert.InRange(falling.Length, 0.01, 1.6);
            Assert.InRange(((Sandbox.Sensing.ImuReading)r.Carried!.Latest(imu.RefDes)!).TrueAccel.Length, 0, 0.1);
        }
    }
}
