using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Pcb;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yorulma-omur] A part shaken randomly at its held face: a cantilever's stress at its middle under a flat base PSD is its
    /// first mode's closed form, σ_rms = E·c·φ''·Γ·√(G_a/(8ζω³)) (Euler–Bernoulli's mass-normalised mode: Γ = 0.7830·√(ρAL),
    /// φ'' from its shape), and its life is finite and shortest where its stress is highest.
    /// </summary>
    public sealed class RandomVibrationTests
    {
        private readonly ITestOutputHelper _out;

        public RandomVibrationTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [gevrek-yorulma] The plane whose normal stress varies most, of modes that go each their own way: one that pulls along any line is felt across that line as it is, a shear as itself (von
        /// Mises: √3 times), two pulls square to one another and unrelated as either alone (√2 times); and no direction of 40 000 feels more than the one found, whatever the modes.
        /// </summary>
        [Fact]
        public void ABrittlePartIsJudgedAcrossThePlaneThatIsPulledMost()
        {
            double[] Pull(Vec3 n, double s) => new[] { n.X * n.X * s, n.Y * n.Y * s, n.Z * n.Z * s, n.X * n.Y * s, n.Y * n.Z * s, n.Z * n.X * s };
            double[][,] Moments(params double[] own)
            {
                var all = new double[4][,];
                for (int p = 0; p < 4; p++)
                {
                    all[p] = new double[own.Length, own.Length];
                    for (int i = 0; i < own.Length; i++) all[p][i, i] = own[i] * Math.Pow(100, p);
                }

                return all;
            }

            double Rms(double[][] modes, params double[] own) => Math.Sqrt(RandomVibration.WorstPlane(modes, Moments(own), 0).M0);
            Assert.Equal(3e6, Rms(new[] { Pull(new Vec3(1, 2, -3).Normalized(), 3e6) }, 1), 3e6 * 1e-7);
            Assert.Equal(3e6, Rms(new[] { new[] { 0, 0, 0, 0, 3e6, 0 } }, 1), 3e6 * 1e-7);
            Assert.Equal(3e6, Rms(new[] { Pull(Vec3.UnitX, 3e6), Pull(Vec3.UnitY, 3e6) }, 1, 1), 3e6 * 1e-7);

            var rng = new Random(4);
            double worst = 0;
            for (int trial = 0; trial < 40; trial++)
            {
                var modes = Enumerable.Range(0, 1 + trial % 4).Select(_ => Enumerable.Range(0, 6).Select(_ => (rng.NextDouble() - 0.5) * 1e6).ToArray()).ToArray();
                double found = Rms(modes, modes.Select(_ => 1.0).ToArray()), most = 0;
                for (int k = 0; k < 40000; k++)
                {
                    double z = (k + 0.5) / 40000, turn = k * Math.PI * (3 - Math.Sqrt(5)), r = Math.Sqrt(1 - z * z);
                    double x = r * Math.Cos(turn), y = r * Math.Sin(turn);
                    double sum = modes.Sum(s => Math.Pow(s[0] * x * x + s[1] * y * y + s[2] * z * z + 2 * (s[3] * x * y + s[4] * y * z + s[5] * z * x), 2));
                    most = Math.Max(most, Math.Sqrt(sum));
                }

                worst = Math.Max(worst, most / found);
            }

            _out.WriteLine($"the most any of 40 000 directions feels over the one found: {worst:0.000000}");
            Assert.InRange(worst, 0.999, 1 + 1e-6);
        }

        /// <summary>[gevrek-yorulma] A glass strip shaken at its root lives as its bending says, by its one pulled fibre: the same life as by von Mises, to what the root's held face adds.</summary>
        [Fact]
        public void AGlassStripShakenWearsWhereItBends()
        {
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", 100);
            spec.Set("y", 20);
            spec.Set("z", 4);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(50, 10, 2));
            int root = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X < -0.99);
            var study = new PartStudy { Material = "CAM", ElementSize = 2 };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            var r = RandomVibration.Run(part, study, new List<(double, double)> { (20, 0.5), (1000, 0.5) }, Vec3.UnitZ, 4, 0.02);
            int node = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - new Vec3(0.03, 0.01, 0.004)).Length).First();
            var (k, c) = SpectralFatigue.SnLine(StructuralMaterial.For("CAM"));
            _out.WriteLine($"rms {r.RmsStress[node] / 1e6:0.00} MPa at 30 mm, life {r.LifeHours[node]:e2} h; highest {r.RmsStress[r.HighestNode] / 1e6:0.0} MPa, shortest {r.LifeHours[r.WorstNode]:e2} h");
            // (one mode answers: its stress is narrow in frequency, and its damage Rayleigh's)
            double f = r.CrossingRate[node], m0 = r.RmsStress[node] * r.RmsStress[node];
            double narrow = SpectralFatigue.RayleighDamageRate(new[] { 0.999 * f, f, 1.001 * f }, new[] { 0, m0 / (0.001 * f), 0 }, k, c);
            _out.WriteLine($"narrow band: {1 / narrow / 3600:e2} h");
            Assert.InRange(r.LifeHours[node] * narrow * 3600, 0.75, 1.33);
        }

        [Fact]
        public void ACantileverShakenAtItsRootHasItsFirstModesStress()
        {
            const double len = 200, b = 20, t = 4, zeta = 0.02, g2 = 0.04;   // mm; flat 0.04 g²/Hz from 20 to 200 Hz
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", len);
            spec.Set("y", b);
            spec.Set("z", t);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(len / 2, b / 2, t / 2));
            int root = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X < -0.99);
            var study = new PartStudy { Material = "ALÜMİNYUM", ElementSize = 2 };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            var psd = new List<(double, double)> { (20, g2), (200, g2) };
            var one = RandomVibration.Run(part, study, psd, Vec3.UnitZ, 1, zeta);

            // the closed form at the middle's top fibre, with the mesh's own first frequency
            var mat = StructuralMaterial.For("ALÜMİNYUM");
            double beta = 1.8751040687, sigma = 0.7340955137, l = len / 1000, c = t / 2000, x = l / 2;
            double bx = beta * x / l;
            double y2 = (beta / l) * (beta / l) * (Math.Cosh(bx) + Math.Cos(bx) - sigma * (Math.Sinh(bx) + Math.Sin(bx)));
            double w = 2 * Math.PI * one.Frequencies[0], ga = g2 * RandomVibration.G0 * RandomVibration.G0;
            double closed = mat.E * c * y2 * 0.7830 * Math.Sqrt(ga / (8 * zeta * w * w * w));
            int node = Enumerable.Range(0, one.Nodes.Length).OrderBy(i => (one.Nodes[i] - new Vec3(x, b / 2000, t / 1000)).Length).First();
            double fe = one.RmsStress[node];
            double eb = beta * beta / (2 * Math.PI) * (t / 1000) / (l * l) * Math.Sqrt(mat.E / (12 * mat.Density));
            _out.WriteLine($"f1 {one.Frequencies[0]:F2} Hz (Euler–Bernoulli {eb:F2}); mass share {one.MassShares[0]:P1} (0.613); g_rms {one.Grms:F3}; σ_rms at the middle {fe / 1e6:F3} MPa, closed form {closed / 1e6:F3} ({fe / closed - 1:P1})");
            Assert.InRange(fe / closed, 0.96, 1.04);
            Assert.InRange(one.MassShares[0], 0.60, 0.625);   // a cantilever's first mode moves 61.3 % of its mass
            Assert.Equal(Math.Sqrt(g2 * 180), one.Grms, 9);

            // with more modes: the second is out of the band, so the middle's stress hardly changes; the life is finite and
            // shortest where the stress is highest, at the root
            var six = RandomVibration.Run(part, study, psd, Vec3.UnitZ, 6, zeta);
            _out.WriteLine($"six modes: σ_rms at the middle {six.RmsStress[node] / 1e6:F3} MPa; highest {six.RmsStress[six.HighestNode] / 1e6:F2} MPa at x = {six.Nodes[six.HighestNode].X * 1000:F0} mm; life {six.LifeHours[six.WorstNode]:E3} h at x = {six.Nodes[six.WorstNode].X * 1000:F0} mm");
            Assert.InRange(six.RmsStress[node] / fe, 0.99, 1.05);
            Assert.True(double.IsFinite(six.LifeHours[six.WorstNode]) && six.LifeHours[six.WorstNode] > 0);
            Assert.True(six.Nodes[six.WorstNode].X < 0.03, "the root wears first");
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AChipResistorsJointsLastAsEngelmaierSays()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"Lehim\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"res-220-0805\"},{\"op\":\"add_part\",\"part\":\"led5-red\"},"
                + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED\"},{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            Ok(s, "pcb.layout");
            var r = Ok(s, "board.solder_life", "{\"delta_t_c\":100,\"mean_c\":25,\"cycles_per_day\":2}");
            var part = Assert.Single((JsonArray)r["parts"]!)!;
            Assert.Equal("R1", (string)part["ref"]!);
            var fp = FootprintLibrary.Get("R0805")!;
            double half = Math.Abs(fp.Pads[0].X - fp.Pads[1].X) / 2 + Math.Abs(fp.Pads[0].Y - fp.Pads[1].Y) / 2;
            double strain = half * 1e-3 * 9.5e-6 * 100 / 0.1e-3;
            double c = -0.442 - 6e-4 * 25 + 1.74e-2 * Math.Log(3);
            double cycles = 0.5 * Math.Pow(strain / (2 * 0.325), 1 / c);
            _out.WriteLine($"R1: L_D {(double)part["l_d_mm"]!:F3} mm, Δγ {(double)part["strain"]!:F5} (hand {strain:F5}), N_f {(double)part["cycles"]!:F0} (hand {cycles:F0}), {(double)part["years"]!:F1} years at 2 a day");
            Assert.Equal(half, (double)part["l_d_mm"]!, 9);
            Assert.Equal(9.5, (double)part["delta_alpha_ppm"]!, 9);
            Assert.Equal(cycles, (double)part["cycles"]!, 6);
            Assert.Contains(((JsonArray)r["skipped"]!).Select(x => (string)x!), x => x == "D1" || x == "BT1");
        }
    }
}
