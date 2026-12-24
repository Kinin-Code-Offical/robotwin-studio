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
            // [esnek-temas] the stand's edge is the strip's root now: 0.80 of the stress and 0.75 of the sag past 25 mm, 0.90 of both past 15
            var (_, down, moment) = Chain(0.02, 20, stand);
            var (_, freely, whole) = Chain(0.02, 20, 0.005);
            Assert.InRange(held.Stress / free.Stress / (moment / whole), 0.85, 1.1);
            Assert.InRange(held.Sag / free.Sag / (down / freely), 0.85, 1.1);
        }

        /// <summary>
        /// The strip at rest by hand, as the chain of its own pieces: the first half a piece long and held, the rest turning on springs of
        /// EI/d, the stand's edge bearing just what leaves it no way down there. What the edge bears (N), the tip's sag (m), the largest moment (N·m).
        /// </summary>
        private static (double Bears, double Down, double Moment) Chain(double wide, int cells, double edge)
        {
            double piece = Long / cells, line = 2700 * 9.80665 * wide * Thick, ei = 70e9 * wide * Thick * Thick * Thick / 12, up = 0, levers = 0;
            var joints = Enumerable.Range(0, cells).Select(i => piece * (i + 0.5)).Where(x => x < Long - 1e-9).ToList();
            double Bends(double x) => line * (Long - x) * (Long - x) / 2;
            foreach (double x in joints)
            {
                double lever = Math.Max(0, edge - x);
                up += Bends(x) * lever;
                levers += lever * lever;
            }

            double bears = levers > 1e-12 ? up / levers : 0;
            var moments = joints.Select(x => (At: x, Moment: Bends(x) - bears * Math.Max(0, edge - x))).ToList();
            return (bears, moments.Sum(m => m.Moment * piece / ei * (Long - m.At)), moments.Max(m => Math.Abs(m.Moment)));
        }

        /// <summary>
        /// A sheet held at 5 mm and leaning on the stand's edge at 15: the edge bears what leaves its first piece no way to turn, R = M/a with M
        /// the weight's moment past 5 mm (a beam in one would ask 3M/2a + wc, half more). Let go level it goes to twice that, and to twice the sag.
        /// </summary>
        [Fact]
        public void ASheetOverAnEdgeLeansOnItByItsOverhangsMoment()
        {
            const double wide = 0.06;
            var (rests, sags, _) = Chain(wide, 20, 0.015);
            double bears = 2 * rests, down = 2 * sags;
            var (sag, _, load) = Drop(wide, 20, 0.015, 48);
            _out.WriteLine($"the edge bears {load:F1} N at most ({bears:F1} by hand), the tip goes {sag * 1000:F2} mm down ({down * 1000:F2})");
            ValidationRecord.Row("flex.over-edge", bears, load, "N", 1, 0);
            Assert.InRange(load / bears, 0.9, 1.1);
            Assert.InRange(sag / down, 0.9, 1.1);
        }

        /// <summary>
        /// [esnek-kenar] The same sheet, thin and thick: what is under the seam of its held piece and the next bears nothing, for the held one keeps that seam where it is.
        /// Each piece taken for a plate by itself, its seam was borne with half of what the edge bore.
        /// </summary>
        [Theory]
        [InlineData(0.001)]
        [InlineData(0.002)]
        [InlineData(0.003)]
        public void OnlyTheEdgeBearsASheetThatLeansOnIt(double thick)
        {
            const double wide = 0.06, stand = 0.015;
            var w = new WorldDocument();
            w.AddBody("box", stand, wide + 0.01, High, new WorldPose { X = -Long / 2 + stand / 2 }, "AHŞAP").IsStatic = true;
            var o = w.AddBody("box", Long, wide, thick, new WorldPose { Z = High }, "ALÜMİNYUM");
            o.IsStatic = true;
            o.MassKg = 2700 * Long * wide * thick;
            o.Parameters["flex"] = "true";
            o.Parameters["flex.segments"] = "20";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.MaxSubstep = 2.5e-4;
            p.Scene.SleepEnabled = false;
            var contacts = new List<ContactSample>();
            double seam = 0, edge = 0;
            for (int i = 0; i < 48; i++)
            {
                p.Advance(1e-3, null);
                contacts.Clear();
                p.Scene.CopyContacts(contacts);
                seam += contacts.Where(c => c.Point.X < -Long / 2 + 0.01).Sum(c => c.NormalForce);
                edge += contacts.Where(c => c.Point.X >= -Long / 2 + 0.01).Sum(c => c.NormalForce);
            }

            _out.WriteLine($"{thick * 1000:F0} mm: on average {edge / 48:F2} N on the edge, {seam / 48:F3} N under the seam");
            Assert.True(edge / 48 > 1, "it does not lean on it");
            Assert.InRange(seam / edge, 0, 0.1);
        }
    }
}
