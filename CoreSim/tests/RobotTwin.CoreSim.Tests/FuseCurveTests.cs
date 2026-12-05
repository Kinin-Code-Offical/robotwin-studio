using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sigorta-kutusu] A fuse is its element, a copper wire sized from two of its kind's numbers (its melting I²t and the
    /// current it melts at in the long run). The rest of its time–current curve is the wire's heat balance, and it falls
    /// inside the gates its standard sets: IEC 60127-2 for fast (F) and time-lag (T) glass fuses, ISO 8820-3 for
    /// automotive blades. A glass fuse on a stiff 48 V supply arcs as it opens; a sand-filled ceramic one does not.
    /// </summary>
    [Trait("Category", "Analog")]
    public class FuseCurveTests
    {
        private readonly ITestOutputHelper _out;

        public FuseCurveTests(ITestOutputHelper output) => _out = output;

        /// <summary>When a fuse of <paramref name="kind"/> rated <paramref name="rating"/> blows at <paramref name="multiple"/> × its rating (s; NaN: it held).</summary>
        private static double BlowTime(string kind, double rating, double multiple, double seconds)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            double volts = 1000;
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, volts));
            c.Add(new Resistor("R1", top, mid, volts / (multiple * rating)));
            var f = HeatedWire.Fuse("F1", mid, AnalogCircuit.Ground, rating, kind);
            c.Add(f);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.5 });
            sim.Initialize();
            double step = Math.Min(0.05, seconds / 200);
            for (double t = 0; t < seconds && !f.IsFailed; t += step) sim.Step(step);
            if (!f.IsFailed) return double.NaN;
            return sim.DrainEvents().First(e => e.Code == EventCodes.FuseBlown).Time;
        }

        private void Gate(string kind, double rating, double multiple, double min, double max)
        {
            double t = BlowTime(kind, rating, multiple, max * 1.5 + 0.05);
            _out.WriteLine($"{kind} {rating} A at {multiple}×: blows at {(double.IsNaN(t) ? "—" : (t * 1000).ToString("F1") + " ms")} (gate {min * 1000:F0} … {max * 1000:F0} ms)");
            Assert.False(double.IsNaN(t), $"{kind} at {multiple}× blows");
            Assert.InRange(t, min, max);
        }

        [Theory]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(5.0)]
        public void AFastGlassFuseKeepsToIec60127(double rating)
        {
            Assert.True(double.IsNaN(BlowTime("fast", rating, 1.5, 120)), "it holds 1.5 × its rating");
            Gate("fast", rating, 2.1, 0, 1800);
            Gate("fast", rating, 2.75, 0.010, 2);
            Gate("fast", rating, 4, 0.003, 0.3);
            Gate("fast", rating, 10, 0, 0.020);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(2.0)]
        public void ATimeLagGlassFuseKeepsToIec60127(double rating)
        {
            Assert.True(double.IsNaN(BlowTime("slow", rating, 1.5, 120)), "it holds 1.5 × its rating");
            Gate("slow", rating, 2.75, 0.2, 10);
            Gate("slow", rating, 4, 0.040, 3);
            Gate("slow", rating, 10, 0.010, 0.3);
        }

        [Fact]
        public void ABladeFuseKeepsToIso8820()
        {
            Assert.True(double.IsNaN(BlowTime("blade", 10, 1.1, 120)), "it holds 1.1 × its rating");
            Gate("blade", 10, 1.35, 0.75, 600);
            Gate("blade", 10, 2.0, 0.15, 5);
            Gate("blade", 10, 3.5, 0.020, 0.5);
        }

        [Fact]
        public void AGlassFuseArcsAsItOpensOn48VoltsAndASandFilledOneDoesNot()
        {
            (bool Arced, bool Open) Run(string kind)
            {
                var c = new AnalogCircuit();
                int top = c.Node("top"), mid = c.Node("mid");
                c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, 48));
                c.Add(new Resistor("R1", top, mid, 48 / 20.0));   // a 20 A fault on a 1 A fuse
                var f = HeatedWire.Fuse("F1", mid, AnalogCircuit.Ground, 1, kind);
                c.Add(f);
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-4 });
                sim.Initialize();
                bool arced = false;
                for (int i = 0; i < 2000; i++)
                {
                    sim.Step(1e-4);
                    arced |= f.Arcing;
                }

                return (arced, f.IsFailed && !f.Arcing && Math.Abs(f.Current) < 1e-6);
            }

            var glass = Run("fast");
            var ceramic = Run("ceramic");
            _out.WriteLine($"glass: arced {glass.Arced}, open {glass.Open}; ceramic: arced {ceramic.Arced}, open {ceramic.Open}");
            Assert.True(glass.Arced && glass.Open);
            Assert.True(!ceramic.Arced && ceramic.Open);
        }
    }
}
