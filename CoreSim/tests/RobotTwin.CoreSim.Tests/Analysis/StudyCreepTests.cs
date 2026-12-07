using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [sunme] A creep study's data (docs/gelistirici/tasarim/sunme-calismasi.md): a law given for MPa and hours creeps the
    /// same as its SI form; the pre-check names each missing or wrong value; the study keeps its law through a clone and a
    /// model file; a bar pulled for 1000 h creeps Norton–Bailey's closed form at every moment, cold and warm.
    /// </summary>
    public class StudyCreepTests
    {
        private readonly ITestOutputHelper _out;

        public StudyCreepTests(ITestOutputHelper output) => _out = output;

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

        /// <summary>
        /// The bar held on three faces as planes of symmetry (the root along X, a side along Y, the bottom along Z) carries
        /// the end's pull as a uniform uniaxial stress σ = F/A.
        /// </summary>
        private static PartStudy Pulled(PolyMesh bar, double newtons, StudyCreep law)
        {
            int Face(Func<Vec3, bool> facing) => Enumerable.Range(0, bar.Faces.Count).First(f => facing(bar.FaceNormal(f)));
            var study = new PartStudy { Kind = PartStudy.Creep, Material = "PLA", ElementSize = 5, CreepLaw = law };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.X < -0.9) }, X = true, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.Y < -0.9) }, X = false, Y = true, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.Z < -0.9) }, X = false, Y = false, Z = true });
            study.Loads.Add(new StudyLoad { Faces = { Face(n => n.X > 0.9) }, Kind = StudyLoad.Force, Magnitude = newtons, X = 1, Y = 0, Z = 0 });
            return study;
        }

        [Theory]
        [InlineData(23, 0)]
        [InlineData(40, 90e3)]
        public void ABarUnderAConstantPullCreepsItsClosedFormAtEveryMoment(double celsius, double q)
        {
            // 10 MPa in a 10 × 10 mm PLA bar; a law creeping about 1 % in 1000 h at 23 °C (n 3, m −0.5)
            var (bar, _, _) = Bar();
            var law = new StudyCreep { A = StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), N = 3, M = -0.5, ActivationEnergy = q, ReferenceCelsius = 23, Celsius = celsius, Hours = 1000, Frames = 6 };
            var study = Pulled(bar, 1000, law);
            var seen = new List<double>();
            var r = PartStudyRunner.Run(bar, study, fraction: seen.Add);

            double sigma = 10e6, l = 0.1, e = StructuralMaterial.For("PLA").AtTemperature(celsius).E;
            var core = law.Law();
            Assert.Equal(PartStudy.Creep, r.Kind);
            Assert.Equal(7, r.CreepTimes.Length);
            Assert.Equal(0, r.CreepTimes[0]);
            Assert.InRange(r.CreepTimes[^1] / (1000 * 3600.0), 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(r.CreepTimes[1] / 3600.0, 0.999, 1.001);   // the first moment a thousandth of the time
            Assert.True(seen.Count > 0 && seen.Zip(seen.Skip(1), (a, b) => b >= a).All(x => x) && Math.Abs(seen[^1] - 1) < 1e-9);

            // the middle plane's stretch and the middle's point (away from the end, where the pull shared equally among the face's
            // nodes is not yet a uniform stress), and the end face's mean stretch
            double x0 = r.Nodes.Min(p => p.X), x1 = r.Nodes.Max(p => p.X);
            var centre = new Vec3((x0 + x1) / 2, (r.Nodes.Min(p => p.Y) + r.Nodes.Max(p => p.Y)) / 2, (r.Nodes.Min(p => p.Z) + r.Nodes.Max(p => p.Z)) / 2);
            var end = Enumerable.Range(0, r.Nodes.Length).Where(i => r.Nodes[i].X > x1 - 1e-9).ToArray();
            int mid = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - centre).Length).First();
            var stretch = r.CreepDisplacement.Select(u => u[3 * mid]).ToArray();
            var endStretch = r.CreepDisplacement.Select(u => end.Average(i => u[3 * i])).ToArray();
            _out.WriteLine($"bar {x0 * 1000:F1}…{x1 * 1000:F1} mm, {end.Length} end nodes, middle node at {(r.Nodes[mid] - centre).Length * 1000:F2} mm from the centre, E {e / 1e9:F3} GPa");
            var creepAt = r.CreepStrainHistory(mid);
            var stress = r.StressHistory(mid);
            for (int k = 0; k < r.CreepTimes.Length; k++)
            {
                double t = r.CreepTimes[k], eps = core.StrainAt(sigma, t, law.Kelvin), expected = (sigma / e + eps) * l;
                _out.WriteLine($"{t / 3600,9:0.###} h: middle {stretch[k] * 1e6:F2} µm (closed form {expected / 2 * 1e6:F2}), end {endStretch[k] * 1e6:F2} µm ({expected * 1e6:F2}), creep strain {creepAt[k]:E4} ({eps:E4}), σ {stress[k] / 1e6:F4} MPa");
                Assert.InRange(stretch[k] / (expected / 2), 0.99, 1.01);
                Assert.InRange(endStretch[k] / expected, 0.98, 1.02);
                Assert.InRange(stress[k] / sigma, 0.99, 1.01);
                if (k > 0) Assert.InRange(creepAt[k] / eps, 0.99, 1.01);
            }

            Assert.Equal(r.CreepStrain[^1].Max(), r.MaxCreepStrain);
            Assert.Equal(r.CreepDisplacement[^1], r.Displacement);
            Assert.InRange(r.Nodes[r.WatchNode].X, x1 - 1e-6, x1 + 1e-6);
            Assert.Contains(r.Assumptions, a => a.StartsWith("Norton–Bailey"));
        }

        [Fact]
        public void TheSameLawInMegapascalHoursAndInSiGivesTheSameRun()
        {
            var (bar, _, _) = Bar();
            double si = StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5);
            var a = PartStudyRunner.Run(bar, Pulled(bar, 1000, new StudyCreep { A = si, N = 3, M = -0.5, Hours = 100, Frames = 2 }));
            var b = PartStudyRunner.Run(bar, Pulled(bar, 1000, new StudyCreep { A = 1.6e-7 / (Math.Pow(1e6, 3) * Math.Pow(3600, 0.5)), N = 3, M = -0.5, Hours = 100, Frames = 2 }));
            for (int k = 0; k < a.CreepTimes.Length; k++)
                for (int i = 0; i < a.CreepDisplacement[k].Length; i++)
                    Assert.InRange(Math.Abs(a.CreepDisplacement[k][i] - b.CreepDisplacement[k][i]), 0, 1e-12 * Math.Abs(a.CreepDisplacement[k][i]) + 1e-18);
        }

        [Fact]
        public void ACreepStudyStopsWhenCancelled()
        {
            var (bar, _, _) = Bar();
            using var cancel = new System.Threading.CancellationTokenSource();
            var study = Pulled(bar, 1000, new StudyCreep { A = StudyCreep.FromMegapascalHours(1.6e-7, 3, -0.5), N = 3, M = -0.5, Hours = 1000 });
            Assert.ThrowsAny<OperationCanceledException>(() => PartStudyRunner.Run(bar, study, cancel.Token, fraction: _ => cancel.Cancel()));
        }
    }
}
