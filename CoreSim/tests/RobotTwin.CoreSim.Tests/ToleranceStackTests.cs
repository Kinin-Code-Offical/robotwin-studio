using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tolerans-analiz] ISO 286's fits as its tables print them (Ø8 H7/g6 a running fit of 5–29 µm, Ø20 H7/p6 a press fit,
    /// Ø50 H7/k6 a transition), a chain's worst case, its RSS against Monte Carlo, thermal growth from 20 °C, and a bush
    /// whose ISO fit sets the clearance the world's fit model closes.
    /// </summary>
    public class ToleranceStackTests
    {
        private readonly ITestOutputHelper _out;

        public ToleranceStackTests(ITestOutputHelper output) => _out = output;

        private static (double, double) Um((double Lower, double Upper) d) => (Math.Round(d.Lower * 1e6, 6), Math.Round(d.Upper * 1e6, 6));

        [Fact]
        public void IsoFitsAreTheTablesLimits()
        {
            Assert.Equal((0.0, 15.0), Um(IsoFits.Deviations(0.008, "H7")));
            Assert.Equal((-14.0, -5.0), Um(IsoFits.Deviations(0.008, "g6")));
            Assert.Equal((-41.0, -20.0), Um(IsoFits.Deviations(0.025, "f7")));
            Assert.Equal((22.0, 35.0), Um(IsoFits.Deviations(0.020, "p6")));
            Assert.Equal((2.0, 18.0), Um(IsoFits.Deviations(0.050, "k6")));
            Assert.Equal((-6.5, 6.5), Um(IsoFits.Deviations(0.020, "js6")));
            Assert.Equal((7.0, 28.0), Um(IsoFits.Deviations(0.020, "G7")));   // EI = −es of g

            var running = IsoFits.Fit(0.008, "H7/g6");
            Assert.Equal((5.0, 29.0, "clearance"), (Math.Round(running.Min * 1e6, 6), Math.Round(running.Max * 1e6, 6), running.Kind));
            var press = IsoFits.Fit(0.020, "H7/p6");
            Assert.Equal((-35.0, -1.0, "interference"), (Math.Round(press.Min * 1e6, 6), Math.Round(press.Max * 1e6, 6), press.Kind));
            Assert.Equal("transition", IsoFits.Fit(0.050, "H7/k6").Kind);
            Assert.Throws<ArgumentException>(() => IsoFits.Deviations(0.008, "K7"));
            Assert.Throws<ArgumentOutOfRangeException>(() => IsoFits.Deviations(0.6, "H7"));
        }

        [Fact]
        public void AChainsRssIsWhatMonteCarloDraws()
        {
            // a housing 50 mm wide holding two 20 mm parts and a 9.8 mm spacer: the gap left
            var stack = new ToleranceStack();
            stack.Dimensions.Add(new StackDimension { Name = "housing", Nominal = 0.050, Lower = 0, Upper = 0.1e-3 });
            stack.Dimensions.Add(new StackDimension { Name = "part 1", Nominal = 0.020, Lower = -0.05e-3, Upper = 0.05e-3, Direction = -1 });
            stack.Dimensions.Add(new StackDimension { Name = "part 2", Nominal = 0.020, Lower = -0.05e-3, Upper = 0.05e-3, Direction = -1 });
            stack.Dimensions.Add(new StackDimension { Name = "spacer", Nominal = 0.0098, Lower = -0.04e-3, Upper = 0.04e-3, Direction = -1, Distribution = "uniform" });
            double sigma = Math.Sqrt(Math.Pow(0.1e-3 / 6, 2) * 3 + Math.Pow(0.08e-3, 2) / 12);
            Assert.Equal(0.2e-3, stack.Nominal, 12);
            Assert.Equal(0.25e-3, stack.Mean, 12);
            Assert.Equal(0.06e-3, stack.WorstCase.Min, 12);   // the half-widths 0.05 + 0.05 + 0.05 + 0.04 mm off the middle
            Assert.Equal(0.44e-3, stack.WorstCase.Max, 12);
            Assert.Equal(sigma, stack.Sigma, 15);

            var gaps = stack.Sample(200000, 7);
            double mean = gaps.Average(), sd = Math.Sqrt(gaps.Sum(g => (g - mean) * (g - mean)) / (gaps.Length - 1));
            double limit = 0.2e-3, share = gaps.Count(g => g < limit) / (double)gaps.Length;
            _out.WriteLine($"gap {mean * 1e3:0.00000} mm (RSS {stack.Mean * 1e3:0.00000}), σ {sd * 1e6:0.000} µm (RSS {sigma * 1e6:0.000}), under 0.2 mm {share:0.0000} (normal {stack.ShareBelow(limit):0.0000})");
            Assert.InRange(mean / stack.Mean, 0.999, 1.001);
            Assert.InRange(sd / sigma, 0.99, 1.01);
            Assert.InRange(share - stack.ShareBelow(limit), -0.004, 0.004);

        }

        [Fact]
        public void ThePartsGrowFromTwentyDegrees()
        {
            var stack = new ToleranceStack();
            stack.Dimensions.Add(new StackDimension { Nominal = 0.1, Alpha = 12e-6, TemperatureC = 70 });   // steel, 50 K warmer
            stack.Dimensions.Add(new StackDimension { Nominal = 0.1, Alpha = 23e-6, TemperatureC = 70, Direction = -1 });   // aluminium
            Assert.Equal(0.1 * 12e-6 * 50 - 0.1 * 23e-6 * 50, stack.Mean, 15);   // −55 µm: the aluminium closes the gap
        }

        [Fact]
        public void ABushsIsoFitSetsTheClearanceTheWorldCloses()
        {
            var j = new WorldJoint { Kind = WorldJointKind.Hinge, Bearing = "bronze" };
            Assert.Equal(0.0025 * 0.008, WorldPhysics.FitClearance(j, 0.008), 15);   // the bush's usual 0.25 %
            j.Fit = "H7/g6";
            Assert.Equal(17e-6, WorldPhysics.FitClearance(j, 0.008), 12);   // (5 + 29) / 2 µm
            j.Fit = "H7/p6";
            Assert.Equal(-12e-6, WorldPhysics.FitClearance(j, 0.008), 12);   // p6 at Ø8: +15 … +24: a press fit
            Assert.Equal("H7/p6", WorldDocument.FromJson(new WorldDocument { Joints = { j } }.ToJson()).Joints.Single().Fit);
        }

        [Fact]
        public void TheApiGivesFitsAndChains()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string args)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            var fit = Ok("assembly.fit", "{\"size_mm\":8,\"fit\":\"H7/g6\",\"hole_material\":\"aluminium\",\"shaft_material\":\"steel\",\"hole_c\":20,\"shaft_c\":80}");
            _out.WriteLine(fit.ToJsonString());
            Assert.Equal(5, (double)fit["min_um"]!);
            Assert.Equal(29, (double)fit["max_um"]!);
            Assert.Equal("clearance", (string)fit["kind"]!);
            double grow = 8 * RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel").Alpha * 60 * 1000;   // µm the hot steel shaft grows
            Assert.Equal(5 - grow, (double)fit["at_temperature"]!["min_um"]!, 6);

            var chain = Ok("assembly.tolerance", "{\"dims\":[{\"nominal_mm\":8,\"class\":\"H7\"},{\"nominal_mm\":8,\"class\":\"g6\",\"direction\":-1}],\"runs\":20000}");
            _out.WriteLine(chain.ToJsonString());
            Assert.Equal(0.005, (double)chain["worst"]!["min_mm"]!, 9);
            Assert.Equal(0.029, (double)chain["worst"]!["max_mm"]!, 9);
            Assert.Equal(0, (double)chain["monte_carlo"]!["below_limit"]!);
            var bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"assembly.fit\",\"params\":{\"size_mm\":8,\"fit\":\"H7/x6\"}}")!)!;
            Assert.Equal("invalid_param", (string)bad["error"]!["data"]!["reason"]!);
        }
    }
}
