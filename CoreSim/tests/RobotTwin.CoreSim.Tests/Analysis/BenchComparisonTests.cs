using System;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analysis;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    public class BenchComparisonTests
    {
        private readonly ITestOutputHelper _out;

        public BenchComparisonTests(ITestOutputHelper output) => _out = output;

        /// <summary>Simulated servo current: moving pulses of 250 mA on a 50 mA idle, 2 Hz.</summary>
        private static double Sim(double t) => 0.05 + 0.2 * (Math.Sin(2 * Math.PI * 2 * t) > 0 ? 1 : 0.2);

        private static (double[] T, double[] V) SimRun()
        {
            var t = Enumerable.Range(0, 2001).Select(i => i * 1e-3).ToArray();
            return (t, t.Select(Sim).ToArray());
        }

        /// <summary>A bench log as an Arduino would print it: millis() since boot; semicolons and decimal commas.</summary>
        private static BenchSeries Log(Func<double, double> value)
        {
            var csv = new StringBuilder("t_ms;akim_mA\n");
            var rnd = new Random(3);
            for (int i = 0; i <= 420; i++)
            {
                double tau = i * 5e-3;   // 200 Hz logger
                double v = value(tau) + (rnd.NextDouble() - 0.5) * 0.004;
                csv.Append((5000 + tau * 1000).ToString("0", CultureInfo.InvariantCulture)).Append(';')
                   .Append((v * 1000).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',')).Append('\n');
            }

            var s = BenchComparison.ParseCsv(csv.ToString()).Single();
            for (int i = 0; i < s.V.Length; i++) s.V[i] /= 1000;   // mA → A
            return s;
        }

        /// <summary>[tablo-oku] One log as loggers, spreadsheets and oscilloscopes write it.</summary>
        [Theory]
        [InlineData("t_ms;akim_mA;hiz\n5000;1,5;-20\n5005;1234,5;30\n5010;2;0,25\n", "akim_mA hiz")]
        [InlineData("millis(),current,speed\n5000,1.5,-20\n5005,1234.5,30\n5010,2,0.25\n", "current speed")]
        [InlineData("Time,Channel A,Channel B\n(ms),(mV),(V)\n\n5000.0,1.5,-20\n5005.0,1234.5,30\n5010.0,2,0.25\n", "Channel A|Channel B")]
        [InlineData("\"Time (s)\",\"I, mA\",\"v\"\r\n\"5.000\",\"1.50\",\"-20\"\r\n\"5.005\",\"1,234.50\",\"30\"\r\n\"5.010\",\"2.00\",\"0.25\"\r\n", "I, mA|v")]
        [InlineData("# t_us I v\n5000000 1.5 -20\n5005000 1234.5 30\n5010000 2 0.25\n", "I v")]
        [InlineData("timeMs\tI\tv\n5000\t1,5\t-20\n50\n5005\t1.234,5\t30\nbrown-out\n5010\t2\t0,25\n", "I v")]
        [InlineData("Logger 7\n12 channels, 2 in use\nElapsed ms since boot;I;v\n5000;1,5;-20\n5005;1234,5;30\n5010;2;0,25\n", "I v")]
        [InlineData("5,1.5,-20\n5.005,1234.5,30\n5.01,2,0.25\n", "#1 #2")]
        public void ALogIsReadAsItWasWritten(string log, string names)
        {
            var s = BenchComparison.ParseCsv(log);
            Assert.Equal(names.Split(names.Contains('|') ? '|' : ' '), s.Select(x => x.Name));
            foreach (var x in s) Assert.True(x.T.Zip(new[] { 0, 0.005, 0.01 }, (a, b) => Math.Abs(a - b)).Max() < 1e-9 && x.T.Length == 3, string.Join(" ", x.T));
            Assert.Equal(new[] { 1.5, 1234.5, 2 }, s[0].V);
            Assert.Equal(new[] { -20, 30, 0.25 }, s[1].V);
        }

        [Fact]
        public void FindsTheTimeLagAndTheCloneGain()
        {
            var (t, v) = SimRun();
            // A clone draws 30 % more; the log's clock runs 40 ms behind the motion.
            var meas = Log(tau => 1.3 * Sim(tau - 0.04));
            var r = BenchComparison.Compare(t, v, meas);
            _out.WriteLine(r.Summary("A"));
            Assert.InRange(r.Lag, 0.03, 0.05);
            Assert.InRange(r.Gain, 1.25, 1.35);
            Assert.InRange(r.Offset, -0.02, 0.02);
        }

        [Fact]
        public void FindsWhereTheBenchDiverges()
        {
            var (t, v) = SimRun();
            // Same part, but the real arm hits an end stop at 1.5 s and stalls at 650 mA.
            var meas = Log(tau => tau < 1.5 ? Sim(tau) : 0.65);
            var r = BenchComparison.Compare(t, v, meas);
            _out.WriteLine(r.Summary("A"));
            Assert.InRange(r.Lag, -0.01, 0.01);
            Assert.InRange(r.FirstDivergence, 1.45, 1.6);
            Assert.InRange(r.Agreement, 0.6, 0.85);   // agrees until the stall, then not
        }
    }
}
