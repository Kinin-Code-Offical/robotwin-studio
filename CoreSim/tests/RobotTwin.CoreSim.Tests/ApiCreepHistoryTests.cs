using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sunme] Creep under a load that changes and in a temperature field: a PLA bar pulled for 50 h and let go keeps the
    /// creep strain it had at 50 h (the closed form there), its stress gone and its elastic stretch back; held at 60 °C at
    /// both ends it creeps at the law's Arrhenius coefficient for 60 °C, as the same bar does at a uniform 60 °C.
    /// </summary>
    public sealed class ApiCreepHistoryTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCreepHistoryTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Arr(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        private const string Setup = "\"fixed\":\"-x\",\"load\":\"+x\",\"force\":[500,0,0],\"material\":\"PLA\",\"element_size\":5,\"probe\":[0,0,5]";

        [Fact]
        public void ABarLetGoKeepsItsCreepAndGivesBackItsStretch()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");
            var r = Ok(s, "part.creep", "{" + Setup + ",\"A\":1.6e-7,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":12,\"load_history\":[[0,1],[50,0]]}");
            var times = Arr(r["times"]!);
            var strain = Arr(r["creep_strain"]!);
            var stress = Arr(r["stress"]!);
            var disp = Arr(r["displacement"]!);
            var law = new NortonBailey(StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), 3, -0.5);
            double at50 = law.StrainAt(5e6, 50 * 3600);
            int loaded = Enumerable.Range(0, times.Length).Last(k => times[k] < 50);
            _out.WriteLine($"{times[loaded]:F2} h: strain {strain[loaded]:E4}, σ {stress[loaded]:F3} MPa, u {disp[loaded]:F5} mm; {times[^1]:F0} h: strain {strain[^1]:E4} (closed form at 50 h {at50:E4}), σ {stress[^1]:F4} MPa, u {disp[^1]:F5} mm");
            Assert.InRange(strain[^1] / at50, 0.98, 1.02);   // the creep strain stays where the load left it
            Assert.InRange(Math.Abs(stress[^1]), 0, 0.02);   // no load, no stress
            Assert.InRange(stress[loaded], 4.95, 5.05);
            // the middle (50 mm from the clamp) moves back by its elastic stretch σ·L/E; the creep stays
            double elastic = 5e6 / StructuralMaterial.For("PLA").E * 50;
            double loadedCreep = law.StrainAt(5e6, times[loaded] * 3600) * 50;
            Assert.InRange((disp[loaded] - loadedCreep - elastic) / elastic, -0.05, 0.05);
            Assert.InRange((disp[^1] - at50 * 50) / (at50 * 50), -0.05, 0.05);   // the clamp holds the bar's end from narrowing: a little less
        }

        [Fact]
        public void AViscoelasticBarCreepsAsAStandardLinearSolid()
        {
            // E∞ 1000 MPa beside one arm 2000 MPa, τ 100 s: J(t) = 1/E∞ − E1/(E0·E∞)·e^(−t·E∞/(E0·τ))
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");
            var r = Ok(s, "part.viscoelastic", "{" + Setup + ",\"prony\":{\"e_inf_mpa\":1000,\"arms\":[[2000,100]]},\"seconds\":2000,\"frames\":8}");
            var times = Arr(r["times"]!);
            var j = Arr(r["compliance"]!);
            var u = Arr(r["displacement"]!);
            for (int k = 0; k < times.Length; k++)
            {
                double closed = 1.0 / 1000 - 2000.0 / (3000 * 1000) * Math.Exp(-times[k] * 1000 / (3000 * 100.0));
                _out.WriteLine($"{times[k],8:F2} s: J {j[k]:E5} 1/MPa (closed form {closed:E5}), u {u[k]:F5} mm (σ·L·J {5 * 50 * closed:F5})");
                Assert.InRange(j[k] / closed, 0.999, 1.001);
                Assert.InRange(u[k] / (5 * 50 * closed), 0.95, 1.05);   // the middle of the bar: σ·L·J, the clamp's narrowing aside
            }

            Assert.Equal(3000, (double)r["instant_mpa"]!, 9);
        }

        [Fact]
        public void CreepAndFatigueAddUpByLarsonMillerAndTheSnLine()
        {
            // 5 MPa for 100 h at 200 °C; rupture LMP 12000 at 1 MPa, 10000 at 10: at 5 MPa LMP 10602, t_r = 10^(LMP/T − 20) h
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");
            var r = Ok(s, "part.creep", "{" + Setup.Replace("PLA", "ALÜMİNYUM") + ",\"A\":1.6e-9,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":8,\"celsius\":200,\"creep_fatigue\":{\"lmp\":[[1,12000],[10,10000]],\"cycles\":1000,\"at\":[0,0,5]}}");
            var cf = r["creep_fatigue"]!;
            double lmp = 12000 - 2000 * Math.Log10(5), rupture = Math.Pow(10, lmp / 473.15 - 20);
            var al = StructuralMaterial.For("ALÜMİNYUM");
            double amp = 2.5e6, nf = Fatigue.CyclesToFailure(al, amp / (1 - amp / al.Ultimate));
            _out.WriteLine($"creep {(double)cf["creep"]!:F4} (100 h / {rupture:F1} h = {100 / rupture:F4}), fatigue {(double)cf["fatigue"]!:E3} (1000 / {nf:E3}), total {(double)cf["total"]!:F4}");
            Assert.InRange((double)cf["creep"]! / (100 / rupture), 0.98, 1.02);   // the bar's middle: 5 MPa
            Assert.Equal((double)cf["creep"]! + (double)cf["fatigue"]!, (double)cf["total"]!, 12);
            Assert.True((bool)cf["holds"]!);
        }

        [Fact]
        public void ABarHeldAtATemperatureCreepsAtItsArrheniusRate()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10},\"infill\":1}]}");
            const string law = "\"A\":1.6e-7,\"n\":3,\"m\":-0.5,\"hours\":100,\"frames\":4,\"q\":30,\"reference_c\":20";
            var held = Ok(s, "part.creep", "{" + Setup + "," + law + ",\"temperatures\":[{\"faces\":\"-x\",\"celsius\":60},{\"faces\":\"+x\",\"celsius\":60}]}");
            var uniform = Ok(s, "part.creep", "{" + Setup + "," + law + ",\"celsius\":60}");
            var nb = new NortonBailey(StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), 3, -0.5, 30000, 293.15);
            double expected = nb.StrainAt(5e6, 100 * 3600, 333.15);
            double h = Arr(held["creep_strain"]!)[^1], u = Arr(uniform["creep_strain"]!)[^1];
            _out.WriteLine($"faces held at 60 °C: {h:E4}; uniform 60 °C {u:E4}; closed form {expected:E4} (Arrhenius ×{nb.CoefficientAt(333.15) / nb.A:F3})");
            Assert.InRange(h / expected, 0.98, 1.02);
            Assert.InRange(h / u, 0.995, 1.005);
        }
    }
}
