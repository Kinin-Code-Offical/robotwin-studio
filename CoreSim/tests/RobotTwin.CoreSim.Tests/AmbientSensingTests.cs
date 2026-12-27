using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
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
    /// [ambient] The sensors of the surroundings read the world: temperature from the heat network, light from the room and
    /// the world's LEDs, motion from warm things moving, sound from buzzers, obstacles and liquids from what is there.
    /// </summary>
    public class AmbientSensingTests
    {
        private readonly ITestOutputHelper _out;

        public AmbientSensingTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private sealed class Rig
        {
            public WorldDocument World = null!;
            public WorldCircuit Circuit = null!;
            public AnalogSimulator Sim = null!;
            public WorldPhysics Physics = null!;
            public WorldSensing Sensing = null!;

            public void Run(double seconds, double dt = 1e-3, Action? each = null)
            {
                int n = (int)Math.Round(seconds / dt);
                for (int i = 0; i < n; i++)
                {
                    Sim.Step(dt);
                    Physics.Advance(dt, Sim);
                    Sensing.Advance(Sim.Time, dt, Sim);
                    each?.Invoke();
                }
            }

            public double Volts(WorldObject o, string pin, string gnd = "GND") =>
                Circuit.Compiled.PinVoltage(Sim, Circuit.ComponentRef(o.Id)!, pin) - Circuit.Compiled.PinVoltage(Sim, Circuit.ComponentRef(o.Id)!, gnd);

            public T Device<T>(WorldObject o) where T : AnalogDevice => Circuit.Compiled.DevicesOf(Circuit.ComponentRef(o.Id)!).OfType<T>().First();
        }

        private static Rig Build(WorldDocument w)
        {
            var wc = WorldCompiler.Compile(w, Lib, c => 0.2);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            return new Rig { World = w, Circuit = wc, Sim = sim, Physics = p, Sensing = WorldSensing.Build(w, wc, p) };
        }

        private static void Power(WorldDocument w, WorldObject bat, WorldObject part, string plus = "VCC", string minus = "GND")
        {
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = part.Id, Pin = plus }, 24);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = part.Id, Pin = minus }, 24);
        }

        private static string Inv(double v) => v.ToString(CultureInfo.InvariantCulture);

        [Fact]
        public void TemperatureSensorsReadTheObjectTheyAreOn()
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
            var lm35 = w.AddComponent(Lib, "lm35", new WorldPose { X = 0.1 });
            var tmp36 = w.AddComponent(Lib, "tmp36", new WorldPose { X = 0.2 });
            var ntc = w.AddComponent(Lib, "ntc", new WorldPose { X = 0.3 });
            lm35.Parameters["temperature"] = "60";   // a hot part: its node starts there and cools in the air
            tmp36.Parameters["temperature"] = "-10";
            Power(w, bat, lm35);
            Power(w, bat, tmp36);
            var r = Build(w);
            r.Run(0.05);
            double air = w.Environment.AmbientC;
            double vLm = r.Volts(lm35, "OUT"), vTmp = r.Volts(tmp36, "OUT");
            double tLm = r.Physics.TemperatureOf(lm35.Id), tTmp = r.Physics.TemperatureOf(tmp36.Id);
            var thermistor = r.Device<Thermistor>(ntc);
            _out.WriteLine($"LM35 at {tLm:F2} °C → {vLm * 1000:F1} mV; TMP36 at {tTmp:F2} °C → {vTmp * 1000:F1} mV; NTC senses {thermistor.SensedTempC:F2} °C (air {air:F1} °C)");
            ValidationRecord.Cells("el.lm35-tmp36", ValidationRecord.Text("{0} / {1} mV", "{0} / {1} mV", ValidationRecord.Num(10 * tLm, "0.0"), ValidationRecord.Num(500 + 10 * tTmp, "0.0")),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} mV", "{0} / {1} mV", ValidationRecord.Num(vLm * 1000, "0.0"), ValidationRecord.Num(vTmp * 1000, "0.0")),
                ValidationRecord.Text("{0} / {1} mV", "{0} / {1} mV", ValidationRecord.Num(vLm * 1000 - 10 * tLm, "+0.0"), ValidationRecord.Num(vTmp * 1000 - 500 - 10 * tTmp, "+0.0")), ValidationRecord.Cell.Of("≈0"));
            Assert.InRange(vLm, 0.01 * tLm - 0.01, 0.01 * tLm + 0.01);   // 10 mV/°C behind its 100 Ω output
            Assert.True(tLm > 55, "the LM35 is still hot");
            Assert.InRange(vTmp, 0.5 + 0.01 * tTmp - 0.01, 0.5 + 0.01 * tTmp + 0.01);   // 500 mV at 0 °C, below zero too
            Assert.InRange(thermistor.SensedTempC, air - 0.01, air + 0.01);   // no longer its parameter's 25 °C: the air it sits in

            // an NTC glued to a hot steel block reads it, some kelvin low: its bead holds little heat and sheds 2 mW/K to the air
            var w2 = new WorldDocument();
            var block = w2.AddBody("box", 0.05, 0.05, 0.03, new WorldPose(), "ÇELİK");
            block.IsStatic = true;
            block.Parameters["temperature"] = "90";
            var ntc2 = w2.AddComponent(Lib, "ntc", new WorldPose { Z = 0.03 });
            w2.Joints.Add(new WorldJoint { Id = "J1", ObjectA = ntc2.Id, ObjectB = block.Id, Fastening = "epoksi" });
            var r2 = Build(w2);
            var t2 = r2.Device<Thermistor>(ntc2);
            r2.Run(0.01);
            double start = t2.SensedTempC;
            r2.Run(20, 2e-3);
            _out.WriteLine($"NTC on a 90 °C block: {start:F2} °C → {t2.SensedTempC:F2} °C after 20 s (node {r2.Physics.TemperatureOf(ntc2.Id):F2} °C)");
            Assert.True(start < 30, "it starts at the room's");
            Assert.InRange(t2.SensedTempC, 84, 90);
            Assert.InRange(t2.SensedTempC, r2.Physics.TemperatureOf(ntc2.Id) - 0.05, r2.Physics.TemperatureOf(ntc2.Id) + 0.05);
        }

        [Fact]
        public void BarometerDieTakesItsObjectsTemperature()
        {
            var w = new WorldDocument();
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { X = 0.2 });
            uno.Firmware = new RobotTwin.CoreSim.Formats.FirmwareSource { FileName = "Barometer.ino.hex", Hex = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "Barometer.ino.hex")) };
            var bmp = w.AddComponent(Lib, "bmp280", new WorldPose());
            bmp.Parameters["temperature"] = "45";
            foreach (var (pin, at) in new[] { ("SDA", "A4"), ("SCL", "A5"), ("VCC", "3V3"), ("GND", "GND1") })
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = at }, new CableEnd { ObjectId = bmp.Id, Pin = pin });
            using var r = new RobotTwin.CoreSim.Automation.WorldRunner(w);
            r.Step(0.05);
            var baro = Assert.Single(r.I2cDeviceMap.Values.OfType<RobotTwin.CoreSim.Firmware.Devices.Bmp280>());
            double t = r.Physics!.TemperatureOf(bmp.Id);
            _out.WriteLine($"BMP280 object at {t:F2} °C, its die at {baro.TemperatureC:F2} °C (air {w.Environment.AmbientC:F1} °C)");
            Assert.True(t > 44);
            Assert.Equal(t, baro.TemperatureC, 0.05);   // the object it is on, no longer the air
        }

        [Fact]
        public void LdrSeesTheRoomItsShadeAndTheLed()
        {
            // in the open, facing up: the room's light
            var w = new WorldDocument();
            var ldr = w.AddComponent(Lib, "ldr", new WorldPose { Z = 0.0 });
            var r = Build(w);
            r.Run(0.2);
            var cell = r.Device<Photoresistor>(ldr);
            double open = cell.Lux;
            _out.WriteLine($"LDR in the open: {open:F0} lx (room {r.Sensing.RoomLux:F0} lx)");
            Assert.InRange(open, 0.85 * r.Sensing.RoomLux, 1.02 * r.Sensing.RoomLux);

            // under an upturned box: dark
            var w2 = new WorldDocument();
            var ldr2 = w2.AddComponent(Lib, "ldr", new WorldPose());
            var lid = w2.AddBody("box", 0.06, 0.06, 0.004, new WorldPose { Z = 0.03 }, "PLA");
            lid.IsStatic = true;
            foreach (var (x, y, sx, sy) in new[] { (0.028, 0.0, 0.004, 0.06), (-0.028, 0.0, 0.004, 0.06), (0.0, 0.028, 0.06, 0.004), (0.0, -0.028, 0.06, 0.004) })
            {
                var wall = w2.AddBody("box", sx, sy, 0.03, new WorldPose { X = x, Y = y }, "PLA");
                wall.IsStatic = true;
            }

            var r2 = Build(w2);
            r2.Run(0.2);
            double covered = r2.Device<Photoresistor>(ldr2).Lux;
            _out.WriteLine($"LDR under a closed box: {covered:F2} lx");
            Assert.True(covered < 0.02 * open, "a covered LDR is in the dark");

            // a dark room, a red LED 5 cm above it pointing down, switched on: I0/d²
            var w3 = new WorldDocument { RoomLight = 0 };
            var ldr3 = w3.AddComponent(Lib, "ldr", new WorldPose());
            var bat = w3.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
            var led = w3.AddComponent(Lib, "led5-red", new WorldPose { Z = 0.06, Roll = 180 });
            led.IsStatic = true;
            var res = w3.AddComponent(Lib, "resistor", new WorldPose { X = -0.15 });
            res.Parameters["resistance"] = "220";
            w3.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 24);
            w3.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = led.Id, Pin = "A" }, 24);
            w3.Connect(new CableEnd { ObjectId = led.Id, Pin = "K" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 24);
            var r3 = Build(w3);
            r3.Run(0.3);
            var diode = r3.Device<Led>(led);
            double lit = r3.Device<Photoresistor>(ldr3).Lux;
            var emitter = WorldLights.EmittersOf(Lib.Find("led")!, new System.Collections.Generic.Dictionary<string, string> { ["color"] = "red" }, new AnalogDevice[] { diode }).Single();
            // from the lens's tip (the upturned LED's lowest point) to the LDR's face (its top)
            Aabb BoundsOf(WorldObject o) => r3.Physics.Scene.FindBody(o.Id) is { Shape: { } s } b ? s.WorldBounds(b.Position, b.Orientation) : default;
            double d = BoundsOf(led).Min.Z - BoundsOf(ldr3).Max.Z;
            _out.WriteLine($"red LED at {diode.Current * 1000:F1} mA ({emitter.Flux:F2} lm), {d * 100:F1} cm above: {lit:F0} lx (I0/d² ≈ {emitter.Flux * emitter.IntensityPerLumen(1) / (d * d):F0} lx)");
            Assert.True(diode.Current > 0.01, "the LED is lit");
            {
                double i0 = emitter.Flux * emitter.IntensityPerLumen(1) / (d * d);   // [d21-1b]
                ValidationRecord.Cells("el.ldr-led", new ValidationRecord.Cell(i0, "0", "lx"), ValidationRecord.Text("{0} lx (zeminden yansıma dahil)", "{0} lx (floor bounce included)", ValidationRecord.Num(lit, "0")),
                    new ValidationRecord.Cell(lit - i0, "+0", "lx"), new ValidationRecord.Cell((lit / i0 - 1) * 100, "+0", "", true));
            }

            Assert.True(lit > 50, "the LED lights the LDR in the dark room");
            Assert.InRange(lit, 0.4 * emitter.Flux * emitter.IntensityPerLumen(1) / (d * d), 2.5 * emitter.Flux * emitter.IntensityPerLumen(1) / (d * d));
        }

        [Fact]
        public void PirSeesAWarmThingMovingNotAColdOne()
        {
            foreach (double warm in new[] { 40.0, double.NaN })
            {
                var w = new WorldDocument();
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3, Y = -0.3 });
                var pir = w.AddComponent(Lib, "pir-hcsr501", new WorldPose { Z = 0.3, Pitch = 90 });   // its dome looks along +X
                pir.IsStatic = true;
                Power(w, bat, pir);
                var thing = w.AddBody("box", 0.3, 0.3, 0.5, new WorldPose { X = 2.0 }, "AHŞAP");
                if (!double.IsNaN(warm)) thing.Parameters["temperature"] = Inv(warm);
                var r = Build(w);
                double highBefore = 0, highAfter = 0;
                r.Run(61, 2e-3, () => highBefore = Math.Max(highBefore, r.Volts(pir, "OUT")));
                var body = r.Physics.Scene.FindBody(thing.Id)!;
                body.Velocity = new Vec3(0, 1.5, 0);   // pushed across its view
                r.Run(0.5, 2e-3, () => highAfter = Math.Max(highAfter, r.Volts(pir, "OUT")));
                _out.WriteLine($"{(double.IsNaN(warm) ? "room-temperature" : warm + " °C")} box: OUT {highBefore:F2} V standing, {highAfter:F2} V moving");
                Assert.True(highBefore < 0.1, "nothing before it settles, nor a still thing after");
                if (double.IsNaN(warm)) Assert.True(highAfter < 0.1, "a thing as warm as the room is invisible to it");
                else Assert.True(highAfter > 3.0, "a warm thing moving across its view triggers it (3.3 V)");
            }
        }

        [Fact]
        public void MicrophoneModuleHearsTheBuzzer()
        {
            foreach (bool on in new[] { true, false })
            {
                var w = new WorldDocument();
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
                var mic = w.AddComponent(Lib, "sound-sensor", new WorldPose());
                var buzzer = w.AddComponent(Lib, "buzzer-5v", new WorldPose());
                // 10 cm between the two bodies: a part's place is its first pin's
                var bodies = new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, Lib);
                Vec3 Middle(WorldObject o) => (bodies.GeometryOf(o).Min + bodies.GeometryOf(o).Max) * 0.5;
                var apart = Middle(mic) + Vec3.UnitX * 0.1 - Middle(buzzer);
                (buzzer.Pose.X, buzzer.Pose.Y, buzzer.Pose.Z) = (apart.X, apart.Y, Math.Max(0, apart.Z));
                Power(w, bat, mic);
                if (on) Power(w, bat, buzzer, "+", "-");
                var r = Build(w);
                r.Run(0.05, 1e-4);
                double lo = double.MaxValue, hi = double.MinValue;
                r.Run(0.02, 2e-5, () =>
                {
                    double v = r.Volts(mic, "OUT");
                    lo = Math.Min(lo, v);
                    hi = Math.Max(hi, v);
                });
                double pa = r.Sensing.SoundPressureAt(r.Physics.Scene.FindBody(mic.Id)!.Position);
                _out.WriteLine($"buzzer {(on ? "on" : "off")}: {20 * Math.Log10(Math.Max(1e-9, pa) / 20e-6):F1} dB SPL at the mic, OUT {lo:F4}…{hi:F4} V ({(hi - lo) * 1000:F1} mV p-p)");
                if (on)
                {
                    double db = 20 * Math.Log10(pa / 20e-6), pp = 2 * Math.Sqrt(2) * pa * 0.028;   // [d21-1b] 28 mV/Pa
                    ValidationRecord.Cells("el.buzzer", ValidationRecord.Text("85,0 dB, {0} mV t-t", "85.0 dB, {0} mV p-p", ValidationRecord.Num(pp * 1000, "0.0")),
                        ValidationRecord.Text("{0} dB, {1} mV t-t", "{0} dB, {1} mV p-p", ValidationRecord.Num(db, "0.0"), ValidationRecord.Num((hi - lo) * 1000, "0.0")),
                        ValidationRecord.Text("{0} dB; {1} mV", "{0} dB; {1} mV", ValidationRecord.Num(db - 85, "+0.0"), ValidationRecord.Num((hi - lo - pp) * 1000, "+0.0")), ValidationRecord.Cell.Of("≈0"));
                    Assert.InRange(20 * Math.Log10(pa / 20e-6), 82, 88);   // 85 dB at 10 cm
                    Assert.InRange(hi - lo, 0.015, 0.04);   // ≈ 2·√2·0.36 Pa·28 mV/Pa
                }
                else
                {
                    Assert.True(hi - lo < 1e-3, "silence");
                }
            }
        }

        /// <summary>[modul-yonu] Turned over with its eye 5 mm over the ground, it reads the tape under the eye, not what is under the board's middle.</summary>
        [Fact]
        public void LineModuleReadsWhatItsEyeIsOver()
        {
            foreach (var (under, beside, lo, hi) in new[] { ("KAĞIT", "KAUÇUK", 0.0, 0.35), ("KAUÇUK", "KAĞIT", 0.8, 1.0) })
            {
                var w = new WorldDocument();
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
                var line = w.AddComponent(Lib, "tcrt5000", new WorldPose { Z = 0.010 + 0.005 + 0.0111, Roll = 180 });
                line.IsStatic = true;
                w.AddBody("box", 0.012, 0.05, 0.010, new WorldPose { X = 0.0269 }, under).IsStatic = true;
                w.AddBody("box", 0.028, 0.05, 0.010, new WorldPose { X = 0.0055 }, beside).IsStatic = true;
                Power(w, bat, line);
                var r = Build(w);
                r.Run(0.05);
                double share = r.Volts(line, "OUT") / r.Volts(line, "VCC");
                _out.WriteLine($"{under} under the eye, {beside} beside it: OUT {share:F3} of the supply");
                Assert.InRange(share, lo, hi);
            }
        }

        [Fact]
        public void IrObstacleModuleSeesWhiteFartherThanBlack()
        {
            foreach (var (material, distance, expectLow) in new[] { ("KAĞIT", 0.08, true), ("KAĞIT", 0.25, false), ("KAUÇUK", 0.08, false), ("KAUÇUK", 0.02, true) })
            {
                var w = new WorldDocument();
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
                var ir = w.AddComponent(Lib, "ir-obstacle", new WorldPose { Z = 0.02 });
                ir.IsStatic = true;
                Power(w, bat, ir);
                var r0 = Build(w);
                var box = r0.Physics.Scene.FindBody(ir.Id)!;
                var bounds = box.Shape!.WorldBounds(box.Position, box.Orientation);
                var target = w.AddBody("box", 0.01, 0.1, 0.1, new WorldPose { X = bounds.Max.X + distance + 0.005 }, material);   // before its LEDs, which point away from its pins
                target.IsStatic = true;
                var r = Build(w);
                r.Run(0.05);
                double v = r.Volts(ir, "OUT");
                _out.WriteLine($"{material} at {distance * 100:F0} cm: OUT {v:F2} V");
                if (expectLow) Assert.True(v < 0.5, "it sees it: low");
                else Assert.True(v > 4, "it does not: high");
            }
        }

        [Fact]
        public void SoilProbeReadsTheLiquidItStandsIn()
        {
            foreach (var (liquid, lo, hi) in new[] { ("water", 0.25, 0.5), ("seawater", 0.0, 0.05), ("oil", 0.98, 1.01), ("", 0.98, 1.01) })
            {
                var w = new WorldDocument();
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3 });
                if (liquid != "")
                {
                    var pool = w.AddBody("box", 0.08, 0.08, 0.07, new WorldPose { Z = 0.2 }, "PLA");
                    pool.Parameters["liquid"] = liquid;
                }

                var probe = w.AddComponent(Lib, "soil-moisture", new WorldPose { Z = 0.302, Pitch = 90 });   // its blade down, the tip 5 mm off the bottom
                probe.IsStatic = true;
                Power(w, bat, probe);
                var r = Build(w);
                r.Run(0.004);
                double v = r.Volts(probe, "OUT"), vcc = r.Volts(probe, "VCC");
                _out.WriteLine($"{(liquid == "" ? "air" : liquid)}: OUT {v:F3} V of {vcc:F2} V ({v / vcc:F3})");
                Assert.InRange(v / vcc, lo, hi);
            }
        }

        [Fact]
        public void SoilProbeReadsTheMoistureOfTheGroundItIsIn()
        {
            // [e-toprak] the prongs in sand: dry, damp and wet; the pore water's conductivity through the soil, Archie's σ_w·θ²
            var levels = new System.Collections.Generic.List<double>();
            foreach (double theta in new[] { 0.0, 0.10, 0.30 })
            {
                var w = new WorldDocument { Terrain = new TerrainMap(1, 1, 0.01, 0, 0, "sand") };
                var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.3, Z = 0.02 });
                var probe = w.AddComponent(Lib, "soil-moisture", new WorldPose { Z = 0.037, Pitch = 90 });
                probe.IsStatic = true;   // its blade pushed 6 cm into the sand
                Power(w, bat, probe);
                var r = Build(w);
                r.Physics.TerrainRun!.Wet(0, 0, 0.2, theta);
                r.Run(0.004);
                double v = r.Volts(probe, "OUT"), vcc = r.Volts(probe, "VCC");
                _out.WriteLine($"sand at θ {theta:F2}: OUT {v:F3} V of {vcc:F2} V ({v / vcc:F3})");
                levels.Add(v / vcc);
                r.Physics.EndRun();
            }

            Assert.True(levels[0] > 0.98, "dry sand does not conduct");
            Assert.True(levels[1] < levels[0] && levels[2] < levels[1], "the wetter the sand, the lower the probe reads");
        }

        [Theory]
        [InlineData("YEŞİL", "green")]
        [InlineData("Yeşil", "green")]
        [InlineData("SARI", "yellow")]
        [InlineData("sarı", "yellow")]
        [InlineData("BEYAZ", "white")]
        [InlineData("WHITE", "white")]
        public void LedColourNamesMatchInEitherCaseAndLanguage(string name, string english)
        {
            // [lang] ToLowerInvariant leaves Turkish's dotted capital İ as it is and turns I into i, not ı
            Assert.Equal(WorldLights.ColourOf(english), WorldLights.ColourOf(name));
            Assert.Equal(WorldLights.IndicatorLumens(english, "LED-5MM"), WorldLights.IndicatorLumens(name, "LED-5MM"));
        }
    }
}
