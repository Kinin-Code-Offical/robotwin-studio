using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Instruments;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [skop-olcum] The instruments judged by signals whose readings are known: random waves, serial messages and circuits, many times more
    /// with ROBOTWIN_HUNT.
    /// </summary>
    [Trait("Category", "Instruments")]
    public class InstrumentTruthTests
    {
        private static readonly int Scale = int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int k) ? Math.Max(1, k) : 1;

        private readonly List<string> _wrong = new List<string>();

        private void Is(bool right, string what, FormattableString how)
        {
            if (right) return;
            lock (_wrong) _wrong.Add(what + ": " + how.ToString(CultureInfo.InvariantCulture));
        }

        private void NoneWrong() => Assert.True(_wrong.Count == 0, _wrong.Count + " wrong\n" + string.Join("\n", _wrong.Take(12)));

        /// <summary>A wave's value (0 … 1) at a phase; r and f: a pulse's rise and fall as parts of its period, its middle crossings at 0 and at its duty.</summary>
        private static double Wave(string k, double x, double duty, double r, double f)   // x: phase 0..1, value 0..1; r, f: rise, fall as part of the period
        {
            x -= Math.Floor(x);
            switch (k)
            {
                case "sine": return 0.5 + 0.5 * Math.Sin(2 * Math.PI * x);
                case "triangle": return x < 0.5 ? 2 * x : 2 - 2 * x;
                case "saw": return x;
                default:   // 50 % crossings at 0 and duty
                    double a = x + (x > 1 - r / 2 ? -1 : 0);
                    if (a < r / 2) return Math.Max(0, 0.5 + a / r);
                    if (a < duty - f / 2) return 1;
                    if (a < duty + f / 2) return 0.5 - (a - duty) / f;
                    return 0;
            }
        }

        /// <summary>The second and the ninety-eighth percentile gave a pulse shorter than 2 % of its period no height and no period.</summary>
        [Fact]
        public void AScopeReadsAWaveOfAnyDuty()
        {
            for (int seed = 1; seed <= 600 * Scale; seed++)
            {
                var r = new Random(seed);
                string k = new[] { "sine", "triangle", "saw", "pulse", "pulse", "pulse" }[r.Next(6)];
                double periods = Math.Pow(10, r.NextDouble() * 1.9 - 0.1), duty = r.Next(2) == 0 ? 0.1 + 0.8 * r.NextDouble() : Math.Pow(10, -3 + 2 * r.NextDouble());
                if (r.Next(4) == 0) duty = 1 - duty;
                const int n = 10000;
                double per = n / periods, least = Math.Min(duty, 1 - duty);
                double rise = Math.Max(1 / per, least * 0.8 * r.NextDouble()), fall = Math.Max(1 / per, least * 0.8 * r.NextDouble());
                double lo = 10 * (r.NextDouble() - 0.5), amp = Math.Pow(10, r.NextDouble() * 3 - 1.5), noise = r.Next(2) * 0.01, ph = r.NextDouble();
                bool pulse = k == "pulse";
                if (periods < 2.2 || (pulse && least * per < 4)) continue;
                var v = new double[n];
                for (int i = 0; i < n; i++)
                    v[i] = lo + amp * (Wave(k, i / per + ph, duty, rise, fall) + noise * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()));
                var m = ScopeMeasurements.Compute(v, 1e-6, amp / 4);
                FormattableString how = $"seed {seed} {k} {periods:0.00} periods, duty {duty:0.0000}: period {m.Period * 1e6 / per:0.0000}, duty {m.Duty:0.0000}, rise {m.RiseTime * 1e6 / per:0.0000}, top {(m.Top - lo) / amp:0.000}, base {(m.Base - lo) / amp:0.000}, mean {(m.Mean - lo) / amp:0.000}";
                Is(Math.Abs(m.Period * 1e6 / per - 1) < (noise > 0 && !pulse ? 0.03 : 0.005), "period", how);
                Is(double.IsNaN(m.Duty) || Math.Abs(m.Duty - (pulse ? duty : 0.5)) < (noise > 0 && !pulse ? 0.02 : 0.01), "duty", how);
                Is(Math.Abs((m.Top - lo) / amp - 1) < 0.03 && Math.Abs((m.Base - lo) / amp) < 0.03, "levels", how);
                Is(Math.Abs((m.Mean - lo) / amp - (pulse ? duty : 0.5)) < 0.02, "mean", how);
                double edge = pulse ? 0.8 * rise : k == "sine" ? 0.2952 : k == "triangle" ? 0.4 : 0.8;
                if ((noise == 0 || pulse) && (!pulse || rise * per > 20) && !double.IsNaN(m.RiseTime)) Is(Math.Abs(m.RiseTime * 1e6 / (edge * per) - 1) < 0.05, "rise", how);
            }

            NoneWrong();
        }

        [Fact]
        public void ALevelWithItsNoiseHasNoPeriod()
        {
            for (int seed = 1; seed <= 60 * Scale; seed++)
            {
                var r = new Random(seed);
                double sigma = 0.03 * r.NextDouble();   // a part of a division; the scope's own is 0.012
                var v = Enumerable.Range(0, 10000).Select(_ => 3 + sigma * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble())).ToArray();
                var m = ScopeMeasurements.Compute(v, 1e-6, 1);
                Is(double.IsNaN(m.Period) && Math.Abs(m.Mean - 3) < 0.01, "a flat line", $"seed {seed} sigma {sigma:0.000} division: period {m.Period:G4}, mean {m.Mean:G4}");
            }

            NoneWrong();
        }

        /// <summary>A probed wire's voltage: levels held for a time, each reached through an RC.</summary>
        private sealed class Line
        {
            public readonly List<double> V = new List<double>();
            private readonly double _hi;
            private double _now;

            public Line(double hi) { _hi = hi; _now = hi; }
            public void Go(bool one, double samples, double tau)   // an RC edge to the level, then on it
            {
                for (int i = 0; i < samples; i++) { _now += ((one ? _hi : 0) - _now) * (tau <= 0 ? 1 : 1 - Math.Exp(-1 / tau)); V.Add(_now); }
            }
            public double[] With(Random r, double noise) => V.Select(x => x + noise * _hi * (r.NextDouble() + r.NextDouble() - 1)).ToArray();
        }

        [Fact]
        public void ADecoderReadsEveryMessageItIsShown()
        {
            void Same(string bus, string want, string got, string how) => Is(want == got, bus, $"{how}\n   sent {want}\n   read {got}");
            for (int seed = 1; seed <= 300 * Scale; seed++)
            {
                var r = new Random(seed);
                double spb = 5 + 40 * r.NextDouble(), hi = new[] { 1.8, 3.3, 5.0, 12 }[r.Next(4)], tau = r.Next(2) == 0 ? 0 : spb * 0.1 * r.NextDouble(), noise = r.Next(2) == 0 ? 0 : 0.05;
                var bytes = Enumerable.Range(0, 1 + r.Next(12)).Select(_ => r.Next(256)).ToArray();
                double dt = 1e-6, th = hi / 2;
                string how = $"seed {seed} samples/bit {spb:0.0} tau {tau:0.0} noise {noise}";
                // UART
                {
                    string parity = new[] { "none", "even", "odd" }[r.Next(3)]; int bits = 5 + r.Next(4); bool inv = r.Next(4) == 0;
                    var l = new Line(hi); double err = 1 + 0.03 * (r.NextDouble() - 0.5), b = spb * err, acc = 0;
                    void Bit(bool one, double nbits = 1) { acc += nbits * b; int s = (int)Math.Round(acc); acc -= s; l.Go(one ^ inv, s, tau); }
                    Bit(true, 12 + r.Next(5));
                    var want = new List<string>();
                    foreach (int x0 in bytes)
                    {
                        int x = x0 & ((1 << bits) - 1); int ones = 0; Bit(false);
                        for (int k = 0; k < bits; k++) { bool o = (x >> k & 1) != 0; if (o) ones++; Bit(o); }
                        bool bad = parity != "none" && r.Next(8) == 0;
                        if (parity != "none") Bit((parity == "even" ? ones % 2 != 0 : ones % 2 == 0) ^ bad);
                        Bit(true, r.Next(2) == 0 ? 1 : 1 + 3 * r.NextDouble());
                        want.Add(x.ToString("X2") + (bad ? "!" : ""));
                    }
                    Bit(true, 12);
                    var got = ProtocolDecoder.Uart(l.With(r, noise), 0, dt, 1 / (spb * dt), th, bits, parity, inv);
                    Same("uart " + (noise > 0 ? "noisy " : "") + (tau > 0 ? "rc" : ""), string.Join(" ", want), string.Join(" ", got.Select(g => g.Value.ToString("X2") + (g.Error ? "!" : ""))), how + $" {bits} {parity} {(inv ? "inv" : "")} off {err:0.000}");
                }
                // I2C
                {
                    var c = new Line(hi); var d = new Line(new[] { 1.8, 3.3, 5.0 }[r.Next(3)]);
                    double q = Math.Max(2, spb / 4);
                    void Go(bool cl, bool da) { int s = (int)Math.Round(q * (1 + (r.Next(20) == 0 ? 3 * r.NextDouble() : 0))); c.Go(cl, s, tau / 4); d.Go(da, s, tau / 4); }
                    Go(true, true); Go(true, true); Go(true, true);
                    var want = new List<string>();
                    int frames = 1 + r.Next(3); bool open = false;
                    for (int f = 0; f < frames; f++)
                    {
                        if (open) { Go(false, true); Go(true, true); }
                        Go(true, false); want.Add(open ? "Sr" : "S"); open = true; Go(false, false);
                        int n = 1 + r.Next(4);
                        for (int k = 0; k < n; k++)
                        {
                            int x = r.Next(256); bool ack = r.Next(4) > 0;
                            for (int m = 7; m >= -1; m--) { bool o = m >= 0 ? (x >> m & 1) != 0 : !ack; Go(false, o); Go(true, o); Go(true, o); Go(false, o); }
                            want.Add((k == 0 ? "a" : "d") + x.ToString("X2")); want.Add(ack ? "ACK" : "NACK");
                        }
                        if (r.Next(2) == 0 || f == frames - 1) { Go(false, false); Go(true, false); Go(true, true); want.Add("P"); open = false; Go(true, true); Go(true, true); }
                    }
                    double[] cv = c.With(r, noise), dv = d.With(r, noise);
                    var got = ProtocolDecoder.I2c(cv, dv, 0, dt, th, dv.Max() / 2);
                    Same("i2c " + (noise > 0 ? "noisy " : "") + (tau > 0 ? "rc" : ""), string.Join(" ", want), string.Join(" ", got.Select(g => g.Kind == "address" ? "a" + g.Value.ToString("X2") : g.Kind == "data" ? "d" + g.Value.ToString("X2") : g.Text)), how);
                }
                // SPI
                {
                    int mode = r.Next(4); bool msb = r.Next(2) == 0, cpol = mode >= 2, cpha = mode % 2 == 1;
                    var k = new Line(hi); var d = new Line(new[] { 1.8, 3.3, 5.0 }[r.Next(3)]); var s = new Line(hi);
                    double h = Math.Max(2, spb / 2); bool da = false;
                    void Go(bool sel, bool ck, bool x) { int n = (int)Math.Round(h); s.Go(!sel, n, tau / 4); k.Go(ck, n, tau / 4); d.Go(da = x, n, tau / 4); }
                    k.Go(cpol, 50, 0); k.V.Clear(); d.Go(false, 50, 0); d.V.Clear();
                    Go(false, cpol, false); Go(false, cpol, false); var want = new List<string>();
                    foreach (var part in new[] { bytes.Take(bytes.Length / 2).ToArray(), bytes.Skip(bytes.Length / 2).ToArray() })
                    {
                        if (part.Length == 0) continue;
                        Go(true, cpol, da);
                        foreach (int x in part)
                        {
                            for (int m = 0; m < 8; m++)
                            {
                                bool o = (x >> (msb ? 7 - m : m) & 1) != 0;
                                if (!cpha) { Go(true, cpol, o); Go(true, !cpol, o); } else { Go(true, !cpol, o); Go(true, cpol, o); }
                            }
                            want.Add(x.ToString("X2"));
                        }
                        Go(true, cpol, da); Go(false, cpol, da); Go(false, cpol, da);
                    }
                    double[] dv = d.With(r, noise);
                    var got = ProtocolDecoder.Spi(k.With(r, noise), dv, s.With(r, noise), 0, dt, th, mode, msb, dv.Max() / 2);
                    Same("spi " + (noise > 0 ? "noisy " : "") + (tau > 0 ? "rc" : ""), string.Join(" ", want), string.Join(" ", got.Select(g => g.Value.ToString("X2") + (g.Error ? "!" + g.Text : ""))), how + $" mode {mode} {(msb ? "msb" : "lsb")}");
                }
            }

            NoneWrong();
        }

        /// <summary>
        /// Over a third of a second 50 Hz has 16.7 periods, and a ripple moved a DC reading by four times the accuracy; an alternating voltage
        /// has no mean, and ohms were shown in a live circuit without a word.
        /// </summary>
        [Fact]
        public void AMeterKeepsItsAccuracyInEveryFunction()
        {
            void Reads(string what, Multimeter m, double want, string how, double extra = 0)
            {
                var r = m.Reading;
                var (pct, digits) = MultimeterSpec.Accuracy(m.Mode);
                double tol = pct / 100 * Math.Abs(want) + digits * m.Range.Resolution + extra;
                Is(r.Valid && !r.Overload && Math.Abs(r.Value - want) <= tol, what, $"{how}: read {r.Text}, true {want:G6}, off {Math.Abs(r.Value - want) / tol:0.0} x the accuracy");
            }

            Parallel.For(1, 180 * Scale + 1, new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
            {
                var r = new Random(seed);
                double L(double a, double b) => a * Math.Pow(b / a, r.NextDouble());
                var c = new AnalogCircuit(); int a = c.Node("a"), b = c.Node("b"), d = c.Node("d"); double max = 1e-3;
                int kind = seed % 9; string id = "XMM" + seed;
                void Go(double s) { var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = max, EnableDamage = false }); sim.Initialize(); while (sim.Time < s - 1e-12) sim.Step(Math.Min(10e-3, s - sim.Time)); }
                if (kind <= 1)
                {
                    // a DC level with a ripple on it, through a resistance
                    double dc = L(0.05, 300) * (r.Next(2) * 2 - 1), f = new[] { 50.0, 60, 100, 120, 400 }[r.Next(5)], rip = kind == 0 ? 0 : Math.Abs(dc) * r.NextDouble() * 2, rs = L(100, 1e6); max = kind == 0 ? 1e-3 : 1 / f / 60;
                    c.Add(new VoltageSource("V", a, 0, new SineWaveform(dc, rip, f, 0, 360 * r.NextDouble()))); c.Add(new Resistor("R", a, b, rs));
                    var m = c.Add(new Multimeter(id, b, 0)); Go(1.5);
                    Reads(kind == 0 ? "DC V" : "DC V with ripple", m, dc * 10e6 / (10e6 + rs), $"seed {seed} dc {dc:G4} ripple {rip:G4} at {f} Hz rs {rs:G3}");
                }
                else if (kind == 2)
                {
                    double amp = L(0.1, 400), f = L(20, 3000), dc = amp * (r.NextDouble() - 0.5); int w = r.Next(3); max = 1 / f / 80;
                    Waveform wave = w == 0 ? new SineWaveform(dc, amp, f) : w == 1 ? new FunctionWaveform(FunctionShape.Triangle, dc - amp, dc + amp, f) : new PulseWaveform(dc - amp, dc + amp, 1 / f, 0.5 / f - 1e-7, 0, 1e-7, 1e-7);
                    c.Add(new VoltageSource("V", a, 0, wave)); var m = c.Add(new Multimeter(id, a, 0) { Mode = MultimeterMode.AcVoltage }); Go(1.5);
                    double want = amp * (w == 0 ? Math.Sqrt(0.5) : w == 1 ? Math.Sqrt(1 / 3.0) : 1);
                    if (w == 2) want *= Math.Sqrt(Math.Max(0, 1 - 4 * f / (2 * Math.PI * 20e3) * 1.5));   // the 20 kHz converter rounds the edges: ∫ (1 − (1 − 2e^{−t/τ})²)
                    Reads("AC V " + (w == 0 ? "sine" : w == 1 ? "triangle" : "square") + (f < 45 ? " under 45 Hz" : ""), m, want, $"seed {seed} amp {amp:G4} f {f:G4} dc {dc:G3}", amp * 0.01);
                }
                else if (kind == 3 || kind == 4)
                {
                    bool amps = r.Next(2) == 0, ac = kind == 4; double i = amps ? L(0.05, 9) : L(50e-6, 0.38), v = L(3, 48), rr = v / i, f = L(45, 1000); max = ac ? 1 / f / 80 : 1e-3;
                    c.Add(new VoltageSource("V", a, 0, ac ? new SineWaveform(0, v * Math.Sqrt(2), f) : (Waveform)new DcWaveform(v))); c.Add(new Resistor("R", a, b, rr));
                    var m = c.Add(new Multimeter(id, -1, 0, amps ? -1 : b, amps ? b : -1) { Mode = ac ? MultimeterMode.AcCurrent : MultimeterMode.DcCurrent }); Go(2.5);
                    double shunt = amps ? MultimeterSpec.AmpShunt : m.Range.Aux;
                    Reads((ac ? "AC" : "DC") + (amps ? " A" : " mA"), m, v / (rr + shunt), $"seed {seed} i {i:G4} v {v:G3} range {m.Range.Label}");
                }
                else if (kind == 5)
                {
                    double rr = L(1, 50e6); c.Add(new Resistor("R", a, 0, rr)); var m = c.Add(new Multimeter(id, a, 0) { Mode = MultimeterMode.Resistance }); Go(4);
                    Reads("Ohm", m, rr, $"seed {seed} R {rr:G4}");
                }
                else if (kind == 6)
                {
                    double cc = L(200e-12, 4e-3); max = 2e-4; c.Add(new Capacitor("C", a, 0, cc)); var m = c.Add(new Multimeter(id, a, 0) { Mode = MultimeterMode.Capacitance }); Go(8);
                    Reads("Farad", m, cc, $"seed {seed} C {cc:G4}");
                }
                else if (kind == 7)
                {
                    double f = L(3, 20e3), duty = 0.05 + 0.9 * r.NextDouble(); bool sine = r.Next(3) == 0; max = 1 / f / 40;
                    c.Add(new VoltageSource("V", a, 0, sine ? new SineWaveform(L(0.1, 5), L(0.1, 5), f) : (Waveform)PulseWaveform.FromDuty(0, 5, f, duty))); var m = c.Add(new Multimeter(id, a, 0) { Mode = MultimeterMode.Frequency }); Go(2.1);
                    Reads("Hz", m, f, $"seed {seed} f {f:G5} duty {(sine ? 0.5 : duty):0.00} read {m.Reading.Secondary:0.0} %");
                    Is(Math.Abs(m.Reading.Secondary - 100 * (sine ? 0.5 : duty)) < 0.5, "duty", $"seed {seed} f {f:G5} duty {duty:0.000} read {m.Reading.Secondary:0.00}");
                }
                else
                {
                    // ohms in a circuit an alternating source is on: no number may be shown without its warning
                    double amp = L(0.03, 300), f = new[] { 50.0, 60, 1000 }[r.Next(3)], r1 = L(100, 1e5), r2 = L(100, 1e5); max = 1 / f / 40;
                    c.Add(new VoltageSource("V", a, 0, new SineWaveform(0, amp, f))); c.Add(new Resistor("R1", a, b, r1)); c.Add(new Resistor("R2", b, 0, r2)); var m = c.Add(new Multimeter(id, b, 0) { Mode = r.Next(3) == 0 ? MultimeterMode.Diode : MultimeterMode.Resistance }); Go(3);
                    double at = amp * r2 / (r1 + r2), rp = r1 * r2 / (r1 + r2), want = m.Mode == MultimeterMode.Diode ? 3.3 * rp / (rp + 2700) : rp;
                    bool told = m.ExternalVoltage && m.Reading.Warning != null;
                    Is(told || Math.Abs(m.Reading.Value - want) <= MultimeterSpec.Accuracy(m.Mode).Percent / 100 * want + 2 * m.Range.Resolution, "ohms in a live circuit", $"seed {seed} {m.Mode} {at:G3} V at {f} Hz: {m.Reading.Text}, true {rp:G4} ohm");
                    Is(amp <= 0.05 || Multimeter.CircuitIsEnergized(c), "a live circuit", $"seed {seed} {amp:G3} V");
                }
            });

            NoneWrong();
        }

        /// <summary>The record is filled up with noughts for the transform, which the line's height and place were worked out without: up to 0.9 dB off.</summary>
        [Fact]
        public void TheTriggerTheTraceAndTheSpectrumAreTheSignals()
        {
            void Near(string what, double off, double tol, string how) => Is(off <= tol, what, $"{how}: off {off:G4} of {tol:G4}");
            for (int seed = 1; seed <= 150 * Scale; seed++)
            {
                var r = new Random(seed); double L(double a, double b) => a * Math.Pow(b / a, r.NextDouble());
                double f = L(20, 2e4), amp = L(0.2, 4), dc = 2 * r.NextDouble() - 1, ph = 6.28 * r.NextDouble(), h = L(0.02, 0.3) * amp, k = 3 + r.Next(5);
                double S(double x) => dc + amp * Math.Sin(2 * Math.PI * f * x + ph) + h * Math.Sin(2 * Math.PI * k * f * x);
                double per = 1 / f, div = Steps125.Snap(per * (1 + 4 * r.NextDouble()) * 1.0), end = 30 * div + 0.02;
                if (div >= 0.1) continue;
                var buf = new SampleBuffer(400_000); for (double x = 0; x <= end; x += per / 300 * (0.5 + r.NextDouble())) buf.Add(x, S(x));
                var scope = new Oscilloscope { SecondsPerDiv = div, NoiseEnabled = false, TriggerLevel = dc + amp * (r.NextDouble() - 0.5), TriggerSlope = r.Next(2) == 0 ? TriggerSlope.Rising : TriggerSlope.Falling, MathFunction = ScopeMathFunction.Fft, Delay = div * (r.Next(3) - 1) };
                for (int i = 1; i < 4; i++) scope.Channels[i].Enabled = false;
                scope.Channels[0].Source = buf; scope.Channels[0].Scale = Steps125.AtLeast((amp + h) / 3.5); scope.Channels[0].Position = -dc / scope.Channels[0].Scale;
                var fr = scope.Acquire(end)!; string how = $"seed {seed} f {f:G4} amp {amp:G3} dc {dc:G3} div {div:G3} h{k}={h:G3}";
                Near("triggered", fr.Status == TriggerStatus.Triggered ? 0 : 1, 0.5, how);
                if (fr.Status != TriggerStatus.Triggered) continue;
                double tt = fr.TriggerTime, e = per * 1e-3;
                Near("trigger level", Math.Abs(S(tt) - scope.TriggerLevel), amp * 0.01, how);
                Near("trigger slope", (S(tt + e) > S(tt - e)) == (scope.TriggerSlope == TriggerSlope.Rising) ? 0 : 1, 0.5, how);
                Near("trigger place", Math.Abs(tt - (fr.StartTime + 5 * div - scope.Delay)), fr.SampleInterval, how);
                var v = fr.Traces[0].Values; double worst = 0; for (int i = 0; i < v.Length; i++) worst = Math.Max(worst, Math.Abs(v[i] - S(fr.TimeAt(i))));
                Near("trace", worst, scope.Channels[0].Scale * 0.08 + (amp + k * h) * 0.004, how);
                var m = fr.Traces[0].Measurements;
                Near("frequency", Math.Abs(m.Frequency / f - 1), 0.002, how + $" read {m.Frequency:G5}"); Near("mean", Math.Abs(m.Mean - dc), 0.02 * amp, how + $" read {m.Mean:G4}"); Near("rms", Math.Abs(m.Rms / Math.Sqrt(dc * dc + (amp * amp + h * h) / 2) - 1), 0.02, how + $" read {m.Rms:G4}");
                Near("fft frequency", Math.Abs(fr.Math!.PeakFrequency / f - 1), 0.002, how + $" read {fr.Math.PeakFrequency:G5}"); Near("fft level dB", Math.Abs(fr.Math.PeakLevel - 20 * Math.Log10(amp / Math.Sqrt(2))), 0.1, how + $" read {fr.Math.PeakLevel:0.00}");
            }

            NoneWrong();
        }

        /// <summary>[tepe-okuma] A line between two bins of a spectrum stood up to 15 % too low in a measure graph and in a shake's table.</summary>
        [Fact]
        public void ALineBetweenTwoBinsHasItsOwnHeight()
        {
            for (int seed = 1; seed <= 300 * Scale; seed++)
            {
                var r = new Random(seed);
                int n = 60 + r.Next(4000);
                double fs = Math.Pow(10, 4 * r.NextDouble()), f = fs * (8.0 / n + (0.45 - 8.0 / n) * r.NextDouble()), a = Math.Pow(10, 4 * r.NextDouble() - 2), ph = 6.28 * r.NextDouble();
                var t = Enumerable.Range(0, n).Select(i => i / fs).ToArray();
                var y = t.Select(x => 3 * a + a * Math.Sin(2 * Math.PI * f * x + ph)).ToArray();
                FormattableString How(double hz, double height) => $"seed {seed} {n} samples, {f * n / fs:0.00} periods: {hz / f:0.0000} of its frequency, {height / a:0.0000} of its height";
                var s = Spectral.AmplitudeSpectrum(y, fs);
                int k = Array.IndexOf(s.Amplitude, s.Amplitude.Max());
                var line = s.Line(k);
                Is(Math.Abs(line.Hz - f) < 0.03 * fs / n && Math.Abs(line.Amplitude / a - 1) < 0.01, "line", How(line.Hz, line.Amplitude));
                Is(Math.Abs(s.PeakFrequency() - f) < 0.03 * fs / n, "peak frequency", How(s.PeakFrequency(), a));
                var top = ChannelQuery.Peaks(t, y, 1)[0];
                Is(Math.Abs(top.Hz - f) < 0.03 * fs / n && Math.Abs(top.Amplitude / a - 1) < 0.01, "channel query", How(top.Hz, top.Amplitude));
            }

            NoneWrong();
        }
    }
}
