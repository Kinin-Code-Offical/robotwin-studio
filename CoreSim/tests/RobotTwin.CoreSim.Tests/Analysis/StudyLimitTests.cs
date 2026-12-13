using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-yukler] The load that brings the safety factor to 1, checked by solving again at it (all loads together, one alone
    /// beside the others, a spin, with a thermal stress in the part), and the pre-check's finds: a part that turns though every
    /// axis is held, and conditions on one face that do not go together.
    /// </summary>
    public class StudyLimitTests
    {
        private readonly ITestOutputHelper _out;

        public StudyLimitTests(ITestOutputHelper output) => _out = output;

        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        private static (PolyMesh Bar, PartStudy Study) Bar()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 5, LoadLimits = true };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Magnitude = 100, Z = -1 });
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Kind = StudyLoad.Torque, Magnitude = 8, X = 1, Z = 0 });
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Spin, Magnitude = 6000, Z = 1, At = new double[] { -50, 0, 0 } });
            return (bar, study);
        }

        [Fact]
        public void SolvingAgainAtTheLimitGivesASafetyFactorOfOne()
        {
            var (bar, study) = Bar();
            var r = PartStudyRunner.Run(bar, study);
            Assert.Equal(3, r.Limits.Count);
            Assert.Equal(r.MinSafetyFactor, r.LimitFactor, 6);   // nothing but loads: the safety factor itself
            foreach (var limit in r.Limits)
            {
                var again = study.Clone();
                again.LoadLimits = false;
                again.Loads[limit.Load].Magnitude = limit.Magnitude;
                double safety = PartStudyRunner.Run(bar, again).MinSafetyFactor;
                _out.WriteLine($"{limit.Kind}: {study.Loads[limit.Load].Magnitude} → {limit.Magnitude:F3} (×{limit.Factor:F4}), safety there {safety:F8}");
                Assert.InRange(safety, 1 - 1e-5, 1 + 1e-5);
            }
        }

        [Fact]
        public void AThermalStressInThePartIsNotFactored()
        {
            // both ends held along the bar and warmed 15 K over its stress-free temperature, then bent: the loads grow, the heat does not
            var (bar, study) = Bar();
            study.Loads.RemoveRange(1, 2);
            study.Loads[0].Faces = new() { Face(bar, Vec3.UnitZ) };
            study.Loads[0].Magnitude = 500;
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, Vec3.UnitX) }, Y = false, Z = false });
            study.Temperatures.Add(new StudyTemperature { Faces = { Face(bar, -Vec3.UnitX), Face(bar, Vec3.UnitX) }, Celsius = 35 });
            var r = PartStudyRunner.Run(bar, study);
            Assert.True(r.LimitFactor > 0);
            Assert.Equal(r.LimitFactor, r.Limits[0].Factor, 6);
            study.Loads[0].Magnitude *= r.LimitFactor;
            double safety = PartStudyRunner.Run(bar, study).MinSafetyFactor;
            _out.WriteLine($"×{r.LimitFactor:F4} (the safety factor was {r.MinSafetyFactor:F4}), safety there {safety:F8}");
            Assert.InRange(safety, 1 - 1e-4, 1 + 1e-4);
        }

        [Fact]
        public void APartThatStillTurnsIsRefused()
        {
            // three rollers on three sides hold the bar; with the two upright ones each holding along its own face instead of
            // across it, X, Y and Z are all held and yet the bar turns about the edge the two faces share
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK" };
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Magnitude = 1, X = 1, Z = 0 });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) }, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitY) }, X = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitZ) }, X = false, Y = false });
            Assert.True(PartStudyRunner.Check(bar, study).Ready, string.Join("; ", PartStudyRunner.Check(bar, study).Errors));
            (study.Fixtures[0].X, study.Fixtures[0].Y) = (false, true);
            (study.Fixtures[1].X, study.Fixtures[1].Y) = (true, false);
            Assert.Contains("Parça Z ekseni çevresinde serbestçe döner: sabitlemeler dönmeyi de tutmalı.", PartStudyRunner.Check(bar, study).Errors);

            // a pad under the bar holds its turn too
            study.Supports.Add(new StudySupport { Faces = { Face(bar, -Vec3.UnitZ) }, Stiffness = 1 });
            Assert.True(PartStudyRunner.Check(bar, study).Ready);
        }

        [Fact]
        public void ConditionsThatDoNotGoTogetherAreSaid()
        {
            var (bar, study) = Bar();
            study.Loads.RemoveRange(1, 2);
            int root = Face(bar, -Vec3.UnitX), tip = Face(bar, Vec3.UnitX), top = Face(bar, Vec3.UnitZ);
            StudyCheck Check() => PartStudyRunner.Check(bar, study);
            Assert.Empty(Check().Warnings);

            // a load on the held end and the tip; then across a roller's free way, which is no contradiction
            study.Loads[0].Faces = new() { root, tip };
            Assert.Contains(Check().Warnings, w => w.Contains("bazı yüzeyleri sabit"));
            study.Loads[0].Faces = new() { tip };
            study.Fixtures.Add(new StudyFixture { Faces = { tip }, Y = false, Z = false });
            Assert.Empty(Check().Warnings);
            (study.Loads[0].X, study.Loads[0].Z) = (1, 0);
            Assert.Contains(Check().Warnings, w => w.Contains("yalnız sabit yüzeylerde"));
            (study.Loads[0].X, study.Loads[0].Z) = (0, -1);

            study.Supports.Add(new StudySupport { Faces = { root }, Stiffness = 1 });
            Assert.Contains(Check().Warnings, w => w.Contains("etkisi yok"));
            study.Supports.Clear();

            study.Loads.Add(new StudyLoad { Faces = { top }, Kind = StudyLoad.Pressure, Magnitude = 1e5 });
            study.Loads.Add(new StudyLoad { Faces = { top }, Kind = StudyLoad.Pressure, Magnitude = -1e5 });
            Assert.Contains(Check().Warnings, w => w.Contains("iki basınç"));
            (study.LoadCases, study.Loads[2].Case) = (true, "2");   // in two load cases they do not meet
            Assert.DoesNotContain(Check().Warnings, w => w.Contains("iki basınç"));

            study.Temperatures.Add(new StudyTemperature { Faces = { top }, Celsius = 20 });
            Assert.True(Check().Ready);
            study.Temperatures.Add(new StudyTemperature { Faces = { top, tip }, Celsius = 80 });
            Assert.Contains(Check().Errors, e => e.Contains("iki ayrı sıcaklık"));
        }
    }
}
