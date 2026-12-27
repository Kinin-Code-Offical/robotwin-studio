using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Recording;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[sonuc-sorgu] One thing worth knowing about a run: what, when (and till when), on what, how bad, by how much.</summary>
    public sealed class Finding
    {
        public string Code { get; set; } = string.Empty;
        public double Time { get; set; }
        public double Until { get; set; } = double.NaN;
        public List<string> Objects { get; } = new List<string>();
        public string Severity { get; set; } = "info";
        public double Value { get; set; } = double.NaN;
        public string Unit { get; set; } = string.Empty;
        public double Limit { get; set; } = double.NaN;
        public int Count { get; set; } = 1;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// [sonuc-sorgu] A run's important happenings found by themselves, each against the part's own limit: overcurrent and
    /// overheating as the parts' datasheet limits report them, a motor stalled (drawing current with its shaft still), a
    /// solved part past its yield stress, a growing oscillation, a cable broken, a solver that did not converge.
    /// </summary>
    public static class Findings
    {
        public const string Critical = "critical", Warning = "warning", Info = "info";

        public static readonly string[] Kinds = { "overcurrent", "stall", "overheat", "yield", "break", "oscillation", "cable_break", "nonconvergence" };

        /// <summary>The event codes each kind is read from (the parts report them against their own limits).</summary>
        private static readonly Dictionary<string, string> ByEvent = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EventCodes.PinOvercurrent] = "overcurrent", [EventCodes.PinDriverBurnt] = "overcurrent", [EventCodes.DriverOvercurrent] = "overcurrent", [EventCodes.DriverShortShutdown] = "overcurrent", [EventCodes.DriverCurrentShutdown] = "overcurrent",
            [EventCodes.DiodeOvercurrent] = "overcurrent", [EventCodes.TransistorOvercurrent] = "overcurrent", [EventCodes.BmsOverCurrent] = "overcurrent",
            [EventCodes.FuseBlown] = "overcurrent", [EventCodes.UsbPortOff] = "overcurrent", [EventCodes.OutputOff] = "overcurrent", [EventCodes.MeterFuseBlown] = "overcurrent",
            [EventCodes.DriverOverheated] = "overheat", [EventCodes.DriverThermalShutdown] = "overheat", [EventCodes.DiodeOverheated] = "overheat", [EventCodes.TransistorOverheated] = "overheat",
            [EventCodes.MosfetOverheated] = "overheat", [EventCodes.BatteryOverheated] = "overheat", [EventCodes.BatteryRunaway] = "overheat",
            [EventCodes.RegulatorThermalShutdown] = "overheat", [EventCodes.ConverterThermalShutdown] = "overheat", [EventCodes.ConverterBurnt] = "overheat", [EventCodes.ShortedPartOpened] = "overheat", [EventCodes.GroundCopperMelted] = "overheat", [EventCodes.MotorWindingBurnt] = "overheat",
            [EventCodes.StepperWindingBurnt] = "overheat", [EventCodes.ResistorBurnt] = "overheat", [EventCodes.InductorBurnt] = "overheat", [EventCodes.RelayCoilBurnt] = "overheat", [EventCodes.MaterialSoftening] = "overheat",
            [EventCodes.MaterialMelting] = "overheat", [EventCodes.JointMelted] = "overheat", [EventCodes.InsulationSmoking] = "overheat",
            [EventCodes.InsulationBurnt] = "overheat",
            [EventCodes.FlexYielded] = "yield", [EventCodes.FlexSnapped] = "yield", [EventCodes.TubeBuckled] = "yield", [EventCodes.ServoStripped] = "yield",
            [EventCodes.BodyBroken] = "break", [EventCodes.JointBroken] = "break", [EventCodes.BondParted] = "break", [EventCodes.ArmBroken] = "break", [EventCodes.PropellerBroken] = "break",
            [EventCodes.CableBroken] = "cable_break", [EventCodes.WireMelted] = "cable_break", [EventCodes.CableUnplugged] = "cable_break",
            [EventCodes.SolverNotConverged] = "nonconvergence", [EventCodes.SolverStopped] = "nonconvergence",
        };

        /// <summary>A stall lasts at least this long (s).</summary>
        public const double StallTime = 0.2;

        public static List<Finding> Of(AnalysisResult r)
        {
            var list = new List<Finding>();
            FromEvents(r, list);
            Yield(r, list);
            Split(r, list);
            Stalls(r.Channels, list);
            Oscillations(r.Channels, list, ChannelEnglish.Of(r));
            foreach (var a in r.AeroFrames.Where(a => !a.Converged).Take(1))
                list.Add(new Finding { Code = "nonconvergence", Time = a.Time, Severity = Info, Objects = { a.ObjectId }, Message = "the air flow round " + a.Name + " did not settle (its force still changing)" });
            return list.OrderBy(f => f.Time).ThenBy(f => Rank(f.Severity)).ToList();
        }

        public static int Rank(string severity) => severity == Critical ? 0 : severity == Warning ? 1 : 2;

        private static void FromEvents(AnalysisResult r, List<Finding> list)
        {
            foreach (var g in r.Events.Where(e => ByEvent.ContainsKey(e.Code)).GroupBy(e => (e.Code, e.Source)))
            {
                var first = g.First();
                var last = g.Last();
                string kind = ByEvent[first.Code];
                var f = new Finding
                {
                    Code = kind, Time = first.Time, Until = g.Count() > 1 ? last.Time : double.NaN, Count = g.Count(),
                    Severity = g.Any(e => e.Kind == "failure") ? Critical : g.Any(e => e.Kind == "warning") ? Warning : Info,
                    Value = g.Select(e => e.Value).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max(),
                    Message = first.English.Length > 0 ? first.English : first.Message,
                };
                if (first.Source.Length > 0) f.Objects.Add(first.Source);
                if (first.Data != null && first.Data.TryGetValue("limit", out double limit)) f.Limit = limit;
                list.Add(f);
            }
        }

        /// <summary>A solved part whose von Mises stress passed its yield: from the first frame above it to the last.</summary>
        private static void Yield(AnalysisResult r, List<Finding> list)
        {
            foreach (var s in r.Stress)
            {
                if (!(s.Yield > 0) || s.Brittle) continue;   // (one that breaks without flowing: Split)
                var over = s.Frames.Where(f => f.MaxVonMises > s.Yield).ToList();
                if (over.Count == 0) continue;
                var peak = over.OrderByDescending(f => f.MaxVonMises).First();
                list.Add(new Finding
                {
                    Code = "yield", Time = over[0].Time, Until = over.Count > 1 ? over[^1].Time : double.NaN, Count = over.Count, Severity = Critical,
                    Objects = { s.ObjectId }, Value = peak.MaxVonMises, Unit = "Pa", Limit = s.Yield,
                    Message = s.Name + " passed its yield stress (" + s.Material + "): " + (peak.MaxVonMises / 1e6).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MPa",
                });
            }
        }

        /// <summary>[katman-dayanimi] A solved part asked for more than its layers or its grain bear before its yield (one that did break there is told by its break).</summary>
        private static void Split(AnalysisResult r, List<Finding> list)
        {
            foreach (var s in r.Stress)
            {
                var over = s.Frames.Where(f => f.SplitsFirst && f.Split >= 1).ToList();
                if (over.Count == 0 || r.Breaks?.BrokeAt(s.ObjectId) != null) continue;
                double most = over.Max(f => f.Split);
                list.Add(new Finding
                {
                    Code = "break", Time = over[0].Time, Until = over.Count > 1 ? over[^1].Time : double.NaN, Count = over.Count, Severity = Critical,
                    Objects = { s.ObjectId }, Value = most, Limit = 1,
                    Message = s.Name + (s.Brittle ? " breaks (" : s.Layered ? " comes apart between its layers (" : " splits along its grain (") + s.Material + "): " + most.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " times what " + (s.Brittle ? "it bears" : "they bear"),
                });
            }
        }

        /// <summary>
        /// A motor drawing current with its shaft still, for at least <see cref="StallTime"/>: its current above a tenth of
        /// its peak (and 50 mA) while its speed is under 2 % of its peak (and 1 rpm).
        /// </summary>
        public static void Stalls(ChannelStore store, List<Finding> list)
        {
            foreach (var current in store.Channels.Where(c => c.Name.StartsWith("dev/", StringComparison.Ordinal) && c.Name.EndsWith(":I", StringComparison.Ordinal)))
            {
                string device = current.Name.Substring(0, current.Name.Length - 2);
                var rpm = store.Find(device + ":RPM");
                if (rpm == null) continue;
                int n = Math.Min(store.Count, Math.Min(current.Count, rpm.Count));
                double iPeak = 0, wPeak = 0;
                for (int i = 0; i < n; i++)
                {
                    if (double.IsFinite(current[i])) iPeak = Math.Max(iPeak, Math.Abs(current[i]));
                    if (double.IsFinite(rpm[i])) wPeak = Math.Max(wPeak, Math.Abs(rpm[i]));
                }

                double iMin = Math.Max(0.05, 0.1 * iPeak), wMax = Math.Max(1, 0.02 * wPeak);
                double start = double.NaN, peakI = 0;
                for (int i = 0; i <= n; i++)
                {
                    bool stalled = i < n && Math.Abs(current[i]) > iMin && Math.Abs(rpm[i]) < wMax;
                    if (stalled)
                    {
                        if (double.IsNaN(start)) start = store.Time(i);
                        peakI = Math.Max(peakI, Math.Abs(current[i]));
                        continue;
                    }

                    if (!double.IsNaN(start))
                    {
                        double end = store.Time(Math.Max(0, i - 1));
                        if (end - start >= StallTime - 1e-9)
                        {
                            string id = device.Substring(4);
                            list.Add(new Finding
                            {
                                Code = "stall", Time = start, Until = end, Severity = Warning, Objects = { id.Split('/')[0] }, Value = peakI, Unit = "A",
                                Message = id + " stalled for " + (end - start).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " s, drawing up to " + peakI.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " A",
                            });
                        }

                        start = double.NaN;
                        peakI = 0;
                    }
                }
            }
        }

        /// <summary>
        /// A swing that grows: a joint's angle or position, or a body's position, whose strongest frequency (three cycles at
        /// least in each half of the run) is half as large again in the second half as in the first, and larger than 0.01 rad
        /// or 1 mm. The halves are detrended first, so a fall or a steady turn is not taken for a swing.
        /// </summary>
        public static void Oscillations(ChannelStore store, List<Finding> list) => Oscillations(store, list, new ChannelEnglish(Array.Empty<string>()));

        private static void Oscillations(ChannelStore store, List<Finding> list, ChannelEnglish english)
        {
            if (store.Count < 64) return;
            var t = store.TimeArray();
            foreach (var c in store.Channels)
            {
                bool joint = c.Name.StartsWith("joint/", StringComparison.Ordinal) && c.Name.EndsWith("/angle", StringComparison.Ordinal);
                bool body = c.Name.StartsWith("body/", StringComparison.Ordinal) && (c.Name.EndsWith("/px", StringComparison.Ordinal) || c.Name.EndsWith("/py", StringComparison.Ordinal) || c.Name.EndsWith("/pz", StringComparison.Ordinal));
                if (!joint && !body) continue;
                var (tt, yy) = ChannelQuery.Window(t, c.ToArray(), double.NegativeInfinity, double.PositiveInfinity);
                if (yy.Length < 64) continue;
                int half = yy.Length / 2;
                double span = (tt[half - 1] - tt[0]);
                if (!(span > 0)) continue;
                double minHz = 3 / span, threshold = c.Unit == "rad" ? 0.01 : 0.001;
                var (e, rate) = ChannelQuery.Even(tt, yy);
                var a = Spectral.AmplitudeSpectrum(Detrend(e, 0, half), rate);
                var b = Spectral.AmplitudeSpectrum(Detrend(e, e.Length - half, half), rate);
                int k = -1;
                for (int i = 1; i < b.Amplitude.Length; i++)
                    if (b.Frequency[i] >= minHz && (k < 0 || b.Amplitude[i] > b.Amplitude[k])) k = i;
                if (k < 0 || !(b.Amplitude[k] > threshold) || !(b.Amplitude[k] > 1.5 * a.Amplitude[k])) continue;
                string id = c.Name.Split('/')[1];
                list.Add(new Finding
                {
                    Code = "oscillation", Time = tt[e.Length - half], Until = tt[^1], Severity = Warning, Objects = { id }, Value = b.Line(k).Hz, Unit = "Hz",
                    Message = english.Label(c.Label) + " swings at " + b.Line(k).Hz.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " Hz with a growing amplitude ("
                              + a.Amplitude[k].ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " → " + b.Amplitude[k].ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " " + c.Unit + ")",
                });
            }
        }

        /// <summary>A stretch of samples with its straight line taken away.</summary>
        private static double[] Detrend(double[] y, int start, int count)
        {
            var r = new double[count];
            double mx = (count - 1) / 2.0, my = 0, sxy = 0, sxx = 0;
            for (int i = 0; i < count; i++) my += y[start + i];
            my /= count;
            for (int i = 0; i < count; i++)
            {
                sxy += (i - mx) * (y[start + i] - my);
                sxx += (i - mx) * (i - mx);
            }

            double slope = sxx > 0 ? sxy / sxx : 0;
            for (int i = 0; i < count; i++) r[i] = y[start + i] - my - slope * (i - mx);
            return r;
        }
    }
}
