using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[r-cesit] The render's reports from real recordings, each held to what physics says it must be.</summary>
    public class RenderReportsTests
    {
        private static AnalysisResult Run(WorldDocument world, double seconds, double rate = 400) =>
            AnalysisRun.Run(world, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = rate, Accuracy = AccuracyPreset.Fast, Firmware = false });

        private static WorldDocument Drop(double height)
        {
            var w = new WorldDocument { Title = "Düşen kutu" };
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = height }, "ALÜMİNYUM");
            box.Name = "Kutu";
            box.MassKg = 0.2;
            return w;
        }

        [Fact]
        public void AFallingBoxsPathEnergyAndLanding()
        {
            var r = Run(Drop(0.5), 0.5);
            var box = RenderReports.Motion(r).Single(m => m.Name == "Kutu");
            // it falls 0.5 m and bounces on the floor: the path is the drop and its bounces, the top speed √(2 g h)
            Assert.InRange(box.PathM, 0.45, 0.9);
            Assert.InRange(box.MaxSpeed, 0.9 * Math.Sqrt(2 * 9.81 * 0.5), 1.1 * Math.Sqrt(2 * 9.81 * 0.5));
            Assert.InRange(box.RiseM, 0.45, 0.55);
            Assert.Equal(r.Channels.Count, RenderReports.Trail(r, box.Id).Length);

            var e = RenderReports.Energy(r);
            // the scene's potential energy follows the box's own height: m g Δz (it may be mid-bounce at the end)
            var pz = r.Channels.Find("body/" + box.Id + "/pz")!;
            double dz = pz[pz.Count - 1] - pz[0];
            Assert.True(Math.Abs(e.PotentialChange - 0.2 * 9.81 * dz) < 0.05 * 0.2 * 9.81 * 0.5, $"ΔPE {e.PotentialChange:0.000} J, m g Δz {0.2 * 9.81 * dz:0.000} J");

            // contacts are read at the recording's samples: once the box has come to rest the floor carries its weight
            var rest = Run(Drop(0.5), 1.5, 200);
            var hit = RenderReports.Contacts(rest).Single(c => c.Name == "Kutu");
            Assert.True(hit.PeakForce >= 0.9 * 0.2 * 9.81, "the floor carries at least the box's weight: " + hit.PeakForce);
            Assert.True(hit.PeakTime > 0.3, "not before it lands at √(2 h / g) ≈ 0.32 s: " + hit.PeakTime);
        }

        [Fact]
        public void EveryNodesDamageIsTheWorstNodesAtMost()
        {
            // a part loaded harder at one end: the damage field peaks where the stress does, and its peak is the part's damage
            var st = new StressResult { ObjectId = "O1", Name = "Kol", Material = "PLA" };
            st.Nodes = new float[] { 0, 0, 0, 0.1f, 0, 0, 0.2f, 0, 0 };
            for (int k = 0; k < 40; k++)
            {
                double s = (k % 2 == 0 ? 1 : 0.1) * 30e6;   // 30 MPa on and off
                st.Frames.Add(new StressFrame { Time = k * 0.01, VonMises = new[] { (float)s, (float)(s * 0.5), (float)(s * 0.1) } });
            }

            var d = RenderReports.FatigueDamage(st);
            Assert.Equal(3, d.Length);
            Assert.True(d[0] > d[1] && d[1] > d[2], string.Join(", ", d));
            var whole = RobotTwin.CoreSim.Analysis.Fem.Fatigue.Evaluate(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("PLA"), st);
            Assert.Equal(whole.Damage, d[0], 3);
            Assert.Empty(RenderReports.FatigueDamage(new StressResult()));
        }

        [Fact]
        public void TheCarsBatteryFeedsItsMotors()
        {
            var r = AnalysisRun.Run(WorldExamples.CarDetailed(PartLibrary.Default),
                new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.4, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = true });
            var rows = RenderReports.Power(r);
            var battery = rows.First(x => x.Battery);
            Assert.True(battery.MeanW > 0.1, "the pack gives power: " + battery.MeanW);
            Assert.True(battery.SocEnd <= battery.SocStart);
            Assert.Contains(rows, x => !x.Battery && x.MeanW > 0.05);   // a motor draws
            var e = RenderReports.Energy(r);
            Assert.True(e.BatteryOutJ > 0);
            Assert.Equal(r.Channels.Count, e.BatteryOut.Length);
        }

        [Fact]
        public void APendulumSwingsOnItsBearingAtItsOwnFrequency()
        {
            var r = Run(WorldExamples.Pendulum(PartLibrary.Default), 4, 200);
            // let go from 30°: its bearing travels about ±30°
            var joints = RenderReports.Joints(r);
            Assert.Contains(joints, j => j.MaxAngleDeg - j.MinAngleDeg > 40);
            var peaks = RenderReports.Spectrum(r, 2, 0.3);
            Assert.NotEmpty(peaks);
            // a compound pendulum of period ≈ 1.11 s: its sideways acceleration swings at ≈ 0.9 Hz, its vertical at twice that
            Assert.Contains(peaks, p => Math.Abs(p.FrequencyHz - 0.9) < 0.15 || Math.Abs(p.FrequencyHz - 1.8) < 0.25);
        }
    }
}
