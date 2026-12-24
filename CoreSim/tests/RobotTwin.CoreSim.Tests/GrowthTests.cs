using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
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

        /// <summary>The quickest of a few, without the collector's pauses: they come at a size of their own, and one that lies between n and 2n is no growth of the job.</summary>
        private static double Best(Func<int, Action> make, int n, int times)
        {
            double best = double.PositiveInfinity;
            for (int k = 0; k < times; k++)
            {
                var job = make(n);
                var paused = GC.GetTotalPauseDuration();
                var w = Stopwatch.StartNew();
                job();
                best = Math.Min(best, (w.Elapsed - (GC.GetTotalPauseDuration() - paused)).TotalMilliseconds);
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

        /// <summary>[parca-al-api] Parts come to the catalogue and are replaced there one by one: each one copied all the others.</summary>
        [Fact]
        public void ALibraryOfPartsIsTakenAsItGrows() => GrowsEvenly("library", 4000, n =>
        {
            var lib = new PartLibrary();
            lib.Add(new PartDefinition { Id = "base" });
            RobotTwin.CoreSim.Formats.CustomPart Part(int i, string value) => new RobotTwin.CoreSim.Formats.CustomPart { Id = "p" + i, Name = "P" + i, BasePartId = "base", Parameters = { ["v"] = value } };
            var parts = Enumerable.Range(0, n).Select(i => Part(i, "1")).ToList();
            var again = Enumerable.Range(0, n).Select(i => Part(i, "2")).ToList();
            return () =>
            {
                foreach (var p in parts.Concat(again)) RobotTwin.CoreSim.Libraries.PartImport.Bring(p, lib);
                Assert.Equal(n, lib.Presets.Count);
            };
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
        public void DraggingAMatedPartGrowsWithItsChain() => GrowsEvenly("mated drag", 40, n =>
        {
            // links pinned one to the next, the first fixed; every move solves the chain a dozen times (a chain of 40 took 3 s)
            var w = new WorldDocument { Mates = new List<WorldMate>() };
            MateFeature Of(WorldObject o, MateFeatureKind kind, double x, double z, double dz) => new MateFeature { Object = o.Id, Kind = kind, X = x, Z = z, DZ = dz };
            for (int i = 0; i < n; i++)
            {
                var o = w.AddBody("box", 0.05, 0.02, 0.01, new WorldPose { X = 0.04 * i, Z = 0.1 + 0.01 * i });
                o.IsStatic = i == 0;
                if (i == 0) continue;
                var last = w.Objects[i - 1];
                w.Mates.Add(new WorldMate { Id = "MT" + 2 * i, Kind = MateKind.Concentric, A = Of(last, MateFeatureKind.Axis, 0.02, 0, 1), B = Of(o, MateFeatureKind.Axis, -0.02, 0, 1) });
                w.Mates.Add(new WorldMate { Id = "MT" + (2 * i + 1), Kind = MateKind.Mate, A = Of(last, MateFeatureKind.Plane, 0, 0.005, 1), B = Of(o, MateFeatureKind.Plane, 0, -0.005, -1) });
            }

            var end = w.Objects[n - 1];
            return () => MateSolver.Drag(w, end.Id, end.Pose.Position + new Vec3(-0.01, 0.01, 0));
        }, most: 6);

        [Fact]
        public void DraggingASketchsPointGrowsWithTheSketch() => GrowsEvenly("sketch drag", 160, n =>
        {
            var s = new ConstrainedSketch();
            s.Constrain(SketchConstraintKind.Fix, s.AddPoint(0, 0).Id);
            for (int i = 0; i < n; i++)
            {
                var last = s.Points[i];
                bool level = i % 2 == 0;
                var line = s.AddLine(last, s.AddPoint(last.X + (level ? 10 : 0.3), last.Y + (level ? 0.2 : 7)));
                s.Constrain(level ? SketchConstraintKind.Horizontal : SketchConstraintKind.Vertical, line.Id);
                if (i % 3 == 0) s.Constrain(SketchConstraintKind.Length, line.Id, value: 9.5);
            }

            return () => s.Solve(explain: false, freedom: false);
        }, most: 5);

        /// <summary>[cizim-buyume] The rules of a drawing in the order they were thought of, not along its outline.</summary>
        private static ConstrainedSketch DrawnInAnyOrder(int n, int seed)
        {
            var s = new ConstrainedSketch();
            var order = new Random(seed);
            s.AddPoint(0, 0);
            for (int i = 0; i < n; i++) s.AddLine(s.Points[i], s.AddPoint(s.Points[i].X + (i % 2 == 0 ? 10 : 0.3), s.Points[i].Y + (i % 2 == 0 ? 0.2 : 7)));
            foreach (int i in Enumerable.Range(0, n).OrderBy(_ => order.Next()))
            {
                s.Constrain(i % 2 == 0 ? SketchConstraintKind.Horizontal : SketchConstraintKind.Vertical, s.Entities[i].Id);
                if (i % 3 == 0) s.Constrain(SketchConstraintKind.Length, s.Entities[i].Id, value: 9.5);
            }

            s.Constrain(SketchConstraintKind.Fix, s.Points[0].Id);
            return s;
        }

        [Fact]
        public void ASketchsRulesTakeNoLongerInAnyOrder() => GrowsEvenly("sketch in any order", 400, n =>
        {
            var s = DrawnInAnyOrder(n, 3);
            return () => s.Solve(explain: false);
        }, most: 5);

        [Fact]
        public void ASketchIsTheSameWhateverOrderItsRulesCameIn()
        {
            ConstrainedSketch first = DrawnInAnyOrder(60, 1), second = DrawnInAnyOrder(60, 2);
            var a = first.Solve();
            var b = second.Solve();
            Assert.Equal(a.State, b.State);
            Assert.Equal(a.Freedom, b.Freedom);
            Assert.Equal(40, a.Freedom);   // 60 lines, each its length; every third given
            for (int i = 0; i < first.Points.Count; i++)
            {
                Assert.Equal(first.Points[i].X, second.Points[i].X, 1e-6);
                Assert.Equal(first.Points[i].Y, second.Points[i].Y, 1e-6);
            }
        }

        [Fact]
        public void AFrequencySweepGrowsWithTheCircuit() => GrowsEvenly("AC sweep", 150, n =>
        {
            // a ladder: every frequency was a dense elimination, the cube of the nodes
            var c = new AnalogCircuit();
            int before = c.Node("in");
            c.Add(new VoltageSource("V", before, AnalogCircuit.Ground, 0.0));
            for (int i = 0; i < n; i++)
            {
                int node = c.Node("n" + i);
                c.Add(new Resistor("R" + i, before, node, 100 + i));
                c.Add(new Capacitor("C" + i, node, AnalogCircuit.Ground, 1e-8));
                before = node;
            }

            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.OperatingPoint);
            var frequencies = AnalogSimulator.Decades(10, 1e6, 60).ToList();
            return () => sim.AcResponse("V", before, 0, frequencies);
        }, most: 4);

        [Fact]
        public void ABlockDiagramGrowsWithItsBlocks() => GrowsEvenly("block diagram", 800, n =>
        {
            var fbd = new FbdProgram { Declarations = "VAR\n Start AT %IX0.0 : BOOL;\n Motor AT %QX0.0 : BOOL;\nEND_VAR" };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            net.Blocks.Add(new FbdBlock { Id = "in1", Kind = "in", Name = "Start" });
            for (int i = 0; i < n; i++)
            {
                net.Blocks.Add(new FbdBlock { Id = "sr" + i, Kind = "SR", Name = "M" + i });
                foreach (string input in new[] { "S1", "R" }) net.Links.Add(new FbdLink { From = i == 0 ? "in1" : "sr" + (i - 1), Output = i == 0 ? "OUT" : "Q1", To = "sr" + i, Input = input });
            }

            return () =>
            {
                fbd.ToStructuredText(out var problems);
                Assert.Empty(problems);
            };
        });

        [Fact]
        public void ComparingABoardGrowsWithIt() => GrowsEvenly("board comparison", 1600, n =>
        {
            var board = new BoardDocument { Width = 900, Height = 900 };
            var layout = new KiCadLayout();
            for (int i = 0; i < n; i++)
            {
                double x = 5 + 10 * (i % 80), y = 5 + 10 * (i / 80);
                board.Components.Add(new BoardComponent { RefDes = "R" + i, X = x, Y = y, FootprintId = "R0805" });
                layout.Components.Add(new KiCadPlacement { RefDes = "R" + i, X = x, Y = y, Footprint = "R0805" });
                foreach (var to in new[] { board.Tracks, layout.Tracks }) to.Add(new Track { Net = "N" + i / 3, X1 = x, Y1 = y, X2 = x + 5, Y2 = y });
            }

            return () => Assert.Empty(BoardDiff.Compare(board, layout));
        });

        /// <summary>[kati-hiz] Two rings of n faces each made one: every face was cut by the planes of all the other's faces, and the time took their square.</summary>
        [Fact]
        public void JoiningTwoSolidsGrowsWithTheirFaces() => GrowsEvenly("union", 3000, n =>
        {
            int k = (int)Math.Sqrt(n / 2.0);
            PolyMesh a = PrimitiveBuilder.Torus(0.03, 0.01, 2 * k, k), b = PrimitiveBuilder.Torus(0.03, 0.009, 2 * k, k).Transform(Affine.Translate(new Vec3(0.02, 0.003, 0.001)) * Affine.Rotate(new Vec3(1, 0.3, 0.2), 70));
            return () => Assert.True(Csg.Union(a, b).IsClosed);
        });

        /// <summary>[kure-step] A ball of n faces written to STEP: one of odd divisions both ways was looked at whole again from each of its faces.</summary>
        [Fact]
        public void WritingABallGrowsWithItsFaces() => GrowsEvenly("ball in STEP", 3000, n =>
        {
            int k = (int)Math.Sqrt(n) | 1;
            var ball = PrimitiveBuilder.Sphere(20, k, k);
            return () =>
            {
                var w = new RobotTwin.CoreSim.Formats.StepWriter("ball");
                w.Add(ball, "ball", "#3B82C4");
                Assert.Equal(2, w.Faces);
            };
        });

        /// <summary>[desen-tek] A plate with n holes cut at once: each was cut from the whole plate, holes and all.</summary>
        [Fact]
        public void BoringAPlateGrowsWithItsHoles() => GrowsEvenly("bored plate", 100, n =>
        {
            var plate = PrimitiveBuilder.Box(20.0 * n, 40, 10);
            var bits = Enumerable.Range(0, n).Select(i => PrimitiveBuilder.Cylinder(4, 30, 24).Translate(new Vec3(-10.0 * n + 10 + 20 * i, i % 2 == 0 ? -8 : 8, 0))).ToList();
            return () => Assert.True(Csg.Apply(plate, bits, BooleanOp.Difference).IsClosed);
        });

        [Fact]
        public void ASoftMoveGrowsWithTheMesh() => GrowsEvenly("soft move", 8000, n =>
        {
            var r = new Random(1);
            var points = Enumerable.Range(0, n).Select(_ => new Vec3(100 * r.NextDouble(), 100 * r.NextDouble(), 5 * r.NextDouble())).ToList();
            var chosen = Enumerable.Range(0, n / 4).ToList();
            return () => MeshProportional.Weights(points, chosen, 12);
        }, most: 4);

        [Theory]
        [InlineData(1, 0)]
        [InlineData(400, 0)]
        [InlineData(400, 3)]   // many on the same spots
        public void TheNearestPointIsTheOneFoundByAskingAll(int count, int grid)
        {
            var r = new Random(count + grid);
            double Of(double size) => grid > 0 ? r.Next(grid) : size * r.NextDouble();
            var points = Enumerable.Range(0, count).Select(_ => new Vec3(Of(50), Of(20), Of(1))).ToArray();
            var near = new NearestPoint(points);
            for (int i = 0; i < 500; i++)
            {
                var p = new Vec3(60 * r.NextDouble() - 5, 30 * r.NextDouble() - 5, 3 * r.NextDouble() - 1);
                double all = points.Min(q => (p - q).Length);
                Assert.Equal(all, near.Distance(p));
                Assert.Equal(Math.Min(all, 4), near.Distance(p, 4));
            }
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

        /// <summary>
        /// [erc-hiz] The electrical rule check: resistors in a row from ground, drawn from the far end, was the square of their number (each
        /// round over all of them carried the supply one further), and each label was asked of every other.
        /// </summary>
        [Fact]
        public void TheElectricalRuleCheckGrowsWithTheSchematic() => GrowsEvenly("electrical rules", 800, n =>
        {
            var lib = PartLibrary.Default;
            var s = new Schematic();
            var preset = lib.Presets.First(p => lib.Get(p.PartId).Pins.Count == 2 && lib.Get(p.PartId).RefPrefix == "R");
            for (int i = 0; i < n; i++)
            {
                var part = s.AddPart(lib, preset.Id, new GridPoint(0, i * 40));
                var pins = lib.Get(part.PartId).Pins;
                s.Labels.Add(new NetLabel { Name = "N" + i, Position = part.Transform(pins[0].X, pins[0].Y) });
                s.Labels.Add(new NetLabel { Name = i == n - 1 ? "GND" : "N" + (i + 1), Position = part.Transform(pins[1].X, pins[1].Y) });
            }

            return () => Assert.DoesNotContain(ElectricalRulesChecker.Check(s, lib), v => v.Severity == ErcSeverity.Error);
        });

        [Fact]
        public void DeletingItemsGrowsWithThem() => GrowsEvenly("deletion", 20000, n =>
        {
            var s = new Schematic();
            for (int i = 0; i < n; i++) s.Labels.Add(new NetLabel { Name = "N" + i, Position = new GridPoint(i, 0) });
            var last = Enumerable.Reverse(s.Labels).Skip(1).Cast<object>().ToList();
            return () =>
            {
                SchematicEditing.Delete(s, last);
                Assert.Equal("N" + (n - 1), Assert.Single(s.Labels).Name);
            };
        }, most: 4);   // two milliseconds: the memory's own pace is in it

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
