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
    /// [part-study] A load spread evenly over a face loads the mesh as a uniform traction does: a bar held on three planes of
    /// symmetry and pulled (a force) or pushed (a pressure) on its end carries a uniform stress right up to the loaded face,
    /// none of it leaking onto the sides beside it.
    /// </summary>
    public class PartStudyLoadTests
    {
        private readonly ITestOutputHelper _out;

        public PartStudyLoadTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(StudyLoad.Force, 1000.0, 10e6)]
        [InlineData(StudyLoad.Pressure, 10e6, 10e6)]
        [InlineData(StudyLoad.Force, 1000.0, 10e6, 2.5)]
        public void AnEvenLoadOnTheEndIsAUniformStressUpToIt(string kind, double magnitude, double sigma, double size = 5)
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int Face(Func<Vec3, bool> facing) => Enumerable.Range(0, bar.Faces.Count).First(f => facing(bar.FaceNormal(f)));
            var study = new PartStudy { Material = "ALÜMİNYUM", ElementSize = size };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.X < -0.9) }, X = true, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.Y < -0.9) }, X = false, Y = true, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(n => n.Z < -0.9) }, X = false, Y = false, Z = true });
            study.Loads.Add(new StudyLoad { Faces = { Face(n => n.X > 0.9) }, Kind = kind, Magnitude = magnitude, X = 1, Y = 0, Z = 0 });
            var r = PartStudyRunner.Run(bar, study);

            double lo = r.VonMises.Min(), hi = r.VonMises.Max();
            _out.WriteLine($"{kind} {size} mm: von Mises {lo / 1e6:F4} … {hi / 1e6:F4} MPa (uniform {sigma / 1e6:F4}), total load {r.TotalLoad:F2} N, {r.LoadedNodes} nodes loaded");
            Assert.InRange(lo / sigma, 0.99, 1.01);
            Assert.InRange(hi / sigma, 0.99, 1.01);
            Assert.InRange(r.TotalLoad, 999.99, 1000.01);
        }
    }
}
