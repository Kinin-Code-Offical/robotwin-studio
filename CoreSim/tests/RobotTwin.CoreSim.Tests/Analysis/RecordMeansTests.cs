using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[kayit-ortalama] What the contacts and the joints pass is told whole, however often a run is sampled and however fine its step.</summary>
    public sealed class RecordMeansTests
    {
        private readonly ITestOutputHelper _out;

        public RecordMeansTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Run(WorldDocument w, double seconds, double hertz, AccuracyPreset accuracy) =>
            AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = hertz, Accuracy = accuracy, Firmware = false });

        /// <summary>A kilogram let go half a metre up and lying still at the end: its contacts gave it m·g·t, the fall, the bounces and the rest together.</summary>
        [Fact]
        public void ADroppedBoxesContactsGiveItItsWeightsImpulse()
        {
            var peaks = new List<double>();
            double worst = 0;
            foreach (var accuracy in new[] { AccuracyPreset.Fast, AccuracyPreset.Fine })
                foreach (double hertz in new[] { 100.0, 200, 333, 2000 })
                {
                    var w = new WorldDocument();
                    w.AddBody("box", 0.1, 0.1, 0.05, new WorldPose { Z = 0.5 }, "PLA").MassKg = 1;
                    var r = Run(w, 1.5, hertz, accuracy);
                    var c = RenderReports.Contacts(r).Single();
                    double theory = 9.81 * 1.5;
                    _out.WriteLine($"{accuracy} {hertz} Hz: {c.ImpulseNs:0.00} N·s ({theory:0.00}), peak {c.PeakForce:0} N");
                    Assert.InRange(c.ImpulseNs / theory, 0.98, 1.02);
                    if (Math.Abs(c.ImpulseNs - theory) > Math.Abs(worst - theory) || worst == 0) worst = c.ImpulseNs;
                    peaks.Add(c.PeakForce);
                }

            ValidationRecord.Row("an.contact-impulse", 9.81 * 1.5, worst, "N·s", 2);
            Assert.InRange(peaks.Max() / peaks.Min(), 1, 1.1);
        }

        /// <summary>A hinged arm let go from level swings down: its hinge's hardest force and its drive's work do not hang on when the samples fall.</summary>
        [Fact]
        public void AJointsForceIsTheSameHoweverOftenItIsRead()
        {
            var force = new List<double>();
            foreach (double hertz in new[] { 50.0, 200, 1000 })
            {
                var w = new WorldDocument();
                w.AddBody("box", 0.02, 0.02, 0.5, new WorldPose(), "ÇELİK").IsStatic = true;
                var arm = w.AddBody("box", 0.2, 0.02, 0.02, new WorldPose { X = 0.11, Z = 0.45 }, "ALÜMİNYUM");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = arm.Id, ObjectB = w.Objects[0].Id, AnchorX = 0.02, AnchorZ = 0.46, AxisX = 0, AxisY = 1, AxisZ = 0 });
                var r = Run(w, 1, hertz, AccuracyPreset.Standard);
                var j = RenderReports.Joints(r).Single();
                _out.WriteLine($"{hertz} Hz: {j.PeakForce:0.000} N");
                force.Add(j.PeakForce);
            }

            Assert.InRange(force.Max() / force.Min(), 1, 1.02);
        }
    }
}
