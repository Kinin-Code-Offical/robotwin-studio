using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [esnek-dikis] A flexible sheet held at one edge on a stand that reaches further under it than its held piece. The sides its pieces share are not its
    /// surface, and its springs take a contact without feeding on it: its stress does not go by where its cells end or how long its passes settle.
    /// </summary>
    public class FlexOnStandTests
    {
        private readonly ITestOutputHelper _out;

        public FlexOnStandTests(ITestOutputHelper output) => _out = output;

        private const double Long = 0.2, Thick = 0.001, High = 0.05;

        /// <summary>A 200 mm aluminium sheet 1 mm thick let go level: its tip's lowest (m), its hardest stress (Pa) and what the stand bore at most (N).</summary>
        private static (double Sag, double Stress, double Load) Drop(double wide, int cells, double stand, int ms, int passes = 0)
        {
            var w = new WorldDocument();
            w.AddBody("box", stand, wide + 0.01, High, new WorldPose { X = -Long / 2 + stand / 2 }, "AHŞAP").IsStatic = true;
            var o = w.AddBody("box", Long, wide, Thick, new WorldPose { Z = High }, "ALÜMİNYUM");
            o.IsStatic = true;
            o.MassKg = 2700 * Long * wide * Thick;
            o.Parameters["flex"] = "true";
            o.Parameters["flex.segments"] = cells.ToString(CultureInfo.InvariantCulture);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.MaxSubstep = 2.5e-4;
            p.Scene.SleepEnabled = false;
            if (passes > 0) p.Scene.Iterations = passes;
            double start = p.FlexTip(o.Id)!.Value.Z, sag = 0, stress = 0, load = 0;
            var contacts = new List<ContactSample>();
            for (int i = 0; i < ms; i++)
            {
                p.Advance(1e-3, null);
                sag = Math.Max(sag, start - p.FlexTip(o.Id)!.Value.Z);
                stress = Math.Max(stress, p.FlexStateOf(o.Id)!.Value.EquivalentStress);
                contacts.Clear();
                p.Scene.CopyContacts(contacts);
                load = Math.Max(load, contacts.Sum(c => Math.Abs(c.NormalForce)));
            }

            return (sag, stress, load);
        }

        /// <summary>
        /// A strip whose cells end just over the stand's edge (25 mm) bends as one with nothing under it but its held end, 4 passes or 60. A piece beyond the
        /// edge met the stand's side with the side it shares with the next: 19 MPa for 6, and with more passes the run stopped at no finite place.
        /// </summary>
        [Theory]
        [InlineData(0.025, 0)]
        [InlineData(0.025, 60)]
        [InlineData(0.015, 0)]
        [InlineData(0.015, 60)]
        public void AStripsStressDoesNotGoByWhereItsCellsEnd(double stand, int passes)
        {
            var free = Drop(0.02, 20, 0.005, 240);
            var held = Drop(0.02, 20, stand, 240, passes);
            _out.WriteLine($"on {stand * 1000:F0} mm of stand, {(passes > 0 ? passes : 4)} passes: {held.Stress / 1e6:F1} MPa, {held.Sag * 1000:F2} mm down; with its end alone held {free.Stress / 1e6:F1} MPa, {free.Sag * 1000:F2} mm");
            Assert.InRange(held.Stress / free.Stress, 0.75, 1.1);
            Assert.InRange(held.Sag / free.Sag, 0.75, 1.05);
        }

        /// <summary>
        /// A sheet held at 5 mm and leaning on the stand's edge at 15: the edge bears what the overhang's moment asks for over those 10 mm, R = 3M/2a + wc,
        /// and the tip goes down by w·c⁴/8EI + M·a·c/4EI. Let go level it goes to about twice both.
        /// </summary>
        [Fact]
        public void ASheetOverAnEdgeLeansOnItByItsOverhangsMoment()
        {
            const double wide = 0.06, a = 0.01, c = Long - 0.015;
            double line = 2700 * 9.80665 * wide * Thick, ei = 70e9 * wide * Thick * Thick * Thick / 12, moment = line * c * c / 2;
            double bears = 2 * (3 * moment / (2 * a) + line * c), down = 2 * (line * c * c * c * c / (8 * ei) + moment * a * c / (4 * ei));
            var (sag, _, load) = Drop(wide, 20, 0.015, 48);
            _out.WriteLine($"the edge bears {load:F1} N at most ({bears:F1} by hand), the tip goes {sag * 1000:F2} mm down ({down * 1000:F2})");
            ValidationRecord.Row("flex.over-edge", bears, load, "N", 1, 0);
            Assert.InRange(load / bears, 0.8, 1.25);
            Assert.InRange(sag / down, 0.85, 1.15);
        }
    }
}
