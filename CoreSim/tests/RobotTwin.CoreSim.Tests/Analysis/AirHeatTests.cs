using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [cht] The render's air cools the parts in it: its last field frozen, the steady temperature around the parts solved on
    /// the same cells, each part's h from its heat out, and the thermal analysis takes that h (with natural convection) in
    /// place of the setting's.
    /// </summary>
    [Collection("Lbm3D")]
    public class AirHeatTests
    {
        private readonly ITestOutputHelper _out;

        public AirHeatTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// An 8520 motor (Ø8.5 mm) running on a stand in a 4 m/s wind: its h is a cylinder's in cross flow, Hilpert's
        /// Nu = 0.683·Re^0.466·Pr^⅓ = 22 at Re 2270, 68 W/m²K. On the 1.8 mm cells the render's budget gives it (4.8 across) the
        /// wall law gave 44 (the lattice's own no-slip slows the air beside it); a part under eight cells across takes its shape's
        /// correlation (Churchill–Bernstein here) at the air a diameter and a half ahead of it, within 15 % of Hilpert. The battery
        /// beside it, which feeds it, takes its own h, and its thermal analysis cools by it.
        /// </summary>
        [Fact]
        public void AMotorInTheWindTakesItsHeatTransferFromTheAir()
        {
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var w = new WorldDocument();
            w.Environment.WindX = 4;
            var stand = w.AddBody("box", 0.02, 0.02, 0.1, new WorldPose(), "AHŞAP");
            stand.IsStatic = true;
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { Z = 0.1 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { Y = 0.04, Z = 0.1 });   // beside it, on the stand too
            w.Joints.Add(new WorldJoint { Id = "J2", ObjectA = bat.Id, ObjectB = stand.Id });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 24);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 24);
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.15, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = 16, Thermal = true, ThermalFrames = 4
            };
            s.ThermalObjects.Add(bat.Id);
            var r = AnalysisRun.Run(w, s);
            Assert.NotEmpty(r.AeroFrames);
            foreach (var n in r.AeroFrames[0].Notes.Where(n => n.StartsWith("Akıştan") || n.StartsWith("Izgara"))) _out.WriteLine(n);
            Assert.True(r.FlowConvection.TryGetValue(motor.Id, out double h), "the motor has an h from the air");
            double re = 4 * 0.0085 / AnalysisRun.AirViscosity, hilpert = 0.683 * Math.Pow(re, 0.466) * Math.Cbrt(AnalysisRun.AirPrandtl) * 0.026 / 0.0085;
            _out.WriteLine($"motor h {h:0.0} W/m²K (Hilpert {hilpert:0.0} at Re {re:0})");
            Assert.InRange(h, hilpert * 0.85, hilpert * 1.15);
            Assert.Contains(r.AeroFrames[0].Notes, n => n.Contains("Churchill–Bernstein"));

            Assert.True(r.FlowConvection.ContainsKey(bat.Id), "the battery too");
            var heat = r.Thermal.FirstOrDefault(t => t.ObjectId == bat.Id);   // the one with a power channel
            Assert.NotNull(heat);
            foreach (var n in heat!.Notes) _out.WriteLine("  " + n);
            Assert.Contains(heat.Notes, n => n.Contains("akıştan"));
        }
    }
}
