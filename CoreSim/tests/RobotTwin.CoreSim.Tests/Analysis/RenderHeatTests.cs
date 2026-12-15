using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Thermal;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [render-isi] A render's heat is the world's own: the parts' temperatures are the running world's, carried on after the run by the
    /// same network, and a board's map is its parts' losses over their footprints spread by its copper, whatever its cells.
    /// </summary>
    public sealed class RenderHeatTests
    {
        private readonly ITestOutputHelper _out;

        public RenderHeatTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Render(WorldDocument w, double seconds, double extend = 0) => AnalysisRun.Run(w, new AnalysisSettings
        {
            Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = true, Thermal = true, ThermalExtend = extend, ThermalFrames = 10
        });

        /// <summary>
        /// A small quadcopter: every part its circuit heats is there at the temperature it has in the world, the motors with their
        /// windings hotter than their cans. Its battery loses what its cells' resistance takes, not what it gives the motors (it
        /// read 1500 °C after a minute of that, in a block of ABS its size).
        /// </summary>
        [Fact]
        public void ThePartsAreAsHotAsInTheWorld()
        {
            var w = WorldCatalog.Build("mini-drone", PartLibrary.Default)!;
            var r = Render(w, 0.5);
            Assert.True(r.Thermal.Count >= 5, "the battery and the four motors");
            foreach (var t in r.Thermal)
            {
                var temp = r.Channels.Find("pose/" + t.ObjectId + "/temp")!;
                _out.WriteLine($"{t.Name}: {t.History[^1].Mean:F2} °C (world {temp[temp.Count - 1]:F2}), hottest {t.PeakTemperature:F2}, {t.History[^1].Power:F2} W");
                Assert.Equal(temp[temp.Count - 1], t.History[^1].Mean, 2);
            }

            var battery = r.Thermal.Single(t => w.Find(t.ObjectId)!.Name.Contains("LiPo"));
            var given = r.Channels.Channels.Single(c => c.Name.StartsWith("dev/" + battery.ObjectId, StringComparison.Ordinal) && c.Name.EndsWith(":P", StringComparison.Ordinal));
            Assert.True(battery.History[^1].Power < 0.5 * Math.Abs(given[given.Count - 1]), "what it loses is not what it gives");
            var motor = r.Thermal.First(t => w.Find(t.ObjectId)!.Name.Contains("motor"));
            Assert.True(motor.PeakTemperature > motor.History.Max(h => h.Mean) + 0.1, "the winding runs hotter than the can");
        }

        /// <summary>
        /// A 12 V LED strip, nine LEDs and three resistors side by side, 1.5 W on 150 mm: it runs some 30 to 50 K over the room as
        /// such strips do, each package its own way to the air. Through one LED's way it read 490 °C.
        /// </summary>
        [Fact]
        public void AStripsLedsCoolSideBySide()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var strip = w.AddComponent(lib, "led-strip-12v", new WorldPose());
            var supply = w.AddComponent(lib, "bat-12v-sla", new WorldPose { X = 0.1 });
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "+" }, new CableEnd { ObjectId = strip.Id, Pin = "+" }, 24);
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "-" }, new CableEnd { ObjectId = strip.Id, Pin = "-" }, 24);
            var r = Render(w, 0.5, 900);
            var t = r.Thermal.Single(x => x.ObjectId == strip.Id);
            _out.WriteLine($"{t.History[^1].Power:F2} W, {t.History[^1].Mean:F1} °C after 15 minutes");
            Assert.InRange(t.History[^1].Power, 1, 2);
            Assert.InRange(t.History[^1].Mean, 45, 80);
        }

        /// <summary>
        /// Under water a part is cooled by the water: a 8.5 mm wide body 20 K over still water at 20 °C takes 700 to 1000 W/m²K (textbooks'
        /// cylinder in water), a metre a second of flow several times that, and the underwater robot's motor, losing 9 W, stays near
        /// the water's temperature. Cooled by air it read 256 °C after a minute.
        /// </summary>
        [Fact]
        public void UnderWaterAPartIsCooledByTheWater()
        {
            double still = WorldPhysics.WaterConvection(LiquidKind.Water, 0.0085, 40, 20, 0), flowing = WorldPhysics.WaterConvection(LiquidKind.Water, 0.0085, 40, 20, 1);
            _out.WriteLine($"still {still:F0} W/m²K, at 1 m/s {flowing:F0}");
            Assert.InRange(still, 700, 1000);
            Assert.InRange(flowing, 6000, 10000);   // Nu 0.3 + 0.62·Re^½·Pr^⅓… = 100 at Re 10 600, Pr 5.4
            var w = WorldCatalog.Build("su-alti-robotu", PartLibrary.Default)!;
            var r = Render(w, 1, 60);
            var motor = r.Thermal.Single(t => t.Name == "Motor");
            _out.WriteLine($"motor {motor.History[^1].Power:F1} W, can {motor.History[^1].Mean:F1} °C, winding {motor.History[^1].Max:F1}");
            Assert.True(motor.History[^1].Power > 5);
            Assert.InRange(motor.History[^1].Mean, 20, 45);
        }

        /// <summary>The heat carried on after a short run is the heat of the longer run: one second and nine more alone against ten.</summary>
        [Fact]
        public void TheHeatGoesOnAfterTheRunAsInALongerOne()
        {
            var w = WorldCatalog.Build("motor-wheel", PartLibrary.Default)!;
            var alone = Render(w, 2, 8);
            var whole = Render(w, 10);
            foreach (var t in alone.Thermal.Where(t => t.History[^1].Power > 0.1))
            {
                var same = whole.Thermal.Single(x => x.ObjectId == t.ObjectId);
                double a = t.History[^1].Mean - 25, b = same.History[^1].Mean - 25;
                _out.WriteLine($"{t.Name}: {a:F3} K carried on, {b:F3} K run ({t.History[^1].Power:F2} and {same.History[^1].Power:F2} W)");
                Assert.InRange(a / b, 0.9, 1.1);
            }
        }

        /// <summary>
        /// Heat let into a thin plate spreads as theory has it, whatever its cells and wherever the part lies on them: the field of
        /// a point source in an infinite fin, θ(r) = Q·K₀(m·r)/(2π·k·t), m = √(2h/(k·t)), 15 and 30 mm from a 5 mm part, and the
        /// part's own place the same on 2, 1 and 0.5 mm cells.
        /// </summary>
        [Fact]
        public void APartsHeatSpreadsThroughItsBoardAsAFinDoes()
        {
            const double side = 0.26, t = 0.0016, k = 17, h = 10, q = 0.5;
            double m = Math.Sqrt(2 * h / (k * t));
            double K0(double x)
            {
                double s = 0;
                for (int i = 0; i < 4000; i++) s += Math.Exp(-x * Math.Cosh((i + 0.5) * 0.002)) * 0.002;   // ∫ e^(−x·cosh u) du
                return s;
            }

            var tops = new double[3];
            for (int c = 0; c < 3; c++)
            {
                double cell = new[] { 0.002, 0.001, 0.0005 }[c];
                int n = (int)Math.Round(side / cell);
                var g = new ThermalGrid(n, n, 1, cell, cell, t, Vec3.Zero) { AmbientC = 0, H = h, Radiation = false };
                g.SetMaterial(k, 2e6);
                g.SetUniformTemperature(0);
                for (int s = 0; s < 4; s++) g.Sides[s].Kind = ThermalSideKind.Insulated;
                var at = new Vec3(side / 2 + 0.0007, side / 2 + 0.0003, 0);   // askew on the cells
                g.AddSource(at - new Vec3(0.0025, 0.0025, 0), at + new Vec3(0.0025, 0.0025, t), q);
                Assert.Equal(q, g.Source.Sum(), 12);
                g.Step(1e7);   // steady
                tops[c] = g.MaxTemperature();
                foreach (double r in new[] { 0.015, 0.03 })
                {
                    // between the cells' middles
                    double u = (at.X + r) / cell - 0.5, v = at.Y / cell - 0.5;
                    int i = (int)u, j = (int)v;
                    double T(int a, int b) => g.T[g.Cell(a, b, 0)];
                    double there = (1 - (u - i)) * ((1 - (v - j)) * T(i, j) + (v - j) * T(i, j + 1)) + (u - i) * ((1 - (v - j)) * T(i + 1, j) + (v - j) * T(i + 1, j + 1));
                    double theory = q * K0(m * r) / (2 * Math.PI * k * t);
                    _out.WriteLine($"{cell * 1000} mm cells, {r * 1000} mm away: {there:F3} K, theory {theory:F3}; hottest {tops[c]:F3}");
                    Assert.InRange(there / theory, 0.98, 1.02);
                    if (cell == 0.001 && r == 0.015) ValidationRecord.Row("heat.plate-source", theory, there, "K", 3);
                }
            }

            Assert.InRange(tops[0] / tops[2], 0.96, 1.04);
            Assert.InRange(tops[1] / tops[2], 0.98, 1.02);
        }

        /// <summary>A board conducts by its copper: bare laminate, one outer layer covered (35 µm on 1.6 mm, 8.8 W/m·K) and half of it by tracks.</summary>
        [Fact]
        public void ABoardConductsByItsCopper()
        {
            var board = new BoardDocument { Width = 50, Height = 40 };
            Assert.All(BoardCopper.Conductivity(board, 10, 8), x => Assert.Equal(0.3, x, 6));
            board.Tracks.Add(new Track { Net = "GND", Layer = CopperLayer.Top, X1 = -50, Y1 = 20, X2 = 100, Y2 = 20, Width = 100 });
            double full = 0.3 + 390 * 0.035 / 1.6;
            Assert.All(BoardCopper.Conductivity(board, 10, 8), x => Assert.Equal(full, x, 6));
            board.Tracks.Clear();
            for (int i = 0; i < 40; i++) board.Tracks.Add(new Track { Net = "N" + i, Layer = CopperLayer.Bottom, X1 = -5, Y1 = i + 0.5, X2 = 55, Y2 = i + 0.5, Width = 0.5 });
            Assert.InRange(BoardCopper.Conductivity(board, 10, 8).Average(), 0.3 + 0.45 * (full - 0.3), 0.3 + 0.65 * (full - 0.3));
        }
    }
}
