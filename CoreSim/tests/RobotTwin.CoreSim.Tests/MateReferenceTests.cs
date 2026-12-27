using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ara-referans] [bag-secim] References between two features of a part, and the mates points and edges made possible.</summary>
    public class MateReferenceTests
    {
        private static MateFeature Plane(double x, double y, double z, double nx, double ny, double nz) => MateFeature.In("O", MateFeatureKind.Plane, new Vec3(x, y, z), new Vec3(nx, ny, nz).Normalized());

        private static MateFeature Axis(double x, double y, double z, double dx, double dy, double dz) => MateFeature.In("O", MateFeatureKind.Axis, new Vec3(x, y, z), new Vec3(dx, dy, dz).Normalized());

        private static MateFeature Point(double x, double y, double z) => MateFeature.In("O", MateFeatureKind.Point, new Vec3(x, y, z), Vec3.UnitZ);

        private static MateFeature? Of(MateFeatureKind kind, MateFeature a, MateFeature b) => MateReference.Between(a, b).SingleOrDefault(f => f.Kind == kind);

        private static double Off(MateFeature plane, Vec3 p) => (p - plane.Origin).Dot(plane.Direction);

        private static double Beside(MateFeature axis, Vec3 p) => (p - axis.Origin).Cross(axis.Direction).Length;

        [Fact]
        public void TwoSidesOfABlockGiveItsMiddlePlane()
        {
            var f = Assert.Single(MateReference.Between(Plane(0.03, 0.01, 0, 1, 0, 0), Plane(-0.01, 0, 0.02, -1, 0, 0)));
            Assert.Equal(MateFeatureKind.Plane, f.Kind);
            Assert.Equal(0.01, f.X, 12);
            Assert.Equal(1, f.DX, 12);
            Assert.Empty(MateReference.Between(Plane(0, 0, 0, 0, 0, 1), Plane(1, 1, 0, 0, 0, 1)));   // one plane twice
        }

        [Fact]
        public void TwoSlantingFacesGiveTheLineTheyMeetInAndThePlaneBetweenThem()
        {
            // a wedge with its edge along y through (0.02, ·, 0.01), its faces 30° either side of the level
            double c = Math.Cos(Math.PI / 6), s = Math.Sin(Math.PI / 6);
            var up = Plane(0.02 + 0.05 * c, 0.3, 0.01 + 0.05 * s, -s, 0, c);
            var down = Plane(0.02 + 0.08 * c, -0.1, 0.01 - 0.08 * s, -s, 0, -c);
            var line = Of(MateFeatureKind.Axis, up, down)!;
            Assert.True(Beside(line, new Vec3(0.02, 5, 0.01)) < 1e-12 && Math.Abs(line.DY) > 1 - 1e-12);
            var middle = Of(MateFeatureKind.Plane, up, down)!;
            Assert.Equal(0, Off(middle, new Vec3(1, 0, 0.01)), 12);
            Assert.Equal(1, Math.Abs(middle.DZ), 12);
        }

        [Fact]
        public void TwoHolesGiveTheAxisMidwayAndThePlaneThroughBoth()
        {
            Vec3 a = new Vec3(0.01, 0.02, 0.1), b = new Vec3(0.05, 0.05, -0.2);
            var (one, two) = (Axis(a.X, a.Y, a.Z, 0, 0, 1), Axis(b.X, b.Y, b.Z, 0, 0, -1));
            var middle = Of(MateFeatureKind.Axis, one, two)!;
            Assert.True(Beside(middle, new Vec3(0.03, 0.035, 7)) < 1e-12);
            var plane = Of(MateFeatureKind.Plane, one, two)!;
            Assert.Equal(0, Off(plane, a), 12);
            Assert.Equal(0, Off(plane, b), 12);
            Assert.Equal(0, plane.DZ, 12);
        }

        [Fact]
        public void TwoSkewAxesGiveTheMiddleOfTheirShortestWay()
        {
            var (one, two) = (Axis(0.3, 0, 0, 1, 0, 0), Axis(0.02, 0.4, 0.06, 0, 1, 0));
            Assert.True((Of(MateFeatureKind.Point, one, two)!.Origin - new Vec3(0.02, 0, 0.03)).Length < 1e-12);
            Assert.Equal(1, Math.Abs(Of(MateFeatureKind.Axis, one, two)!.DZ), 12);
        }

        [Fact]
        public void AnAxisMeetsAFaceInAPointAndGivesThePlaneSquareToOneItRunsAlong()
        {
            Assert.True((Of(MateFeatureKind.Point, Axis(0, 0, 0.1, 1, 0, -1), Plane(0, 0, 0.04, 0, 0, 1))!.Origin - new Vec3(0.06, 0, 0.04)).Length < 1e-12);
            var f = Assert.Single(MateReference.Between(Axis(0.01, 0.02, 0.1, 1, 0, 0), Plane(0, 0, 0, 0, 0, 1)));
            Assert.Equal(MateFeatureKind.Plane, f.Kind);
            Assert.Equal(1, Math.Abs(f.DY), 12);
            Assert.Equal(0, Off(f, new Vec3(5, 0.02, 9)), 12);
        }

        [Fact]
        public void PointsGiveTheirMiddleTheLineThroughThemAndThePlaneBetween()
        {
            var (one, two) = (Point(0.01, 0, 0), Point(0.03, 0.04, 0));
            Assert.Equal(new[] { MateFeatureKind.Point, MateFeatureKind.Axis, MateFeatureKind.Plane }, MateReference.Between(one, two).Select(f => f.Kind));
            Assert.True((Of(MateFeatureKind.Point, one, two)!.Origin - new Vec3(0.02, 0.02, 0)).Length < 1e-12);
            var axis = Of(MateFeatureKind.Axis, one, two)!;
            Assert.True(Beside(axis, one.Origin) < 1e-12 && Beside(axis, two.Origin) < 1e-12);
            var plane = Of(MateFeatureKind.Plane, one, two)!;
            Assert.Equal(0, Off(plane, one.Origin) + Off(plane, two.Origin), 12);
            Assert.Empty(MateReference.Between(one, one.Clone()));
            var across = Of(MateFeatureKind.Plane, Axis(0, 0, 0, 0, 0, 1), two)!;
            Assert.True(Math.Abs(across.DZ - 1) < 1e-12 && Math.Abs(Off(across, two.Origin)) < 1e-12);
            var level = Of(MateFeatureKind.Plane, Plane(0, 0, 0.5, 1, 0, 0), two)!;
            Assert.True(Math.Abs(level.X - 0.03) < 1e-12 && Math.Abs(level.DX - 1) < 1e-12);
        }

        [Fact]
        public void TheOrderOfTheTwoDoesNotMatter()
        {
            var random = new Random(3);
            Vec3 Any() => new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            for (int i = 0; i < 2000; i++)
            {
                var shared = Any().Normalized();
                MateFeature Some() => MateFeature.In("O", (MateFeatureKind)random.Next(3), Any(), random.Next(3) == 0 ? (random.Next(2) == 0 ? shared : -shared) : Any().Normalized());
                var (a, b) = (Some(), Some());
                var (one, two) = (MateReference.Between(a, b), MateReference.Between(b, a));
                Assert.Equal(one.Select(f => f.Kind), two.Select(f => f.Kind));
                Assert.NotEmpty(one);
                foreach (var (f, g) in one.Zip(two, (f, g) => (f, g)))
                {
                    if (f.Kind != MateFeatureKind.Point) Assert.True((f.Direction - g.Direction).Length < 1e-6, $"{i}: {f.Kind} {f.Direction} and {g.Direction}");
                    double off = f.Kind switch { MateFeatureKind.Plane => Math.Abs(Off(f, g.Origin)), MateFeatureKind.Axis => Beside(f, g.Origin), _ => (f.Origin - g.Origin).Length };
                    double scale = 1 + f.Origin.Length;
                    Assert.True(off < 1e-6 * scale * scale, $"{i}: {f.Kind} off by {off}");
                }
            }
        }

        /// <summary>A fixed block and a loose one turned any way.</summary>
        private static (WorldDocument W, string Fixed, string Loose) Two(int seed = 1)
        {
            var random = new Random(seed);
            var w = new WorldDocument();
            var a = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose { Z = 0.01, Yaw = 20 });
            a.IsStatic = true;
            var b = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.1, Y = 0.05, Z = 0.2, Roll = 60 * random.NextDouble(), Pitch = 40 * random.NextDouble(), Yaw = 300 * random.NextDouble() });
            return (w, a.Id, b.Id);
        }

        [Theory]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Point, 3)]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Axis, 4)]
        [InlineData(MateFeatureKind.Axis, MateFeatureKind.Point, 4)]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Plane, 5)]
        [InlineData(MateFeatureKind.Plane, MateFeatureKind.Point, 5)]
        [InlineData(MateFeatureKind.Axis, MateFeatureKind.Plane, 4)]
        [InlineData(MateFeatureKind.Plane, MateFeatureKind.Axis, 4)]
        public void OneOnTheOtherLeavesWhatItShould(MateFeatureKind ka, MateFeatureKind kb, int freedom)
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var (w, a, b) = Two(seed);
                var fa = MateFeature.In(a, ka, new Vec3(0.02, 0.03, 0.01), new Vec3(0, 0, 1));
                var fb = MateFeature.In(b, kb, new Vec3(0.025, 0.01, 0.02), new Vec3(1, 0, 0));
                Assert.True(WorldMates.Fits(MateKind.Coincident, ka, kb));
                var (_, r) = WorldMates.Add(w, MateKind.Coincident, fa, fb);
                Assert.Equal(MateState.UnderConstrained, r.State);
                Assert.Equal(freedom, r.Freedom);
                Vec3 pa = w.Find(a)!.Pose.ToWorld(fa.Origin), da = w.Find(a)!.Pose.Orientation.Rotate(fa.Direction), pb = w.Find(b)!.Pose.ToWorld(fb.Origin), db = w.Find(b)!.Pose.Orientation.Rotate(fb.Direction);
                double off = (ka, kb) switch
                {
                    (MateFeatureKind.Point, MateFeatureKind.Point) => (pa - pb).Length,
                    (MateFeatureKind.Plane, _) => Math.Abs((pb - pa).Dot(da)) + (kb == MateFeatureKind.Axis ? Math.Abs(da.Dot(db)) : 0),
                    (_, MateFeatureKind.Plane) => Math.Abs((pb - pa).Dot(db)) + (ka == MateFeatureKind.Axis ? Math.Abs(da.Dot(db)) : 0),
                    (MateFeatureKind.Axis, _) => (pb - pa).Cross(da).Length,
                    _ => (pb - pa).Cross(db).Length
                };
                Assert.True(off < 1e-7, $"{seed}: off by {off}");
            }
        }

        [Theory]
        [InlineData(MateFeatureKind.Axis, MateFeatureKind.Axis, 3)]   // it slides, turns, and goes round
        [InlineData(MateFeatureKind.Plane, MateFeatureKind.Plane, 3)]
        [InlineData(MateFeatureKind.Plane, MateFeatureKind.Axis, 4)]
        [InlineData(MateFeatureKind.Axis, MateFeatureKind.Plane, 4)]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Point, 5)]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Axis, 5)]
        [InlineData(MateFeatureKind.Axis, MateFeatureKind.Point, 5)]
        [InlineData(MateFeatureKind.Point, MateFeatureKind.Plane, 5)]
        [InlineData(MateFeatureKind.Plane, MateFeatureKind.Point, 5)]
        public void ADistanceHoldsBetweenAxesAndPointsToo(MateFeatureKind ka, MateFeatureKind kb, int freedom)
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var (w, a, b) = Two(seed);
                var fa = MateFeature.In(a, ka, new Vec3(0.02, 0.03, 0.01), new Vec3(0, 0, 1));
                var fb = MateFeature.In(b, kb, new Vec3(0.025, 0.01, 0.02), new Vec3(1, 0, 0));
                var (_, r) = WorldMates.Add(w, MateKind.Distance, fa, fb, 0.045);
                Assert.Equal(MateState.UnderConstrained, r.State);
                Assert.Equal(freedom, r.Freedom);
                Assert.Equal(0.045, WorldMates.Now(w, MateKind.Distance, fa, fb), 7);
                if (ka != MateFeatureKind.Point && kb != MateFeatureKind.Point)
                    Assert.Equal(ka == kb ? 1 : 0, Math.Abs(w.Find(a)!.Pose.Orientation.Rotate(fa.Direction).Dot(w.Find(b)!.Pose.Orientation.Rotate(fb.Direction))), 9);
                var (_, limited) = WorldMates.Add(Two(seed).W, MateKind.LimitDistance, fa.Clone(), fb.Clone(), 0.01, 0.02);
                Assert.NotEqual(MateState.Conflicting, limited.State);
            }
        }

        [Theory]
        [InlineData(MateKind.Mate, 0, 0)]
        [InlineData(MateKind.Mate, 0, 35)]
        [InlineData(MateKind.Flush, 180, 0)]
        [InlineData(MateKind.Flush, 180, 35)]
        public void AFaceLookingExactlyTheWrongWayIsTurnedRound(MateKind kind, double roll, double yaw)
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose());
            plate.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.04, 0.03, new WorldPose { X = 0.02, Z = 0.1, Roll = roll, Yaw = yaw });
            var (_, r) = WorldMates.Add(w, kind, MateFeature.In(plate.Id, MateFeatureKind.Plane, new Vec3(0, 0, 0.01), Vec3.UnitZ), MateFeature.In(block.Id, MateFeatureKind.Plane, new Vec3(0, 0, 0.015), Vec3.UnitZ));
            Assert.Equal((MateState.UnderConstrained, 3), (r.State, r.Freedom));
            Assert.Equal(kind == MateKind.Mate ? -1 : 1, block.Pose.Orientation.Rotate(Vec3.UnitZ).Z, 9);
            Assert.True((block.Pose.Position - new Vec3(0.02, 0, 0.01)).Length < 0.09, $"it went to {block.Pose.Position}");
        }

        [Theory]
        [InlineData(MateKind.Parallel, 0, 90)]
        [InlineData(MateKind.Perpendicular, 0, 0)]
        [InlineData(MateKind.Perpendicular, 0, 180)]
        [InlineData(MateKind.Angle, 30, 0)]
        [InlineData(MateKind.Angle, 0, 0)]
        [InlineData(MateKind.Angle, 0, 180)]
        [InlineData(MateKind.Angle, 180, 0)]
        [InlineData(MateKind.Angle, 0, 50)]
        [InlineData(MateKind.Distance, 0.2, 90)]
        public void ASideStandingSquareOrInLineIsTurnedToo(MateKind kind, double value, double yaw)
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose());
            plate.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.04, 0.03, new WorldPose { X = 0.02, Z = 0.1, Yaw = yaw });
            MateFeature F(WorldObject o, Vec3 at, Vec3 n) => MateFeature.In(o.Id, MateFeatureKind.Plane, at, n);
            Assert.True(WorldMates.Add(w, MateKind.Mate, F(plate, new Vec3(0, 0, 0.01), Vec3.UnitZ), F(block, new Vec3(0, 0, -0.015), -Vec3.UnitZ)).Result.Solved);
            var (_, r) = WorldMates.Add(w, kind, F(plate, new Vec3(0.1, 0, 0), Vec3.UnitX), F(block, new Vec3(0.025, 0, 0), Vec3.UnitX), value);
            Assert.Equal(MateState.UnderConstrained, r.State);
            double cos = block.Pose.Orientation.Rotate(Vec3.UnitX).X;
            Assert.Equal(kind switch { MateKind.Perpendicular => 0, MateKind.Angle => Math.Cos(value * Math.PI / 180), _ => 1 }, kind == MateKind.Angle ? cos : Math.Abs(cos), 7);
            Assert.Equal(0.025, block.Pose.Z, 7);
        }

        [Theory]
        [InlineData(MateKind.Parallel, 0, 0)]
        [InlineData(MateKind.Perpendicular, 0, 90)]
        [InlineData(MateKind.Angle, 30, 30)]
        [InlineData(MateKind.Angle, 0, 0)]
        [InlineData(MateKind.Angle, 90, 90)]
        public void AnAxisIsHeldToTheFaceItselfNotToItsNormal(MateKind kind, double value, double lean)
        {
            // from every lean of the shaft, the ones exactly along the face and exactly on it among them, and named either way round
            for (int roll = 0; roll < 180; roll += 15)
                foreach (bool faceFirst in new[] { true, false })
                {
                    var w = new WorldDocument();
                    var plate = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose { Pitch = 20 });
                    plate.IsStatic = true;
                    var shaft = w.AddBody("cylinder", 0.01, 0.01, 0.1, new WorldPose { X = 0.05, Z = 0.1, Roll = roll, Pitch = 20 });
                    var face = MateFeature.In(plate.Id, MateFeatureKind.Plane, new Vec3(0, 0, 0.02), Vec3.UnitZ);
                    var axis = MateFeature.In(shaft.Id, MateFeatureKind.Axis, new Vec3(0, 0, 0.05), Vec3.UnitZ);
                    var (_, r) = WorldMates.Add(w, kind, faceFirst ? face : axis, faceFirst ? axis : face, value);
                    Assert.True(r.Solved, $"roll {roll}");
                    double sine = shaft.Pose.Orientation.Rotate(Vec3.UnitZ).Dot(plate.Pose.Orientation.Rotate(Vec3.UnitZ));
                    Assert.Equal(Math.Sin(lean * Math.PI / 180), Math.Abs(sine), 6);
                    Assert.Equal(lean, WorldMates.Now(w, MateKind.Angle, face, axis), 4);
                    Assert.Equal(lean == 90 ? 4 : 5, r.Freedom);
                }
        }

        [Fact]
        public void AFileWrittenTheOldWayKeepsItsPartsWhereTheyStand()
        {
            // up to 0.15.14 an axis "parallel" to a face stood on it: such a file opens with the mate named after how the parts stand
            foreach (var (old, stands, now) in new[] { (MateKind.Parallel, true, MateKind.Perpendicular), (MateKind.Perpendicular, false, MateKind.Parallel), (MateKind.Parallel, false, MateKind.Parallel), (MateKind.Perpendicular, true, MateKind.Perpendicular) })
            {
                var w = new WorldDocument { IsAssembly = true };
                var plate = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose());
                plate.IsStatic = true;
                var shaft = w.AddBody("cylinder", 0.01, 0.01, 0.1, new WorldPose { Z = 0.05, Roll = stands ? 0 : 90 });
                w.Mates = new List<WorldMate> { new WorldMate { Id = "MT1", Kind = old, A = MateFeature.In(plate.Id, MateFeatureKind.Plane, Vec3.Zero, Vec3.UnitZ), B = MateFeature.In(shaft.Id, MateFeatureKind.Axis, Vec3.Zero, Vec3.UnitZ) } };
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-mate-" + System.Guid.NewGuid().ToString("N") + WorldDocument.Extension);
                try
                {
                    w.Save(path);
                    var read = WorldDocument.Load(path);
                    Assert.Equal(now, read.Mates![0].Kind);
                    Assert.True(WorldMates.Solve(read).Solved);
                    Assert.Equal(stands ? 1 : 0, Math.Abs(read.Find(shaft.Id)!.Pose.Orientation.Rotate(Vec3.UnitZ).Z), 9);
                }
                finally
                {
                    System.IO.File.Delete(path);
                }
            }
        }

        [Fact]
        public void APartHeldByItsBottomTurnsRoundOnIt()
        {
            // its side must look the other way while its bottom stays down: a half turn about the upright, from any heading
            for (int yaw = 0; yaw < 360; yaw += 15)
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose { Yaw = yaw });
                plate.IsStatic = true;
                var block = w.AddBody("box", 0.05, 0.04, 0.03, new WorldPose { X = 0.02, Z = 0.1, Yaw = yaw });
                MateFeature F(WorldObject o, Vec3 at, Vec3 n) => MateFeature.In(o.Id, MateFeatureKind.Plane, at, n);
                Assert.True(WorldMates.Add(w, MateKind.Mate, F(plate, new Vec3(0, 0, 0.01), Vec3.UnitZ), F(block, new Vec3(0, 0, -0.015), -Vec3.UnitZ)).Result.Solved);
                var (_, r) = WorldMates.Add(w, MateKind.Mate, F(plate, new Vec3(0.1, 0, 0), Vec3.UnitX), F(block, new Vec3(0.025, 0, 0), Vec3.UnitX));
                Assert.Equal((MateState.UnderConstrained, 1), (r.State, r.Freedom));
                Assert.Equal(0.025, block.Pose.Z, 7);
            }
        }

        [Fact]
        public void TurnedOverItHoldsTheOtherWayRound()
        {
            foreach (var kind in new[] { MateKind.Concentric, MateKind.Parallel, MateKind.Distance })
            {
                var (w, a, b) = Two(4);
                var mate = new WorldMate
                {
                    Id = "MT1", Kind = kind, Value = 0.03, A = MateFeature.In(a, MateFeatureKind.Axis, new Vec3(0.02, 0.03, 0.01), new Vec3(0, 0, 1)),
                    B = MateFeature.In(b, MateFeatureKind.Axis, new Vec3(0.025, 0.01, 0.02), new Vec3(1, 0, 0))
                };
                double Way() => w.Find(a)!.Pose.Orientation.Rotate(mate.A.Direction).Dot(w.Find(b)!.Pose.Orientation.Rotate(mate.B.Direction));
                Assert.True(WorldMates.TurnsOver(kind, mate.A.Kind, mate.B.Kind));
                Assert.True(WorldMates.Put(w, mate).Solved);
                double was = Way();
                Assert.Equal(1, Math.Abs(was), 9);
                Assert.Equal(b, WorldMates.TurnOver(w, mate));
                Assert.True(WorldMates.Solve(w).Solved);
                Assert.Equal(-was, Way(), 9);
                w.Find(b)!.IsStatic = true;
                Assert.Null(WorldMates.TurnOver(w, mate));
            }
        }

        [Fact]
        public void AMatePutInAnothersPlaceIsTakenBackWhenItCannotHold()
        {
            var (w, a, b) = Two();
            MateFeature Top() => MateFeature.In(a, MateFeatureKind.Plane, new Vec3(0, 0, 0.02), Vec3.UnitZ);
            var (first, _) = WorldMates.Add(w, MateKind.Flush, Top(), MateFeature.In(b, MateFeatureKind.Plane, new Vec3(0, 0, 0.05), Vec3.UnitZ), 0.05);
            var (second, _) = WorldMates.Add(w, MateKind.Perpendicular, MateFeature.In(a, MateFeatureKind.Plane, new Vec3(0, 0, 0), Vec3.UnitX), MateFeature.In(b, MateFeatureKind.Plane, new Vec3(0, 0, 0), Vec3.UnitY));
            var turned = second.Clone();
            turned.Kind = MateKind.Parallel;
            var r = WorldMates.Put(w, turned);
            Assert.True(r.Solved);
            Assert.Equal(new[] { first.Id, second.Id }, w.Mates!.Select(m => m.Id));
            Assert.Equal(MateKind.Parallel, w.Mates![1].Kind);
            var pose = w.Find(b)!.Pose.Clone();
            var wrong = turned.Clone();
            wrong.B = MateFeature.In(b, MateFeatureKind.Plane, new Vec3(0, 0, 0), Vec3.UnitZ);   // its top level and, by this, upright
            Assert.Equal(MateState.Conflicting, WorldMates.Put(w, wrong).State);
            Assert.Same(turned, w.Mates[1]);
            Assert.Equal((pose.X, pose.Y, pose.Z, pose.Yaw), (w.Find(b)!.Pose.X, w.Find(b)!.Pose.Y, w.Find(b)!.Pose.Z, w.Find(b)!.Pose.Yaw));
        }
    }
}
