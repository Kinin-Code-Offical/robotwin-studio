using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[titresim-ornek] A vibration stands in the spectrum at its own frequency and height, however far apart the samples are.</summary>
    public sealed class ShakeTrackTests
    {
        private readonly ITestOutputHelper _out;

        public ShakeTrackTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Shaken(double hertz, double force, AccuracyPreset accuracy)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 1 }, "ALÜMİNYUM");
            box.MassKg = 0.2;
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = box.Id, Kind = TimedLoadKind.Force, X = force, XOf = FormattableString.Invariant($"{force} * cos(2 * pi * {hertz} * t)"), Start = 0, Duration = 10 }
            };
            return AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 2, OutputRate = 200, Accuracy = accuracy, Firmware = false });
        }

        /// <summary>0.2 kg pushed to and fro by 1 N: 5 m/s² at the push's own frequency. Samples every 5 ms put 150 Hz at 50 and 430 at 30.</summary>
        [Theory]
        [InlineData(40, AccuracyPreset.Standard)]
        [InlineData(150, AccuracyPreset.Standard)]
        [InlineData(430, AccuracyPreset.Fine)]
        public void ATrembleIsAtItsOwnFrequency(double hertz, AccuracyPreset accuracy)
        {
            var r = Shaken(hertz, 1, accuracy);
            var peaks = RenderReports.Spectrum(r, 3);
            foreach (var p in peaks) _out.WriteLine($"{hertz} Hz: {p.FrequencyHz:0.0} Hz, {p.Amplitude:0.00} m/s² ({p.Channel})");
            if (hertz > 400) ValidationRecord.Row("an.shake", hertz, peaks[0].FrequencyHz, "Hz", 1);
            Assert.InRange(peaks[0].FrequencyHz, hertz - 1, hertz + 1);
            Assert.InRange(peaks[0].Amplitude, 4.5, 5.2);   // (a Hann window reads up to 15 % low between two of its lines)
            Assert.DoesNotContain(peaks, p => Math.Abs(p.FrequencyHz - hertz) > 5 && p.Amplitude > 0.5);
        }

        /// <summary>The track goes with the file, and the spectrum of a file opened again is the same.</summary>
        [Fact]
        public void TheTrackIsKeptInTheFile()
        {
            var r = Shaken(150, 1, AccuracyPreset.Standard);
            string path = Path.Combine(Path.GetTempPath(), "rw-shake-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.Equal(r.Shake!.Every, back.Shake!.Every);
                Assert.Equal(RenderReports.Spectrum(r)[0].Amplitude, RenderReports.Spectrum(back)[0].Amplitude);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
