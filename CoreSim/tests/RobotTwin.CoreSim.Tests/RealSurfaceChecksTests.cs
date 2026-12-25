using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gercek-yuzey] The overlap and clearance checks take parts by their real surfaces: judged by closed forms (a shaft in its
    /// hole, hollow boxes and tubes), by an exact intersection of convex bodies made of their planes alone, by the convex
    /// distance, and by turning and swapping the parts.
    /// </summary>
    public class RealSurfaceChecksTests
    {
        private static readonly int Hunt = int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int h) ? h : 1;
        private readonly ITestOutputHelper _out;

        public RealSurfaceChecksTests(ITestOutputHelper output) => _out = output;

        private static ApproximateGeometry Geo(WorldDocument w) => new ApproximateGeometry(w, PartLibrary.Default);

        private static WorldDocument World(params (PolyMesh Mesh, WorldPose Pose)[] parts)
        {
            var w = new WorldDocument();
            foreach (var (mesh, pose) in parts) w.AddModel(mesh.ToMeshModel(), "p.stl", pose);
            return w;
        }

        private static List<InterferencePair> Overlaps(WorldDocument w, InterferenceOptions? o = null) => Interference.Find(w, Geo(w), o);

        private static List<ClearancePair> Gaps(WorldDocument w, double mm) => Clearance.Find(w, Geo(w), new ClearanceOptions { MinimumMm = mm });

        [Fact]
        public void AShaftInItsHoleHasTheGapItsRadiiLeave()
        {
            var plate = Csg.Difference(PrimitiveBuilder.Box(30, 30, 5), PrimitiveBuilder.Cylinder(1.6, 8, 96));
            for (int turn = 0; turn < 4; turn++)
            {
                // the shaft off the hole's middle by 0.04 mm: 0.1 − 0.04 mm on the near side
                var w = World((plate, new WorldPose()), (PrimitiveBuilder.Cylinder(1.5, 20, 96), new WorldPose { X = 4e-5, Yaw = 17 * turn }));
                Assert.Empty(Overlaps(w));
                var gap = Assert.Single(Gaps(w, 0.5));
                Assert.False(gap.Overlapping);
                Assert.InRange(gap.GapMm, 0.058, 0.061);
                Assert.Equal(gap.GapMm / 1000, (gap.PointA - gap.PointB).Length, 9);
                Assert.Empty(Gaps(w, 0.05));
            }
        }

        [Fact]
        public void WhatStandsInAHollowPartSharesNothingWithIt()
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.1, 0.08, 0.05, new WorldPose { Yaw = 30 }, "PLA");
            box.Parameters["shell"] = "true";
            box.Parameters["wall"] = "0.002";
            var inside = w.AddBody("box", 0.05, 0.03, 0.02, new WorldPose { Yaw = 30, Z = 0.004 }, "PLA");
            Assert.Empty(Overlaps(w));
            Assert.Equal(2, Assert.Single(Gaps(w, 5)).GapMm, 6);   // over the 2 mm floor
            inside.Pose.Z = 0.001;   // 1 mm into the floor
            var into = Assert.Single(Overlaps(w));
            Assert.InRange(into.VolumeMm3, 1500 * 0.999, 1500 * 1.001);
            Assert.Equal(1, into.DepthMm, 6);

            // a cup: a tube with a bottom, a ball in it
            var cup = w.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose { X = 0.3 }, "PLA");
            cup.Parameters["tube.wall"] = "0.003";
            cup.Parameters["tube.bottom"] = "0.004";
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.3, Z = 0.0045 }, "PLA");
            Assert.DoesNotContain(Overlaps(w), p => p.A == cup.Id || p.B == cup.Id);
            Assert.Equal(0.5, Gaps(w, 3).Single(p => p.B == ball.Id).GapMm, 3);
            // and pushed to the wall: 27 mm of bore, 10 of ball
            ball.Pose.X = 0.3 + 0.016;
            Assert.InRange(Gaps(w, 3).Where(p => p.B == ball.Id).Min(p => p.GapMm), 0.49, 0.51);
            ball.Pose.Z = 0.03;
            Assert.InRange(Gaps(w, 3).Where(p => p.B == ball.Id).Min(p => p.GapMm), 0.98, 1.03);
        }

        [Fact]
        public void LiquidsAndZonesAreNoSolids()
        {
            var w = WorldExamples.Lake(PartLibrary.Default);
            Assert.Empty(Overlaps(w));
            var glass = new WorldDocument();
            var cup = glass.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose(), "PLA");
            glass.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.01 }, "PLA").Parameters["liquid"] = "water";
            Assert.Empty(Overlaps(glass));
            glass.Objects[1].Parameters.Clear();
            Assert.Equal(cup.Id, Assert.Single(Overlaps(glass)).A);
        }

        [Fact]
        public void PartsInMeshAndPressedPartsAreMeant()
        {
            var w = World((Csg.Difference(PrimitiveBuilder.Box(30, 30, 5), PrimitiveBuilder.Cylinder(1.6, 8, 64)), new WorldPose()), (PrimitiveBuilder.Cylinder(1.65, 20, 64), new WorldPose()));
            var ring = Assert.Single(Overlaps(w));
            double polygon(double r) => 32 * r * r * Math.Sin(2 * Math.PI / 64);
            Assert.InRange(ring.VolumeMm3 / ((polygon(1.65) - polygon(1.6)) * 5), 0.98, 1.02);
            string a = w.Objects[0].Id, b = w.Objects[1].Id;
            w.Mates = new List<WorldMate> { new WorldMate { Id = "C1", Kind = MateKind.Concentric, A = new MateFeature { Object = a }, B = new MateFeature { Object = b }, PressFit = true } };
            Assert.Empty(Overlaps(w));
            Assert.Empty(Gaps(w, 1));
            Assert.True(Assert.Single(Overlaps(w, new InterferenceOptions { IncludeJoined = true })).Joined);
            w.Mates.Clear();
            Assert.Single(Overlaps(w));
            w.Couplings = new List<WorldCoupling> { new WorldCoupling { Id = "K1", PulleyA = b, PulleyB = a } };
            Assert.Empty(Overlaps(w));
        }

        /// <summary>A small clash of two large parts, between the lines they are looked through on.</summary>
        [Fact]
        public void ASmallClashOfLargePartsIsFound()
        {
            // two 1 m trays, one 5 mm in the other, and a 0.2 mm wide pin from one through the other's floor
            PolyMesh Tray(double side) => Csg.Difference(PrimitiveBuilder.Box(side, side, 60), PrimitiveBuilder.Box(side - 4, side - 4, 60).Translate(new Vec3(0, 0, 2)));
            var outer = Tray(1000).ToMeshModel();
            var inner = Tray(990).ToMeshModel();
            var w = new WorldDocument();
            w.AddModel(outer, "o.stl", new WorldPose());
            w.AddModel(inner, "i.stl", new WorldPose { Z = 0.005 });
            Assert.Empty(Overlaps(w));
            Assert.Equal(3, Assert.Single(Gaps(w, 5)).GapMm, 3);   // to the walls: (1000 − 4 − 990) / 2

            w.Objects.Clear();
            w.AddModel(outer, "o.stl", new WorldPose());
            inner.Append(WorldDrawing.Box(new Vec3(0.12345, 0.2345, -0.034), new Vec3(0.12345 + 2e-4, 0.2345 + 2e-4, -0.029)));
            w.AddModel(inner, "i.stl", new WorldPose { Z = 0.0005 });   // (its lowest point stands on the frame's nought: the pin's tip)
            var clash = Assert.Single(Overlaps(w));
            _out.WriteLine($"pin: {clash.VolumeMm3:F5} mm³, {clash.DepthMm:F4} mm");
            Assert.InRange(clash.VolumeMm3, 0.2 * 0.2 * 1.5 * 0.97, 0.2 * 0.2 * 1.5 * 1.03);
        }

        /// <summary>The volume two convex bodies share, from their planes alone: every corner three planes make that lies in all of them.</summary>
        private static double Exact(ConvexHull a, ConvexHull b)
        {
            var planes = a.Planes.Concat(b.Planes).ToList();
            var corners = new List<Vec3>();
            for (int i = 0; i < planes.Count; i++)
                for (int j = i + 1; j < planes.Count; j++)
                    for (int k = j + 1; k < planes.Count; k++)
                    {
                        Vec3 n1 = planes[i].Normal, n2 = planes[j].Normal, n3 = planes[k].Normal, c = n2.Cross(n3);
                        double det = n1.Dot(c);
                        if (Math.Abs(det) < 1e-9) continue;
                        double d1 = -planes[i].Distance(Vec3.Zero), d2 = -planes[j].Distance(Vec3.Zero), d3 = -planes[k].Distance(Vec3.Zero);
                        var p = (c * d1 + n3.Cross(n1) * d2 + n1.Cross(n2) * d3) / det;
                        if (planes.All(q => q.Distance(p) <= 1e-9)) corners.Add(p);
                    }

            if (corners.Count < 4) return 0;
            var hull = ConvexHull.Compute(corners);
            if (hull.IsDegenerate) return 0;
            double volume = 0;
            for (int i = 0; i + 2 < hull.Indices.Count; i += 3)
                volume += hull.Vertices[hull.Indices[i]].Dot(hull.Vertices[hull.Indices[i + 1]].Cross(hull.Vertices[hull.Indices[i + 2]])) / 6;
            return Math.Abs(volume);
        }

        private static PartSolid Solid(ConvexHull h, string id, WorldPose? pose = null)
        {
            var m = new MeshModel();
            m.Vertices.AddRange(h.Vertices);
            m.Indices.AddRange(h.Indices);
            return new PartSolid(id, m, pose ?? new WorldPose());
        }

        [Fact]
        public void RandomConvexPartsShareWhatTheirPlanesSay()
        {
            var worst = (Error: 0.0, Seed: -1);
            int met = 0, apart = 0;
            for (int seed = 0; seed < 150 * Hunt; seed++)
            {
                var rng = new Random(seed);
                double size = Math.Pow(10, -3 + 2.5 * rng.NextDouble());   // 1 mm … 0.3 m
                List<Vec3> Points(Vec3 off, double flat) => Enumerable.Range(0, 5 + rng.Next(6)).Select(_ => off + new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, (rng.NextDouble() - 0.5) * flat) * size).ToList();
                var a = ConvexHull.Compute(Points(Vec3.Zero, 1));
                var b = ConvexHull.Compute(Points(new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * (1.6 * size), rng.Next(3) == 0 ? 0.05 : 1));
                double exact = Exact(a, b);
                PartSolid sa = Solid(a, "a"), sb = Solid(b, "b");
                var found = PartSolid.Between(sa, sb, 5e-4);
                double side = Math.Pow(exact, 1.0 / 3), got = found?.Volume ?? 0;
                if (exact > 0 && side > 2e-5)
                {
                    met++;
                    Assert.True(found != null, $"seed {seed}: {exact * 1e9} mm³ not found");
                    var box = found!.Value.Max - found.Value.Min;
                    // (what is thinner than a touch is left out: a sliver a few micrometres thick loses its rim)
                    double rim = PartSolid.Touch * Math.Max(box.X * box.Y, Math.Max(box.Y * box.Z, box.X * box.Z));
                    Assert.True(Math.Abs(got - exact) <= 0.01 * exact + rim, $"seed {seed}: size {size * 1000:F1} mm, {exact * 1e9:G5} mm³, not {got * 1e9:G5}");
                    if (Math.Min(box.X, Math.Min(box.Y, box.Z)) > 2e-4 && Math.Abs(got / exact - 1) is var error && error > worst.Error) worst = (error, seed);
                }

                var gap = PartSolid.Gap(sa, sb, 10);
                var convex = ConvexDistance.Between(a.Vertices, b.Vertices);
                if (exact == 0 && convex.Distance > 1e-7)
                {
                    apart++;
                    Assert.True(found == null, $"seed {seed}: shares {got * 1e9} mm³, {convex.Distance * 1000} mm apart");
                    Assert.True(Math.Abs(gap!.Value.Distance - convex.Distance) < 1e-7 + 1e-6 * size, $"seed {seed}: gap {gap.Value.Distance * 1000} mm, not {convex.Distance * 1000}");
                }

                Assert.Equal(got, PartSolid.Between(sb, sa, 5e-4)?.Volume ?? 0, 15);
            }

            _out.WriteLine($"{met} met, {apart} apart; worst volume {worst.Error:P2} (seed {worst.Seed})");
            Assert.True(met > 20 * Hunt && apart > 20 * Hunt);
        }

        /// <summary>
        /// A bracket of three walls along the axes and a leaning tube share what the solid cut of one with the other holds. Thin walls along
        /// the axes are what a straight grid of lines measures badly: all of its rows meet them or none.
        /// </summary>
        [Fact]
        public void HollowPartsShareWhatTheirCutHolds()
        {
            int met = 0;
            for (int seed = 0; seed < 60 * Hunt; seed++)
            {
                var rng = new Random(1000 + seed);
                double R(double lo, double hi) => lo + (hi - lo) * rng.NextDouble();
                double side = R(10, 60), wall = R(1, 4);
                var bracket = Csg.Difference(PrimitiveBuilder.Box(side, side, side), PrimitiveBuilder.Box(side, side, side).Translate(new Vec3(wall, wall, wall)));
                var tube = Csg.Difference(PrimitiveBuilder.Cylinder(side / 4, side, 24), PrimitiveBuilder.Cylinder(side / 4 - wall / 2, side * 2, 24));
                var place = new WorldPose { X = R(-side, side) / 1.5, Y = R(-side, side) / 1.5, Z = R(-side, side) / 1.5, Yaw = R(-180, 180), Pitch = R(-90, 90), Roll = R(-180, 180) };
                for (int i = 0; i < tube.Vertices.Count; i++) tube.Vertices[i] = place.ToWorld(tube.Vertices[i]);   // (mm; the pose is only a way to turn it)
                var both = Csg.Intersection(bracket, tube).ToMeshModel();
                var found = PartSolid.Between(new PartSolid("a", bracket.ToMeshModel(), new WorldPose()), new PartSolid("b", tube.ToMeshModel(), new WorldPose()), 5e-4);
                if (both.TriangleCount == 0)
                {
                    Assert.True(found == null, $"seed {seed}: {found?.Volume * 1e9} mm³ of nothing");
                    continue;
                }

                met++;
                double exact = Math.Abs(MassProperties.FromMesh(both, 1).Volume) * 1e9, got = (found?.Volume ?? 0) * 1e9;
                Assert.True(Math.Abs(got - exact) <= 0.01 * exact + 0.01, $"seed {seed}: {exact:G5} mm³, not {got:G5}");
            }

            _out.WriteLine($"{met} met");
            Assert.True(met > 40 * Hunt);
        }

        /// <summary>Two hollow parts turned and moved together keep their overlap and their gap.</summary>
        [Fact]
        public void TurnedTogetherPartsKeepTheirOverlapAndGap()
        {
            for (int seed = 0; seed < 25 * Hunt; seed++)
            {
                var rng = new Random(1000 + seed);
                double R(double lo, double hi) => lo + (hi - lo) * rng.NextDouble();
                double side = R(10, 60), wall = R(1, 4);
                var bracket = Csg.Difference(PrimitiveBuilder.Box(side, side, side), PrimitiveBuilder.Box(side, side, side).Translate(new Vec3(wall, wall, wall))).ToMeshModel();
                var tube = Csg.Difference(PrimitiveBuilder.Cylinder(side / 4, side, 24), PrimitiveBuilder.Cylinder(side / 4 - wall / 2, side * 2, 24)).ToMeshModel();
                var place = new WorldPose { X = R(-side, side) / 1500, Y = R(-side, side) / 1500, Z = R(-side, side) / 1500, Yaw = R(-180, 180), Pitch = R(-90, 90), Roll = R(-180, 180) };
                var moved = new MeshModel();
                moved.Append(tube);
                for (int i = 0; i < moved.Vertices.Count; i++) moved.Vertices[i] = place.ToWorld(moved.Vertices[i]);
                PartSolid a = new PartSolid("a", bracket, new WorldPose()), b = new PartSolid("b", moved, new WorldPose());
                var one = PartSolid.Between(a, b, 5e-4);
                var gap = one == null ? PartSolid.Gap(a, b, 10) : null;
                for (int k = 0; k < 3; k++)
                {
                    var turn = new WorldPose { X = R(-1, 1), Y = R(-1, 1), Z = R(-1, 1), Yaw = R(-180, 180), Pitch = R(-90, 90), Roll = R(-180, 180) };
                    PartSolid ta = new PartSolid("a", bracket, turn), tb = new PartSolid("b", moved, turn);
                    var two = PartSolid.Between(ta, tb, 5e-4);
                    Assert.True((one == null) == (two == null), $"seed {seed}: {one?.Volume * 1e9} and {two?.Volume * 1e9} mm³");
                    if (one is { } p && two is { } q)
                        Assert.True(Math.Abs(p.Volume - q.Volume) < 0.03 * Math.Max(p.Volume, q.Volume) + 1e-12, $"seed {seed}: {p.Volume * 1e9} and {q.Volume * 1e9} mm³");
                    else
                        Assert.Equal(gap!.Value.Distance, PartSolid.Gap(ta, tb, 10)!.Value.Distance, 10);
                }
            }
        }
    }
}
