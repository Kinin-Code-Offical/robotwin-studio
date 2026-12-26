using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Random warm and cold parts, touching, fastened and apart, in a room: no part leaves the span of the temperatures
    /// there were (the maximum principle), heat runs from the hotter end of every path to the colder, the books of the heat
    /// close, a room all at one temperature stays so, and nothing hangs on the order the parts are written in.
    /// </summary>
    public class RandomLabHeatTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabHeatTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Materials = { "steel", "ALÜMİNYUM", "PLA", "wood", "BAKIR", "CAM", "rubber" };

        /// <summary>Towers of boxes, balls and cylinders, some screwed together; <paramref name="order"/> writes the same parts in another order.</summary>
        private static WorldDocument Make(int seed, bool even, int order = 0)
        {
            var rng = new Random(7000 + seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var w = new WorldDocument();
            w.Environment.AmbientC = U(0, 35);
            var parts = new List<(string Id, string Shape, double X, double Y, double Z, WorldPose Pose, string Material, bool Static, double T)>();
            var joints = new List<(string A, string B, double X, double Y, double Z)>();
            int towers = 1 + rng.Next(3);
            for (int t = 0; t < towers; t++)
            {
                double x = t * 0.09 + U(0, 0.02), y = U(-0.02, 0.02), z = 0;
                string? under = null;
                int high = 1 + rng.Next(3);
                for (int k = 0; k < high; k++)
                {
                    double sx = U(0.03, 0.06) * (1 - 0.15 * k), sy = U(0.03, 0.06) * (1 - 0.15 * k), sz = U(0.005, 0.04);
                    bool top = k == high - 1;
                    string shape = top && rng.Next(3) == 0 ? "sphere" : rng.Next(3) == 0 ? "cylinder" : "box";
                    if (shape == "sphere") sy = sz = sx = Math.Min(sx, 0.04);
                    if (shape == "cylinder") sy = sx;
                    string id = $"P{t}{k}";
                    parts.Add((id, shape, sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, Materials[rng.Next(Materials.Length)], shape == "sphere" || rng.Next(4) == 0,
                        even ? w.Environment.AmbientC : U(-20, 250)));
                    if (under != null && rng.Next(2) == 0) joints.Add((id, under, x, y, z));
                    under = id;
                    z += sz;
                }
            }

            if (order > 0)
            {
                var mix = new Random(order);
                parts = parts.OrderBy(_ => mix.Next()).ToList();
                joints = joints.OrderBy(_ => mix.Next()).ToList();
            }

            foreach (var p in parts)
            {
                var o = w.AddBody(p.Shape, p.X, p.Y, p.Z, p.Pose, p.Material);
                o.Id = p.Id;
                o.IsStatic = p.Static;
                o.Parameters["temperature"] = p.T.ToString("R", CultureInfo.InvariantCulture);
            }

            int j = 0;
            foreach (var l in joints) w.Joints.Add(new WorldJoint { Id = "J" + ++j, Kind = WorldJointKind.Fixed, ObjectA = l.A, ObjectB = l.B, AnchorX = l.X, AnchorY = l.Y, AnchorZ = l.Z });
            return w;
        }

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        [Fact]
        public void HeatRunsDownhillAndItsBooksClose()
        {
            double worstOut = 0, worstOpen = 0, worstUp = 0;
            int outSeed = -1, openSeed = -1, upSeed = -1, paths = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var w = Make(seed, false);
                var p = Build(w);
                p.EnergyBalance();
                double hi = w.Objects.Max(o => double.Parse(o.Parameters["temperature"], CultureInfo.InvariantCulture)), lo = w.Objects.Min(o => double.Parse(o.Parameters["temperature"], CultureInfo.InvariantCulture));
                hi = Math.Max(hi, w.Environment.AmbientC);
                lo = Math.Min(lo, w.Environment.AmbientC);
                for (int i = 0; i < 5000; i++)
                {
                    p.Advance(1e-3, null);
                    if (i % 250 != 0) continue;
                    foreach (var o in w.Objects)
                    {
                        foreach (var (_, t) in p.PartTemperatures(o.Id).Append((o.Id, p.TemperatureOf(o.Id))))
                        {
                            double over = Math.Max(t - hi, lo - t);
                            if (over > worstOut) (worstOut, outSeed) = (over, seed);
                        }
                    }

                    // a path's heat leaves the one part somewhere warmer than where it enters the other
                    foreach (var path in p.HeatPaths())
                    {
                        paths++;
                        double up = p.ThermalDetail(path.To)!.Value.Min - p.ThermalDetail(path.From)!.Value.Max;
                        if (path.FlowW > 1e-3 && up > worstUp) (worstUp, upSeed) = (up, seed);
                    }
                }

                double open = p.EnergyBalance().Max(l => Math.Abs(l.Unaccounted)) / Math.Max(1e-3, p.Energy.TotalFlow);
                if (open > worstOpen) (worstOpen, openSeed) = (open, seed);
            }

            _out.WriteLine($"60 rooms: a part past the span of temperatures by {worstOut:E1} K at most (seed {outSeed}); a path up by {worstUp:E1} K (seed {upSeed}) of {paths}; the books open by {worstOpen:P3} (seed {openSeed})");
            Assert.True(worstOut < 0.01, $"seed {outSeed}: {worstOut:F3} K");
            Assert.True(worstUp <= 0, $"seed {upSeed}: {worstUp:F3} K");
            Assert.True(worstOpen < 0.001, $"seed {openSeed}: {worstOpen:P2}");
        }

        /// <summary>
        /// [isi-yolu] A hot steel ball held on a thick rubber block: the block's face comes near the ball's temperature long before
        /// its middle does, and what passes between them falls with the difference left and as the heat comes deeper. Shown by the parts' means, the
        /// path kept its first flow.
        /// </summary>
        [Fact]
        public void APathsHeatFollowsTheFacesItJoins()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.046, 0.046, 0.016, new WorldPose(), "rubber");
            var ball = w.AddBody("sphere", 0.038, 0.038, 0.038, new WorldPose { Z = 0.016 }, "steel");
            block.IsStatic = ball.IsStatic = true;
            ball.Parameters["temperature"] = "215";
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = ball.Id, ObjectB = block.Id, AnchorZ = 0.016 });
            var p = Build(w);
            double Flow() => p.HeatPaths().Single().FlowW;
            double Path() => p.HeatLinksOf(ball.Id).Single().ConductanceWK;
            p.Advance(1e-3, null);
            double Between() => p.ThermalDetail(ball.Id)!.Value.Min - p.TemperatureOf(block.Id);   // where they meet: the ball's coldest cell, the block's hottest
            double first = Flow(), difference = Between(), path = Path();
            for (int i = 0; i < 5000; i++) p.Advance(1e-3, null);
            double then = Flow(), left = Between(), later = Path();
            _out.WriteLine($"{first:F2} W over {difference:F0} K, after 5 s {then:F2} W over {left:F0} K");
            Assert.InRange(first / (path * difference), 0.999, 1.001);
            Assert.InRange(then / (later * left), 0.999, 1.001);
            Assert.True(then < 0.8 * first);
        }

        [Fact]
        public void ARoomAtOneTemperatureStaysSo()
        {
            double worst = 0;
            int worstSeed = -1;
            for (int seed = 0; seed < 60; seed++)
            {
                var w = Make(seed, true);
                var p = Build(w);
                for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
                foreach (var o in w.Objects)
                {
                    double off = Math.Abs(p.TemperatureOf(o.Id) - w.Environment.AmbientC);
                    if (off > worst) (worst, worstSeed) = (off, seed);
                }
            }

            _out.WriteLine($"60 even rooms: {worst:E1} K at most (seed {worstSeed})");
            Assert.True(worst < 1e-3, $"seed {worstSeed}: {worst:E2} K");   // the settling blocks' own knocks warm them by microkelvins
        }

        [Fact]
        public void APartsTemperatureDoesNotHangOnTheOrderTheWorldIsWrittenIn()
        {
            double worst = 0;
            int worstSeed = -1;
            for (int seed = 0; seed < 40; seed++)
            {
                var one = Make(seed, false);
                var a = Build(one);
                for (int i = 0; i < 3000; i++) a.Advance(1e-3, null);
                foreach (int order in new[] { 1, 2 })
                {
                    var b = Build(Make(seed, false, order));
                    for (int i = 0; i < 3000; i++) b.Advance(1e-3, null);
                    foreach (var o in one.Objects)
                    {
                        double off = Math.Abs(a.TemperatureOf(o.Id) - b.TemperatureOf(o.Id));
                        if (off > worst) (worst, worstSeed) = (off, seed);
                    }
                }
            }

            _out.WriteLine($"40 rooms in three orders: {worst:E1} K apart at most (seed {worstSeed})");
            Assert.True(worst < 0.05, $"seed {worstSeed}: {worst:F3} K");
        }
    }
}
