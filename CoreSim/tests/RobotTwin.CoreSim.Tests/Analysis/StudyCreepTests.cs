using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [sunme] A creep study's data (docs/gelistirici/tasarim/sunme-calismasi.md): a law given for MPa and hours creeps the
    /// same as its SI form; the pre-check names each missing or wrong value; the study keeps its law through a clone and a
    /// model file.
    /// </summary>
    public class StudyCreepTests
    {
        private static (PolyMesh Bar, int Root, int Tip) Bar()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int root = -1, tip = -1;
            for (int f = 0; f < bar.Faces.Count; f++)
            {
                var n = bar.FaceNormal(f);
                if (n.X < -0.9) root = f;
                if (n.X > 0.9) tip = f;
            }

            return (bar, root, tip);
        }

        private static StudyCreep Law() => new StudyCreep { A = StudyCreep.FromMegapascalHours(2e-9, 4.5, -0.4), N = 4.5, M = -0.4, Celsius = 40, Hours = 500 };

        [Theory]
        [InlineData(2e-9, 4.5, -0.4, 20, 100)]
        [InlineData(3e-12, 1, 0, 5, 1)]
        [InlineData(7e-6, 2.2, -0.8, 35, 1e4)]
        public void ALawInMegapascalsAndHoursCreepsAsItsSiForm(double a, double n, double m, double mpa, double hours)
        {
            double byHand = a * Math.Pow(mpa, n) * Math.Pow(hours, m + 1) / (m + 1);
            var law = new StudyCreep { A = StudyCreep.FromMegapascalHours(a, n, m), N = n, M = m }.Law();
            double si = law.StrainAt(mpa * 1e6, hours * 3600);
            Assert.InRange(si / byHand, 1 - 1e-12, 1 + 1e-12);
            Assert.InRange(StudyCreep.ToMegapascalHours(StudyCreep.FromMegapascalHours(a, n, m), n, m) / a, 1 - 1e-12, 1 + 1e-12);
        }

        [Fact]
        public void TheLawTakesItsTemperatureFromCelsius()
        {
            var c = Law();
            c.ActivationEnergy = 90e3;
            c.ReferenceCelsius = 23;
            var law = c.Law();
            Assert.Equal(23 + 273.15, law.ReferenceK, 9);
            double expected = c.A * Math.Exp(-90e3 / NortonBailey.GasConstant * (1 / (40 + 273.15) - 1 / (23 + 273.15)));
            Assert.InRange(law.CoefficientAt(c.Kelvin) / expected, 1 - 1e-12, 1 + 1e-12);
            Assert.Equal(500 * 3600.0, c.Seconds);
        }

        public static IEnumerable<object[]> Faults() => new[]
        {
            new object[] { new Action<StudyCreep>(c => c.A = 0), "Sünme yasası yok." },
            new object[] { new Action<StudyCreep>(c => c.A = double.NaN), "Sünme yasası yok." },
            new object[] { new Action<StudyCreep>(c => c.N = 0.5), "Sünme üssü n geçersiz." },
            new object[] { new Action<StudyCreep>(c => c.M = -1), "Sünme zaman üssü m geçersiz." },
            new object[] { new Action<StudyCreep>(c => c.M = 0.2), "Sünme zaman üssü m geçersiz." },
            new object[] { new Action<StudyCreep>(c => c.ActivationEnergy = -1), "Sünme etkinleşme enerjisi geçersiz." },
            new object[] { new Action<StudyCreep>(c => c.ActivationEnergy = 80e3), "Sünmede referans sıcaklığı yok." },
            new object[] { new Action<StudyCreep>(c => c.Hours = 0), "Sünme süresi yok." },
            new object[] { new Action<StudyCreep>(c => c.Celsius = -300), "Sünme sıcaklığı geçersiz." },
        };

        [Theory]
        [MemberData(nameof(Faults))]
        public void ThePreCheckNamesEachFault(Action<StudyCreep> spoil, string message)
        {
            var (bar, root, tip) = Bar();
            var study = new PartStudy { Kind = PartStudy.Creep, Material = "PLA", CreepLaw = Law() };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = 50, X = 1, Y = 0, Z = 0 });
            Assert.True(PartStudyRunner.Check(bar, study).Ready);

            spoil(study.CreepLaw!);
            var check = PartStudyRunner.Check(bar, study);
            Assert.Equal(new[] { message }, check.Errors.ToArray());
        }

        [Fact]
        public void ACreepStudyWithoutALawDoesNotRunAndAHotOneIsWarned()
        {
            var (bar, root, tip) = Bar();
            var study = new PartStudy { Kind = PartStudy.Creep, Material = "PLA" };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = 50, X = 1, Y = 0, Z = 0 });
            Assert.Contains("Sünme yasası yok.", PartStudyRunner.Check(bar, study).Errors);

            study.CreepLaw = Law();
            study.CreepLaw.Celsius = StructuralMaterial.For("PLA").GlassTransition + 5;
            var hot = PartStudyRunner.Check(bar, study);
            Assert.True(hot.Ready);
            Assert.Contains("Sünme sıcaklığı camsı geçişin üstünde.", hot.Warnings);

            // a static study does not ask for a law
            study.Kind = PartStudy.Static;
            study.CreepLaw = null;
            Assert.True(PartStudyRunner.Check(bar, study).Ready);
        }

        [Fact]
        public void TheLawGoesThroughACloneAndAModelFile()
        {
            var study = new PartStudy { Name = "Sünme 1", Kind = PartStudy.Creep, CreepLaw = Law() };
            study.CreepLaw.ActivationEnergy = 90e3;
            study.CreepLaw.ReferenceCelsius = 23;

            var copy = study.Clone();
            Assert.NotSame(study.CreepLaw, copy.CreepLaw);
            copy.CreepLaw!.Hours = 1;
            Assert.Equal(500, study.CreepLaw.Hours);

            var doc = new ModelDocument { Studies = new List<PartStudy> { study, new PartStudy() } };
            var back = ModelDocument.FromJson(doc.ToJson()).Studies!;
            var c = back[0].CreepLaw!;
            Assert.Equal(PartStudy.Creep, back[0].Kind);
            Assert.Equal(study.CreepLaw.A, c.A);
            Assert.Equal((4.5, -0.4, 90e3, 23.0, 40.0, 500.0, 20), (c.N, c.M, c.ActivationEnergy, c.ReferenceCelsius!.Value, c.Celsius, c.Hours, c.Frames));
            Assert.Null(back[1].CreepLaw);
        }

        [Fact]
        public void AStudyFillsItselfFromAMaterialsMeasuredLaw()
        {
            var mat = StructuralMaterial.For("PLA");
            Assert.Null(StudyCreep.From(mat));
            mat.Creep = new NortonBailey(1e-30, 3, -0.3, 70e3, 296.15);
            var c = StudyCreep.From(mat)!;
            Assert.Equal((1e-30, 3.0, -0.3, 70e3), (c.A, c.N, c.M, c.ActivationEnergy));
            Assert.Equal(23, c.ReferenceCelsius!.Value, 9);
            Assert.Empty(StudyCreep.Faults(c));
            Assert.Null(StructuralMaterial.For("PLA").Creep);   // the library's own stays without one
        }
    }
}
