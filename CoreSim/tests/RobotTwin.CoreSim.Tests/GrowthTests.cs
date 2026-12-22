using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [buyume] How the time of a job grows when the job is twice as big. A speed test at one size does not see it: adding
    /// objects took the cube of their number and the rule check the square of the board's parts, each quick enough at the
    /// size it was tried at. The ratio does not depend on the machine: twice the work is twice the time, four times where
    /// everything is compared with everything.
    /// </summary>
    [Collection("Alone")]
    public class GrowthTests
    {
        private readonly ITestOutputHelper _out;

        public GrowthTests(ITestOutputHelper output) => _out = output;

        /// <summary>The job at n and at 2n, each the quickest of a few; tried again when the machine was busy with something else.</summary>
        private void GrowsEvenly(string what, int n, Func<int, Action> make, double most = 3)
        {
            Best(make, n, 1);   // compiled and warm
            double ratio = 0;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                double one = Best(make, n, 5), two = Best(make, 2 * n, 5);
                ratio = two / one;
                _out.WriteLine($"{what}: {n} → {one:F2} ms, {2 * n} → {two:F2} ms, ×{ratio:F2}");
                if (ratio < most) return;
            }

            Assert.Fail($"{what} takes ×{ratio:F1} the time for twice the size (at most ×{most})");
        }

        private static double Best(Func<int, Action> make, int n, int times)
        {
            double best = double.PositiveInfinity;
            for (int k = 0; k < times; k++)
            {
                var job = make(n);
                var w = Stopwatch.StartNew();
                job();
                best = Math.Min(best, w.Elapsed.TotalMilliseconds);
            }

            return best;
        }

        [Fact]
        public void APatternTakesTwiceAsLongForTwiceTheCopies() => GrowsEvenly("pattern", 1000, n =>
        {
            var w = new WorldDocument();
            var b = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose());
            return () => WorldPatterns.Linear(w, new[] { b.Id }, n, new Vec3(0.2, 0, 0));
        });

        [Fact]
        public void AThousandObjectsOfOneNameAreAddedAtOnce()
        {
            // one by one each reads the names in use once: the square of their number, but of a few nanoseconds (it was the cube)
            GrowsEvenly("adding", 1000, n =>
            {
                var w = new WorldDocument();
                return () =>
                {
                    for (int i = 0; i < n; i++) w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = i });
                };
            }, 6);
        }

        [Fact]
        public void TheRuleCheckGrowsWithTheBoard() => GrowsEvenly("rule check", 400, n =>
        {
            var board = Board(n, 3, scattered: true);
            return () => DesignRuleChecker.Check(board);
        });

        [Fact]
        public void TheNetlistOfAWiredSchematicGrowsWithIt() => GrowsEvenly("netlist", 400, n =>
        {
            var s = Labelled(n);
            SchematicTidy.Apply(s, PartLibrary.Default);   // each label a wire and a symbol
            return () => s.BuildNetlist(PartLibrary.Default);
        });

        [Fact]
        public void TidyingASchematicGrowsWithIt() => GrowsEvenly("tidying", 200, n =>
        {
            var s = Labelled(n);
            return () => SchematicTidy.Apply(s, PartLibrary.Default);
        }, 4);   // the designators are looked for one by one (it was eight times)

        /// <summary>Resistors on a wide grid, a supply or ground label on each pin.</summary>
        private static Schematic Labelled(int n)
        {
            var lib = PartLibrary.Default;
            var s = new Schematic();
            var preset = lib.Presets.First(p => lib.Get(p.PartId).Pins.Count == 2 && lib.Get(p.PartId).RefPrefix == "R");
            int row = (int)Math.Ceiling(Math.Sqrt(n));
            for (int i = 0; i < n; i++)
            {
                var part = s.AddPart(lib, preset.Id, new GridPoint(i % row * 40, i / row * 40));
                var pins = lib.Get(part.PartId).Pins;
                s.Labels.Add(new NetLabel { Name = "GND", Position = part.Transform(pins[0].X, pins[0].Y) });
                s.Labels.Add(new NetLabel { Name = i % 2 == 0 ? "5V" : "3V3", Position = part.Transform(pins[1].X, pins[1].Y) });
            }

            return s;
        }

        [Fact]
        public void PlacingGrowsNoFasterThanPartsTimesPlaces() => GrowsEvenly("placement", 120, n =>
        {
            var board = Board(n, 5, scattered: false);
            return () => AutoPlacer.Place(board);
        }, 6);   // each part looks over the whole board: four times (it was seven)

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARowOfBodiesTakesTwiceAsLongAlongEitherAxis(bool alongY) => GrowsEvenly("row along " + (alongY ? "y" : "x"), 1600, n =>
        {
            var s = new PhysicsScene();
            for (int i = 0; i < n; i++) s.AddBody(SceneBody.Sphere("b" + i, 0.1, 1, alongY ? new Vec3(0, i * 0.5, 0.099) : new Vec3(i * 0.5, 0, 0.099)));
            for (int i = 0; i < 5; i++) s.Step(0.001);
            return () =>
            {
                for (int i = 0; i < 10; i++) s.Step(0.001);
            };
        });

        /// <summary>A board of small parts with tracks and vias between them, its size growing with their number.</summary>
        private static BoardDocument Board(int n, int seed, bool scattered)
        {
            var r = new Random(seed);
            double side = Math.Ceiling(Math.Sqrt(n) * 10);
            var b = new BoardDocument { Width = side, Height = side };
            var ids = FootprintLibrary.KnownIds.Where(id => FootprintLibrary.Get(id)!.Pads.Count is >= 2 and <= 8).Take(8).ToArray();
            string Net() => "N" + r.Next(n);
            for (int i = 0; i < n; i++)
            {
                var c = new BoardComponent { RefDes = "U" + (i + 1), FootprintId = ids[r.Next(ids.Length)], X = r.NextDouble() * side, Y = r.NextDouble() * side };
                foreach (var p in FootprintLibrary.Get(c.FootprintId)!.Pads) c.PadNets[p.Name] = Net();
                b.Components.Add(c);
            }

            if (!scattered) return b;
            for (int i = 0; i < 3 * n; i++)
            {
                double x = r.NextDouble() * side, y = r.NextDouble() * side;
                b.Tracks.Add(new Track { Net = Net(), Layer = i % 2 == 0 ? CopperLayer.Top : CopperLayer.Bottom, X1 = x, Y1 = y, X2 = x + 4 * r.NextDouble() - 2, Y2 = y + 4 * r.NextDouble() - 2 });
                if (i % 3 == 0) b.Vias.Add(new Via { Net = Net(), X = y, Y = x });
            }

            return b;
        }
    }

    /// <summary>[ad-hiz] [drc-hiz] [tarama] The quicker ways find what the plain ones do.</summary>
    public class SameAsBeforeTests
    {
        [Fact]
        public void TheFirstFreeNameIsTheOneFoundByAskingForEach()
        {
            var r = new Random(4);
            var stems = new[] { "Kutu", "kutu", "Kutu 2", "Direk", "KUTU 02", "Kutu 1", "Kutu x", "Kutu  3", "Kutu 99999999999", "Kutu -3" };
            for (int round = 0; round < 400; round++)
            {
                var w = new WorldDocument();
                for (int k = r.Next(12); k > 0; k--)
                {
                    var o = w.AddBody("box", 1, 1, 1, new WorldPose());
                    o.Name = stems[r.Next(stems.Length)] + (r.Next(2) == 0 ? "" : " " + r.Next(1, 7));
                }

                string asked = stems[r.Next(stems.Length)], expected = asked;
                for (int i = 2; w.Objects.Any(o => string.Equals(o.Name, expected, StringComparison.OrdinalIgnoreCase)); i++) expected = asked + " " + i;
                Assert.Equal(expected, w.UniqueName(asked));
                using (w.BeginAdding()) Assert.Equal(expected, w.UniqueName(asked));
            }
        }

        [Fact]
        public void APatternsNamesAndIdsAreThoseOfPastingOneByOne()
        {
            WorldDocument Two()
            {
                var w = new WorldDocument();
                var a = w.AddBody("plate", 1, 1, 0.1, new WorldPose());
                var b = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.1 });
                w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 3 }).Name = "Kutu 4";
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = b.Id, ObjectB = a.Id });
                return w;
            }

            var (whole, single) = (Two(), Two());
            WorldPatterns.Linear(whole, new[] { "O1" }, 6, new Vec3(2, 0, 0));
            var fragment = WorldFragment.Take(single, new[] { "O1" });
            for (int i = 1; i < 6; i++) fragment.PasteInto(single, new Vec3(2, 0, 0) * i);
            Assert.Equal(single.Objects.Select(o => o.Id + o.Name + o.Pose.X), whole.Objects.Select(o => o.Id + o.Name + o.Pose.X));
            Assert.Equal(single.Joints.Select(j => j.Id + j.ObjectA + j.ObjectB), whole.Joints.Select(j => j.Id + j.ObjectA + j.ObjectB));
            Assert.Equal("Kutu 8", whole.UniqueName("Kutu"));   // the names are read afresh after it
        }

        [Fact]
        public void TheGridFindsEveryBoxThatMeetsAnother()
        {
            var r = new Random(9);
            for (int round = 0; round < 200; round++)
            {
                int n = r.Next(1, 90);
                double flat = round % 5 == 0 ? 0 : 1;   // all on one line, now and then
                var boxes = Enumerable.Range(0, n).Select(_ =>
                {
                    double x = r.NextDouble() * 50 - 20, y = (r.NextDouble() * 30 + 5) * flat, w = r.NextDouble() < 0.1 ? 40 : r.NextDouble() * 3, h = r.NextDouble() * 2 * flat;
                    return (x, y, x + w, y + h);
                }).ToList();
                var grid = new NearGrid(n, i => boxes[i]);
                for (int look = 0; look < 20; look++)
                {
                    double x = r.NextDouble() * 60 - 25, y = r.NextDouble() * 45 - 5, w = r.NextDouble() * 10, h = r.NextDouble() * 10;
                    int after = r.Next(-1, n);
                    var expected = Enumerable.Range(0, n).Where(i => i > after && boxes[i].Item1 <= x + w && boxes[i].Item3 >= x && boxes[i].Item2 <= y + h && boxes[i].Item4 >= y);
                    Assert.Equal(expected, grid.Near(x, y, x + w, y + h, after));
                }
            }
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, true)]
        public void TheMotionIsTheSameByBands(int seed, bool sideBySide)
        {
            List<Vec3> Run(bool bands, out long looks)
            {
                var r = new Random(seed);
                var s = new PhysicsScene { ForceBands = bands, ForceNarrowSideBySide = sideBySide };
                s.AddBody(SceneBody.StaticBox("floor", new Vec3(3, 40, 0.1), new Vec3(0, 0, 0.05), Quat.Identity));
                for (int i = 0; i < 150; i++)
                {
                    var at = new Vec3(r.NextDouble() * 1.5 - 0.75, (r.NextDouble() - 0.5) * 14, 0.25 + r.NextDouble());
                    s.AddBody(i % 3 == 0 ? SceneBody.Sphere("b" + i, 0.08, 1, at) : SceneBody.Box("b" + i, new Vec3(0.2, 0.15, 0.1), 1, at));
                }

                looks = 0;
                for (int i = 0; i < 400; i++)
                {
                    s.Step(0.001);
                    looks += s.SweepLooks;
                }

                return s.Bodies.SelectMany(b => new[] { b.Position, b.Velocity, b.AngularVelocity }).ToList();
            }

            var plain = Run(false, out long all);
            var banded = Run(true, out long few);
            Assert.Equal(plain, banded);
            Assert.True(few < all / 3, $"{few} looks by bands, {all} along x");
        }

        [Fact]
        public void ABodyIsHeldOnceHoweverItWasGiven()
        {
            var s = new PhysicsScene();
            var (a, b) = (SceneBody.Sphere("a", 0.1, 1), SceneBody.Sphere("b", 0.1, 1));
            s.AddBody(a);
            s.AddBody(a);
            s.Bodies.Add(b);
            s.AddBody(b);
            Assert.Equal(new[] { a, b }, s.Bodies);
            s.RemoveBody(a);
            s.AddBody(a);
            s.AddBody(a);
            Assert.Equal(new[] { b, a }, s.Bodies);
        }
    }
}
