using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[r-cesit] The kinds of result a render can give beyond its replay, each read from what the run recorded.</summary>
    public enum RenderReportKind
    {
        /// <summary>Where every moving body went: its path in 3D, its length, top speed and acceleration.</summary>
        Motion,

        /// <summary>Every joint's travel, speed, reaction, drive torque and power.</summary>
        Joints,

        /// <summary>Kinetic, potential and mechanical energy; the batteries' energy out, the motors' work, the heat.</summary>
        Energy,

        /// <summary>What each part of the circuit draws, and how long the batteries last at that.</summary>
        Power,

        /// <summary>The frequencies the bodies shake at, beside the parts' natural frequencies.</summary>
        Spectrum,

        /// <summary>Contacts and impacts: how many, how hard, on which body and when.</summary>
        Contacts,

        /// <summary>How many times the recorded run can repeat before a solved part's worst point fails (S-N, rainflow, Miner).</summary>
        Fatigue
    }

    public sealed class MotionRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public double PathM { get; set; }
        public double MaxSpeed { get; set; }
        public double MaxAcceleration { get; set; }
        public double RiseM { get; set; }
        public double DisplacementM { get; set; }
    }

    public sealed class JointRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>[eklem-birim] A slider: its travel in mm, its speed in m/s, its drive a force (N); else a turn in °, rad/s and N·m.</summary>
        public bool Linear { get; set; }

        public double MinAngleDeg { get; set; }
        public double MaxAngleDeg { get; set; }
        public double MinMm { get; set; } = double.NaN;
        public double MaxMm { get; set; } = double.NaN;
        public string SpeedUnit => Linear ? "m/s" : "rad/s";
        public string DriveUnit => Linear ? "N" : "N·m";
        public double MaxSpeed { get; set; }
        public double PeakForce { get; set; }
        public double PeakTorque { get; set; }
        public double PeakDrive { get; set; }
        public double PeakPower { get; set; }
        public double WorkJ { get; set; }
    }

    public sealed class PowerRow
    {
        public string Device { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public double MeanW { get; set; }
        public double PeakW { get; set; }
        public double EnergyJ { get; set; }
        public bool Battery { get; set; }
        public double SocStart { get; set; } = double.NaN;
        public double SocEnd { get; set; } = double.NaN;

        /// <summary>A battery's time to empty at the run's average drain (s); ∞ when it did not drain.</summary>
        public double RuntimeS { get; set; } = double.PositiveInfinity;

        /// <summary>[r-cesit-2] A battery's temperature at the start, the end and its highest (°C; NaN when not recorded).</summary>
        public double TempStart { get; set; } = double.NaN;

        public double TempEnd { get; set; } = double.NaN;

        public double TempPeak { get; set; } = double.NaN;
    }

    public sealed class EnergySummary
    {
        public double KineticEnd { get; set; }
        public double PotentialChange { get; set; }
        public double MechanicalChange { get; set; }
        public double BatteryOutJ { get; set; }

        /// <summary>
        /// [r-cesit-2] The circuit's efficiency: the drives' work over the energy the batteries gave (0 … 1; NaN when they
        /// gave none). The rest went to heat in the parts, the wires and the batteries themselves.
        /// </summary>
        public double Efficiency => BatteryOutJ > 1e-9 ? Math.Min(1, JointWorkJ / BatteryOutJ) : double.NaN;
        public double JointWorkJ { get; set; }
        public double DeviceHeatJ { get; set; }

        /// <summary>The batteries' energy out over time (J), cumulative, on the recording's time axis.</summary>
        public double[] BatteryOut { get; set; } = Array.Empty<double>();

        /// <summary>The joints' drive work over time (J), cumulative.</summary>
        public double[] JointWork { get; set; } = Array.Empty<double>();
    }

    public sealed class SpectrumPeak
    {
        public string Body { get; set; } = string.Empty;
        public string Channel { get; set; } = string.Empty;
        public double FrequencyHz { get; set; }
        public double Amplitude { get; set; }

        /// <summary>A solved part's natural frequency within 10 % of the peak (resonance), or NaN.</summary>
        public double NearModeHz { get; set; } = double.NaN;
        public string NearModePart { get; set; } = string.Empty;
    }

    public sealed class ContactRow
    {
        /// <summary>The object's id (its body's, or the owner of its pieces).</summary>
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
        public double PeakForce { get; set; }
        public double PeakTime { get; set; }
        public double ImpulseNs { get; set; }
    }

    public sealed class FatigueRow
    {
        public string Part { get; set; } = string.Empty;
        public string Material { get; set; } = string.Empty;
        public double Damage { get; set; }
        public double Repetitions { get; set; }
        public double LifeSeconds { get; set; }
        public double PeakAmplitudePa { get; set; }
        public double Cycles { get; set; }
    }

    /// <summary>
    /// [r-cesit] The render's reports, worked out from a finished recording: nothing is solved again, so they come for any
    /// render (an old saved one too) in a moment. The app shows each in its own tab; the API gives the same numbers.
    /// </summary>
    public static class RenderReports
    {
        /// <summary>What a channel's label names before its " · ": the body, the joint, the device.</summary>
        public static string Subject(Channel c)
        {
            int dot = c.Label.IndexOf(" · ", StringComparison.Ordinal);
            return dot > 0 ? c.Label.Substring(0, dot) : c.Label;
        }

        private static IEnumerable<string> Ids(ChannelStore s, string prefix, string suffix) =>
            s.Channels.Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal) && c.Name.EndsWith(suffix, StringComparison.Ordinal))
                .Select(c => c.Name.Substring(prefix.Length, c.Name.Length - prefix.Length - suffix.Length)).Distinct();

        private static double At(Channel? c, int i) => c != null && i < c.Count ? c[i] : double.NaN;

        private static double MaxAbs(Channel? c)
        {
            double m = 0;
            if (c == null) return 0;
            for (int i = 0; i < c.Count; i++)
                if (double.IsFinite(c[i])) m = Math.Max(m, Math.Abs(c[i]));
            return m;
        }

        /// <summary>∫ f dt over the recording (trapezoids), and its running total.</summary>
        private static double Integral(ChannelStore s, Func<int, double> f, out double[] running)
        {
            running = new double[s.Count];
            double total = 0;
            for (int i = 1; i < s.Count; i++)
            {
                double a = f(i - 1), b = f(i);
                if (double.IsFinite(a) && double.IsFinite(b)) total += 0.5 * (a + b) * (s.Time(i) - s.Time(i - 1));
                running[i] = total;
            }

            return total;
        }

        // ------------------------------------------------------------------ flexible bodies

        /// <summary>
        /// [flex] Whether a recorded body or joint is a piece of a flexible body or a joint between its pieces ("O1:esnek3",
        /// "O1:esnek-u1-2"): the reports show the body as one object, its bending in its own section.
        /// </summary>
        public static bool IsFlexPiece(string id) => id.IndexOf(":esnek", StringComparison.Ordinal) > 0;

        private static string OwnerOf(string id)
        {
            int k = id.IndexOf(":esnek", StringComparison.Ordinal);
            return k > 0 ? id.Substring(0, k) : id;
        }

        /// <summary>The recorded bodies that make up <paramref name="id"/>: itself, and a flexible body's pieces.</summary>
        private static Dictionary<string, List<string>> Owners(ChannelStore s)
        {
            var owners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var id in Ids(s, "body/", "/px"))
            {
                string owner = OwnerOf(id);
                if (!owners.TryGetValue(owner, out var list)) owners[owner] = list = new List<string>();
                list.Add(id);
            }

            return owners;
        }

        /// <summary>
        /// A body's recorded quantity sample by sample (px, py, pz, vx … , "v" and "a" their size): a flexible body's taken
        /// over its pieces, the mean of their positions and velocities (its middle), the sum of their contact forces ("fc").
        /// </summary>
        public static double[]? Series(AnalysisResult r, string id, string key) => Series(r.Channels, Owners(r.Channels), id, key);

        private static double[]? Series(ChannelStore s, Dictionary<string, List<string>> owners, string id, string key)
        {
            if (!owners.TryGetValue(id, out var pieces) || pieces.Count <= 1) return s.Find("body/" + id + "/" + key)?.ToArray();
            if (key == "v" || key == "a")
            {
                string axis = key == "v" ? "v" : "a";
                double[]? x = Series(s, owners, id, axis + "x"), y = Series(s, owners, id, axis + "y"), z = Series(s, owners, id, axis + "z");
                if (x == null || y == null || z == null) return null;
                int m = Math.Min(x.Length, Math.Min(y.Length, z.Length));
                var size = new double[m];
                for (int i = 0; i < m; i++) size[i] = Math.Sqrt(x[i] * x[i] + y[i] * y[i] + z[i] * z[i]);
                return size;
            }

            var channels = pieces.Select(p => s.Find("body/" + p + "/" + key)).Where(c => c != null && c.Count > 0).Select(c => c!).ToList();
            if (channels.Count == 0) return null;
            bool sum = key == "fc";
            int n = channels.Min(c => c.Count);
            var series = new double[n];
            for (int i = 0; i < n; i++)
            {
                double total = 0;
                int k = 0;
                foreach (var c in channels)
                    if (double.IsFinite(c[i]))
                    {
                        total += c[i];
                        k++;
                    }

                series[i] = k == 0 ? double.NaN : sum ? total : total / k;
            }

            return series;
        }

        private static double MaxAbs(double[]? a)
        {
            double m = 0;
            if (a == null) return 0;
            foreach (double v in a)
                if (double.IsFinite(v)) m = Math.Max(m, Math.Abs(v));
            return m;
        }

        // ------------------------------------------------------------------ motion

        /// <summary>
        /// Every body that moved more than a tenth of a millimetre: its path's length, top speed and acceleration, how far it
        /// rose and ended up; a flexible body as one, by its middle.
        /// </summary>
        public static List<MotionRow> Motion(AnalysisResult r, double minPath = 1e-4)
        {
            var s = r.Channels;
            var rows = new List<MotionRow>();
            var owners = Owners(s);
            foreach (var id in owners.Keys)
            {
                double[]? px = Series(s, owners, id, "px"), py = Series(s, owners, id, "py"), pz = Series(s, owners, id, "pz");
                var label = s.Find("body/" + id + "/px") ?? s.Find("body/" + owners[id][0] + "/px");
                if (px == null || py == null || pz == null || px.Length == 0 || label == null) continue;
                int count = Math.Min(px.Length, Math.Min(py.Length, pz.Length));
                double path = 0, zMin = double.MaxValue, zMax = double.MinValue;
                var parted = PartedAt(r, id);
                var leap = Vec3.Zero;
                for (int i = 0; i < count; i++)
                {
                    if (i > 0)
                    {
                        double dx = px[i] - px[i - 1], dy = py[i] - py[i - 1], dz = pz[i] - pz[i - 1];
                        if (parted.Contains(i))
                        {
                            leap += new Vec3(dx, dy, dz);
                            continue;
                        }

                        double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (double.IsFinite(d)) path += d;
                    }

                    if (double.IsFinite(pz[i]))
                    {
                        zMin = Math.Min(zMin, pz[i]);
                        zMax = Math.Max(zMax, pz[i]);
                    }
                }

                if (path < minPath) continue;
                int last = count - 1;
                double ex = px[last] - px[0] - leap.X, ey = py[last] - py[0] - leap.Y, ez = pz[last] - pz[0] - leap.Z;
                rows.Add(new MotionRow
                {
                    Id = id,
                    Name = Subject(label),
                    PathM = path,
                    MaxSpeed = MaxAbs(Series(s, owners, id, "v")),
                    MaxAcceleration = MaxAbs(Series(s, owners, id, "a")),
                    RiseM = zMax >= zMin ? zMax - zMin : 0,
                    DisplacementM = Math.Sqrt(ex * ex + ey * ey + ez * ez),
                });
            }

            return rows.OrderByDescending(x => x.PathM).ToList();
        }

        /// <summary>
        /// [video-olay] The samples a part was first seen in other pieces at: its middle is another piece's from there, which is no way it went.
        /// </summary>
        public static HashSet<int> PartedAt(AnalysisResult r, string bodyId)
        {
            var at = new HashSet<int>();
            foreach (var stage in r.Breaks?.Stages ?? new List<BreakTrack.Stage>())
                if (stage.Times.Count > 0 && string.Equals(stage.ObjectId, bodyId, StringComparison.OrdinalIgnoreCase)) at.Add(AnalysisRun.SampleAt(r.Channels, stage.Times[0] - r.Channels.Time(0) + 1e-7));
            return at;
        }

        /// <summary>A body's recorded positions (one per sample; a flexible body's middle), for its trail in the replay.</summary>
        public static Vec3[] Trail(AnalysisResult r, string bodyId)
        {
            var owners = Owners(r.Channels);
            double[]? px = Series(r.Channels, owners, bodyId, "px"), py = Series(r.Channels, owners, bodyId, "py"), pz = Series(r.Channels, owners, bodyId, "pz");
            if (px == null || py == null || pz == null) return Array.Empty<Vec3>();
            var p = new Vec3[Math.Min(px.Length, Math.Min(py.Length, pz.Length))];
            for (int i = 0; i < p.Length; i++) p[i] = new Vec3(px[i], py[i], pz[i]);
            return p;
        }

        /// <summary>[kayit-ortalama] The integral of a channel whose every sample is the mean since the one before it.</summary>
        private static double IntegralOfMeans(ChannelStore s, Func<int, double> mean)
        {
            double sum = 0;
            for (int i = 1; i < s.Count; i++)
                if (mean(i) is var v && double.IsFinite(v)) sum += v * (s.Time(i) - s.Time(i - 1));
            return sum;
        }

        // ------------------------------------------------------------------ joints

        public static List<JointRow> Joints(AnalysisResult r)
        {
            var s = r.Channels;
            var rows = new List<JointRow>();
            foreach (var id in Ids(s, "joint/", "/angle").Where(j => !IsFlexPiece(j)))   // a flexible body's own joints: its bending
            {
                var angle = s.Find("joint/" + id + "/angle")!;
                double lo = double.MaxValue, hi = double.MinValue;
                for (int i = 0; i < angle.Count; i++)
                    if (double.IsFinite(angle[i]))
                    {
                        lo = Math.Min(lo, angle[i]);
                        hi = Math.Max(hi, angle[i]);
                    }

                var power = s.Find("joint/" + id + "/power");
                double work = power == null ? 0 : IntegralOfMeans(s, i => At(power, i));
                // [eklem-birim] a slider's "angle" is its travel in metres: it read as degrees (an outside tester's 0.12 report)
                bool linear = angle.Unit == "m";
                rows.Add(new JointRow
                {
                    Id = id,
                    Name = Subject(angle),
                    Linear = linear,
                    MinAngleDeg = lo <= hi && !linear ? lo * 180 / Math.PI : double.NaN,
                    MaxAngleDeg = lo <= hi && !linear ? hi * 180 / Math.PI : double.NaN,
                    MinMm = lo <= hi && linear ? lo * 1000 : double.NaN,
                    MaxMm = lo <= hi && linear ? hi * 1000 : double.NaN,
                    MaxSpeed = MaxAbs(s.Find("joint/" + id + "/speed")),
                    PeakForce = MaxAbs(s.Find("joint/" + id + "/f_peak") ?? s.Find("joint/" + id + "/f")),
                    PeakTorque = MaxAbs(s.Find("joint/" + id + "/t_peak") ?? s.Find("joint/" + id + "/t")),
                    PeakDrive = MaxAbs(s.Find("joint/" + id + "/drive")),
                    PeakPower = MaxAbs(power),
                    WorkJ = work,
                });
            }

            return rows;
        }

        // ------------------------------------------------------------------ power and energy

        /// <summary>The devices of the circuit with a voltage and a current: what each draws (V·I), the batteries' charge and time to empty.</summary>
        public static List<PowerRow> Power(AnalysisResult r)
        {
            var s = r.Channels;
            var rows = new List<PowerRow>();
            foreach (var dev in Ids(s, "dev/", ":V"))
            {
                var v = s.Find("dev/" + dev + ":V")!;
                var i = s.Find("dev/" + dev + ":I");
                if (i == null) continue;
                var soc = s.Find("dev/" + dev + ":SOC");
                double peak = 0;
                for (int k = 0; k < Math.Min(v.Count, i.Count); k++)
                    if (double.IsFinite(v[k] * i[k])) peak = Math.Max(peak, Math.Abs(v[k] * i[k]));
                double energy = Integral(s, k => At(v, k) * At(i, k), out _);
                double span = s.Duration;
                var row = new PowerRow
                {
                    Device = dev,
                    Name = Subject(v),
                    PeakW = peak,
                    EnergyJ = Math.Abs(energy),
                    MeanW = span > 0 ? Math.Abs(energy) / span : 0,
                    Battery = soc != null,
                };
                if (soc != null && soc.Count > 1)
                {
                    row.SocStart = soc[0];
                    row.SocEnd = soc[soc.Count - 1];
                    double drop = row.SocStart - row.SocEnd;
                    if (drop > 1e-9 && span > 0) row.RuntimeS = row.SocStart / (drop / span);
                }

                // [r-cesit-2] a battery warms by its own losses (its cells' resistance): its part's temperature over the run
                if (row.Battery && s.Find("pose/" + dev.Split('/')[0] + "/temp") is { } temp && temp.Count > 0)
                {
                    var finite = temp.ToArray().Where(double.IsFinite).ToArray();
                    if (finite.Length > 0)
                    {
                        row.TempStart = finite[0];
                        row.TempEnd = finite[finite.Length - 1];
                        row.TempPeak = finite.Max();
                    }
                }

                rows.Add(row);
            }

            return rows.Where(x => x.PeakW > 1e-6 || x.Battery).OrderByDescending(x => x.Battery).ThenByDescending(x => x.MeanW).ToList();
        }

        public static EnergySummary Energy(AnalysisResult r)
        {
            var s = r.Channels;
            var e = new EnergySummary();
            Channel? ke = s.Find("scene/ke"), pe = s.Find("scene/pe"), me = s.Find("scene/e");
            if (s.Count > 0)
            {
                int last = s.Count - 1;
                e.KineticEnd = At(ke, last);
                e.PotentialChange = At(pe, last) - At(pe, 0);
                e.MechanicalChange = At(me, last) - At(me, 0);
            }

            var batteries = Ids(s, "dev/", ":SOC").Select(d => (V: s.Find("dev/" + d + ":V"), I: s.Find("dev/" + d + ":I"))).Where(b => b.V != null && b.I != null).ToList();
            e.BatteryOutJ = Math.Abs(Integral(s, k => batteries.Sum(b => At(b.V, k) * At(b.I, k)), out var battery));
            if (battery.Length > 0 && battery[battery.Length - 1] < 0) battery = battery.Select(x => -x).ToArray();   // a battery's current is counted out of its + pin
            e.BatteryOut = battery;
            var joints = Ids(s, "joint/", "/power").Select(id => s.Find("joint/" + id + "/power")).ToList();
            e.JointWorkJ = Integral(s, k => joints.Sum(c => Math.Max(0, At(c, k))), out var work);   // what the drives put in
            e.JointWork = work;
            var heat = Ids(s, "dev/", ":P").Select(d => s.Find("dev/" + d + ":P")).ToList();
            e.DeviceHeatJ = Integral(s, k => heat.Sum(c => Math.Max(0, At(c, k))), out _);
            return e;
        }

        // ------------------------------------------------------------------ vibration

        /// <summary>
        /// The strongest frequencies each moving body's acceleration carries (a Hann-windowed amplitude spectrum of each axis),
        /// above <paramref name="minHz"/>; a peak within 10 % of a solved part's natural frequency is marked (resonance). [titresim-ornek] From
        /// the fast track where the run kept one (up to 1 kHz), each amplitude as it was before the means were taken.
        /// </summary>
        public static List<SpectrumPeak> Spectrum(AnalysisResult r, int perBody = 2, double minHz = 1)
        {
            var s = r.Channels;
            var peaks = new List<SpectrumPeak>();
            if (s.Count < 16 || s.Duration <= 0) return peaks;
            double fs = (s.Count - 1) / s.Duration;
            var modes = r.Stress.Where(st => st.Modal != null).SelectMany(st => st.Modal!.Frequencies.Select(f => (Part: st.Name, Hz: f))).ToList();
            foreach (var row in Motion(r, 0))   // a tremble goes nowhere
            {
                var found = new List<SpectrumPeak>();
                for (int n = 0; n < 3; n++)
                {
                    var c = s.Find("body/" + row.Id + "/" + new[] { "ax", "ay", "az" }[n]);
                    if (c == null || c.Count < 16) continue;
                    var fast = r.Shake?.Acceleration(row.Id, n);
                    var sp = fast is { Length: >= 16 } ? Spectral.AmplitudeSpectrum(fast, 1 / r.Shake!.Every) : Spectral.AmplitudeSpectrum(c, fs);
                    if (fast is { Length: >= 16 })
                        for (int k = 0; k < sp.Amplitude.Length; k++) sp.Amplitude[k] /= Math.Max(0.1, r.Shake!.Seen(sp.Frequency[k]));
                    for (int k = 1; k + 1 < sp.Frequency.Length; k++)
                    {
                        double a = sp.Amplitude[k];
                        if (sp.Frequency[k] < minHz || !(a > sp.Amplitude[k - 1] && a >= sp.Amplitude[k + 1]) || a < 1e-3) continue;
                        var line = sp.Line(k);
                        found.Add(new SpectrumPeak { Body = row.Name, Channel = c.Name, FrequencyHz = line.Hz, Amplitude = line.Amplitude });
                    }
                }

                foreach (var p in found.OrderByDescending(x => x.Amplitude).GroupBy(x => Math.Round(x.FrequencyHz, 1)).Select(g => g.First()).Take(perBody))
                {
                    var near = modes.Where(m => Math.Abs(m.Hz - p.FrequencyHz) <= 0.1 * m.Hz).OrderBy(m => Math.Abs(m.Hz - p.FrequencyHz)).FirstOrDefault();
                    if (near.Part != null)
                    {
                        p.NearModeHz = near.Hz;
                        p.NearModePart = near.Part;
                    }

                    peaks.Add(p);
                }
            }

            return peaks.OrderByDescending(x => x.Amplitude).ToList();
        }

        // ------------------------------------------------------------------ contacts

        /// <summary>
        /// Every body's hardest contact (its net contact force), when it came and the impulse the contacts gave it; a flexible
        /// body's over all its pieces.
        /// </summary>
        public static List<ContactRow> Contacts(AnalysisResult r)
        {
            var s = r.Channels;
            var rows = new List<ContactRow>();
            var owners = Owners(s);
            foreach (var id in Ids(s, "body/", "/fc").Select(OwnerOf).Distinct().ToList())
            {
                var fc = Series(s, owners, id, "fc");
                var hard = Series(s, owners, id, "fc_peak") ?? fc;
                var label = s.Find("body/" + id + "/fc") ?? (owners.TryGetValue(id, out var ps) ? s.Find("body/" + ps[0] + "/fc") : null);
                if (fc == null || label == null) continue;
                double peak = 0, at = 0;
                for (int i = 0; hard != null && i < hard.Length; i++)
                    if (double.IsFinite(hard[i]) && hard[i] > peak)
                    {
                        peak = hard[i];
                        at = s.Time(i) - s.Time(0);
                    }

                rows.Add(new ContactRow { Id = id, Name = Subject(label), PeakForce = peak, PeakTime = at, ImpulseNs = IntegralOfMeans(s, i => i < fc.Length ? fc[i] : double.NaN) });
            }

            // [temas-darbe] the impacts the solver saw at every step are contacts too: a knock between two samples was in the
            // impacts and not in the bodies' contacts, so a run with impacts could report no contact (an outside tester's 0.12
            // report: two sources out of step). Each impact's body has its row, its peak at least the impact's force.
            double start = s.Count > 0 ? s.Time(0) : 0;
            foreach (var e in Impacts(r))
            {
                if (!double.IsFinite(e.Value) || e.Value <= 0) continue;
                string owner = OwnerOf(e.Source);
                var row = rows.FirstOrDefault(x => string.Equals(x.Id, owner, StringComparison.Ordinal) || string.Equals(x.Name, e.Source, StringComparison.Ordinal));
                if (row == null)
                {
                    var label = s.Find("body/" + owner + "/fc") ?? s.Find("pose/" + owner + "/px");
                    row = new ContactRow { Id = owner, Name = label != null ? Subject(label) : e.Source, ImpulseNs = double.NaN };
                    rows.Add(row);
                }

                if (e.Value > row.PeakForce)
                {
                    row.PeakForce = e.Value;
                    row.PeakTime = e.Time - start;
                }
            }

            rows.RemoveAll(x => x.PeakForce <= 1e-6);
            return rows.OrderByDescending(x => x.PeakForce).ToList();
        }

        /// <summary>The impacts the run reported (time, what was struck, the force).</summary>
        public static List<EventLine> Impacts(AnalysisResult r) =>
            r.Events.Where(e => e.Code == EventCodes.Impact || string.Equals(e.Kind, "impact", StringComparison.OrdinalIgnoreCase)).ToList();

        // ------------------------------------------------------------------ fatigue

        /// <summary>
        /// [r-cesit-2] Miner's damage at every node of a solved part over its frames (1 = it breaks once the recorded loads have
        /// been through once), what the render colours the part by; empty for a part with fewer than two frames.
        /// </summary>
        public static float[] FatigueDamage(StressResult st)
        {
            if (st.Damage.Length > 0) return st.Damage;   // [yorulma-cevrim] over every moment of the run
            if (st.Frames.Count < 2 || st.NodeCount == 0) return Array.Empty<float>();
            var m = StructuralMaterial.For(st.Material);
            var damage = new float[st.NodeCount];
            var history = new double[st.Frames.Count];
            for (int n = 0; n < st.NodeCount; n++)
            {
                for (int k = 0; k < st.Frames.Count; k++) history[k] = n < st.Frames[k].VonMises.Length ? st.Frames[k].VonMises[n] : 0;
                damage[n] = (float)Fem.Fatigue.Damage(m, history, out _, out _);
            }

            return damage;
        }

        public static List<FatigueRow> Fatigue(AnalysisResult r)
        {
            var rows = new List<FatigueRow>();
            foreach (var st in r.Stress.Where(x => x.Frames.Count > 1))
            {
                var m = StructuralMaterial.For(st.Material);
                var f = st.Damage.Length > 0 && st.Fatigue != null ? st.Fatigue : Fem.Fatigue.Evaluate(m, st);
                rows.Add(new FatigueRow
                {
                    Part = st.Name, Material = st.Material, Damage = f.Damage, Repetitions = f.Repetitions, LifeSeconds = f.LifeSeconds,
                    PeakAmplitudePa = f.PeakAmplitude, Cycles = f.Cycles,
                });
            }

            return rows.OrderByDescending(x => x.Damage).ToList();
        }
    }
}
