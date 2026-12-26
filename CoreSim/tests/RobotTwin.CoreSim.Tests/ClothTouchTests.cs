using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-temas] What a cloth touches is solved with it (Mechanics/Cloth.Contact.cs). Put out of a surface after its own solve, a stiff sheet gained energy from
    /// nowhere: of sixty random sheets let fall fourteen went to infinity as they landed and twenty-seven more gained some, and a box set on a tablecloth went through it.
    /// </summary>
    public class ClothTouchTests
    {
        private readonly ITestOutputHelper _out;

        public ClothTouchTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Built(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>
        /// Sheets of random material, size, thickness and tilt, some held by an edge, let fall on up to two random boxes, balls and cylinders, some of them loose: the
        /// kinetic, elastic and potential energy of the sheet and the loose bodies together only ever goes down (within a hundredth of the sheet's fall over a metre).
        /// A body pressed into the ground's own springiness has work of the ground's in it, not of the sheet's: it is taken no lower than it stood before the sheet came.
        /// </summary>
        [Theory]
        [InlineData(0, 8)]
        public void ASheetLetFallGainsNoEnergy(int from, int to) => Fall(from, to);

        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(8, 38)]
        [InlineData(38, 68)]
        [InlineData(68, 98)]
        [InlineData(1030, 1060)]
        public void ManySheetsLetFallGainNoEnergy(int from, int to) => Fall(from, to);

        /// <summary>
        /// [kumas-hiz] Two of them where a sheet's edge runs along a box's and the substep's touches do not settle, set down a millionth of a millimetre apart: in one of five the
        /// last touches' springs, thousands of newtons nothing answered to, threw the box of a kilogram metres high. [kumas-yuz] In one of twenty of the other a particle on
        /// the floor, pressed into the box's side, was taken for one under the box, and jacked it up.
        /// </summary>
        [Theory]
        [InlineData(1041, 10)]
        [InlineData(2353, 13)]
        public void ABoxIsNotThrownByTouchesThatNeverSettled(int seed, int times)
        {
            for (int i = 0; i < times; i++) Fall(seed, seed + 1, i * 1e-9);
        }

        /// <summary>[kumas-hiz] The angle the sheet's bends are worked out with, a vector at a time, is the system's own to the last bit or two, whichever way it looks.</summary>
        [Fact]
        public void TheVectorsAngleIsTheSystemsOwn()
        {
            var r = new Random(5);
            int w = Vector<double>.Count;
            double[] y = new double[w], x = new double[w];
            for (int i = 0; i < 100000; i++)
            {
                for (int k = 0; k < w; k++)
                {
                    double a = (2 * r.NextDouble() - 1) * Math.PI, size = Math.Pow(10, 12 * r.NextDouble() - 6);
                    if (i % 3 == 0) a = Math.Sign(a) * Math.Pow(10, -14 * r.NextDouble());
                    if (i % 7 == 0) a = Math.Sign(a) * Math.PI * (1 - Math.Pow(10, -14 * r.NextDouble()));
                    (y[k], x[k]) = (Math.Sin(a) * size, Math.Cos(a) * size);
                }

                var v = ClothSheet.Angle(new Vector<double>(y), new Vector<double>(x));
                for (int k = 0; k < w; k++)
                {
                    double own = Math.Atan2(y[k], x[k]);
                    Assert.True(Math.Abs(v[k] - own) <= 5e-16 * Math.Abs(own), $"{y[k]:r}, {x[k]:r}: {v[k]:r}, the system's {own:r}");
                }
            }

            foreach (var (a, b) in new[] { (0.0, 0.0), (0, 1), (1, 0), (-1, 0), (0, -1), (1, -1), (-1, -1) })
                Assert.Equal(Math.Atan2(a, b), ClothSheet.Angle(new Vector<double>(a), new Vector<double>(b))[0], 15);
        }

        /// <summary>
        /// [kumas-hiz] What a stiff sheet costs: a sheet of paper that tumbles down keeps its factor from one substep to the next, turned with it, and conjugate gradients take a
        /// few iterations with it; by themselves they took a hundred, or a new factor at each solve.
        /// </summary>
        [Fact]
        public void ATumblingSheetOfPaperKeepsItsFactor()
        {
            var w = new WorldDocument();
            w.Environment.WindX = 3;
            var sheet = w.AddBody("box", .3, .2, .0002, new WorldPose { Z = .4, Pitch = 20 }, "KAĞIT");
            sheet.Parameters[WorldPhysics.ClothKey] = "true";
            w.AddBody("box", .15, .15, .15, new WorldPose { X = .1 }, "AHŞAP").IsStatic = true;
            var p = Built(w);
            var c = p.Cloths.Single();
            for (int i = 0; i < 450; i++) p.Advance(1e-3, null);
            _out.WriteLine($"{c.Solves} solves, {c.SolveIterations} iterations, {c.Factors} factors");
            Assert.InRange(c.SolveIterations, 1, 12 * c.Solves);
            Assert.InRange(c.Factors, 1, c.Solves / 4);
        }

        private void Fall(int from, int to, double higher = 0)
        {
            var bad = new List<string>();
            for (int seed = from; seed < to; seed++)
            {
                var r = new Random(9100 + seed);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                T One<T>(params T[] x) => x[r.Next(x.Length)];
                var w = new WorldDocument();
                string material = One("PAMUK", "PLA", "ÇELİK", "ALÜMİNYUM", "KAUÇUK", "KAĞIT", "");
                double wide = U(.1, .6), deep = U(.1, .6), t = One(.0002, .0005, .001, .002);
                U(0, 1);
                double pitch = One(0, 90, U(0, 90)), roll = One(0, U(-90, 90)), z = U(.31, .4) + Math.Max(wide, deep) * .5;
                var sheet = w.AddBody("box", wide, deep, t, new WorldPose { Z = z + higher, Pitch = pitch, Roll = roll }, material);
                sheet.Parameters[WorldPhysics.ClothKey] = "true";
                if (One("", "", "edge") != "") sheet.IsStatic = true;   // its edge is held
                var loose = new List<string>();
                int things = r.Next(3);
                string what = "";
                for (int i = 0; i < things; i++)
                {
                    string shape = One("box", "sphere", "cylinder");
                    double s = U(.04, .15);
                    var o = w.AddBody(shape, s, s, s * U(.5, 1.5), new WorldPose { X = -.16 + .32 * i, Y = U(-deep, deep) / 2, Z = .0002 }, One("PLA", "ÇELİK", "AHŞAP"));
                    o.IsStatic = r.Next(2) == 0;
                    if (!o.IsStatic) loose.Add(o.Id);
                    what += $", {shape} {s * 1e3:0}{(o.IsStatic ? "" : " loose")}";
                }

                var p = Built(w);
                var c = p.Cloths.Single();
                var stood = new Dictionary<string, double>();
                double least = double.PositiveInfinity, most = 0;
                int at = 0;
                for (int i = 0; i < 700; i++)
                {
                    p.Advance(1e-3, null);
                    if (i == 99) foreach (var id in loose) stood[id] = p.Scene.FindBody(id)!.Position.Z;   // (no sheet lands sooner)
                    if (i < 99) continue;
                    double e = Energy(p, c, stood);
                    if (!double.IsFinite(e))
                    {
                        (most, at) = (double.PositiveInfinity, i);
                        break;
                    }

                    least = Math.Min(least, e);
                    if (e - least > most) (most, at) = (e - least, i);
                }

                double share = most / (c.Mass * 9.80665);
                _out.WriteLine($"{seed}: {material} {wide * 1e3:0} × {deep * 1e3:0} × {t * 1e3:0.0}, tilt {pitch:0}/{roll:0}{(sheet.IsStatic ? ", held" : "")}{what}: gained {share * 1e3:0.00} mm of its height at {at} ms");
                if (!(share < 0.01)) bad.Add($"{seed} gained {share * 1e3:0.0} mm of its height at {at} ms");
            }

            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }

        private static double Energy(WorldPhysics p, ClothSheet c, Dictionary<string, double> loose)
        {
            var (membrane, bending) = c.ElasticEnergy();
            double e = c.KineticEnergy + membrane + bending + c.Mass * 9.80665 * c.Centre.Z;
            foreach (var (id, stood) in loose)
            {
                var b = p.Scene.FindBody(id)!;
                var spin = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + b.Mass * 9.80665 * Math.Max(stood, b.Position.Z)
                    + 0.5 * (b.Inertia.X * spin.X * spin.X + b.Inertia.Y * spin.Y * spin.Y + b.Inertia.Z * spin.Z * spin.Z);
            }

            return e;
        }

        /// <summary>A box let fall on a tablecloth stands on it, the cloth between it and the table, and stands still.</summary>
        [Theory]
        [InlineData("PLA")]
        [InlineData("ÇELİK")]
        public void ABoxOnATableclothStandsOnIt(string material)
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", .1, .1, .1, new WorldPose { Z = 0.23 }, material);
            w.AddBody("box", .6, .6, .2, new WorldPose(), "AHŞAP").IsStatic = true;
            var cloth = w.AddBody("box", .5, .5, .0004, new WorldPose { Z = 0.21 }, "PAMUK");
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            var p = Built(w);
            var b = p.Scene.FindBody(box.Id)!;
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            double low = double.MaxValue, high = double.MinValue, fastest = 0;
            for (int i = 0; i < 300; i++)
            {
                p.Advance(1e-3, null);
                (low, high, fastest) = (Math.Min(low, b.Position.Z - 0.05), Math.Max(high, b.Position.Z - 0.05), Math.Max(fastest, b.Velocity.Length));
            }

            _out.WriteLine($"{material}, {b.Mass:0.0} kg: its bottom at {low * 1e3:0.000}–{high * 1e3:0.000} mm over a 200 mm table, at most {fastest * 1e3:0.0} mm/s");
            double thick = 2 * p.Cloths.Single().CollisionRadius;
            Assert.InRange(low, 0.2 + thick - 1e-4, 0.2 + thick + 1e-4);
            Assert.InRange(high, 0.2 + thick - 1e-4, 0.2 + thick + 1e-4);
            Assert.InRange(fastest, 0, 2e-3);
        }

        /// <summary>Random boxes and cylinders let fall on random tablecloths: each comes to rest on the cloth, as high as it is thick.</summary>
        [Theory]
        [InlineData(0, 4)]
        public void ARandomBoxStandsOnATablecloth(int from, int to) => Stand(from, to);

        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(4, 24)]
        [InlineData(24, 44)]
        [InlineData(44, 60)]
        public void ManyBoxesStandOnTablecloths(int from, int to) => Stand(from, to);

        private void Stand(int from, int to)
        {
            var bad = new List<string>();
            for (int seed = from; seed < to; seed++)
            {
                var r = new Random(500 + seed);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                T One<T>(params T[] x) => x[r.Next(x.Length)];
                var w = new WorldDocument();
                w.AddBody("box", .6, .6, .2, new WorldPose(), "AHŞAP").IsStatic = true;
                string shape = One("box", "box", "cylinder"), material = One("PLA", "ÇELİK", "AHŞAP"), woven = One("PAMUK", "KAUÇUK", "KAĞIT", "fabric");
                double wide = U(.04, .2), high = U(.03, .2), t = One(.0003, .0005, .001);
                var box = w.AddBody(shape, wide, shape == "cylinder" ? wide : U(.04, .2), high, new WorldPose { X = U(-.1, .1), Y = U(-.1, .1), Z = .21, Yaw = U(0, 90) }, material);
                var cloth = w.AddBody("box", .5, .5, t, new WorldPose { Z = .203 }, woven);
                cloth.Parameters[WorldPhysics.ClothKey] = "true";
                cloth.Parameters["cloth.cells"] = One("16", "24", "32");
                var p = Built(w);
                var b = p.Scene.FindBody(box.Id)!;
                double stands = .2 + 2 * p.Cloths.Single().CollisionRadius, off = 0, speed = 0;
                for (int i = 0; i < 1500; i++)
                {
                    p.Advance(1e-3, null);
                    if (i < 1000) continue;
                    off = Math.Max(off, Math.Abs(b.Position.Z - high / 2 - stands));
                    speed += b.Velocity.Length / 500;
                }

                string what = $"{seed}: {shape} {material} {b.Mass:0.00} kg on {woven} {t * 1e3:0.0} mm, {cloth.Parameters["cloth.cells"]} cells";
                _out.WriteLine($"{what}: at most {off * 1e6:0} µm from where it stands, {speed * 1e3:0.00} mm/s");
                if (!(off < 1e-4 && speed < 2e-3)) bad.Add($"{what}: {off * 1e6:0} µm off, {speed * 1e3:0.0} mm/s");
            }

            Assert.True(bad.Count == 0, string.Join("; ", bad));
        }

        /// <summary>
        /// Taken back to a moment in the middle of its touches, or to one it slept through, a run goes on to the bit as it did: what its touches are strained by comes back,
        /// and what a sleeping sheet bears.
        /// </summary>
        [Theory]
        [InlineData(0.5, 0.15, false)]
        [InlineData(0.32, 3, true)]
        public void AClothUnderABoxGoesOnToTheBitFromACheckpoint(double wide, double before, bool sleeps)
        {
            var w = new WorldDocument();
            w.AddBody("box", .1, .1, .1, new WorldPose { Z = 0.23, Yaw = 20 }, "PLA");
            w.AddBody("box", .3, .3, .2, new WorldPose(), "AHŞAP").IsStatic = true;
            w.AddBody("box", wide, wide, .0004, new WorldPose { Z = 0.21 }, "PAMUK").Parameters[WorldPhysics.ClothKey] = "true";
            using var s = new ApiSession();
            Ok("world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Step(before);
            Assert.Equal(sleeps, (bool)Ok("cloth.list", new JsonObject())[0]!["asleep"]!);
            Assert.False((bool)Ok("sim.checkpoint", new JsonObject { ["name"] = "at" })["replayed"]!);
            Step();
            Ok("sim.checkpoint", new JsonObject { ["name"] = "a" });
            Ok("sim.checkpoint_restore", new JsonObject { ["id"] = "at" });
            Step();
            Ok("sim.checkpoint", new JsonObject { ["name"] = "b" });
            var diff = Ok("sim.checkpoint_diff", new JsonObject { ["a"] = "a", ["b"] = "b" });
            Assert.True((bool)diff["equal"]!, diff["parts"]!.ToJsonString());

            void Step(double seconds = 0.15) => Ok("sim.step", new JsonObject { ["duration"] = seconds });

            JsonNode Ok(string method, JsonObject p)
            {
                bool ok = true;
                var a = JsonNode.Parse(s.Handle(new JsonObject { ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString(), ref ok, null)!)!;
                Assert.True(a["error"] == null, method + ": " + a["error"]?.ToJsonString());
                return a["result"]!;
            }
        }

        /// <summary>A steel sheet let fall on a box lies on it: a sheet of that stiffness is what an unsolved touch blew up soonest.</summary>
        [Fact]
        public void ASteelSheetLiesOnABox()
        {
            var w = new WorldDocument();
            w.AddBody("box", .2, .2, .2, new WorldPose(), "PLA").IsStatic = true;
            w.AddBody("box", .5, .5, .001, new WorldPose { Z = .22 }, "ÇELİK").Parameters[WorldPhysics.ClothKey] = "true";
            var p = Built(w);
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var c = p.Cloths.Single();
            double low = c.Positions.Min(q => q.Z), high = c.Positions.Max(q => q.Z), fastest = c.Velocities.Max(v => v.Length);
            _out.WriteLine($"between {low * 1e3:0.00} and {high * 1e3:0.00} mm, at most {fastest * 1e3:0.0} mm/s");
            Assert.InRange(high, 0.2 + c.CollisionRadius - 1e-4, 0.2 + c.CollisionRadius + 1e-3);
            Assert.InRange(low, 0.195, high);
            Assert.InRange(fastest, 0, 0.02);
        }

        /// <summary>A cloth let fall across a rod's middle hangs down it evenly, whatever the grid and the step.</summary>
        [Theory]
        [InlineData(16, 1e-3)]
        [InlineData(16, 2.5e-4)]
        [InlineData(24, 1e-3)]
        public void AClothHangsEvenlyOverARod(int cells, double dt)
        {
            var w = new WorldDocument();
            w.AddBody("cylinder", 0.02, 0.02, 0.6, new WorldPose { Y = 0.3, Z = 0.3, Roll = 90 }, "ÇELİK").IsStatic = true;
            var cloth = w.AddBody("box", 0.4, 0.4, 0.0003, new WorldPose { Z = 0.35 }, "fabric");
            cloth.MassKg = 0.15 * 0.4 * 0.4;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            cloth.Parameters["cloth.cells"] = cells.ToString();
            var p = Built(w);
            var c = p.Cloths.Single();
            c.MaxSubstep = dt;
            for (int i = 0; i < (int)Math.Round(1.5 / dt); i++) p.Advance(dt, null);
            int u = c.Nx - 1, v = c.Ny - 1;
            var corners = new[] { c.Index(0, 0), c.Index(u, 0), c.Index(0, v), c.Index(u, v) }.Select(k => c.Positions[k]).ToArray();
            _out.WriteLine($"{cells} cells, {dt * 1e3} ms: corners {string.Join(" ", corners.Select(q => $"({q.X * 1e3:0} {q.Y * 1e3:0} {q.Z * 1e3:0})"))} mm");
            foreach (var q in corners)
            {
                Assert.InRange(q.Z, 0.115, 0.135);
                Assert.InRange(Math.Abs(q.X), 0.022, 0.040);
                Assert.InRange(Math.Abs(q.Y), 0.19, 0.21);
            }
        }
    }
}
