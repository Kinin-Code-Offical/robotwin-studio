using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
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
            Assert.Equal(10 * 6.894757e6, c[0][1], 3);

            var sn = MaterialFit.SnCsv("N;Sa (MPa)\n1000;500\n1e7;200\n");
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
    }
}
