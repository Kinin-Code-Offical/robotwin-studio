using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [d7-8] A part-value sweep, as SPICE's .STEP over a DC operating point: one part's parameter (a resistor's value, a
    /// potentiometer's position, a supply's set point, any number it takes) stepped between two values, linearly or by
    /// decades, the circuit compiled and its operating point solved at each, and the chosen nets' voltages and the part's own
    /// current kept: a divider's output against its lower resistor, an LED's current against its series resistor, a
    /// potentiometer's wiper along its travel. The schematic is left as it was; parts are not damaged on the way.
    /// </summary>
    public sealed class ParameterSweep
    {
        private ParameterSweep(string part, string parameter, double[] values)
        {
            Part = part;
            Parameter = parameter;
            Values = values;
        }

        public string Part { get; }
        public string Parameter { get; }

        /// <summary>The parameter's value at each point.</summary>
        public double[] Values { get; }

        /// <summary>Each net's voltage at each point (V); NaN where the operating point did not converge.</summary>
        public Dictionary<string, double[]> Nets { get; } = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The swept part's current at each point (A, its first device's "I"); NaN where it reports none.</summary>
        public double[] PartCurrent { get; private set; } = Array.Empty<double>();

        public int Failed { get; private set; }

        /// <summary>A part's parameters that take a number (its current value reads as one, or it has a unit and none was given), by their keys.</summary>
        public static IEnumerable<ParameterDefinition> Sweepable(SchematicPart part, PartLibrary library)
        {
            var def = library.Find(part.PartId);
            if (def == null) yield break;
            var preset = part.PresetId != null ? library.FindPreset(part.PresetId) : null;
            var values = library.ResolveParameters(def, preset, part.Parameters);
            foreach (var p in def.Parameters)
                if ((p.Choices == null || p.Choices.Length == 0) && values.TryGetValue(p.Key, out var v) && (SiValue.TryParse(v, out _) || (v.Length == 0 && p.Unit.Length > 0)))
                    yield return p;
        }

        public static ParameterSweep Run(Schematic schematic, PartLibrary library, string refDes, string parameter, double from, double to, int points,
            bool decades = false, IEnumerable<string>? nets = null, double ambientC = 25)
        {
            if (points < 2 || points > 2001) throw new ArgumentOutOfRangeException(nameof(points), "2 … 2001 points");
            if (!double.IsFinite(from) || !double.IsFinite(to) || from == to) throw new ArgumentException("the sweep's ends must differ", nameof(to));
            if (decades && (from <= 0 || to <= 0)) throw new ArgumentException("a sweep by decades needs both ends above zero", nameof(from));
            var part = schematic.Parts.FirstOrDefault(p => string.Equals(p.RefDes, refDes, StringComparison.OrdinalIgnoreCase))
                       ?? throw new ArgumentException("no part '" + refDes + "' (" + string.Join(", ", schematic.Parts.Select(p => p.RefDes)) + ")", nameof(refDes));
            var spec = Sweepable(part, library).FirstOrDefault(p => string.Equals(p.Key, parameter, StringComparison.OrdinalIgnoreCase))
                       ?? throw new ArgumentException("'" + refDes + "' has no number '" + parameter + "' (" + string.Join(", ", Sweepable(part, library).Select(p => p.Key)) + ")", nameof(parameter));
            var values = Enumerable.Range(0, points).Select(i => decades
                ? from * Math.Pow(to / from, (double)i / (points - 1))
                : from + (to - from) * i / (points - 1)).ToArray();
            var sweep = new ParameterSweep(part.RefDes, spec.Key, values);
            bool had = part.Parameters.TryGetValue(spec.Key, out var kept);
            var current = new double[points];
            List<string>? names = null;
            try
            {
                for (int i = 0; i < points; i++)
                {
                    part.Parameters[spec.Key] = values[i].ToString("R", CultureInfo.InvariantCulture);
                    var compiled = CircuitCompiler.Compile(schematic, library, new CompileOptions { AmbientC = ambientC });
                    if (names == null)
                    {
                        names = (nets ?? compiled.NodeByNet.Keys).Where(n => compiled.NodeByNet.ContainsKey(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        foreach (var n in names) sweep.Nets[n] = new double[points];
                    }

                    var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { EnableDamage = false, AmbientTempC = ambientC });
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
                    foreach (var n in names) sweep.Nets[n][i] = ok && compiled.NodeByNet.TryGetValue(n, out int node) ? sim.NodeVoltage(node) : double.NaN;
                    var device = compiled.DevicesOf(part.RefDes).FirstOrDefault();
                    current[i] = ok && device != null && sim.TryGetSignal(device.Id, "I", out double amps) ? amps : double.NaN;
                }
            }
            finally
            {
                if (had) part.Parameters[spec.Key] = kept!;
                else part.Parameters.Remove(spec.Key);
            }

            sweep.PartCurrent = current;
            return sweep;
        }
    }
}
