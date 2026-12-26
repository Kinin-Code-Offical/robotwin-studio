using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [malzeme-editor] A project's own material: the fits of a measured stress–strain curve and an S-N curve, CSV reading,
    /// and the material reaching the solvers by its name (strength, density, heat, fatigue, contact as its base) and the file.
    /// </summary>
    public class ProjectMaterialTests
    {
        private readonly ITestOutputHelper _out;

        public ProjectMaterialTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A Ramberg–Osgood tension curve with 6061-T6's typical values (E 68.9 GPa, 0.2 % yield 276 MPa, tensile 310 MPa,
        /// n = 17, 12 % elongation): the fit finds E within 1 %, the yield within 2 %, the tensile strength and the
        /// elongation as they are.
        /// </summary>
        [Fact]
        public void StressStrainFitFindsModulusYieldAndStrength()
        {
            const double E = 68.9e9, Sy = 276e6, Su = 310e6, n = 17, Eb = 0.12;
            var pts = new List<(double, double)> { (0, 0) };
            for (int i = 1; i <= 60; i++)
            {
                double s = Su * i / 60;
                pts.Add((s / E + 0.002 * Math.Pow(s / Sy, n), s));
            }

            double last = pts[pts.Count - 1].Item1;
            for (int i = 1; i <= 8; i++) pts.Add((last + (Eb - last) * i / 8, Su));
            var fit = MaterialFit.StressStrain(pts)!;
            _out.WriteLine($"E {fit.E / 1e9:F2} GPa ({fit.LinearPoints} points straight), yield {fit.Yield / 1e6:F1} MPa, tensile {fit.Ultimate / 1e6:F1} MPa, " +
                           $"elongation {fit.Elongation:P1}, model RMS {fit.Rms / 1e6:F1} MPa");
            ValidationRecord.Row("mat.fit-e", 68.9, fit.E / 1e9, "GPa", 1, 1);
            ValidationRecord.Row("mat.fit-yield", 276, fit.Yield / 1e6, "MPa", 2, 1);
            Assert.InRange(fit.E, 0.99 * E, 1.01 * E);
            Assert.InRange(fit.Yield, 0.98 * Sy, 1.02 * Sy);
            Assert.Equal(Su, fit.Ultimate, 3);
            Assert.Equal(Eb, fit.Elongation, 9);
            Assert.True(fit.LinearPoints >= 5);
            Assert.True(fit.Rms < 0.05 * Su);
        }

        /// <summary>A brittle curve (straight to the break) yields at its top.</summary>
        [Fact]
        public void BrittleCurveYieldsAtItsTop()
        {
            var pts = Enumerable.Range(0, 11).Select(i => (i * 0.00007, i * 0.00007 * 70e9)).ToList();
            var fit = MaterialFit.StressStrain(pts)!;
            Assert.InRange(fit.E, 0.999999 * 70e9, 1.000001 * 70e9);
            Assert.Equal(fit.Ultimate, fit.Yield, 3);
            Assert.Null(MaterialFit.StressStrain(new[] { (0.0, 0.0), (0.001, 1e6) }));
        }

        /// <summary>Basquin points (σ'f 900 MPa, b −0.09) give their line back, and the fatigue life follows it.</summary>
        [Fact]
        public void BasquinFitGivesTheLineBackAndTheLifeFollowsIt()
        {
            var pts = new[] { 1e3, 1e4, 1e5, 1e6, 1e7 }.Select(nc => (nc, MaterialFit.BasquinAt(900e6, -0.09, nc))).ToList();
            var b = MaterialFit.Basquin(pts)!.Value;
            Assert.InRange(b.Coefficient, 0.999999 * 900e6, 1.000001 * 900e6);
            Assert.Equal(-0.09, b.Exponent, 9);
            Assert.True(b.RmsLog < 1e-9);

            var m = ProjectMaterial.From("ÇELİK", "Basquin " + Guid.NewGuid().ToString("N"));
            m.SN = pts.Select(p => new[] { p.Item1, p.Item2 }).ToList();
            m.EnduranceLimit = false;
            var s = m.ToStructural();
            double life = Fatigue.CyclesToFailure(s, MaterialFit.BasquinAt(900e6, -0.09, 1e5));
            _out.WriteLine($"σ'f {b.Coefficient / 1e6:F1} MPa, b {b.Exponent:F4}; life at the 10⁵-cycle amplitude {life:E3}");
            Assert.InRange(life, 0.999e5, 1.001e5);
            Assert.True(Fatigue.StrainLife(s, MaterialFit.BasquinAt(900e6, -0.09, 1e6) / s.E) > 1e5);   // the elastic part follows the fit too
        }

        /// <summary>CSV with decimal commas, percent strain and a unit in the header; a plain one with fractions and MPa.</summary>
        [Fact]
        public void CsvIsReadWithItsUnits()
        {
            var a = MaterialFit.StressStrainCsv("Uzama (%);Gerilme (MPa)\n0;0\n0,1;69\n0,4;250\n12;310\n");
            Assert.Equal(4, a.Count);
            Assert.Equal(0.001, a[1][0], 12);
            Assert.Equal(69e6, a[1][1], 3);
            Assert.Equal(0.12, a[3][0], 12);

            var b = MaterialFit.StressStrainCsv("0,0\n0.001,69\n0.12,310\n");
            Assert.Equal(0.12, b[2][0], 12);
            Assert.Equal(310e6, b[2][1], 3);

            var c = MaterialFit.StressStrainCsv("strain,stress ksi\n0.001,10\n");
            Assert.Equal(10 * 6894757.293168, c[0][1], 3);

            // [tablo-oku] a row with its thousands parted was dropped, a quoted heading's unit lost, a tab's decimal comma read as thousands
            foreach (string table in new[]
            {
                "Strain (%),Stress (MPa)\n0,0\n0.1,69\n12,\"1,310.5\"\n", "Strain (%);Stress (MPa)\n0;0\n0,1;69\n12;1.310,5\n", "\"Strain, %\",\"Stress, MPa\"\n0,0\n0.1,69\n12,1310.5\n",
                "Strain\tStress\n%\tMPa\n0\t0\n0,1\t69\n12\t1310,5\n", "Strain;Stress\n%;MPa\n0;0\n0,1;69\n12;1310,5\n", "strain stress/ksi\n0 0\n0.001 10.00760385\n0.12 190.07195\n",
                "# rig 4\n# Strain [-]  Stress [N/mm²]\n0 0\n0.001 69\n0.12 1310.5\n", "% Strain,Stress (GPa)\n0,0\n0.1,0.069\n12,1.3105\n", "Strain-%;Stress-MPa\n0;0\n0,1;69\n12;1310,5\n",
                "Strain (true);Stress (true)\n0;0\n0,001;69\n0,12;1310,5\n", "Strain [µε];Stress [kPa];Note\n0;0;start\n1000;69000;yield\n120000;1310500;\n", "Strain % (gauge 2);MPa\n0;0\n0,1;69\n12;1310,5\n"
            })
            {
                var r = MaterialFit.StressStrainCsv(table);
                Assert.True(r.Count == 3 && Math.Abs(r[1][0] - 0.001) < 1e-12 && Math.Abs(r[2][0] - 0.12) < 1e-12 && Math.Abs(r[1][1] - 69e6) < 1 && Math.Abs(r[2][1] - 1310.5e6) < 200,
                    table + string.Join(" | ", r.Select(x => x[0] + " " + x[1])));
            }

            Assert.Empty(MaterialFit.StressStrainCsv("Strain (%);Stress (t/ft²)\n0;0\n0,1;69\n12;310\n"));   // not read as MPa
            Assert.Empty(MaterialFit.StressStrainCsv("Extension (mm);Stress (MPa)\n0;0\n0,1;69\n12;310\n"));

            var hot = MaterialFit.TemperatureCsv("T (K),E (GPa),Yield (ksi)\n293.15,69,40\n473.15,55.2,20\n", 69e9, 40 * 6894757.293168);
            Assert.Equal(200, hot[1][0], 9);
            Assert.Equal(0.5, hot[1][2], 9);
            Assert.Equal(20, MaterialFit.TemperatureCsv("T_F;E;Yield\n68;69;276\n392;55;103\n", 69e9, 276e6)[0][0], 9);

            var sn = MaterialFit.SnCsv("N;Sa (MPa)\n1000;500\n1e7;200\n");
            var parted = MaterialFit.SnCsv("Cycles,\"Amplitude, MPa\"\n\"1,000\",500\n\"10,000,000\",200\n");
            Assert.Equal(sn.SelectMany(r => r), parted.SelectMany(r => r));
            Assert.Equal(1e7, sn[1][0], 3);
            Assert.Equal(200e6, sn[1][1], 3);

            var t = MaterialFit.TemperatureCsv("T;E (GPa);Akma (MPa)\n20;69;276\n200;55,2;103,5\n", 69e9, 276e6);
            Assert.Equal(0.8, t[1][1], 9);
            Assert.Equal(0.375, t[1][2], 9);
        }

        /// <summary>
        /// A project material made from steel, edited: the solvers asking for its name get its strength, density and
        /// heat; contact, damping and conduction stay steel's; a library name is never taken; the file keeps it.
        /// </summary>
        [Fact]
        public void ProjectMaterialReachesTheSolversByItsName()
        {
            string name = "Test çeliği " + Guid.NewGuid().ToString("N").Substring(0, 8);
            var m = ProjectMaterial.From("ÇELİK", name);
            m.E = 210e9;
            m.Yield = 355e6;
            m.Ultimate = 490e6;
            m.Density = 7900;
            m.SpecificHeat = 470;
            m.Temperature = new List<double[]> { new[] { 20.0, 1, 1 }, new[] { 400.0, 0.8, 0.6 } };
            UserMaterials.Use(new[] { m });

            var s = StructuralMaterial.For(name);
            Assert.Equal(name, s.Name);
            Assert.Equal(210e9, s.E);
            Assert.Equal(355e6, s.Yield);
            Assert.Equal(0.9, s.ModulusFactor(210), 9);
            Assert.Equal(0.8, s.YieldFactor(210), 9);
            Assert.Equal(7900, MechatronicSystem.DensityOf(name));
            Assert.Equal(470, s.SpecificHeatAt(20));
            Assert.Equal("steel", Materials.Canonical(name));
            Assert.Equal(Materials.Pair("steel", "wood").KineticFriction, Materials.Pair(name, "wood").KineticFriction);
            Assert.Equal(StructuralMaterial.LossFactorOf("ÇELİK"), StructuralMaterial.LossFactorOf(name));
            Assert.Equal(WorldPhysics.ElectricalConductivity("ÇELİK"), WorldPhysics.ElectricalConductivity(name));
            Assert.False(MechatronicSystem.IsPrinted(name));
            Assert.True(StructuralMaterial.IsKnown(name));
            Assert.False(StructuralMaterial.IsLibrary(name));

            // a library name or spelling is never a project material's
            var taken = ProjectMaterial.From("PLA", "Çelik");
            taken.E = 1;
            UserMaterials.Use(new[] { taken });
            Assert.Equal(200e9, StructuralMaterial.For("ÇELİK").E);
            Assert.Equal(200e9, StructuralMaterial.For("steel").E);

            // the world's file keeps it and makes it known again
            var w = new WorldDocument { Title = "malzeme" };
            var copy = m.Copy();
            copy.Name = name + " b";
            copy.E = 190e9;
            w.Materials = new List<ProjectMaterial> { copy };
            w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), copy.Name);
            string json = w.ToJson();
            UserMaterials.Use(new[] { new ProjectMaterial { Name = copy.Name, Base = "ÇELİK", E = 1e9 } });   // changed meanwhile
            var back = WorldDocument.FromJson(json);
            Assert.Single(back.Materials!);
            Assert.Equal(190e9, StructuralMaterial.For(copy.Name).E);
            Assert.Equal(2, back.Materials![0].Temperature!.Count);
        }

        /// <summary>[malzeme-yogunluk] No field stays behind: each one changed alone changes what the solvers are given (the density did not).</summary>
        [Fact]
        public void EveryFieldReachesTheSolvers()
        {
            string Solvers(ProjectMaterial m)
            {
                var s = m.ToStructural();
                var values = typeof(StructuralMaterial).GetProperties().Where(p => p.CanWrite && p.GetIndexParameters().Length == 0)
                    .Select(p => p.Name + "=" + JsonSerializer.Serialize(p.GetValue(s), p.PropertyType, new JsonSerializerOptions { IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
                return string.Join(";", values) + ";" + s.ModulusFactor(150).ToString("R", CultureInfo.InvariantCulture) + ";" + s.YieldFactor(150).ToString("R", CultureInfo.InvariantCulture);
            }

            string was = Solvers(ProjectMaterial.From("ÇELİK", "Deneme"));
            foreach (var p in typeof(ProjectMaterial).GetProperties().Where(p => p.CanWrite))
            {
                var m = ProjectMaterial.From("ÇELİK", "Deneme");
                if (p.Name is nameof(ProjectMaterial.Crushes) or nameof(ProjectMaterial.Weibull))
                {
                    // (of one that breaks without flowing alone: BrittleStrengthTests, PieceStrengthTests)
                    m = ProjectMaterial.From("CAM", "Deneme");
                    was = Solvers(m);
                    p.SetValue(m, (double)p.GetValue(m)! * 1.25);
                    Assert.True(Solvers(m) != was, p.Name + " changes nothing the solvers read");
                    was = Solvers(ProjectMaterial.From("ÇELİK", "Deneme"));
                    continue;
                }

                if (p.PropertyType == typeof(double)) p.SetValue(m, (double)p.GetValue(m)! * 1.25);
                else if (p.PropertyType == typeof(bool)) p.SetValue(m, !(bool)p.GetValue(m)!);
                else if (p.Name == nameof(ProjectMaterial.Name)) m.Name = "Deneme 2";
                else if (p.Name == nameof(ProjectMaterial.Base)) m.Base = "ALÜMİNYUM";
                else if (p.Name == nameof(ProjectMaterial.StressStrain)) m.StressStrain = new List<double[]> { new[] { 0.0, 0 }, new[] { 0.001, 2e8 }, new[] { 0.2, 4e8 } };
                else if (p.Name == nameof(ProjectMaterial.SN)) m.SN = new List<double[]> { new[] { 1e3, 4e8 }, new[] { 1e6, 1e8 } };
                else if (p.Name == nameof(ProjectMaterial.Temperature)) m.Temperature = new List<double[]> { new[] { 20.0, 1, 1 }, new[] { 200.0, 0.5, 0.4 } };
                else Assert.Fail("a new field, " + p.Name + ": give it a value here");
                Assert.True(Solvers(m) != was, p.Name + " changes nothing the solvers read");
            }
        }

        /// <summary>[malzeme-yogunluk] A bar's natural frequency falls with the root of its own material's density.</summary>
        [Fact]
        public void ABarsFrequencyFollowsItsDensity()
        {
            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            var light = ProjectMaterial.From("PLA", "Hafif " + id);
            var heavy = ProjectMaterial.From("PLA", "Ağır " + id);
            light.Density = 1240;
            heavy.Density = 7000;
            UserMaterials.Use(new[] { light, heavy });

            using var api = new ApiSession();
            System.Text.Json.Nodes.JsonNode Call(string method, string p)
            {
                var r = System.Text.Json.Nodes.JsonNode.Parse(api.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Call("model.new", "{}");
            Call("model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":200,\"y\":20,\"z\":10}}]}");
            double First(string material) => (double)Call("part.random_vibration",
                "{\"fixed\":\"-x\",\"psd\":[[5,0.001],[2000,0.001]],\"axis\":\"z\",\"modes\":3,\"element_size\":5,\"material\":\"" + material + "\"}")["frequencies"]![0]!;
            double f1 = First(light.Name), f2 = First(heavy.Name);
            double beam = 1.8751 * 1.8751 / (2 * Math.PI) * Math.Sqrt(3.5e9 * 0.01 * 0.01 / 12 / 1240) / (0.2 * 0.2);   // Euler–Bernoulli, clamped and free
            Assert.InRange(f1, beam * 0.97, beam * 1.03);
            Assert.Equal(Math.Sqrt(7000.0 / 1240), f1 / f2, 4);
        }

        /// <summary>[malzeme-yogunluk] A material weighs one thing, in a body and in an analysis (ABS and brass had two densities).</summary>
        [Fact]
        public void AMaterialHasOneDensity()
        {
            foreach (string name in StructuralMaterial.Names) Assert.Equal((name, MechatronicSystem.DensityOf(name)), (name, StructuralMaterial.Library(name).Density));
        }
    }
}
