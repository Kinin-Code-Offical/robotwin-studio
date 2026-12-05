using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [montaj-ortami] The assembly's ruler: two parallel faces 12 mm apart read 12 mm wherever they are picked, square
    /// faces 90°, two parallel shafts their centre distance, two crossing ones their shortest distance and angle, a shaft
    /// lying over a plate its height, and two points their straight distance and its X, Y, Z parts.
    /// </summary>
    public class AssemblyMeasureTests
    {
        private static MeasurePick Face(Vec3 p, Vec3 n, Vec3? hit = null) => new MeasurePick(MateFeatureKind.Plane, p, n, hit ?? p);

        private static MeasurePick Axis(Vec3 p, Vec3 d, Vec3? hit = null) => new MeasurePick(MateFeatureKind.Axis, p, d, hit ?? p);

        [Fact]
        public void ParallelFacesGiveTheirDistanceWhereverPicked()
        {
            // a box's top at z = 20 mm against a plate's top at z = 8 mm, picked 50 mm apart sideways
            var r = AssemblyMeasure.Between(Face(new Vec3(0, 0, 0.020), new Vec3(0, 0, 1)), Face(new Vec3(0.05, 0.03, 0.008), new Vec3(0, 0, -1)));
            Assert.Equal(0.012, r.Gap!.Value, 9);
            Assert.Equal("faces", r.GapKind);
            Assert.Equal(0.012, r.Distance, 9);   // the line is drawn square between them
            Assert.Equal(0, r.AngleDeg!.Value, 6);
            Assert.Equal(-0.012, r.Delta.Z, 9);
        }

        [Fact]
        public void SquareFacesGiveNinetyDegreesAndNoGap()
        {
            var r = AssemblyMeasure.Between(Face(new Vec3(0, 0, 0.02), new Vec3(0, 0, 1)), Face(new Vec3(0.03, 0, 0.01), new Vec3(1, 0, 0)));
            Assert.Equal(90, r.AngleDeg!.Value, 6);
            Assert.Null(r.Gap);
            Assert.Equal(System.Math.Sqrt(0.03 * 0.03 + 0.01 * 0.01), r.Distance, 9);
        }

        [Fact]
        public void ParallelAxesGiveTheirCentreDistance()
        {
            // two shafts along y, 40 mm apart in x and 5 mm in z
            var r = AssemblyMeasure.Between(Axis(new Vec3(0, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0.02, 0)), Axis(new Vec3(0.04, 0.3, 0.005), new Vec3(0, -1, 0)));
            Assert.Equal(System.Math.Sqrt(0.04 * 0.04 + 0.005 * 0.005), r.Gap!.Value, 9);
            Assert.Equal("axes", r.GapKind);
            Assert.Equal(0, r.AngleDeg!.Value, 6);
            Assert.Equal(0.02, r.A.Y, 9);   // measured square across from where the first was picked
            Assert.Equal(0.02, r.B.Y, 9);
        }

        [Fact]
        public void CrossingAxesGiveShortestDistanceAndAngle()
        {
            // one along x at z = 0, the other along y at z = 30 mm: 30 mm apart at 90°
            var r = AssemblyMeasure.Between(Axis(new Vec3(-0.1, 0, 0), new Vec3(1, 0, 0)), Axis(new Vec3(0.02, 0.5, 0.03), new Vec3(0, 1, 0)));
            Assert.Equal(0.03, r.Gap!.Value, 9);
            Assert.Equal(90, r.AngleDeg!.Value, 6);
            Assert.Equal(0.02, r.A.X, 9);
            Assert.Equal(0.0, r.B.Y, 9);
        }

        [Fact]
        public void AxisOverAFaceGivesItsHeightOrItsAngle()
        {
            var plate = Face(new Vec3(0, 0, 0.01), new Vec3(0, 0, 1));
            var lying = AssemblyMeasure.Between(Axis(new Vec3(0, 0, 0.025), new Vec3(1, 0, 0), new Vec3(0.03, 0, 0.025)), plate);
            Assert.Equal(0.015, lying.Gap!.Value, 9);
            Assert.Equal("axis-face", lying.GapKind);
            Assert.Equal(0, lying.AngleDeg!.Value, 6);
            var standing = AssemblyMeasure.Between(plate, Axis(new Vec3(0, 0, 0.025), new Vec3(0, 0, 1)));
            Assert.Equal(90, standing.AngleDeg!.Value, 6);
            Assert.Null(standing.Gap);
        }

        [Fact]
        public void PointsGiveTheirStraightDistance()
        {
            var r = AssemblyMeasure.Between(new MeasurePick(MateFeatureKind.Point, new Vec3(0, 0, 0), new Vec3(0, 0, 1), new Vec3(0, 0, 0)),
                new MeasurePick(MateFeatureKind.Point, new Vec3(0.03, 0.04, 0), new Vec3(0, 0, 1), new Vec3(0.03, 0.04, 0)));
            Assert.Equal(0.05, r.Distance, 9);
            Assert.Null(r.AngleDeg);
            Assert.Null(r.Gap);
            Assert.Equal(0.04, r.Delta.Y, 9);
        }
    }
}
