using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [d7-8] A DC sweep, as SPICE's .DC: one voltage source stepped from one value to another, the circuit's operating
    /// point solved at each, and every chosen net's voltage and the source's current kept: a diode's I–V curve, a
    /// transistor's transfer curve, a regulator's dropout, a divider's line. Parts are not damaged on the way (a sweep
    /// goes where the circuit would burn, to show where it starts to).
    /// </summary>
    public sealed class DcSweep
    {
        private DcSweep(string source, double[] values)
        {
            Source = source;
            Values = values;
        }

        public string Source { get; }

        /// <summary>The source's value at each point (V).</summary>
        public double[] Values { get; }

        /// <summary>Each net's voltage at each point (V); NaN where the operating point did not converge.</summary>
        public Dictionary<string, double[]> Nets { get; } = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The current out of the source's + terminal at each point (A).</summary>
        public double[] SourceCurrent { get; private set; } = Array.Empty<double>();

        /// <summary>How many points did not converge.</summary>
        public int Failed { get; private set; }

        /// <summary>The voltage sources a sweep can step: the ones whose value is set, not a battery's chemistry or a meter's shunt.</summary>
        public static IEnumerable<VoltageSource> Sweepable(CompiledCircuit compiled) =>
            compiled.Circuit.Devices.OfType<VoltageSource>().Where(d => d is not Battery && d is not Ammeter);

        public static DcSweep Run(CompiledCircuit compiled, string sourceId, double from, double to, int points,
            IEnumerable<string>? nets = null, double ambientC = 25)
        {
            if (points < 2 || points > 10001) throw new ArgumentOutOfRangeException(nameof(points), "2 … 10001 points");
            if (!double.IsFinite(from) || !double.IsFinite(to) || from == to) throw new ArgumentException("the sweep's ends must differ", nameof(to));
            var source = Sweepable(compiled).FirstOrDefault(d => string.Equals(d.Id, sourceId, StringComparison.OrdinalIgnoreCase))
                         ?? throw new ArgumentException("no voltage source '" + sourceId + "' to sweep (" + string.Join(", ", Sweepable(compiled).Select(d => d.Id)) + ")", nameof(sourceId));
            var names = (nets ?? compiled.NodeByNet.Keys).Where(n => compiled.NodeByNet.ContainsKey(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var values = Enumerable.Range(0, points).Select(i => from + (to - from) * i / (points - 1)).ToArray();
            var sweep = new DcSweep(source.Id, values);
            foreach (var n in names) sweep.Nets[n] = new double[points];
            var current = new double[points];
            var kept = source.Waveform;
            try
            {
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { EnableDamage = false, AmbientTempC = ambientC });
                for (int i = 0; i < points; i++)
                {
                    source.Waveform = new DcWaveform(values[i]);
                    bool ok;
                    try
                    {
                        sim.Initialize(InitialState.OperatingPoint);
                        ok = true;
                    }
                    catch (AnalogSimulationException)
                    {
                        ok = false;
                    }

                    if (!ok) sweep.Failed++;
                    foreach (var n in names) sweep.Nets[n][i] = ok ? sim.NodeVoltage(compiled.NodeByNet[n]) : double.NaN;
                    current[i] = ok && sim.TryGetSignal(source.Id, "I", out double amps) ? amps : double.NaN;
                }
            }
            finally
            {
                source.Waveform = kept;
            }

            sweep.SourceCurrent = current;
            return sweep;
        }
    }
}
