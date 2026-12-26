using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [e-toprak] Soil in the world (docs/gelistirici/tasarim/toprak.md): a wheel's sinkage against Bekker's closed form, the rut it
    /// leaves and a second pass that does not sink again, moisture changing the soil, and the run never touching the map itself.
    /// </summary>
    public class SoilTests
    {
        private readonly ITestOutputHelper _out;

        public SoilTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81;

        private static (TerrainMap Map, TerrainRun Run, PhysicsScene Scene) Ground(string layer, double length = 4)
        {
            var m = new TerrainMap(length, 1, 0.01, 0, 0, layer);
            var run = new TerrainRun(m);
            m.Run = run;
            return (m, run, new PhysicsScene { Terrain = new TerrainSurface(m), AirDensity = 0 });
        }

        private static SceneBody Wheel(PhysicsScene s, double x, double r, double width, double mass, int nudge = 0)
        {
            // [e-toprak] nudged k·0.1 µm along x and 0.3·k·0.1 µm up: a result that hangs on where it starts is chaos, not physics
            var wheel = SceneBody.Cylinder("w", r, width, mass, new Vec3(x + nudge * 1e-7, 0, r + 0.3 * nudge * 1e-7), "rubber");
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            return s.AddBody(wheel);
        }

        private static void Run(PhysicsScene s, double seconds, Action? each = null)
        {
            for (int i = 0, n = (int)Math.Round(seconds / 1e-3); i < n; i++)
            {
                s.Step(1e-3);
                each?.Invoke();
            }
        }

        /// <summary>The sinkage (m) of a 1.5 kg, 100 × 40 mm wheel set on a layer, after 1.5 s, from a start nudged by <paramref name="nudge"/>.</summary>
        private static (double Total, double Rut, TerrainMap Map) Settle(string layer, int nudge)
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var (m, run, s) = Ground(layer);
            var wheel = Wheel(s, 0, r, b, mass, nudge);
            Run(s, 1.5);
            // from the sand's first surface (z = 0) to the wheel's bottom: the rut the ground took and what the wheel sank past it
            return (r - wheel.Position.Z, -run.At(run.Offset, wheel.Position.X, 0), m);
        }

        [Fact]
        public void AWheelStandingOnDrySandSinksAsBekkerSays()
        {
            // eight starts 0.1 µm apart, each within Bekker's 10 % (Linux CI, 7 Dec: the soil pressed ahead of the wheel and under
            // whichever tread edge it leant on, and the same wheel sank anywhere from 0.91 to 1.17 of Bekker's, on damp sand to 2.7×)
            double expected = TerrainLayers.Find("sand")!.SoilAt(0)!.Value.Sinkage(1.5 * G, 0.05, 0.04);
            for (int k = 0; k < 8; k++)
            {
                var (total, rut, m) = Settle("sand", k);
                _out.WriteLine($"start {k}: 1.5 kg on a 100 × 40 mm wheel sinks {total * 1000:F2} mm (rut {rut * 1000:F2} mm), Bekker {expected * 1000:F2} mm");
                Assert.InRange(total, expected * 0.9, expected * 1.1);
                Assert.True(rut > 0.6 * expected, "most of the sinkage is in the ground: a rut the wheel stands in");
                Assert.Equal(0f, m.Heights.Max(h => Math.Abs(h)));   // the map itself is untouched
            }
        }

        /// <summary>
        /// [toprak-gecis] A wheel that rolls leaves the rut it would stand in, whatever its speed, and a second pass with the same load sinks no
        /// further. The soil's push leant back like a ramp that stood still and threw the wheel up at its own speed: at 1 m/s it hopped from blow to
        /// blow, its first rut was half of Bekker's, and the second pass went two fifths deeper.
        /// </summary>
        [Theory]
        [InlineData(0.05, 0.01)]
        [InlineData(0.2, 0.01)]
        [InlineData(1.0, 0.01)]
        [InlineData(1.0, 0.02)]
        [InlineData(2.0, 0.005)]
        public void ASecondPassSinksNoFurther(double pace, double cell)
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var m = new TerrainMap(3, 1, cell, 0, 0, "sand");
            var run = new TerrainRun(m);
            m.Run = run;
            var s = new PhysicsScene { Terrain = new TerrainSurface(m), AirDensity = 0 };
            var wheel = Wheel(s, -0.5, r, b, mass);
            Run(s, 0.5);
            double least = double.PositiveInfinity, most = 0;
            double Pass(double vx, double to)
            {
                while (vx > 0 ? wheel.Position.X < to : wheel.Position.X > to)
                {
                    // held at speed: a driven wheel's own rolling, not its coasting, is what passes
                    double vz = wheel.Velocity.Z;
                    wheel.Velocity = new Vec3(vx, 0, vz);
                    wheel.AngularVelocity = new Vec3(0, vx / r, 0);
                    s.Step(1e-3);
                    if (Math.Abs(wheel.Position.X) > 0.1) continue;
                    double push = mass * ((wheel.Velocity.Z - vz) / 1e-3 + G);
                    least = Math.Min(least, push);
                    most = Math.Max(most, push);
                }

                return Enumerable.Range(0, 21).Average(k => run.PressedAt(-0.1 + 0.01 * k, 0));
            }

            double due = TerrainLayers.Find("sand")!.SoilAt(0)!.Value.Sinkage(mass * G, r, b), first = Pass(pace, 0.5), second = Pass(-pace, -0.5);
            _out.WriteLine($"{pace} m/s on a {cell * 1000:F0} mm grid: rut {first * 1000:F2} mm after the first pass, {second * 1000:F2} mm after the second (Bekker {due * 1000:F2} mm); "
                + $"the ground bears {least:F2} to {most:F2} N of the wheel's {mass * G:F2}");
            Assert.InRange(first, 0.98 * due, 1.02 * due);
            Assert.InRange(second - first, -1e-6, 0.01 * first);
            Assert.InRange(least, 0.95 * mass * G, mass * G);   // (it rolls: a wheel that hops is borne by nothing and then by twenty times its weight)
            Assert.InRange(most, mass * G, 1.05 * mass * G);
        }

        /// <summary>
        /// [toprak-adim] What loose ground does to a wheel does not depend on the step it is worked out by: set on sand or mud it sinks to Bekker's depth and
        /// stays there, borne by the ground, standing or rolling. At a step of 0.1 ms it stood on top of the sand (its floor began again from nothing at
        /// every step it did not touch it), and at 0.1, 0.2 or 0.4 ms it hopped for good: each landing's blow, taken for a load, asked for a deeper floor.
        /// </summary>
        [Theory]
        [InlineData("sand", 0.0)]
        [InlineData("sand", 1.0)]
        [InlineData("mud", 1.0)]
        public void AWheelSinksAlikeAtAnyStep(string layer, double pace)
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var soil = TerrainLayers.Find(layer)!;
            double due = soil.SoilAt(soil.Moisture)!.Value.Sinkage(mass * G, r, b);
            var bad = new List<string>();
            foreach (double dt in new[] { 0.1e-3, 0.2e-3, 0.25e-3, 0.4e-3, 0.5e-3, 1e-3, 2e-3 })
            {
                var m = new TerrainMap(6, 1, 0.01, 0, 0, layer);
                m.Run = new TerrainRun(m);
                var s = new PhysicsScene { Terrain = new TerrainSurface(m), AirDensity = 0 };
                var wheel = Wheel(s, -1.5, r, b, mass);
                double least = double.PositiveInfinity, most = 0;
                for (int i = 0, n = (int)Math.Round(1.6 / dt); i < n; i++)
                {
                    double t = i * dt, vz = wheel.Velocity.Z;
                    if (pace > 0 && t > 0.6)
                    {
                        wheel.Velocity = new Vec3(pace, 0, vz);
                        wheel.AngularVelocity = new Vec3(0, pace / r, 0);
                    }

                    s.Step(dt);
                    if (t < 1.3) continue;
                    double push = mass * ((wheel.Velocity.Z - vz) / dt + G);
                    least = Math.Min(least, push);
                    most = Math.Max(most, push);
                }

                double sunk = r - wheel.Position.Z;
                string line = $"{layer}, {pace} m/s, a step of {dt * 1000:G2} ms: {sunk * 1000:F2} mm deep (Bekker {due * 1000:F2}), borne by {least:F1} to {most:F1} N of {mass * G:F1}";
                _out.WriteLine(line);
                if (Math.Abs(sunk - due) > 0.02 * due || least < 0.95 * mass * G || most > 1.05 * mass * G) bad.Add(line);
            }

            Assert.True(bad.Count == 0, string.Join("\n", bad));
        }

        /// <summary>
        /// [toprak-gecis] A wheel let go on sand rolls as far as its energy lasts against Bekker's compaction resistance, ½(m + I/r²)v² = R_c·x, and all of
        /// that energy is in the rut. The layer's own rolling resistance, of the same sand, was counted on top, and it stopped a quarter short.
        /// </summary>
        [Theory]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(1.5)]
        public void AWheelLetGoOnSandRollsAsFarAsItsEnergyPresses(double pace)
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var (_, _, s) = Ground("sand");
            var wheel = Wheel(s, -1.5, r, b, mass);
            wheel.LinearDrag = wheel.AngularDrag = 0;
            Run(s, 1);
            for (int i = 0; i < 300; i++)
            {
                wheel.Velocity = new Vec3(pace, 0, wheel.Velocity.Z);
                wheel.AngularVelocity = new Vec3(0, pace / r, 0);
                s.Step(1e-3);
            }

            double Energy() => wheel.KineticEnergy + mass * G * wheel.Position.Z;
            s.TakeWheelWork();
            var sand = TerrainLayers.Find("sand")!.SoilAt(0)!.Value;
            double resists = sand.CompactionResistance(sand.Sinkage(mass * G, r, b), b), from = wheel.Position.X, had = Energy(), moving = wheel.KineticEnergy, pressed = 0;
            for (int i = 0; i < 3000; i++)
            {
                s.Step(1e-3);
                pressed -= s.TakeWheelWork();
            }

            double went = wheel.Position.X - from, due = moving / resists, spent = had - Energy();
            _out.WriteLine($"let go at {pace} m/s: {went * 1000:F1} mm, {due * 1000:F1} mm by hand against {resists:F2} N; {spent * 1000:F2} mJ gone, {pressed * 1000:F2} mJ of it in the rut");
            Assert.InRange(went, due - 0.002, due + 0.002);
            Assert.InRange(pressed, 0.99 * spent, 1.01 * spent);
            Assert.True(wheel.Velocity.Length < 1e-3, "and stands there");
        }

        [Fact]
        public void MoistureMakesSandFirmerAndClayWeaker()
        {
            var sand = TerrainLayers.Find("sand")!;
            var clay = TerrainLayers.Find("clay")!;
            double Sink(TerrainLayer l, double theta) => l.SoilAt(theta)!.Value.Sinkage(15, 0.05, 0.04);
            double dry = Sink(sand, 0.03), damp = Sink(sand, 0.15), soaked = Sink(sand, 0.40);
            double firm = Sink(clay, 0.10), mud = Sink(clay, 0.42);
            _out.WriteLine($"sand: dry {dry * 1000:F2} mm, damp {damp * 1000:F2} mm, saturated {soaked * 1000:F2} mm; clay: θ 0.10 {firm * 1000:F2} mm, θ 0.42 {mud * 1000:F2} mm");
            _out.WriteLine($"sand's cohesion: dry {sand.SoilAt(0.03)!.Value.Cohesion:F0} Pa, damp {sand.SoilAt(0.15)!.Value.Cohesion:F0} Pa; repose {sand.ReposeAt(0.03):F1}° → {sand.ReposeAt(0.15):F1}°");
            Assert.True(damp < dry, "damp sand carries a wheel better");
            Assert.True(soaked > damp, "saturated sand loses its capillary pull");
            Assert.True(mud > 2 * firm, "clay turns to mud as it fills with water");
            Assert.InRange(sand.ReposeAt(0.15), 38, 40.5);   // dry 34°, damp 40°
        }

        [Fact]
        public void DampSandUnderTheWheelSinksLessThanDry()
        {
            // Bekker puts damp sand 1.8 % under dry for this wheel, less than a start's scatter (±3 %): the means of eight starts
            var dry = Enumerable.Range(0, 8).Select(k => Settle("sand", k).Total).ToArray();
            var damp = Enumerable.Range(0, 8).Select(k => Settle("wet-sand", k).Total).ToArray();
            _out.WriteLine($"the same wheel: dry sand {dry.Average() * 1000:F2} mm ({dry.Min() * 1000:F2}–{dry.Max() * 1000:F2}), damp sand {damp.Average() * 1000:F2} mm ({damp.Min() * 1000:F2}–{damp.Max() * 1000:F2})");
            Assert.True(damp.Average() < dry.Average());
            Assert.True(damp.Max() < 1.1 * TerrainLayers.Find("wet-sand")!.SoilAt(0.15)!.Value.Sinkage(1.5 * G, 0.05, 0.04), "no second, deeper state");
        }

        [Fact]
        public void SandBearsWhatTerzaghiAndVesicSay()
        {
            // φ = 28°: N_q = 14.72, N_c = 25.80, N_γ = 16.72 (Vesić's table)
            var sand = TerrainLayers.Find("sand")!.SoilAt(0)!.Value;
            double gamma = 1600 * G, b = 0.005;
            double expected = 1040 * 25.80 + 0.5 * gamma * b * 16.72;
            _out.WriteLine($"a 5 mm strip on dry sand bears {sand.Bearing(b, gamma) / 1000:F2} kPa (by hand {expected / 1000:F2} kPa)");
            Assert.InRange(sand.Bearing(b, gamma), expected * 0.995, expected * 1.005);
        }

        [Fact]
        public void APlatePushedOnItsEdgeDigsInAndTheSoilComesOutAsClumps()
        {
            var (m, run, s) = Ground("sand", 2);
            // a steel blade 100 × 5 mm on its edge, pushed down with 40 N: 80 kPa on sand that bears 27.5 kPa
            var blade = s.AddBody(SceneBody.Box("blade", new Vec3(0.1, 0.005, 0.06), 0.24, new Vec3(0, 0, 0.03), "steel"));
            Run(s, 0.6, () => blade.AddForce(new Vec3(0, 0, -40)));
            double sunk = 0.03 - blade.Position.Z;
            int clumps = s.SoilClumps.Count();
            double inClumps = clumps * PhysicsScene.ClumpVolume;
            _out.WriteLine($"blade sank {sunk * 1000:F1} mm; dug {run.Dug * 1e6:F1} cm³, {clumps} clumps hold {inClumps * 1e6:F1} cm³, back in the ground {run.Poured * 1e6:F1} cm³");
            Assert.True(sunk > 0.005, "the blade cuts into the sand");
            Assert.True(clumps > 0 || run.Poured > 0, "the soil it moves comes out beside it");
            // nothing is lost: what was dug is in the clumps, back in the ground, or not yet a whole clump
            Assert.InRange(run.Dug - inClumps - run.Poured, -1e-9, PhysicsScene.ClumpVolume + 1e-9);
            Assert.Equal(0f, m.Heights.Max(h => Math.Abs(h)));
        }

        [Fact]
        public void AHeapOfDrySandSlidesToItsAngleOfRepose()
        {
            var (m, run, s) = Ground("sand", 1);
            // 200 cm³ poured on one spot, then let slide
            var changed = run.Deposit(0, 0, 200e-6);
            s.SlideSoil(changed.C0, changed.R0, changed.C1, changed.R1);
            Run(s, 1.0);
            double volume = run.Offset.Sum(h => (double)h) * m.CellSize * m.CellSize;
            double steepest = 0;
            for (int r = 1; r < m.Rows - 1; r++)
                for (int c = 1; c < m.Columns - 1; c++)
                {
                    int i = m.Index(c, r);
                    steepest = Math.Max(steepest, Math.Abs(run.HeightOf(i) - run.HeightOf(i + 1)) / m.CellSize);
                    steepest = Math.Max(steepest, Math.Abs(run.HeightOf(i) - run.HeightOf(i + m.Columns)) / m.CellSize);
                }

            double angle = Math.Atan(steepest) * 180 / Math.PI, top = run.Offset.Max();
            _out.WriteLine($"the heap: {top * 1000:F1} mm high, its steepest slope {angle:F1}° (dry sand's repose 34°), volume {volume * 1e6:F1} cm³");
            Assert.InRange(angle, 32, 34.5);
            Assert.InRange(volume, 199.9e-6, 200.1e-6);
        }

        [Fact]
        public void WaterSoaksIntoSandFasterThanIntoClay()
        {
            // the soil takes K_s·A·t: sand (5·10⁻⁴ m/s) in seconds, clay (10⁻⁷) hardly at all
            foreach (var (layer, quick) in new[] { ("sand", true), ("clay", false) })
            {
                var m = new TerrainMap(1, 1, 0.01, 0, 0, layer);
                var run = new TerrainRun(m);
                int v = m.Index(50, 50);
                double before = run.Moisture[v];
                double took = 0;
                for (int k = 0; k < 1000; k++) took += run.Soak(v, Math.Min(TerrainLayers.Find(layer)!.Conductivity * 1e-4 * 0.01, 1e-6));
                _out.WriteLine($"{layer}: θ {before:F3} → {run.Moisture[v]:F3} after 10 s of standing water (it took {took * 1e6:F2} cm³)");
                // 10 s at K_s = 5·10⁻⁴ m/s: 5 mm of water into the top 5 cm, Δθ = 0.1
                if (quick) Assert.InRange(run.Moisture[v] - before, 0.095, 0.105);
                else Assert.True(run.Moisture[v] - before < 1e-3);
            }
        }

        [Fact]
        public void TheSandsGripUnderASlippingWheelIsWhatJanosiAndHanamotoSay()
        {
            // a 100 × 40 mm wheel carrying 1.5 kg, driven at 0.2 m/s with its slip held, in its own rut: the grip the sand gives the
            // contact against H/W = (A·c + W·tan φ)/W·[1 − K/(s·L)·(1 − e^(−s·L/K))], A = b·L over the sunk arc's chord (Bekker–Wong)
            const double r = 0.05, b = 0.04, mass = 1.5, v = 0.2;
            var sand = TerrainLayers.Find("sand")!.SoilAt(0)!.Value;
            foreach (double slip in new[] { 0.1, 0.3, 0.6 })
            {
                var (map, run, s) = Ground("sand");
                var wheel = Wheel(s, -1.5, r, b, mass);
                double w = v / (r * (1 - slip)), pull = 0, grip = 0, expected = 0, z = 0, load = mass * G;
                int n = 0, on = 0;
                for (int i = 0; i < 2500; i++)
                {
                    wheel.Velocity = new Vec3(v, 0, wheel.Velocity.Z);
                    wheel.AngularVelocity = new Vec3(0, w, 0);
                    s.Step(1e-3);
                    if (i < 1500) continue;
                    pull += mass * (wheel.Velocity.X - v) / 1e-3;   // what the step's contact did to its held speed
                    n++;
                    // the grip and the closed form at the sinkage of the same step, over the last second: read at one step, the
                    // wheel's bounce in its rut (8–12 mm sunk from starts 0.1 µm apart) put 60 % slip's anywhere from 0.98 to 1.28;
                    // a step it is off the sand has no grip (NaN) and is left out
                    double traction = s.SoilTraction(wheel);
                    if (double.IsNaN(traction)) continue;
                    var at = wheel.Position - new Vec3(0, 0, r);
                    double sunk = s.SoilSinkage(wheel) + run.PressedAt(at.X, at.Y), length = SoilModel.ContactLength(r, sunk);
                    grip += traction;
                    expected += sand.PeakTraction(load, b * length) * sand.ShearDevelopment(slip, length);
                    z += sunk;
                    on++;
                }

                pull /= n;
                grip /= on;
                expected /= on;
                z /= on;
                _out.WriteLine($"slip {slip:P0}: the sand's grip {grip:F3} (Janosi–Hanamoto {expected:F3} at the {z * 1000:F1} mm it sank, "
                    + $"{on} of {n} steps on the sand); the pull on the wheel {pull:F2} N, {pull / (expected * load):P0} of the grip's");
                Assert.True(on > n / 2, $"the wheel was on the sand {on} of {n} steps");
                // against the closed form at the slip held (the soil's own slip and load are the step's, after the contact acted). While the
                // wheel hopped in its rut it was 0.89 to 1.05 of it, by the start; rolling, 0.97 to 1.00 [toprak-gecis]
                Assert.InRange(grip, expected * 0.95, expected * 1.05);
            }
        }

        /// <summary>
        /// [e-toprak] The whole pull on a driven wheel, H − R_c, is Bekker–Wong's within a fiftieth of its load, the median of three nudged
        /// starts, and grows with slip. Sunk 15 mm as such a wheel sinks it does not yet get along by itself at 10 % slip: the rut takes more than the
        /// sand holds (it was told to sink 10 mm on this grid, and pulled); at 60 % it does.
        /// </summary>
        [Fact]
        public void ADrivenWheelPullsAsBekkerAndWongSay()
        {
            const double r = 0.05, b = 0.04, mass = 1.5, v = 0.2;
            var sand = TerrainLayers.Find("sand")!.SoilAt(0)!.Value;
            double Median(double slip, out double drawbar)
            {
                var pulls = new List<double>();
                var bars = new List<double>();
                for (int k = 0; k < 3; k++)
                {
                    var (_, run, s) = Ground("sand");
                    var wheel = Wheel(s, -1.5, r, b, mass, k);
                    double w = v / (r * (1 - slip)), pull = 0;
                    int n = 0;
                    for (int i = 0; i < 2500; i++)
                    {
                        wheel.Velocity = new Vec3(v, 0, wheel.Velocity.Z);
                        wheel.AngularVelocity = new Vec3(0, w, 0);
                        s.Step(1e-3);
                        if (i < 1500) continue;
                        pull += mass * (wheel.Velocity.X - v) / 1e-3;
                        n++;
                    }

                    pulls.Add(pull / n);
                    var at = wheel.Position - new Vec3(0, 0, r);
                    double load = mass * G, z = s.SoilSinkage(wheel) + run.PressedAt(at.X, at.Y), length = SoilModel.ContactLength(r, z);
                    // (the wheel its slip dug deeper rests on a longer arc at a lower pressure: the arc's resistance by the load it carries)
                    bars.Add(sand.PeakTraction(load, b * length) * sand.ShearDevelopment(slip, length) * load
                        - sand.CompactionResistance(z, b) * Math.Min(1, load / sand.WheelLoad(z, r, b)));
                }

                pulls.Sort();
                bars.Sort();
                drawbar = bars[1];
                return pulls[1];
            }

            var pulled = new List<double>();
            foreach (double slip in new[] { 0.1, 0.2, 0.3, 0.45, 0.6 })
            {
                double pull = Median(slip, out double bar);
                _out.WriteLine($"{slip:P0} slip: pull {pull:F2} N (Bekker–Wong {bar:F2} N)");
                // (a small difference of two large forces: measured by the load they come of, 14.7 N)
                Assert.InRange(pull - bar, -0.02 * mass * G, 0.02 * mass * G);
                if (pulled.Count > 0) Assert.True(pull > pulled[^1] - 0.01 * mass * G, "the pull grows with slip");
                pulled.Add(pull);
            }

            Assert.True(pulled[^1] > pulled[0] + 0.1 * mass * G, "and by much");
            Assert.True(pulled[0] < 0 && pulled[^1] > 0, "it gets along by itself at 60 % slip, not at 10 %");
        }

        [Fact]
        public void WithoutARunTheGroundIsTheMapsAgain()
        {
            var (m, run, s) = Ground("sand");
            Wheel(s, 0, 0.05, 0.04, 1.5);
            Run(s, 1.0);
            Assert.True(m.Height(0, 0) < -0.001, "the run's rut is in the ground while it runs");
            m.Run = null;
            Assert.Equal(0, m.Height(0, 0), 9);
            Assert.True(run.Offset.Min() < -0.001, "the run keeps what it did, apart from the map");
        }
    }
}
