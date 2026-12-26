using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dalga-ivmesi] The waves of open water as linear theory has them, over a deep bed and a near one, and what they do to what floats:
    /// it swings with the water it takes the place of; a current carries waves and floats alike.
    /// </summary>
    public sealed class WavePushTests
    {
        private readonly ITestOutputHelper _out;

        public WavePushTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(4.0)]
        [InlineData(0.15)]
        public void TheWaterUnderTheWavesFillsNoPlaceTwiceAndIsPushedByItsPressure(double depth)
        {
            var w = new WaterBody { Min = new Vec3(-20, -20, 0), Max = new Vec3(20, 20, depth), SurfaceZ = depth, WaveAmplitude = 0.01, WaveLength = 1.5, WaveDirectionDeg = 25 };
            w.SetSea("jonswap", 0.02, 1.1, directionDeg: 70, count: 8);
            var random = new Random(5);
            const double h = 1e-5;
            double spread = 0, off = 0, pressed = 0, most = 0, bed = 0;
            for (int i = 0; i < 200; i++)
            {
                var p = new Vec3(random.NextDouble() * 6 - 3, random.NextDouble() * 6 - 3, depth * (0.02 + 0.8 * random.NextDouble()));
                double t = random.NextDouble() * 9;
                Vec3 Along(Vec3 d) => (w.VelocityAt(p + d * h, t) - w.VelocityAt(p - d * h, t)) / (2 * h);
                double Rise(Vec3 d) => (w.PressureAt(p + d * h, t) - w.PressureAt(p - d * h, t)) / (2 * h);
                spread = Math.Max(spread, Math.Abs(Along(Vec3.UnitX).X + Along(Vec3.UnitY).Y + Along(Vec3.UnitZ).Z));
                var a = w.AccelerationAt(p, t);
                off = Math.Max(off, ((w.VelocityAt(p, t + h) - w.VelocityAt(p, t - h)) / (2 * h) - a).Length);
                // ρ·a = −∇p − ρ·g
                var push = new Vec3(-Rise(Vec3.UnitX), -Rise(Vec3.UnitY), -Rise(Vec3.UnitZ)) / w.Liquid.Density - new Vec3(0, 0, w.Gravity);
                pressed = Math.Max(pressed, (push - a).Length);
                most = Math.Max(most, a.Length);
                bed = Math.Max(bed, Math.Abs(w.VelocityAt(new Vec3(p.X, p.Y, 0), t).Z));
            }

            _out.WriteLine($"{depth} m deep: the water speeds up by {most:F2} m/s² at the most; its flow parts from its own by {spread:E1} 1/s, its speed's change by {off:E1}, its pressure's push by {pressed:E1}; through the bed {bed:E1} m/s");
            Assert.InRange(spread, 0, 1e-6);
            Assert.InRange(off, 0, 1e-5);
            Assert.InRange(pressed, 0, 1e-3 * most);
            Assert.InRange(bed, 0, 1e-15);
        }

        private static WorldPhysics Afloat(double current, double wave, double x, out string id, double depth = 1)
        {
            var w = new WorldDocument();
            var lake = w.AddBody("box", 40, 4, depth, new WorldPose(), "PLA");
            lake.IsStatic = true;
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            if (wave > 0)
            {
                lake.Parameters["water.wave"] = wave.ToString(System.Globalization.CultureInfo.InvariantCulture);
                lake.Parameters["water.wavelength"] = "3";
            }

            if (current != 0) lake.Parameters["water.current.x"] = current.ToString(System.Globalization.CultureInfo.InvariantCulture);
            w.Environment.WindX = current;   // the air over it goes along
            var buoy = w.AddBody("sphere", 0.05, 0.05, 0.05, new WorldPose { X = x, Z = depth - 0.025 }, "PLA");
            buoy.MassKg = 0.5 * 998.2 * 4.0 / 3 * Math.PI * Math.Pow(0.025, 3);
            id = buoy.Id;
            return WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
        }

        [Fact]
        public void ASmallFloatSwingsToAndFroAsFarAsTheWaterDoes()
        {
            // begun where the water's to and fro is at rest (a quarter of a wave off the crest), as the water there: it goes on with it
            const double A = 0.03, Lambda = 3;
            var p = Afloat(0, A, Lambda / 4, out var id);
            var b = p.Scene.FindBody(id)!;
            var water = new WaterBody { Min = new Vec3(-20, -2, 0), Max = new Vec3(20, 2, 1), SurfaceZ = 1, WaveAmplitude = A, WaveLength = Lambda };
            b.Velocity = water.VelocityAt(b.Position, 0);
            double period = 2 * Math.PI / water.WaveFrequency, c = 0, s = 0, n = 0;
            for (int i = 0; i < (int)Math.Round(2 * period / 1e-3); i++)
            {
                p.Advance(1e-3, null);
                double t = (i + 1) * 1e-3, ph = water.WaveFrequency * t;
                c += b.Velocity.X * Math.Cos(ph);
                s += b.Velocity.X * Math.Sin(ph);
                n++;
            }

            double swing = 2 * Math.Sqrt(c * c + s * s) / n / water.WaveFrequency;
            _out.WriteLine($"to and fro by {swing * 1000:F2} mm, the water by {A * 1000:F0} mm");
            Assert.InRange(swing, 0.97 * A, 1.03 * A);
        }

        [Fact]
        public void ACurrentCarriesTheWavesAndWhatFloatsInThem()
        {
            // the same float in the same waves, and all of it, the air too, carried at 0.4 m/s: seen from a raft adrift, nothing is different
            const double U = 0.4;
            var still = Afloat(0, 0.03, 0.4, out var one);
            var carried = Afloat(U, 0.03, 0.4, out var other);
            Vec3 Of(WorldPhysics p, string id) => p.Scene.FindBody(id)!.Position;
            carried.Scene.FindBody(other)!.Velocity = new Vec3(U, 0, 0);
            double apart = 0;
            for (int i = 0; i < 3000; i++)
            {
                still.Advance(1e-3, null);
                carried.Advance(1e-3, null);
                apart = Math.Max(apart, (Of(carried, other) - new Vec3(U * (i + 1) * 1e-3, 0, 0) - Of(still, one)).Length);
            }

            _out.WriteLine($"3 s: {apart * 1000:F4} mm apart");
            Assert.InRange(apart, 0, 1e-4);
        }
    }
}
