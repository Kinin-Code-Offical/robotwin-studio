using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [em-alan] The magnetic field of currents and magnets (Mechanics/MagneticField.cs) against the formulas: a long straight
    /// wire's μ0·I/(2π·r), a finite solenoid's μ0·n·I·b/√(a² + b²) at its middle and its field off the axis against a
    /// brute-force Biot–Savart sum over its turns, a cylindrical magnet's axial field, and Ampère's force between two
    /// parallel wires (attracting with their currents the same way, repelling the other). In the world: a supply's two leads
    /// to a 40 W heater carry its current out and back and push each other off, nearly as much each, with the field
    /// of the other's rope; a compass above a magnet reads the magnet's field on top of the Earth's, and a linear Hall
    /// sensor gives it as its voltage.
    /// </summary>
    public class MagneticFieldTests
    {
        private readonly ITestOutputHelper _out;

        public MagneticFieldTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ALongStraightWireCirclesItsFieldAtMu0IOver2PiR()
        {
            const double I = 10, R = 0.01;
            var b = MagneticField.Segment(new Vec3(0, 0, -50), new Vec3(0, 0, 50), I, new Vec3(R, 0, 0));
            double theory = MagneticField.Mu0 * I / (2 * Math.PI * R);
            _out.WriteLine($"B at 10 mm from 10 A: {b.Length * 1e6:F4} µT along ({b.X:F3}, {b.Y * 1e6:F3}, {b.Z:F3}) (μ0·I/(2π·r) {theory * 1e6:F4} µT)");
            ValidationRecord.Row("em.wire", theory * 1e6, b.Length * 1e6, "µT", 3, 3);
            Assert.InRange(b.Length, theory * (1 - 1e-6), theory * (1 + 1e-6));
            Assert.True(b.Y > 0 && Math.Abs(b.X) < 1e-12 && Math.Abs(b.Z) < 1e-12, "it circles the current by the right-hand rule");
        }

        [Fact]
        public void ASolenoidsFieldIsTheFiniteSolenoidsInsideAndOut()
        {
            const double A = 0.01, Half = 0.05, Sheet = 1000;   // a 100 mm coil of 20 mm across, 1000 ampere-turns a metre
            var c = MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, A, Half, Sheet, Vec3.Zero);
            double middle = MagneticField.Mu0 * Sheet * Half / Math.Sqrt(A * A + Half * Half);
            _out.WriteLine($"at its middle {c.Z * 1e3:F6} mT (μ0·n·I·b/√(a² + b²) {middle * 1e3:F6} mT)");
            ValidationRecord.Row("em.solenoid", middle * 1e3, c.Z * 1e3, "mT", 4, 4);
            Assert.InRange(c.Z, middle * (1 - 1e-9), middle * (1 + 1e-9));

            // off its axis, inside, at its mouth and outside, against its turns summed piece by piece
            foreach (var p in new[] { new Vec3(0.006, 0, 0.02), new Vec3(0.009, 0.002, 0.049), new Vec3(0.015, 0, 0.03), new Vec3(0.03, 0.01, 0.08) })
            {
                var exact = MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, A, Half, Sheet, p);
                var sum = Vec3.Zero;
                const int Rings = 2000, Sides = 360;
                double perRing = Sheet * 2 * Half / Rings;   // each ring's share of the ampere-turns
                for (int r = 0; r < Rings; r++)
                {
                    double z = -Half + (r + 0.5) * 2 * Half / Rings;
                    for (int s = 0; s < Sides; s++)
                    {
                        double t0 = 2 * Math.PI * s / Sides, t1 = 2 * Math.PI * (s + 1) / Sides;
                        // the polygon's corners pushed out so it encloses the circle's area
                        double rr = A * Math.Sqrt(2 * Math.PI / (Sides * Math.Sin(2 * Math.PI / Sides)));
                        sum += MagneticField.Segment(new Vec3(rr * Math.Cos(t0), rr * Math.Sin(t0), z), new Vec3(rr * Math.Cos(t1), rr * Math.Sin(t1), z), perRing, p);
                    }
                }

                double err = (exact - sum).Length / sum.Length;
                _out.WriteLine($"at ({p.X * 1000:F0}, {p.Y * 1000:F0}, {p.Z * 1000:F0}) mm: closed form ({exact.X * 1e6:F3}, {exact.Y * 1e6:F3}, {exact.Z * 1e6:F3}) µT, its turns summed ({sum.X * 1e6:F3}, {sum.Y * 1e6:F3}, {sum.Z * 1e6:F3}) µT, {err * 100:F3} % apart");
                Assert.True(err < 2e-3);
            }
        }

        [Fact]
        public void ACylindricalMagnetsAxialFieldIsItsSheetCurrents()
        {
            const double Br = 1.3, R = 0.005, L = 0.01;   // a 10 × 10 mm N42 disc
            foreach (double z in new[] { 0.001, 0.005, 0.02 })
            {
                var b = MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, R, L / 2, Br / MagneticField.Mu0, new Vec3(0, 0, L / 2 + z));
                double theory = Br / 2 * ((z + L) / Math.Sqrt((z + L) * (z + L) + R * R) - z / Math.Sqrt(z * z + R * R));
                _out.WriteLine($"{z * 1000:F0} mm off its face: {b.Z * 1e3:F3} mT (Br/2·[(z+L)/√((z+L)²+R²) − z/√(z²+R²)] {theory * 1e3:F3} mT)");
                Assert.InRange(b.Z, theory * (1 - 1e-9), theory * (1 + 1e-9));
            }
        }

        [Theory]
        [InlineData(10, 10)]
        [InlineData(10, -10)]
        public void TwoParallelWiresPushEachOtherAsAmpereSays(double i1, double i2)
        {
            const double L = 1, D = 0.01;
            Vec3 Field(Vec3 p) => MagneticField.Segment(new Vec3(0, 0, 0), new Vec3(0, 0, L), i1, p);
            var wire = new List<Vec3>();
            for (int k = 0; k <= 200; k++) wire.Add(new Vec3(D, 0, k * L / 200));
            var f = MagneticField.ForceOnWire(wire, i2, Field);
            // two equal, aligned parallel wires: μ0·I₁·I₂/(2π)·(√(L² + d²) − d)/d, toward each other with the currents alike
            double theory = MagneticField.Mu0 * i1 * i2 / (2 * Math.PI) * (Math.Sqrt(L * L + D * D) - D) / D;
            _out.WriteLine($"{i1} A and {i2} A, 1 m long, 10 mm apart: {f.X * 1000:F6} mN across ({(i1 * i2 > 0 ? "toward" : "away from")} the other), Ampère {-theory * 1000:F6} mN");
            ValidationRecord.Row(i1 * i2 > 0 ? "em.ampere" : "em.ampere-repel", -theory * 1000, f.X * 1000, "mN", 5, 4);
            Assert.InRange(f.X, -theory - Math.Abs(theory) * 1e-6, -theory + Math.Abs(theory) * 1e-6);
            Assert.True(Math.Abs(f.Z) < Math.Abs(theory) * 1e-6, "no pull along them");
        }

        [Fact]
        public void TheLeadsOfAHeaterPushEachOtherApartInTheWorld()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var psu = w.AddComponent(lib, "psu-12v", new WorldPose { X = 0 });
            psu.IsStatic = true;
            var heater = w.AddComponent(lib, "heater-12v-40w", new WorldPose { X = 0.3 });
            heater.IsStatic = true;
            var outward = w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = heater.Id, Pin = "A" }, 22);
            var back = w.Connect(new CableEnd { ObjectId = heater.Id, Pin = "B" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 22);
            var geo = new ApproximateGeometry(w, lib) { Pins = true };
            var wc = WorldCompiler.Compile(w, lib);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            p.AttachCables(w, geo.PinsOf, 300);
            for (int i = 0; i < 1500; i++)   // the leads settle and lie still: the forces were found where they lie
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            double i1 = wc.CableDevices[outward.Id].Current, i2 = wc.CableDevices[back.Id].Current;
            var f1 = p.MagneticForceOnCable(outward.Id);
            var f2 = p.MagneticForceOnCable(back.Id);
            var a = p.CablePoints(outward.Id)!.ToList();
            var b = p.CablePoints(back.Id)!.ToList();
            // the same forces recomputed from the ropes as they lie now: the other wire's field and the Earth's
            Vec3 FieldOf(List<Vec3> wire, double current, Vec3 q)
            {
                var sum = p.EarthField;
                double core = Math.Sqrt(p.RopeOf(outward.Id)!.ConductorArea / Math.PI);
                for (int k = 0; k + 1 < wire.Count; k++) sum += MagneticField.Segment(wire[k], wire[k + 1], current, q, core);
                return sum;
            }

            // each piece in 64 parts: wherever the leads cross, finer than the world needs
            Vec3 Fine(List<Vec3> wire, double current, Func<Vec3, Vec3> field)
            {
                var sum = Vec3.Zero;
                for (int k = 0; k + 1 < wire.Count; k++) sum += MagneticField.ForceOnPiece(wire[k], wire[k + 1], current, field, 64);
                return sum;
            }

            var check1 = Fine(a, i1, q => FieldOf(b, i2, q));
            var check2 = Fine(b, i2, q => FieldOf(a, i1, q));
            double cos = f1.Dot(f2) / (f1.Length * f2.Length);
            _out.WriteLine($"{i1:F3} A out, {i2:F3} A back; push on the lead out ({f1.X * 1e6:F2}, {f1.Y * 1e6:F2}, {f1.Z * 1e6:F2}) µN (recomputed {check1.Length * 1e6:F2} µN), on the lead back ({f2.X * 1e6:F2}, {f2.Y * 1e6:F2}, {f2.Z * 1e6:F2}) µN (recomputed {check2.Length * 1e6:F2} µN); cos between them {cos:F3}");
            Assert.InRange(i1, 3.0, 3.5);   // 12 V into 3.6 Ω
            Assert.InRange(i2, 3.0, 3.5);
            // to the field's floor: a thousandth of the wire's weight (the kept field is made again past it)
            double floor = 1e-3 * 9.81 * p.RopeOf(outward.Id)!.LinearDensity * p.RopeOf(outward.Id)!.Length;
            _out.WriteLine($"apart from the recomputed: {(f1 - check1).Length * 1e6:F2} and {(f2 - check2).Length * 1e6:F2} µN (floor {floor * 1e6:F1} µN)");
            Assert.True((f1 - check1).Length < floor + 0.01 * check1.Length, "the push on the lead out is its rope's Biot–Savart and Ampère");
            Assert.True((f2 - check2).Length < floor + 0.01 * check2.Length, "the push on the lead back is its rope's Biot–Savart and Ampère");
            // out and back: each pushes the other off, nearly as much (two open pieces of a circuit are not exactly
            // equal and opposite; the rest of the loop runs through the supply and the heater)
            Assert.True(cos < -0.95, "the two leads are not pushed against each other");
            Assert.InRange(f1.Length, 20e-6, 200e-6);   // μ0·I²/(2π)·L/d: 2·10⁻⁷ · 10.3 A² · 0.3 m over 5 … 30 mm
        }

        [Fact]
        public void ACompassAboveAMagnetReadsItsFieldOnTopOfTheEarths()
        {
            double Br = Magnetics.Remanence("N42"); const double R = 0.005, L = 0.004, Gap = 0.03;   // a 10 × 4 mm N42 disc, 30 mm below the compass
            double Read(bool magnet)
            {
                var lib = PartLibrary.Default;
                var w = new WorldDocument();
                var mag = w.AddComponent(lib, "gy-271", new WorldPose { Z = 0.05 });
                var bat = w.AddComponent(lib, "bat-4nimh", new WorldPose { X = -0.5 });
                w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = mag.Id, Pin = "VCC" });
                w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = mag.Id, Pin = "GND" });
                if (magnet)
                {
                    var disc = w.AddBody("cylinder", 2 * R, 2 * R, L, new WorldPose { Z = 0.05 - Gap - L }, "PLA");   // a body's pose is its base
                    disc.IsStatic = true;
                    disc.Parameters[WorldPhysics.MagnetKey] = "N42";
                }

                var geo = new ApproximateGeometry(w, lib);
                var wc = WorldCompiler.Compile(w, lib);
                var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize(InitialState.OperatingPoint);
                var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
                var sensing = WorldSensing.Build(w, wc, p);
                sensing.BindCompass(mag.Id, new Hmc5883l(), null);
                var zs = new List<double>();
                sensing.Sensors.Published += r => { if (r is CompassReading cr) zs.Add(cr.Field.Z); };
                for (int k = 0; k < 2000; k++)
                {
                    sim.Step(1e-3);
                    sensing.Advance(sim.Time, 1e-3, sim);
                }

                return zs.Average();
            }

            double without = Read(false), with = Read(true);
            double theory = Br / 2 * ((Gap + L) / Math.Sqrt((Gap + L) * (Gap + L) + R * R) - Gap / Math.Sqrt(Gap * Gap + R * R)) * 1e4;   // G
            _out.WriteLine($"Bz {without * 1000:F1} mG alone, {with * 1000:F1} mG over the magnet: {(with - without) * 1000:F1} mG of it (Br/2·[…] {theory * 1000:F1} mG)");
            ValidationRecord.Row("em.compass", theory * 1000, (with - without) * 1000, "mG", 1, 2);
            Assert.InRange(with - without, theory * 0.97, theory * 1.03);   // its sensitivity's temperature drift and 2 mG of noise
        }

        [Fact]
        public void AMagnetsFieldLinesCloseThroughIt()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var disc = w.AddBody("cylinder", 0.01, 0.01, 0.01, new WorldPose { Z = 0.1 }, "PLA");
            disc.IsStatic = true;
            disc.Parameters[WorldPhysics.MagnetKey] = "N42";
            var geo = new ApproximateGeometry(w, lib);
            var p = WorldPhysics.Build(w, geo.GeometryOf, null);
            var lines = p.MagneticFieldLines(8);
            int closed = 0;
            double worst = 1;
            foreach (var line in lines)
            {
                if ((line[0] - line[line.Count - 1]).Length < 1e-9 || (line[1] - line[line.Count - 1]).Length < 0.002) closed++;
                for (int i = 0; i + 1 < line.Count; i += 7)
                {
                    var step = line[i + 1] - line[i];
                    if (step.Length < 1e-9) continue;
                    var b = p.MagneticFieldAt((line[i] + line[i + 1]) * 0.5, false);
                    worst = Math.Min(worst, step.Normalized().Dot(b.Normalized()));
                }
            }

            var slice = p.MagneticFieldSlice(new Vec3(-0.02, 0, 0.08), new Vec3(0.04, 0, 0), new Vec3(0, 0, 0.04), 9, 9, false);
            _out.WriteLine($"{lines.Count} lines, {closed} closed through the magnet, {lines.Sum(l => l.Count)} points; the steps along the field to cos {worst:F5}; |B| at the slice's middle {slice[4, 4].Length * 1e3:F1} mT, at its corner {slice[0, 0].Length * 1e3:F3} mT");
            Assert.Equal(8, lines.Count);
            Assert.True(closed >= 6, "a magnet's lines leave one face and come back to the other");
            Assert.True(worst > 0.999, "the lines run along the field");
            Assert.True(slice[4, 4].Length > 100 * slice[0, 0].Length, "strongest at the magnet");
        }

        [Fact]
        public void AHallSensorOverAMagnetGivesItsFieldAsAVoltage()
        {
            double Br = Magnetics.Remanence("N42");
            const double R = 0.005, L = 0.004, Gap = 0.01;   // a 10 × 4 mm N42 disc, 10 mm below the sensor
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            // lying on its back, its branded face up, its element at 50 mm over the disc's axis
            var e = WorldSensing.HallElement;
            var hall = w.AddComponent(lib, "ss49e", new WorldPose { X = -e.X, Y = e.Z, Z = 0.05 - e.Y, Roll = 90 });
            var bat = w.AddComponent(lib, "bat-4nimh", new WorldPose { X = -0.5 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = hall.Id, Pin = "VCC" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = hall.Id, Pin = "GND" });
            var disc = w.AddBody("cylinder", 2 * R, 2 * R, L, new WorldPose { Z = 0.05 - Gap - L }, "PLA");   // a body's pose is its base
            disc.IsStatic = true;
            disc.Parameters[WorldPhysics.MagnetKey] = "N42";
            var geo = new ApproximateGeometry(w, lib);
            var wc = WorldCompiler.Compile(w, lib);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var sensing = WorldSensing.Build(w, wc, p);
            for (int k = 0; k < 20; k++)
            {
                sim.Step(1e-3);
                sensing.Advance(sim.Time, 1e-3, sim);
            }

            var source = wc.Compiled.DevicesOf(wc.ComponentRef(hall.Id)!).OfType<RobotTwin.CoreSim.Analog.Devices.ControlledSource>().Single();
            double gauss = Br / 2 * ((Gap + L) / Math.Sqrt((Gap + L) * (Gap + L) + R * R) - Gap / Math.Sqrt(Gap * Gap + R * R)) * 1e4 + p.EarthField.Z * 1e4;
            double expected = WorldSensing.HallRatio(gauss);
            _out.WriteLine($"{gauss:F1} G through its face: output {source.Level:F5} of its supply (0.5 + 1.4 mV/G at 5 V: {expected:F5}), {(source.Level - 0.5) * 5000:F1} mV at 5 V");
            ValidationRecord.Row("em.hall", expected * 5000, source.Level * 5000, "mV", 1, 3);
            Assert.InRange(source.Level, expected - 1e-5, expected + 1e-5);
            Assert.Equal(0.5, WorldSensing.HallRatio(0));
            Assert.Equal(0.842, WorldSensing.HallRatio(5000));   // saturated past ±1000 G as its sheet's 4.21 V of 5 V
        }

        /// <summary>
        /// [em-alan] The sensor rover's 20 wires carry 1 to 300 mA along each other a few millimetres apart and push each
        /// other by at most a microgram, under a thousandth of their weight: a neighbour that could not push a wire by a
        /// quarter of that even lying along it at contact is left out, and one coming within reach is weighed, not made
        /// again outright. Made again outright, the wires' kernels were made twice a step and the field took 5 s of
        /// compute a simulated second (the cables' share of the rover's step 85 %, from 30 %).
        /// </summary>
        [Fact]
        public void TheWiresOfARoverCarryingMilliamperesCostTheFieldLittle()
        {
            var w = WorldCatalog.Build("sensor-rover", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            var ph = r.Physics!;
            r.Step(0.2);
            int made = ph.FieldKernelsMade;
            for (int i = 0; i < 1000; i++)
            {
                foreach (var b in ph.Scene.Bodies.Where(b => !b.IsStatic))   // driven round a circle: the wires move with it
                    b.Velocity = new Vec3(0.3 * Math.Cos(i * 0.002), 0.3 * Math.Sin(i * 0.002), b.Velocity.Z);
                r.Step(0.001);
            }

            made = ph.FieldKernelsMade - made;
            var pushes = w.Cables.Select(c => ph.MagneticForceOnCable(c.Id).Length).ToList();
            _out.WriteLine($"1000 adımda {made} çekirdek; en büyük itiş {(pushes.Count > 0 ? pushes.Max() : 0):E2} N");
            Assert.InRange(made, 0, 300);   // was 3100
            Assert.All(pushes, p => Assert.True(p < 1e-5, "a microgram or two: under a thousandth of the wires' weight"));
        }

        /// <summary>
        /// [perf] The pushes between wires go with where they lie against each other: the mini drone carried along at 2 m/s, its
        /// wires with it, keeps its kernels and its touching pieces' pushes (both were taken again at every step: the field
        /// was most of the drone's step).
        /// </summary>
        [Fact]
        public void WiresCarriedTogetherKeepTheirKernels()
        {
            var w = WorldCatalog.Build("mini-drone", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            var ph = r.Physics!;
            ph.Scene.Gravity = Vec3.Zero;
            ph.Scene.GroundEnabled = false;
            r.Step(0.2);
            int made = ph.FieldKernelsMade;
            for (int i = 0; i < 500; i++)
            {
                foreach (var b in ph.Scene.Bodies.Where(b => !b.IsStatic))
                {
                    b.Velocity = new Vec3(2, 0, 0);
                    b.AngularVelocity = Vec3.Zero;
                }

                r.Step(0.001);
            }

            made = ph.FieldKernelsMade - made;
            var pushes = w.Cables.Select(c => ph.MagneticForceOnCable(c.Id).Length).ToList();
            _out.WriteLine($"500 steps carried at 2 m/s: {made} kernels for {w.Cables.Count} wires; largest push {(pushes.Count > 0 ? pushes.Max() : 0):E2} N");
            Assert.InRange(made, 0, 1200);   // 3993 before: every wire at every step
        }
    }
}
