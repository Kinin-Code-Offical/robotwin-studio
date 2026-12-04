using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d5-6] Dynamic analysis by modal superposition (Analysis/Fem/ElasticModel.Dynamic.cs): a part's steady response to a
    /// swinging load and its motion under a load that changes in time, checked against closed forms.
    /// </summary>
    public class DynamicAnalysisTests
    {
        private readonly ITestOutputHelper _out;

        public DynamicAnalysisTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// Each mode's oscillator is stepped exactly for a load straight between steps: a suddenly applied load,
        /// q = (p/k)(1 − e^(−ζωt)(cos ω_d t + ζ/√(1−ζ²)·sin ω_d t)), and a ramp, q = (t − sin ωt / ω)/k undamped, to rounding
        /// at seven steps a period.
        /// </summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(0.05)]
        [InlineData(0.3)]
        public void AModesOscillatorIsSteppedExactly(double zeta)
        {
            double w = 2 * Math.PI * 50, k = w * w, h = 1.0 / 50 / 7, r = Math.Sqrt(1 - zeta * zeta), wd = w * r;
            var osc = new ElasticModel.Oscillator(w, zeta, h);
            double q = 0, qd = 0, worst = 0;
            for (int s = 1; s <= 70; s++)
            {
                osc.Step(ref q, ref qd, 1, 1);
                double t = s * h, exact = (1 - Math.Exp(-zeta * w * t) * (Math.Cos(wd * t) + zeta / r * Math.Sin(wd * t))) / k;
                worst = Math.Max(worst, Math.Abs(q - exact) * k);
            }

            _out.WriteLine($"ζ {zeta}: suddenly applied load, worst error {worst:E2} of p/k");
            Assert.True(worst < 1e-9);
            double sudden = worst;   // [d21-1b] the worst of the three dampings and the ramp
            static void Write(double[] r) => ValidationRecord.Cells("fem.oscillator", ValidationRecord.Cell.Of("0"),
                ValidationRecord.Text("p/k'nın {0} katı", "{0} of p/k", ValidationRecord.Sci(r.Max())), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            if (zeta > 0)
            {
                ValidationRecord.Gather("fem.oscillator", zeta, 3, worst, Write);
                return;
            }
            q = qd = 0;
            worst = 0;
            for (int s = 1; s <= 70; s++)
            {
                osc.Step(ref q, ref qd, (s - 1) * h, s * h);
                double t = s * h, exact = (t - Math.Sin(w * t) / w) / k;
                worst = Math.Max(worst, Math.Abs(q - exact) * k / t);
            }

            _out.WriteLine($"ramp, worst error {worst:E2} of t/k");
            ValidationRecord.Gather("fem.oscillator", 0, 3, Math.Max(sudden, worst), Write);
            Assert.True(worst < 1e-9);
        }

        private static (ElasticModel Model, double[] Force, double[] Static, ModalResult Modes, int Tip) Cantilever()
        {
            // a 200 × 10 × 10 mm steel cantilever, 1 N down at its tip
            var mesh = TetMesh.Box(new Vec3(0, 0, 0), new Vec3(0.2, 0.01, 0.01), 40, 2, 2, 2);
            var model = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK")) { Tolerance = 1e-10 };
            model.FixNodes(p => p.X < 1e-6);
            model.Assemble();
            var f = new double[model.DofCount];
            model.AddPointLoad(f, new Vec3(0.2, 0.005, 0.005), new Vec3(0, 0, -1));
            var stat = model.Solve(f, model.Fixed).Displacement;
            var modes = model.NaturalFrequencies(6, model.Fixed);
            int tip = 3 * model.NearestNode(new Vec3(0.2, 0.005, 0.005)) + 2;
            return (model, f, stat, modes, tip);
        }

        /// <summary>
        /// A cantilever swung at its tip: slowly it bends as under the load held still; it rings at its first mode, the swing
        /// there the first mode's share of the static deflection (97.07 % for a tip load, Euler–Bernoulli) over 2ζ; the band
        /// between the half-power frequencies is 2ζ of it.
        /// </summary>
        [Fact]
        public void ACantileverSwungAtItsTipRingsAtItsFirstMode()
        {
            var (model, f, stat, modes, tip) = Cantilever();
            const double zeta = 0.02;
            double f1 = modes.Frequencies[0];
            var sweep = Enumerable.Range(0, 801).Select(i => f1 * (0.9 + 0.2 * i / 800.0)).Prepend(f1 * 1e-3).ToArray();
            var frf = model.FrequencyResponse(modes, f, sweep, zeta, new[] { tip }, stat);
            double slow = frf.Amplitude(0, 0), still = Math.Abs(stat[tip]);
            int at = 1;
            for (int i = 1; i < sweep.Length; i++)
                if (frf.Amplitude(i, 0) > frf.Amplitude(at, 0)) at = i;
            double peak = frf.Amplitude(at, 0), half = peak / Math.Sqrt(2);
            int lo = at, hi = at;
            while (lo > 1 && frf.Amplitude(lo, 0) > half) lo--;
            while (hi < sweep.Length - 1 && frf.Amplitude(hi, 0) > half) hi++;
            double band = (sweep[hi] - sweep[lo]) / sweep[at];
            _out.WriteLine($"f1 {f1:F2} Hz; static {still * 1e6:F4} µm, at f1/1000 {slow * 1e6:F4} µm; peak {peak * 1e6:F2} µm at {sweep[at]:F2} Hz ({peak / still:F2} × static; one mode 0.9707/2ζ = {0.9707 / (2 * zeta):F2}); half-power band {band:F4} (2ζ = {2 * zeta})");
            ValidationRecord.Cells("fem.frf",   // [d21-1b]
                ValidationRecord.Text("statik sehim; f1'de 0,9707/(2ζ) = {0} × statik; 2ζ = {1}", "the static deflection; 0.9707/(2ζ) = {0} × static at f1; 2ζ = {1}",
                    ValidationRecord.Num(0.9707 / (2 * zeta), "0.00"), ValidationRecord.Num(2 * zeta, "0.000")),
                ValidationRecord.Text("{0} ×; {1} Hz'de {2} × (f1 {3}); {4}", "{0} ×; {2} × at {1} Hz (f1 {3}); {4}", ValidationRecord.Num(slow / still, "0.0000"),
                    ValidationRecord.Num(sweep[at], "0.00"), ValidationRecord.Num(peak / still, "0.00"), ValidationRecord.Num(f1, "0.00"), ValidationRecord.Num(band, "0.0000")),
                ValidationRecord.Cell.Of("—"),
                ValidationRecord.Text("{0} / {1} / {2} %", "{0} / {1} / {2} %", ValidationRecord.Num((slow / still - 1) * 100, "0.00"),
                    ValidationRecord.Num((peak / still / (0.9707 / (2 * zeta)) - 1) * 100, "+0.0"), ValidationRecord.Num((band / (2 * zeta) - 1) * 100, "+0.0")));
            Assert.InRange(slow / still, 0.999, 1.001);
            Assert.InRange(sweep[at] / f1, 0.998, 1.002);
            Assert.InRange(peak / still / (0.9707 / (2 * zeta)), 0.97, 1.03);
            Assert.InRange(band / (2 * zeta), 0.95, 1.05);
        }

        /// <summary>
        /// A load put on a cantilever all at once: undamped its tip swings to twice the static deflection (the dynamic load
        /// factor of a suddenly applied load); damped (ζ = 5 %) it settles on the static deflection.
        /// </summary>
        [Fact]
        public void ALoadPutOnAllAtOnceBendsACantileverTwiceAsFar()
        {
            var (model, f, stat, modes, tip) = Cantilever();
            double f1 = modes.Frequencies[0], still = Math.Abs(stat[tip]);
            var free = model.Transient(modes, f, _ => 1, 2 / f1, 0.02 / f1, 0, new[] { tip }, stat);
            var (top, when) = free.Peak(0);
            var damped = model.Transient(modes, f, _ => 1, 25 / f1, 0.02 / f1, 0.05, new[] { tip }, stat);
            double end = Math.Abs(damped.Displacement[damped.Steps - 1, 0]);
            _out.WriteLine($"undamped: peak {top * 1e6:F4} µm at {when * 1e3:F3} ms ({top / still:F4} × static {still * 1e6:F4} µm; {when * f1:F3} periods); damped, after 25 periods {end / still:F4} × static");
            ValidationRecord.Cells("fem.sudden-load", ValidationRecord.Cell.Of("2 × statik; statik", "2 × static; static"),   // [d21-1b]
                ValidationRecord.Text("{0} ×; {1} ×", "{0} ×; {1} ×", ValidationRecord.Num(top / still, "0.000"), ValidationRecord.Num(end / still, "0.0000")), ValidationRecord.Cell.Of("—"),
                ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((top / still / 2 - 1) * 100, "+0.0"), ValidationRecord.Num((end / still - 1) * 100, "+0.00")));
            Assert.InRange(top / still, 1.95, 2.02);
            Assert.InRange(when * f1 - Math.Floor(when * f1), 0.45, 0.55);   // half-way through a period (each one peaks alike)
            Assert.InRange(end / still, 0.995, 1.005);
        }
    }
}
