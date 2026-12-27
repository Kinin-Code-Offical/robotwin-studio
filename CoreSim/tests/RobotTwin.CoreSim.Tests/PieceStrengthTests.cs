using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kucuk-parca] A brittle part breaks at the worst of its flaws, so what is left of it has the worst of fewer: a share s of it bears s^(−1/m) times
    /// what the whole did (Weibull).
    /// </summary>
    public class PieceStrengthTests
    {
        private readonly ITestOutputHelper _out;

        public PieceStrengthTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Space()
        {
            var w = new WorldDocument();
            (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, true, false);
            return w;
        }

        /// <summary>A post held at its foot and broken across, then what is left of it pulled by a load that rises until it parts too.</summary>
        [Theory]
        [InlineData("CAM", 0.5)]
        [InlineData("CAM", 0.25)]
        [InlineData("BETON", 0.5)]
        public void WhatIsLeftBearsMoreThanTheWholeDid(string material, double share)
        {
            const double a = 0.02, h = 0.2;
            var m = StructuralMaterial.For(material);
            double expected = m.Ultimate * Math.Pow(share, -1 / m.Weibull) * a * a;
            var w = Space();
            var block = w.AddBody("box", 0.2, 0.2, 0.1, new WorldPose { Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var post = w.AddBody("box", a, a, h, new WorldPose { Z = 1.1 }, material);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = post.Id, ObjectB = block.Id, AnchorZ = 1.1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = post.Id, Kind = TimedLoadKind.Force, Z = 2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { 0, 0, h * share * 0.8 } } };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            Assert.True(p.BreakApart(p.BodiesOf(post.Id).Single(), new Vec3(0, 0, h * (share - 0.5)), Vec3.UnitZ), "it did not break");
            foreach (var b in p.BodiesOf(post.Id)) _out.WriteLine($"piece {b.Mass * 1e3:F2} g at {b.Position.Z:F4}");
            double force = 0;
            while (p.Breaks.Count == 1 && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? now.Force.Length : 0;
                p.Advance(p.Step, null);
            }

            _out.WriteLine($"{material}, {share} of it left: {force / 1000:F3} kN, by hand {expected / 1000:F3}, the whole {m.Ultimate * a * a / 1000:F3}; {p.Breaks.Count} breaks");
            Assert.True(p.Breaks.Count > 1, "it did not break again");
            Assert.InRange(force / expected, 0.985, 1.015);
            if (share == 0.25) ValidationRecord.Row("fracture.piece-pulled", expected / 1000, force / 1000, "kN", 2, 2);
        }

        /// <summary>Steel's strength is what flows, not its worst flaw: a piece of it is as strong as the whole.</summary>
        [Fact]
        public void OnlyWhatBreaksAtAFlawGrowsStronger()
        {
            foreach (string name in StructuralMaterial.Names)
            {
                var m = StructuralMaterial.For(name);
                var half = m.OfPiece(0.5);
                Assert.True(m.Weibull == 0 || m.Crushes > 0, name);
                Assert.Equal(m.Weibull > 0 ? m.Ultimate * Math.Pow(2, 1 / m.Weibull) : m.Ultimate, half.Ultimate, 3);
                Assert.True(half.Crushes == 0 || half.Crushes >= half.Ultimate, name);
                Assert.Equal(m.Ultimate, m.OfPiece(1).Ultimate);
            }
        }

        /// <summary>
        /// A glass strip held at both ends, a 110 g steel ball through it at 5 m/s: what comes the same however the pieces fall. Of 32 balls, a micrometre aside each and at
        /// steps of 0.1 and 0.025 ms, half the glass was in three or four pieces, the breaks took 20 to 35 mJ, and splinters made it 24 to 47 pieces in all.
        /// </summary>
        [Fact]
        public void AStruckStripGoesToPiecesNotToDust()
        {
            var w = Space();
            foreach (double x in new[] { -0.025, 0.225 }) w.AddBody("box", 0.05, 0.06, 0.06, new WorldPose { X = x, Z = 0.97 }, "ÇELİK").IsStatic = true;
            var bar = w.AddBody("box", 0.2, 0.02, 0.008, new WorldPose { X = 0.1, Z = 0.996 }, "CAM");
            for (int i = 0; i < 2; i++) w.Joints.Add(new WorldJoint { Id = "J" + i, Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = w.Objects[i].Id, AnchorX = 0.2 * i, AnchorZ = 1 });
            var ball = w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { X = 0.08, Y = 0.001, Z = 1.007 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.MaxSubstep = 1e-4;
            p.BodiesOf(ball.Id).Single().Velocity = new Vec3(0, 0, -5);
            while (p.Scene.Time < 0.05) p.Advance(p.Step, null);
            var masses = p.BodiesOf(bar.Id).Select(b => b.Mass).OrderByDescending(m => m).ToList();
            int pieces = masses.Count, half = Enumerable.Range(1, pieces).First(n => masses.Take(n).Sum() >= 0.5 * masses.Sum());
            double spent = p.Breaks.Sum(b => b.Energy), brought = p.BodiesOf(ball.Id).Single().Mass * 12.5;
            foreach (var g in p.Breaks.GroupBy(b => Math.Round(b.Time * 1e3))) _out.WriteLine($"{g.Key} ms: {g.Count()} breaks, {g.Min(b => b.Stress) / 1e6:F0}–{g.Max(b => b.Stress) / 1e6:F0} MPa");
            _out.WriteLine($"{pieces} pieces, half the glass in {half}, {spent * 1e3:F1} mJ of {brought * 1e3:F0}");
            Assert.InRange(half, 2, 6);
            Assert.InRange(pieces, 10, 60);
            Assert.InRange(spent, 0.01, 0.05);
            Assert.True(p.Breaks.Max(b => b.Stress) < 3e8, $"{p.Breaks.Max(b => b.Stress) / 1e6:F0} MPa");   // [sacma-gerilme]
        }
    }
}
