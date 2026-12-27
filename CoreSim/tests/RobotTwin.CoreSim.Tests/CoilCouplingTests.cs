using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-bobin-induksiyon] Two air-core windings placed near each other, no transformer part: a sine through one induces
    /// M·dI/dt in the other, M from where they are. An outside tester found the second winding's voltage stayed at nought.
    /// </summary>
    public class CoilCouplingTests
    {
        private readonly ITestOutputHelper _out;

        public CoilCouplingTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private const double Radius = 0.012, Length = 0.01, Turns = 200;

        /// <summary>
        /// Maxwell's mutual inductance of two coaxial circular loops (radii a, b, d apart), by the arithmetic–geometric mean for
        /// the complete elliptic integrals: an independent reckoning.
        /// </summary>
        private static double Loops(double a, double b, double d)
        {
            double k2 = 4 * a * b / ((a + b) * (a + b) + d * d), k = Math.Sqrt(k2);
            // K(k) and E(k) by the AGM: K = π / (2·AGM(1, k')), E = K·(1 − Σ 2ⁿ⁻¹·cₙ²), c₀ = k, cₙ = (aₙ₋₁ − bₙ₋₁) / 2
            double x = 1, y = Math.Sqrt(1 - k2), sum = k2 / 2, pow = 0.5;
            for (int i = 0; i < 40; i++)
            {
                double c = (x - y) / 2;
                pow *= 2;
                sum += pow * c * c;
                double nx = (x + y) / 2;
                y = Math.Sqrt(x * y);
                x = nx;
                if (c < 1e-17) break;
            }

            double kk = Math.PI / (2 * x), ee = kk * (1 - sum);
            return 4e-7 * Math.PI * Math.Sqrt(a * b) * ((2 / k - k) * kk - 2 / k * ee);
        }

        /// <summary>Two coaxial uniform windings' mutual inductance: N1·N2 / (L1·L2) ∬ M_loops(z1 − z2) dz1 dz2 (Gauss, 64 × 64).</summary>
        private static double Windings(double apart)
        {
            var x = new double[64];
            var wt = new double[64];
            double[] gx = { -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498, 0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363 };
            double[] gw = { 0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620, 0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763 };
            for (int panel = 0; panel < 8; panel++)
                for (int g = 0; g < 8; g++)
                {
                    x[panel * 8 + g] = -Length / 2 + Length / 8 * (panel + 0.5 + 0.5 * gx[g]);
                    wt[panel * 8 + g] = Length / 8 * 0.5 * gw[g];
                }

            double m = 0;
            for (int i = 0; i < 64; i++)
                for (int j = 0; j < 64; j++)
                    m += wt[i] * wt[j] * Loops(Radius, Radius, apart + x[i] - x[j]);
            return m * Turns * Turns / (Length * Length);
        }

        private static (WorldDocument W, WorldObject Primary, WorldObject Secondary, WorldObject Load) Pair(double apart)
        {
            var w = new WorldDocument();
            WorldObject Winding(double z)
            {
                var c = w.AddComponent(Lib, "coil", new WorldPose { Z = z });
                c.IsStatic = true;
                c.Parameters["turns"] = Turns.ToString(CultureInfo.InvariantCulture);
                c.Parameters["diameter"] = (2000 * Radius).ToString(CultureInfo.InvariantCulture);
                c.Parameters["length"] = (1000 * Length).ToString(CultureInfo.InvariantCulture);
                c.Parameters["awg"] = "30";
                return c;
            }

            var primary = Winding(0.05);
            var secondary = Winding(0.05 + apart);
            var gen = w.AddComponent(Lib, "signal-generator", new WorldPose { X = -0.2 });
            gen.Parameters["shape"] = "sine";
            gen.Parameters["frequency"] = "1000";
            gen.Parameters["amplitude"] = "5";
            gen.Parameters["rs"] = "50";
            var load = w.AddComponent(Lib, "resistor", new WorldPose { X = 0.2 });
            load.Parameters["resistance"] = "1000000";   // a voltmeter's: the open winding's voltage
            w.Connect(new CableEnd { ObjectId = gen.Id, Pin = "+" }, new CableEnd { ObjectId = primary.Id, Pin = "1" }, 26);
            w.Connect(new CableEnd { ObjectId = primary.Id, Pin = "2" }, new CableEnd { ObjectId = gen.Id, Pin = "-" }, 26);
            w.Connect(new CableEnd { ObjectId = secondary.Id, Pin = "1" }, new CableEnd { ObjectId = load.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = load.Id, Pin = "B" }, new CableEnd { ObjectId = secondary.Id, Pin = "2" }, 26);

            return (w, primary, secondary, load);
        }

        [Theory]
        [InlineData(0.012)]   // 2 mm apart, end to end
        [InlineData(0.03)]
        public void ASineInOneWindingInducesMdIdtInTheOther(double apart)
        {
            var (w, primary, secondary, load) = Pair(apart);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-5 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            var c1 = wc.Compiled.DevicesOf(wc.ComponentRef(primary.Id)!).OfType<Coil>().Single();
            var c2 = wc.Compiled.DevicesOf(wc.ComponentRef(secondary.Id)!).OfType<Coil>().Single();
            var r = wc.Compiled.DevicesOf(wc.ComponentRef(load.Id)!).OfType<Resistor>().Single();
            double i1 = 0, v2 = 0;
            for (int k = 0; k < 40; k++)
            {
                // the world's step 1 ms; the circuit within it in 10 µs steps, the peaks over the last ten periods
                for (int q = 0; q < 100; q++)
                {
                    sim.Step(1e-5);
                    if (k >= 30)
                    {
                        i1 = Math.Max(i1, Math.Abs(c1.Current));
                        v2 = Math.Max(v2, Math.Abs(r.Current) * 1e6);
                    }
                }

                p.Advance(1e-3, sim);
            }

            double m = Windings(apart), expected = 2 * Math.PI * 1000 * m * i1;
            double coupled = c1.Couplings.FirstOrDefault(x => ReferenceEquals(x.Other, c2)).M;
            _out.WriteLine($"{apart * 1000} mm: primary {i1 * 1000:F2} mA peak, secondary {v2 * 1000:F3} mV peak; ω·M·I {expected * 1000:F3} mV (M {m * 1e6:F3} µH, the world's {coupled * 1e6:F3} µH)");
            Assert.True(v2 > 0, "the second winding sees its flux change");
            Assert.InRange(v2 / expected, 0.97, 1.03);
        }

        /// <summary>
        /// [ortak-enerji] Two windings with their currents, one falling away from the other: what their shared field holds goes as
        /// they part, and no step of the circuit gave or took it. The circuit's books and the world's stay closed.
        /// </summary>
        [Fact]
        public void WindingsThatPartTakeTheirSharedFieldOutOfTheBooks()
        {
            var w = new WorldDocument();
            WorldObject Fed(double z, double x, bool held)
            {
                var c = w.AddComponent(Lib, "coil", new WorldPose { Z = z });
                foreach (var (name, value) in new[] { ("turns", Turns.ToString(CultureInfo.InvariantCulture)), ("diameter", "20"), ("length", "10") }) c.Parameters[name] = value;
                c.IsStatic = held;
                var v = w.AddComponent(Lib, "dc-source", new WorldPose { X = x });
                v.Parameters["voltage"] = "5";
                v.IsStatic = true;
                w.Connect(new CableEnd { ObjectId = v.Id, Pin = "+" }, new CableEnd { ObjectId = c.Id, Pin = "1" }, 26);
                w.Connect(new CableEnd { ObjectId = c.Id, Pin = "2" }, new CableEnd { ObjectId = v.Id, Pin = "-" }, 26);
                return c;
            }

            Fed(0.512, -0.2, true);
            var falls = Fed(0.5, 0.2, false);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(0.002);
            var coils = r.Compiled!.DevicesByPart.Values.SelectMany(x => x).OfType<Coil>().ToList();
            double Shared() => coils[0].Current * coils[1].Current * coils[0].Couplings.Select(x => x.M).FirstOrDefault();
            r.RestartEnergy();
            r.Physics!.Energy.Reset();
            r.Physics.EnergyBalance();
            double before = Shared();
            for (int i = 0; i < 12; i++) r.Step(0.005);
            var line = r.Physics.EnergyBalance().Single(x => x.Account == EnergyAccount.Electrical);
            double told = r.CircuitEnergy().Sum(x => x.Given - x.Heat - x.Held - (double.IsNaN(x.Work) ? 0 : x.Work));
            double after = Shared();
            _out.WriteLine($"fell to {(r.TryGetBody(falls.Id, out var b) ? b.Position.Z : double.NaN):F4} m; shared {before * 1e6:F3} uJ, then {after * 1e6:F3}; the world's books short {line.Unaccounted * 1e6:F4} uJ, the circuit's {told * 1e6:F4}");
            Assert.True(Math.Abs(before) > 5 * Math.Abs(after) && Math.Abs(before) > 1e-6, "they part while they carry their currents");
            Assert.InRange(Math.Abs(line.Unaccounted), 0, 0.05 * Math.Abs(before));
        }

        [Fact]
        public void TheHeadlessRunnerCouplesThemToo()
        {
            // the API's world: its own circuit step (the app's 0.2 ms), stepped as an agent would, a tenth of a millisecond at a time
            const double apart = 0.012;
            var (w, _, _, _) = Pair(apart);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var devices = r.Compiled!.DevicesByPart.Values.SelectMany(x => x).ToList();
            var coils = devices.OfType<Coil>().ToList();
            var load = devices.OfType<Resistor>().Single(x => !(x is Coil) && x.Resistance > 1e5);
            Assert.Equal(2, coils.Count);
            double i1 = 0, v2 = 0;
            for (int k = 0; k < 400; k++)
            {
                r.Step(1e-4);
                if (k < 300) continue;
                i1 = Math.Max(i1, coils.Max(c => Math.Abs(c.Current)));
                v2 = Math.Max(v2, Math.Abs(load.Current) * load.Resistance);
            }

            double expected = 2 * Math.PI * 1000 * Windings(apart) * i1;
            _out.WriteLine($"runner: primary {i1 * 1000:F2} mA peak, secondary {v2 * 1000:F3} mV peak; ω·M·I {expected * 1000:F3} mV");
            Assert.InRange(v2 / expected, 0.9, 1.1);   // sampled each 0.1 ms: the peaks a little low
        }

        /// <summary>
        /// Coil b's flux linkage per ampere in coil a (H) from a's field: a as its sheet current N·I/(2h) (Derby–Olbert), its
        /// field through b's turns (eight planes along b, each disc by Gauss in radius and evenly round): a reckoning apart
        /// from the engine's circle-to-circle Neumann sum.
        /// </summary>
        private static double FluxMutual(Vec3 ca, Vec3 na, Vec3 cb, Vec3 nb)
        {
            double sheet = Turns / Length;   // per ampere
            var u = nb.Cross(Math.Abs(nb.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Normalized();
            var v = nb.Cross(u);
            double[] gx = { -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498, 0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363 };
            double[] gw = { 0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620, 0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763 };
            double linkage = 0;
            for (int s = 0; s < 8; s++)
            {
                var plane = cb + nb * (Length / 2 * gx[s]);
                double flux = 0;
                for (int i = 0; i < 8; i++)
                {
                    double r = Radius * (1 + gx[i]) / 2, wr = Radius / 2 * gw[i];
                    for (int j = 0; j < 64; j++)
                    {
                        double t = 2 * Math.PI * (j + 0.5) / 64;
                        var p = plane + (u * Math.Cos(t) + v * Math.Sin(t)) * r;
                        flux += MagneticField.Solenoid(ca, na, Radius, Length / 2, sheet, p).Dot(nb) * r * wr * (2 * Math.PI / 64);
                    }
                }

                linkage += gw[s] / 2 * flux;
            }

            return Turns * linkage;
        }

        [Fact]
        public void TheMutualInductanceFollowsWhereTheyAreAndHowTheyFace()
        {
            var o = Vec3.Zero;
            double M(Vec3 cb, Vec3 nb) => Induction.CoilMutual(o, Vec3.UnitZ, Radius, Length / 2, Turns, cb, nb, Radius, Length / 2, Turns);
            var up = new Vec3(0, 0, 0.03);
            var tilted = new Vec3(1, 0, 1).Normalized();
            var cases = new (string Name, Vec3 Centre, Vec3 Axis)[]
            {
                ("coaxial", up, Vec3.UnitZ), ("flipped", up, -Vec3.UnitZ), ("tilted 45°", up, tilted),
                ("side by side", new Vec3(0.03, 0, 0), Vec3.UnitZ), ("across, on its axis", up, Vec3.UnitX)
            };
            double coaxial = M(up, Vec3.UnitZ);
            foreach (var (name, c, n) in cases)
            {
                double engine = M(c, n), flux = FluxMutual(o, Vec3.UnitZ, c, n);
                _out.WriteLine($"{name}: {engine * 1e6:F4} µH, from the field's flux {flux * 1e6:F4} µH");
                Assert.True(Math.Abs(engine - flux) < 0.01 * Math.Abs(coaxial), $"{name}: Neumann against the flux");
            }

            Assert.True(M(up, -Vec3.UnitZ) < 0 && Math.Abs(M(up, -Vec3.UnitZ) + coaxial) < 1e-9 * coaxial, "flipped, the same with its sign turned");
            Assert.True(M(new Vec3(0.03, 0, 0), Vec3.UnitZ) < 0, "side by side, the field comes back through it");
            Assert.True(Math.Abs(M(up, Vec3.UnitX)) < 1e-6 * coaxial, "across the field, nothing links it");
        }

        [Fact]
        public void AShortedSecondaryOpposesThePrimarysChange()
        {
            // Lenz: shorted, the secondary's current runs against the primary's (its flux opposes the change), and the
            // primary sees the secondary reflected into its loop, Z = R₁ + jωL₁ + ω²M² / (R₂ + jωL₂)
            double Primary(double load, out Coil c1, out Coil c2, out double together)
            {
                var (w, primary, secondary, l) = Pair(0.012);
                l.Parameters["resistance"] = load.ToString(CultureInfo.InvariantCulture);
                var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
                var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-5 });
                sim.Initialize(InitialState.OperatingPoint);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
                c1 = wc.Compiled.DevicesOf(wc.ComponentRef(primary.Id)!).OfType<Coil>().Single();
                c2 = wc.Compiled.DevicesOf(wc.ComponentRef(secondary.Id)!).OfType<Coil>().Single();
                double peak = 0, both = 0, a = 0, b = 0;
                for (int k = 0; k < 40; k++)
                {
                    for (int q = 0; q < 100; q++)
                    {
                        sim.Step(1e-5);
                        if (k < 30) continue;
                        peak = Math.Max(peak, Math.Abs(c1.Current));
                        both += c1.Current * c2.Current;
                        a += c1.Current * c1.Current;
                        b += c2.Current * c2.Current;
                    }

                    p.Advance(1e-3, sim);
                }

                together = both / Math.Sqrt(a * b);   // the currents' correlation over ten periods
                return peak;
            }

            double open = Primary(1e6, out _, out _, out _), shorted = Primary(0.01, out var b1, out var b2, out double together);
            double w = 2 * Math.PI * 1000, l1 = b1.Inductance, l2 = b2.Inductance, m = b1.Couplings.Single().M;
            double r1 = 50 + b1.Resistance, r2 = 0.01 + b2.Resistance;
            // |Z| of each: the primary loop with the secondary reflected into it
            double den = r2 * r2 + w * w * l2 * l2;
            double zr = r1 + w * w * m * m * r2 / den, zi = w * l1 - w * w * m * m * w * l2 / den;
            double ratio = Math.Sqrt((r1 * r1 + w * w * l1 * l1) / (zr * zr + zi * zi));
            _out.WriteLine($"primary {open * 1000:F2} mA with the secondary open, {shorted * 1000:F2} mA shorted ({shorted / open:F4}×; the reflected impedance says {ratio:F4}×); L1 {l1 * 1e3:F3} mH, L2 {l2 * 1e3:F3} mH, M {m * 1e6:F1} µH");
            // i₂ = −jωM·i₁ / (R₂ + jωL₂): behind the primary's by 90° and the secondary's own lag, cos of that is −sin(atan(ωL₂/R₂))
            double against = -Math.Sin(Math.Atan(w * l2 / r2));
            _out.WriteLine($"the two currents' correlation {together:F3}, i₂ = −jωM·i₁/(R₂ + jωL₂) says {against:F3}");
            Assert.True(together < 0, "the secondary's current runs against the primary's");
            Assert.InRange(together - against, -0.03, 0.03);
            Assert.InRange(shorted / open / ratio, 0.995, 1.005);
        }

        [Theory]
        [InlineData(0.012, true)]
        [InlineData(0.5, false)]
        public void TwoInductorsSideBySideAreATransformer(double apart, bool near)
        {
            // two 1 mH circuit inductors placed in the world: their windings' flux links each other as a coil's does
            var w = new WorldDocument();
            WorldObject Inductor(double x)
            {
                var l = w.AddComponent(Lib, "inductor", new WorldPose { X = x, Z = 0.01 });
                l.IsStatic = true;
                l.Parameters["inductance"] = "0.001";
                l.Parameters["dcr"] = "2";
                return l;
            }

            var primary = Inductor(0);
            var secondary = Inductor(apart);
            var gen = w.AddComponent(Lib, "signal-generator", new WorldPose { X = -0.2 });
            gen.Parameters["shape"] = "sine";
            gen.Parameters["frequency"] = "1000";
            gen.Parameters["amplitude"] = "5";
            gen.Parameters["rs"] = "50";
            var load = w.AddComponent(Lib, "resistor", new WorldPose { X = 0.2, Y = 0.2 });
            load.Parameters["resistance"] = "1000000";
            w.Connect(new CableEnd { ObjectId = gen.Id, Pin = "+" }, new CableEnd { ObjectId = primary.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = primary.Id, Pin = "B" }, new CableEnd { ObjectId = gen.Id, Pin = "-" }, 26);
            w.Connect(new CableEnd { ObjectId = secondary.Id, Pin = "A" }, new CableEnd { ObjectId = load.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = load.Id, Pin = "B" }, new CableEnd { ObjectId = secondary.Id, Pin = "B" }, 26);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-5 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            var l1 = wc.Compiled.DevicesOf(wc.ComponentRef(primary.Id)!).OfType<Inductor>().Single();
            var l2 = wc.Compiled.DevicesOf(wc.ComponentRef(secondary.Id)!).OfType<Inductor>().Single();
            var r = wc.Compiled.DevicesOf(wc.ComponentRef(load.Id)!).OfType<Resistor>().Single();
            double i1 = 0, v2 = 0;
            for (int k = 0; k < 40; k++)
            {
                for (int q = 0; q < 100; q++)
                {
                    sim.Step(1e-5);
                    if (k < 30) continue;
                    i1 = Math.Max(i1, Math.Abs(l1.Current));
                    v2 = Math.Max(v2, Math.Abs(r.Current) * 1e6);
                }

                p.Advance(1e-3, sim);
            }

            double m = l1.Couplings.FirstOrDefault(x => ReferenceEquals(x.Other, l2)).M, expected = 2 * Math.PI * 1000 * Math.Abs(m) * i1;
            _out.WriteLine($"{apart * 1000} mm: L {l1.Inductance * 1e3:F3} mH each, M {m * 1e6:F3} µH (k {Math.Abs(m) / l1.Inductance:F4}); primary {i1 * 1000:F2} mA, secondary {v2 * 1000:F3} mV, ω·M·I {expected * 1000:F3} mV");
            Assert.InRange(l1.Inductance, 0.999e-3, 1.001e-3);   // its own inductance kept
            if (!near)
            {
                Assert.Equal(0, m);
                Assert.True(v2 < 1e-6, "half a metre apart nothing links them");
                return;
            }

            Assert.True(m != 0 && Math.Abs(m) < l1.Inductance, "coupled, below perfect coupling");
            Assert.InRange(v2 / expected, 0.97, 1.03);
        }

        /// <summary>
        /// An open second winding's voltage read through the API by the objects' names, as an agent writes it: circuit.voltage
        /// took "object:pin" by the object's id alone, so an outside tester's "Secondary:1" was not found and the induced
        /// voltage looked absent.
        /// </summary>
        [Fact]
        public void TheApiReadsAnOpenSecondarysVoltageByItsName()
        {
            using var s = new ApiSession();
            System.Text.Json.Nodes.JsonNode Ok(string method, string json)
            {
                var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}"))!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var made = Ok("world.edit", "{\"ops\":[" +
                "{\"op\":\"add_part\",\"part\":\"coil\",\"position\":[0,0,0.05],\"fixed\":true,\"name\":\"Primary\"}," +
                "{\"op\":\"add_part\",\"part\":\"coil\",\"position\":[0,0,0.07],\"fixed\":true,\"name\":\"Secondary\"}," +
                "{\"op\":\"add_part\",\"part\":\"signal-generator\",\"position\":[-0.2,0,0],\"name\":\"Gen\",\"params\":{\"shape\":\"sine\",\"frequency\":1000,\"amplitude\":5}}," +
                "{\"op\":\"connect\",\"a\":\"Gen:+\",\"b\":\"Primary:1\"},{\"op\":\"connect\",\"a\":\"Primary:2\",\"b\":\"Gen:-\"}]}");
            string id = (string)made["ids"]![1]!;   // the second winding, by the id the edit gave it
            double peak = 0, worst = 0;
            for (int k = 0; k < 40; k++)
            {
                Ok("sim.step", "{\"dt\":0.0001,\"steps\":1}");
                double byName = (double)Ok("circuit.voltage", "{\"node\":\"Secondary:1\"}") - (double)Ok("circuit.voltage", "{\"node\":\"Secondary:2\"}");
                double byId = (double)Ok("circuit.voltage", "{\"node\":\"" + id + ":1\"}") - (double)Ok("circuit.voltage", "{\"node\":\"" + id + ":2\"}");
                if (k > 10) peak = Math.Max(peak, Math.Abs(byName));
                worst = Math.Max(worst, Math.Abs(byName - byId));
            }

            _out.WriteLine($"open secondary, read by its name: {peak * 1000:F1} mV peak; by name against by id {worst:E1} V");
            Assert.True(peak > 0.1, "the open winding's induced voltage is there to read");
            Assert.Equal(0, worst);
        }
    }
}
