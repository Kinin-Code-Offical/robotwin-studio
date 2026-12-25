using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Instruments;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [alet-api] The bench instruments of the running circuit: the oscilloscope with its measurements, its maths and spectrum and its
    /// serial decoder, and the multimeter, a loose one whose leads are put on nets or one that stands on the schematic.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void RegisterInstruments()
        {
            Add("scope.set", "{channels?: [{channel?: integer (1 … 4), net?: string, reference?: string|null, part?: string, scale?: number|null, position?: number|null, "
                + "coupling?: dc|ac|gnd, probe?: 1|10, bandwidth_limit?: bool, invert?: bool, label?: string|null, off?: bool}], seconds_per_div?: number|null, delay?: number, "
                + "trigger?: {channel?: integer, level?: number|null, slope?: rising|falling, mode?: auto|normal, holdoff?: number}|null, "
                + "math?: {function: add|subtract|multiply|integrate|differentiate|fft, a?: integer = 1, b?: integer = 2, zoom?: integer|null}|null, "
                + "decode?: {protocol: uart|i2c|spi, channel?: integer, baud?: number, parity?: none|even|odd = none, scl?: integer, sda?: integer, sck?: integer, data?: integer, cs?: integer, spi_mode?: integer}|null, "
                + "acquire?: run|stop|single, record?: integer, probe_load?: bool, noise?: bool, keep?: bool, mask?: number|null, off?: bool} → {settings, status} — "
                + "an oscilloscope on the running circuit: a probe on a net (or between two: reference) or round a part's lead (its current); "
                + "what is left out stays as it was (at first dc, 10x, a rising edge, auto, 10000 samples, with the probe's load and noise), a scale, time or trigger level never given (or null) fits the signal", p =>
            {
                Bench.SetScope(p ?? new JsonObject(), R);
                return ScopeState();
            });
            Add("scope.read", "{points?: integer, path?: string (.csv)} → {status, time, start, seconds_per_div, sample_interval, trigger{channel, level, slope, mode, time}, channels[{channel, label, unit, scale, position, clipped, "
                + "max, min, peak_to_peak, top, base, amplitude, mean, rms, period, frequency, duty, rise_time, fall_time, trace?, difference_rms?, outside_mask?}], math?, decoded?[{start, end, kind, text, value, error}], note?} — "
                + "the oscilloscope's screen now, its readings; points: the traces too, thinned to that many columns; path: every sample", ReadScope);
            Add("meter.set", "{red?: string, black?: string|null, jack?: v|ma|a, mode?: dcv|acv|dca|aca|ohm|cont|diode|cap|freq, range?: number|null, hold?: bool, new_fuse?: bool, part?: string, off?: bool} → the reading as meter.read gives it — "
                + "a multimeter's leads on two nets (black: ground), its function (at first dcv) and range (null: chosen by itself); part: one that stands on the schematic instead. "
                + "In the ma and a jacks it is a shunt between its leads: break the circuit there, as with a real one", p =>
            {
                if (J.Str(p, "part") is { } part)
                {
                    var given = (JsonObject)p!.DeepClone();
                    given.Remove("part");
                    RunnerInstruments.SetPlaced(PlacedMeter(part), given);
                    return MeterState(PlacedMeter(part));
                }

                Bench.SetMeter(p ?? new JsonObject(), R);
                return Bench.Meter is { } meter ? MeterState(meter) : new JsonObject { ["off"] = true };
            });
            Add("meter.read", "{part?: string} → {mode, jack, text, value, unit, overload, valid, range, auto_range, duty? (with freq), beep, hold, warning, fuse_ma, fuse_a, updates} — what the multimeter shows; its display changes three times a second", p =>
                MeterState(J.Str(p, "part") is { } part ? PlacedMeter(part)
                    : R.Instruments?.Meter ?? throw new ApiException(ApiException.InvalidParams, "No multimeter is on the circuit: meter.set {red, black} puts one on, or give 'part'", "no_instrument", "part")));
        }

        private RunnerInstruments Bench => R.Instruments ??= new RunnerInstruments();

        private Multimeter PlacedMeter(string part)
        {
            var devices = R.Compiled?.DevicesOf(R.PartRef(part)) ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded");
            if (devices.Count == 0) throw ApiException.Missing("part", part, R.Compiled!.DevicesByPart.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
            return devices.OfType<Multimeter>().FirstOrDefault() ?? throw ApiException.BadParam("part", "'" + part + "' is not a multimeter");
        }

        private JsonObject ScopeState()
        {
            var bench = Bench;
            if (bench.ScopeAsked == null) return new JsonObject { ["off"] = true };
            return new JsonObject { ["settings"] = bench.ScopeAsked.DeepClone(), ["status"] = Status(bench.Scope) };
        }

        private static string Status(Oscilloscope scope) =>
            scope.Running && scope.TriggerMode == TriggerMode.Single ? "waiting" : scope.Status.ToString().ToLowerInvariant();

        private JsonNode ReadScope(JsonObject? p)
        {
            var bench = R.Instruments;
            if (bench?.ScopeAsked == null)
                throw new ApiException(ApiException.InvalidParams, "No oscilloscope is on the circuit: scope.set {channels: [{net}]} puts one on", "no_instrument");
            int points = J.Int(p, "points", 0, 20_000) ?? 0;
            string? path = J.Str(p, "path");
            if (path != null) path = SafePath(path, ".csv");
            var scope = bench.Scope;
            var frame = bench.Read(R.Time);
            var o = new JsonObject
            {
                ["status"] = Status(scope), ["time"] = J.N(R.Time), ["start"] = frame == null ? null : J.N(frame.StartTime), ["seconds_per_div"] = J.N(frame?.SecondsPerDiv ?? scope.SecondsPerDiv),
                ["sample_interval"] = frame == null ? null : J.N(frame.SampleInterval),
                ["trigger"] = new JsonObject
                {
                    ["channel"] = scope.TriggerSource + 1, ["level"] = J.N(scope.TriggerLevel), ["slope"] = scope.TriggerSlope == TriggerSlope.Falling ? "falling" : "rising",
                    ["mode"] = scope.TriggerMode.ToString().ToLowerInvariant(), ["time"] = frame == null ? null : J.N(frame.TriggerTime)
                }
            };
            var channels = new JsonArray();
            double from = double.NegativeInfinity;
            foreach (var ch in scope.Channels)
            {
                if (ch.Source == null) continue;
                var trace = frame?.TraceOf(ch);
                var one = new JsonObject
                {
                    ["channel"] = ch.Index + 1, ["label"] = ch.Title, ["unit"] = ch.Unit, ["scale"] = J.N(trace?.Scale ?? ch.Scale), ["position"] = J.N(trace?.Position ?? ch.Position),
                    ["clipped"] = trace?.Clipped ?? false
                };
                Readings(one, trace?.Measurements ?? ScopeMeasurements.Empty);
                if (trace != null && points > 0) one["trace"] = Thinned(trace.Values, frame!.StartTime, frame.SampleInterval, points, "start", "step");
                if (trace != null && scope.Reference is { } kept)
                {
                    one["difference_rms"] = J.N(Oscilloscope.ReferenceDeviation(kept, frame!, trace));
                    if (scope.MaskDivisions > 0 && Oscilloscope.MaskViolations(kept, frame!, trace, scope.MaskDivisions) is var outside && outside >= 0) one["outside_mask"] = outside;
                }

                channels.Add(one);
                from = Math.Max(from, bench.RecordedFrom(ch.Index));
            }

            o["channels"] = channels;
            if (frame?.Math is { } math)
            {
                var m = new JsonObject { ["label"] = math.Name, ["unit"] = math.Unit, ["clipped"] = math.Clipped };
                if (math.FrequencySpan > 0)
                {
                    m["peak_hz"] = J.N(math.PeakFrequency);
                    m["peak_db"] = J.N(math.PeakLevel);
                    m["span_hz"] = J.N(math.FrequencySpan);
                    if (points > 0) m["trace"] = Thinned(math.Values, 0, math.FrequencySpan / Math.Max(1, math.Values.Length - 1), points, "start_hz", "step_hz");
                }
                else
                {
                    Readings(m, math.Measurements);
                    if (points > 0) m["trace"] = Thinned(math.Values, frame!.StartTime, frame.SampleInterval, points, "start", "step");
                }

                o["math"] = m;
            }

            if (frame != null && scope.DecodeProtocol.Length > 0)
                o["decoded"] = new JsonArray(scope.Decode(frame).Select(f => (JsonNode)new JsonObject
                {
                    ["start"] = J.N(f.Start), ["end"] = J.N(f.End), ["kind"] = f.Kind, ["text"] = CatalogueEnglish.Say(f.Text), ["value"] = f.Value >= 0 ? f.Value : null, ["error"] = f.Error
                }).ToArray());
            if (frame == null)
                o["note"] = scope.Channels.All(c => c.Source == null) ? "no probe is on: scope.set {channels: [{net}]}"
                    : scope.TriggerMode == TriggerMode.Auto ? "nothing is recorded yet: step the simulation"
                    : "no trigger yet: its edge has not come, or the half of the screen after it is not over";
            else if (from > frame.StartTime + frame.SampleInterval)
                o["note"] = "the signal is recorded from " + from.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + " s on: the screen is empty before it";
            if (path != null)
            {
                if (frame == null) throw ApiException.BadParam("path", "nothing is on the screen to write yet: " + (string?)o["note"]);
                File.WriteAllText(path, ScopeExport.ToCsv(frame));
                o["path"] = path;
            }

            return o;
        }

        private static void Readings(JsonObject o, ScopeMeasurements m)
        {
            o["max"] = J.N(m.Max);
            o["min"] = J.N(m.Min);
            o["peak_to_peak"] = J.N(m.PeakToPeak);
            o["top"] = J.N(m.Top);
            o["base"] = J.N(m.Base);
            o["amplitude"] = J.N(m.Amplitude);
            o["mean"] = J.N(m.Mean);
            o["rms"] = J.N(m.Rms);
            o["period"] = J.N(m.Period);
            o["frequency"] = J.N(m.Frequency);
            o["duty"] = J.N(m.Duty);
            o["rise_time"] = J.N(m.RiseTime);
            o["fall_time"] = J.N(m.FallTime);
        }

        /// <summary>A trace in at most so many columns: its samples when they fit, else each column's least and most, so no pulse is lost.</summary>
        private static JsonObject Thinned(double[] v, double start, double step, int columns, string startName, string stepName)
        {
            if (v.Length <= columns) return new JsonObject { [startName] = J.N(start), [stepName] = J.N(step), ["values"] = J.Arr(v) };
            var low = new double[columns];
            var high = new double[columns];
            for (int c = 0; c < columns; c++)
            {
                int i0 = (int)((long)c * v.Length / columns), i1 = (int)((long)(c + 1) * v.Length / columns);
                (low[c], high[c]) = (double.NaN, double.NaN);
                for (int i = i0; i < i1; i++)
                {
                    if (double.IsNaN(v[i])) continue;
                    if (!(v[i] >= low[c])) low[c] = v[i];
                    if (!(v[i] <= high[c])) high[c] = v[i];
                }
            }

            return new JsonObject { [startName] = J.N(start), [stepName] = J.N(step * v.Length / columns), ["low"] = J.Arr(low), ["high"] = J.Arr(high) };
        }

        private static JsonObject MeterState(Multimeter meter)
        {
            var r = meter.Reading;
            var o = new JsonObject
            {
                ["mode"] = MultimeterSpec.ModeKey(meter.Mode), ["jack"] = meter.AmpNode >= 0 && meter.MilliAmpNode < 0 && meter.VoltOhmNode < 0 ? "a" : meter.MilliAmpNode >= 0 && meter.VoltOhmNode < 0 ? "ma" : "v",
                ["text"] = r.Text, ["value"] = J.N(r.Value), ["unit"] = BaseUnit(meter.Mode), ["overload"] = r.Overload, ["valid"] = r.Valid, ["range"] = meter.Range.Label, ["auto_range"] = meter.AutoRange,
                ["beep"] = r.Beep, ["hold"] = meter.Hold, ["warning"] = r.Warning == null ? null : CatalogueEnglish.Say(r.Warning),
                ["fuse_ma"] = meter.MilliAmpFuseBlown ? "blown" : "whole", ["fuse_a"] = meter.AmpFuseBlown ? "blown" : "whole", ["updates"] = r.Sequence
            };
            if (meter.Mode == MultimeterMode.Frequency) o["duty"] = J.N(r.Secondary / 100);
            if (!r.Valid && r.Warning == null) o["note"] = "it is still settling: step the simulation about a second";
            return o;
        }

        private static string BaseUnit(MultimeterMode mode) => mode switch
        {
            MultimeterMode.DcCurrent or MultimeterMode.AcCurrent => "A",
            MultimeterMode.Resistance or MultimeterMode.Continuity => "ohm",
            MultimeterMode.Capacitance => "F",
            MultimeterMode.Frequency => "Hz",
            _ => "V"
        };

        /// <summary>The instruments of the run before put on the one an edit built anew; what no longer has its net is told.</summary>
        private void CarryInstruments(RunnerInstruments? from)
        {
            if (from == null || (from.ScopeAsked == null && from.MeterAsked == null)) return;
            var left = new List<string>();
            Bench.PutOn(R, from.ScopeAsked, from.MeterAsked, left);
            if (left.Count > 0) Warn("instruments: " + string.Join(", ", left) + " taken off, the net or the part is no longer there");
            // said again, so a snapshot's restore puts them on too
            if (Bench.ScopeAsked is { } scope) _journal.Add(("scope.set", (JsonObject)scope.DeepClone()));
            if (Bench.MeterAsked is { } meter) _journal.Add(("meter.set", (JsonObject)meter.DeepClone()));
        }
    }
}
