using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>When a wire comes to rest in the machine it lies in, and what asking after its contacts gives.</summary>
    [Collection("Alone")]   // (its tests turn a rule of every wire off and on)
    public sealed class CableRestTests
    {
        private readonly ITestOutputHelper _out;

        public CableRestTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// A cart that stands with blocks and plates strewn about on it, and a wire laid among them from plug to plug; null where a
        /// block lies on a plug or shuts the wire in.
        /// </summary>
        private static (PhysicsScene Scene, CableRope Rope)? AmongBlocks(int seed)
        {
            var rnd = new Random(seed);
            double U(double lo, double hi) => lo + (hi - lo) * rnd.NextDouble();
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var cart = scene.AddBody(SceneBody.Box("cart", new Vec3(0.3, 0.3, 0.02), 1, new Vec3(0, 0, 0.5)));
            cart.IsStatic = true;
            var own = new HashSet<SceneBody> { cart };
            double half = U(0.03, 0.08);
            int many = rnd.Next(1, 6);
            for (int n = 0; n < many; n++)
            {
                double high = U(0.005, 0.03);
                var size = rnd.Next(3) == 0 ? new Vec3(U(0.02, 0.06), U(0.001, 0.003), high) : new Vec3(U(0.01, 0.05), U(0.004, 0.03), high);
                var block = scene.AddBody(SceneBody.Box("b" + n, size, 0.1, new Vec3(U(-0.015, 0.015), U(-0.8, 0.8) * half, 0.51 + high / 2 + (rnd.Next(3) == 0 ? U(0, 0.02) : 0))));
                block.Orientation = Quat.FromYaw(U(-0.6, 0.6));
                block.IsStatic = true;
                own.Add(block);
            }

            RopeEnd End(double y, double side) => new RopeEnd { Body = cart, Local = new Vec3(U(-0.01, 0.01), y, U(0.012, 0.04)), Exit = rnd.Next(2) == 0 ? new Vec3(0, side, 0) : Vec3.UnitZ };
            var rope = new CableRope("w", End(-half, 1), End(half, -1), 2 * half * U(1.0, 1.6), new[] { 20, 22, 24, 26, 28 }[rnd.Next(5)]) { InternalTo = own };
            rope.Relax(scene, 1500);
            var p = rope.Points;
            foreach (var at in new[] { p[0], p[1], p[p.Count - 2], p[p.Count - 1] })
                foreach (var b in scene.Bodies.Skip(1))
                    if (b.Shape!.SignedDistance(b.Orientation.InverseRotate(at - b.Position), rope.Radius, out double d, out _) && d < rope.Radius) return null;
            return Enumerable.Range(1, p.Count - 1).Sum(i => (p[i] - p[i - 1]).Length) > 1.03 * rope.Length ? null : (scene, rope);
        }

        /// <summary>Whether the wire is at rest and carried within the time given.</summary>
        private static bool Rests(PhysicsScene scene, CableRope rope, double seconds)
        {
            for (int i = 0; i < seconds * 1000 && !rope.CarriedNow; i++)
            {
                scene.Step(1e-3);
                rope.Step(scene, 1e-3, true);
            }

            return rope.CarriedNow;
        }

        /// <summary>
        /// [uyuyan-tel] A wire strung between two posts over a block: what it lies on bears it as long as it lies there. Its posts and the block together hold up its free weight, awake and
        /// asleep; once asleep it leant on its plugs only, and the block was let go.
        /// </summary>
        [Theory]
        [InlineData(0.09, 0.2)]
        [InlineData(0.07, 0.02)]
        [InlineData(0.105, 0.001)]
        public void AWireAsleepLeansOnWhatItLiesOn(double high, double kg)
        {
            var scene = new PhysicsScene { AirDensity = 0 };
            SceneBody Post(double x) => scene.AddBody(SceneBody.Box("post", new Vec3(0.04, 0.04, 0.1), 1, new Vec3(x, 0, 0.05)));
            var (left, right) = (Post(-0.1), Post(0.1));
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, high), kg, new Vec3(0.01, 0, high / 2)));
            var rope = new CableRope("w", new RopeEnd { Body = left, Local = new Vec3(0, 0, 0.05), Exit = Vec3.UnitZ }, new RopeEnd { Body = right, Local = new Vec3(0, 0, 0.05), Exit = Vec3.UnitZ }, 0.26, 24);
            rope.Relax(scene, 1500);
            double awake = 0, all = 0;
            int n = 0;
            for (int i = 0; i < 8000 && !rope.Asleep; i++)
            {
                rope.Step(scene, 1e-3, true);
                if (rope.Asleep) break;
                double on = -block.Force.Z, sum = on - left.Force.Z - right.Force.Z;
                (awake, all) = (awake + (on - awake) * 0.05, all + (sum - all) * 0.05);   // (over its last twenty steps)
                scene.Step(1e-3);
                n++;
            }

            Assert.True(rope.Asleep, "it comes to rest");
            double asleep = -block.Force.Z, held = asleep - left.Force.Z - right.Force.Z, weight = 9.81 * rope.FreeMass();
            _out.WriteLine($"after {n} ms: the block bears {awake * 1e3:F4} mN awake, {asleep * 1e3:F4} asleep; all together {all * 1e3:F4} and {held * 1e3:F4} mN of {weight * 1e3:F4}");
            Assert.True(awake > 0.1 * weight, "it lies on the block");
            Assert.InRange(asleep / awake, 0.97, 1.03);
            Assert.InRange(held / weight, 0.97, 1.03);
            for (int i = 0; i < 2000; i++)
            {
                scene.Step(1e-3);
                rope.Step(scene, 1e-3, true);
                Assert.True(rope.Asleep, $"what it lies on wakes it after {i} ms");
            }

            Assert.InRange(-block.Force.Z / awake, 0.97, 1.03);
        }

        /// <summary>
        /// [tel-durulur] A wire laid among parts comes to rest there and is carried. Its own solve drew a taut one into the part it
        /// goes round and the contacts afterwards put it back out, by one face and by the next in turn; and both ends of a piece
        /// were put out by all of it wherever the part met it. Either kept a wire shaking for good.
        /// </summary>
        [Fact]
        public void AWireLaidAmongPartsComesToRest()
        {
            int laid = 0;
            var moving = new List<int>();
            for (int seed = 1000; seed < 1400; seed++)
            {
                if (AmongBlocks(seed) is not { } c) continue;
                laid++;
                if (!Rests(c.Scene, c.Rope, 4)) moving.Add(seed);
            }

            _out.WriteLine($"of {laid} wires {moving.Count} still move after 4 s ({string.Join(", ", moving)})");
            Assert.True(laid > 250, $"{laid} wires laid");
            Assert.True(moving.Count <= laid / 100, $"{moving.Count} of {laid} are still moving");
        }

        /// <summary>[tel-durulur] The wires that shook for good while they met the parts only after their own solve.</summary>
        [Fact]
        public void AWireDrawnOverAnEdgeIsHeldInItsOwnSolve()
        {
            try
            {
                var text = new List<string>();
                int before = 0, now = 0, laid = 0;
                foreach (int seed in new[] { 2064, 2076, 2156, 2355, 2358, 2365, 2562, 2729, 2924, 2993, 3320 })
                {
                    CableRope.Settles = false;
                    if (AmongBlocks(seed) is not { } old) continue;
                    bool was = Rests(old.Scene, old.Rope, 3);
                    CableRope.Settles = true;
                    if (AmongBlocks(seed) is not { } c) continue;
                    laid++;
                    bool rests = Rests(c.Scene, c.Rope, 3);
                    if (!was) before++;
                    if (!rests) now++;
                    text.Add($"{seed} {(was ? "rests" : "shakes")} -> {(rests ? "rests" : "shakes")}");
                }

                _out.WriteLine(string.Join("; ", text));
                Assert.True(before >= 2, $"{before} of {laid} shake with the contacts after the solve alone");
                Assert.Equal(0, now);
            }
            finally
            {
                CableRope.Settles = true;
            }
        }

        /// <summary>
        /// How many steps a wire hanging under a cart is stepped in each round of the cart's speeding up, braking, speeding up less
        /// and going on as it goes; between two walls of the cart, or free.
        /// </summary>
        private static int[] Rounds(double length, bool walls, double g, int rounds)
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var cart = scene.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.5)));
            cart.IsStatic = cart.IsKinematic = true;
            var own = new HashSet<SceneBody> { cart };
            var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, -0.03), Exit = -Vec3.UnitZ }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, -0.03), Exit = -Vec3.UnitZ }, length, 22) { InternalTo = own };
            foreach (int side in walls ? new[] { -1, 1 } : Array.Empty<int>())
            {
                var wall = scene.AddBody(SceneBody.Box("wall" + side, new Vec3(0.002, 0.16, 0.1), 0.01, new Vec3(0.15 + side * (rope.Radius + 0.0012), 0, 0.42)));
                wall.IsStatic = wall.IsKinematic = true;
                own.Add(wall);
            }

            rope.Relax(scene, 1500);
            Assert.True(Rests(scene, rope, 8), "hanging still under its cart it is carried");
            var stepped = new int[rounds];
            for (int n = 0; n < rounds; n++)
                foreach (double push in new[] { g, -g, 0.7 * g, 0 })
                {
                    for (int i = 0; i < 700; i++)
                    {
                        foreach (var b in own) b.Velocity += new Vec3(push * 9.81e-3, 0, 0);
                        scene.Step(1e-3);
                        rope.Step(scene, 1e-3, true);
                        if (!rope.CarriedNow) stepped[n]++;
                    }
                }

            return stepped;
        }

        /// <summary>
        /// [denenmis-ivme] A lead that cannot swing is let go when it first feels a pull, and not at every one after it; one that
        /// does swing is let go every time.
        /// </summary>
        [Fact]
        public void AWireThatDidNotSwingIsNotTriedAgain()
        {
            try
            {
                CableRope.KeepTried = false;
                var before = Rounds(0.16, true, 0.4, 3);
                CableRope.KeepTried = true;
                var now = Rounds(0.16, true, 0.4, 3);
                var free = Rounds(0.16, false, 0.4, 3);
                _out.WriteLine($"steps of 2800 in each round: between walls {string.Join(", ", before)} tried anew, {string.Join(", ", now)} with what it lay still under kept; hanging free {string.Join(", ", free)}");
                Assert.True(before[2] > 400, "each time let go, tried anew");
                Assert.True(now[0] > 0, "the first time it is tried");
                Assert.Equal(0, now[2]);
                Assert.True(free.Min() > 1500, "one that swings is let go every time");
            }
            finally
            {
                CableRope.KeepTried = true;
            }
        }

        /// <summary>A panel of the kind a car's model has: a bent sheet of long slivers with fine corners.</summary>
        private static MeshModel Panel(Random rnd)
        {
            var m = new MeshModel();
            int wide = 6 + rnd.Next(30), along = 2 + rnd.Next(4);
            double turn = 0.3 + 2.5 * rnd.NextDouble();
            for (int j = 0; j <= along; j++)
                for (int i = 0; i <= wide; i++)
                {
                    double a = turn * i / wide;
                    m.Vertices.Add(new Vec3(0.03 * Math.Cos(a) + 0.0005 * rnd.NextDouble(), 0.12 * ((double)j / along - 0.5), 0.03 * Math.Sin(a)));
                }

            for (int j = 0; j < along; j++)
                for (int i = 0; i < wide; i++)
                {
                    if (rnd.Next(12) == 0) continue;   // a hole
                    int v = j * (wide + 1) + i;
                    m.Indices.AddRange(new[] { v, v + 1, v + wide + 1, v + 1, v + wide + 2, v + wide + 1 });
                }

            return m;
        }

        /// <summary>
        /// [tel-ucuz] The triangles kept about a place, and those of a box along a piece, give what the whole panel gives: how far
        /// it is and which way, and whether a way crosses it.
        /// </summary>
        [Fact]
        public void TheTrianglesKeptNearAPieceGiveWhatThePanelGives()
        {
            var rnd = new Random(5);
            Vec3 About(double size) => new Vec3(size * (rnd.NextDouble() - 0.5), size * (rnd.NextDouble() - 0.5), size * (rnd.NextDouble() - 0.5));
            int near = 0, met = 0, crossed = 0;
            for (int n = 0; n < 60; n++)
            {
                var mesh = Panel(rnd);
                var tree = new MeshBvh(mesh);
                var set = new MeshBvh.NearSet();
                var closer = new MeshBvh.NearSet();
                int[] few = new int[4], along = new int[4];
                for (int k = 0; k < 200; k++)
                {
                    var on = mesh.Vertices[rnd.Next(mesh.Vertices.Count)] + About(0.004);
                    tree.Near(on, 0.0015, set);
                    tree.Near(set, on + About(0.0001), 0.0011, closer);
                    for (int q = 0; q < 4; q++)
                    {
                        var p = on + About(0.0005);
                        foreach (var (kept, reach) in new[] { (set, 0.0010), (closer, 0.0006) })
                        {
                            if ((p - kept.At).Length + reach > kept.Reach) continue;
                            bool whole = tree.ClosestPoint(p, reach, out var c0, out _, out double d0), part = tree.ClosestAmong(kept, p, reach, out var c1, out _, out double d1);
                            Assert.Equal(whole, part);
                            near++;
                            if (!whole) continue;
                            met++;
                            Assert.InRange(Math.Abs(d0 - d1), 0, 1e-12);
                            Assert.InRange((c0 - c1).Length, 0, d0 < 1e-6 ? 1e-9 : 1e-6);
                        }
                    }

                    // a piece of wire and where it lay a moment before, and the ways between their ends
                    var a = on;
                    var b = on + About(0.02);
                    Vec3 a0 = a + About(0.002), b0 = b + About(0.002);
                    var q4 = RobotTwin.CoreSim.Modeling.ModelReferences.ZTo(b - a);
                    Vec3 In(Vec3 p) => q4.InverseRotate(p - a);
                    var spare = new Vec3(1e-4, 1e-4, 1e-4);
                    var lo = Vec3.Min(Vec3.Min(In(a), In(b)), Vec3.Min(In(a0), In(b0))) - spare;
                    var hi = Vec3.Max(Vec3.Max(In(a), In(b)), Vec3.Max(In(a0), In(b0))) + spare;
                    int count = tree.Within(Vec3.Min(Vec3.Min(a, b), Vec3.Min(a0, b0)) - spare, Vec3.Max(Vec3.Max(a, b), Vec3.Max(a0, b0)) + spare, ref few);
                    count = tree.Within(few, count, a, q4, lo, hi, ref along);
                    foreach (var (from, to) in new[] { (a, b), (a0, b0), (a0, a), (b0, b), (a, b0), (b, a0) })
                    {
                        double length = (to - from).Length;
                        bool whole = tree.Raycast(from, (to - from) / length, length, out _);
                        Assert.Equal(whole, tree.Meets(from, to, along, count));
                        if (whole) crossed++;
                    }
                }
            }

            _out.WriteLine($"{near} places asked, {met} within reach of the panel; {crossed} of {60 * 200 * 6} ways cross it");
            Assert.True(met > 1000 && crossed > 1000, "the panel was met");
        }

        /// <summary>[tel-ucuz] A hull's faces asked several at a time give what they give one after another, to the last bit.</summary>
        [Fact]
        public void AHullsFacesAskedTogetherGiveWhatTheyGiveOneByOne()
        {
            var rnd = new Random(7);
            Vec3 In(double size) => new Vec3(size * (rnd.NextDouble() - 0.5), size * (rnd.NextDouble() - 0.5), size * (rnd.NextDouble() - 0.5));
            int met = 0, near = 0, met2 = 0;
            long asked = 0, of = 0;
            for (int n = 0; n < 200; n++)
            {
                var hull = CollisionShape.ConvexHull(Enumerable.Range(0, 5 + rnd.Next(80)).Select(_ => In(0.06)).ToList(), 64);
                var faces = hull.SideBySide;
                for (int k = 0; k < 300; k++)
                {
                    double r = 0.0003 + 0.001 * rnd.NextDouble();
                    var p = In(0.08);
                    double about = 0.02 * rnd.NextDouble();
                    bool within = hull.SignedDistance(p, about, out _, out _);
                    Assert.Equal(within, hull.IsWithin(p, about));
                    if (within) near++;

                    Vec3 a = p, b = p + In(0.02);
                    double best = double.MaxValue;
                    var way = Vec3.Zero;
                    bool overlap = true;
                    for (int f = 0; f < hull.Planes.Length && overlap; f++)
                    {
                        var u = hull.Planes[f].Normal;
                        u /= u.Length;
                        double lo = hull.Vertices.Min(v => v.Dot(u)), hi = hull.Vertices.Max(v => v.Dot(u)), pa = a.Dot(u), pb = b.Dot(u);
                        faces.Reach(u, out double lo1, out double hi1);
                        Assert.Equal(lo, lo1);
                        Assert.Equal(hi, hi1);
                        double up = hi - (Math.Min(pa, pb) - r), down = Math.Max(pa, pb) + r - lo;
                        overlap = up > 0 && down > 0;
                        if (up < best) (best, way) = (up, u);
                        if (down < best) (best, way) = (down, -u);
                    }

                    Assert.Equal(overlap, faces.Overlaps(a, b, r, out double best1, out var way1, out double from, out double to));

                    // and while it hardly moves, the few faces that can matter
                    var few = new HullFaces.FewFaces();
                    faces.Near(a, b, r, few);
                    for (int m = 0; m < 4; m++)
                    {
                        Vec3 a2 = a + In(1).Normalized() * (HullFaces.Slack * rnd.NextDouble()), b2 = b + In(1).Normalized() * (HullFaces.Slack * rnd.NextDouble());
                        bool o1 = faces.Overlaps(a2, b2, r, out double q1, out var w1, out double f1, out double t1);
                        Assert.Equal(o1, faces.Overlaps(few, a2, b2, r, out double q2, out var w2, out double f2, out double t2));
                        if (o1) Assert.Equal((q1, w1, f1, t1), (q2, w2, f2, t2));
                        if (few.Sure < 0.02) Assert.True(hull.SignedDistance((a2 + b2) * 0.5, few.Sure, out _, out _), "surely within");
                    }

                    asked += few.Count;
                    of += hull.Planes.Length;
                    if (!overlap) continue;
                    met++;
                    Assert.Equal(best, best1);
                    Assert.Equal(way, way1);
                    if (from >= to) continue;
                    met2++;
                    foreach (double t in new[] { from, to })
                        Assert.True(hull.Planes.All(q => q.Distance(a + (b - a) * t) < r + 1e-9), "the ends of the stretch are in reach of the solid");
                }
            }

            _out.WriteLine($"{near} places near a hull, {met} pieces across one ({met2} within its faces); of {of} faces {asked} can matter");
            Assert.True(near > 3000 && met2 > 3000, "the hulls were met");
        }
    }
}
