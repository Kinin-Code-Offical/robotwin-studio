using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// What a board that "passes" must not hide: a short at a plated mounting hole, a via too small for its current, a stack
    /// that cannot be made, a part whose footprint is not known.
    /// </summary>
    public class DrcHolesAndViasTests
    {
        private readonly ITestOutputHelper _out;

        public DrcHolesAndViasTests(ITestOutputHelper output) => _out = output;

        /// <summary>A piece of copper as a judge of its own sees it: a net, what the check calls it and whether a point is within it (or within a margin of it).</summary>
        private sealed record Copper(string Net, string Name, object? Part, double X0, double Y0, double X1, double Y1, Func<double, double, double, bool> Holds);

        private static IEnumerable<Copper> On(BoardDocument b, CopperLayer layer)
        {
            foreach (var p in b.Pads().Where(p => p.OnLayer(layer)))
            {
                bool round = p.Pad.Shape == PadShape.Circle;
                double hx = p.Width / 2, hy = p.Height / 2, r = round ? Math.Max(hx, hy) : Math.Min(p.CornerRadius, Math.Min(hx, hy));
                if (round) hx = hy = r;
                yield return new Copper(p.Net, p.Component.RefDes + "." + p.Pad.Name, p.Component, p.X - hx, p.Y - hy, p.X + hx, p.Y + hy, (x, y, m) =>
                {
                    double dx = Math.Max(0, Math.Abs(x - p.X) - (hx - r)), dy = Math.Max(0, Math.Abs(y - p.Y) - (hy - r));
                    return Math.Sqrt(dx * dx + dy * dy) <= r + m;
                });
            }

            Copper Disc(string net, string name, double cx, double cy, double r) =>
                new Copper(net, name, null, cx - r, cy - r, cx + r, cy + r, (x, y, m) => Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) <= r + m);
            foreach (var v in b.Vias) yield return Disc(v.Net, v.Net, v.X, v.Y, v.Diameter / 2);
            foreach (var h in b.MountingHoles.Where(h => h.Plated)) yield return Disc(h.Net, "montaj deliği", h.X, h.Y, h.PadDiameter / 2);
        }

        private static bool Touch(Copper a, Copper b, double margin)
        {
            const double step = 0.03;
            for (double x = Math.Max(a.X0, b.X0) - margin; x <= Math.Min(a.X1, b.X1) + margin; x += step)
                for (double y = Math.Max(a.Y0, b.Y0) - margin; y <= Math.Min(a.Y1, b.Y1) + margin; y += step)
                    if (a.Holds(x, y, margin) && b.Holds(x, y, margin)) return true;
            return false;
        }

        [Fact]
        public void NoShortAtAMountingHoleGoesUnsaid()
        {
            var random = new Random(58);
            string[] kinds = { "AXIAL-400", "R0805", "DIP-8", "LED-5MM", "SOT23" };
            string[] footprints = kinds.Where(k => FootprintLibrary.Get(k) != null).ToArray();
            Assert.True(footprints.Length >= 3, string.Join(" ", FootprintLibrary.AllIds.Take(80)));
            int shorts = 0, said = 0;
            for (int trial = 0; trial < 300; trial++)
            {
                var b = new BoardDocument { Width = 30, Height = 24 };
                for (int i = 0; i < 3; i++)
                {
                    var c = new BoardComponent { RefDes = "U" + (i + 1), FootprintId = footprints[random.Next(footprints.Length)], X = 6 + 9 * i, Y = 12, Rotation = 90 * random.Next(4) };
                    foreach (var pad in FootprintLibrary.Get(c.FootprintId)!.Pads) c.PadNets[pad.Name] = "N" + random.Next(4);
                    b.Components.Add(c);
                }

                for (int i = 0; i < 2; i++) b.Vias.Add(new Via { Net = "N" + random.Next(4), X = 3 + 24 * random.NextDouble(), Y = 3 + 18 * random.NextDouble() });
                for (int i = 0; i < 3; i++)
                    b.MountingHoles.Add(new MountingHole { X = 3 + 24 * random.NextDouble(), Y = 3 + 18 * random.NextDouble(), Drill = 2 + 2 * random.NextDouble(), PadDiameter = 4.2 + 3 * random.NextDouble(), Net = random.Next(3) == 0 ? string.Empty : "N" + random.Next(4) });

                var reported = DesignRuleChecker.Check(b).Where(v => v.Rule == "Kısa devre").ToList();
                foreach (var layer in b.CopperLayers())
                {
                    var copper = On(b, layer).ToList();
                    for (int i = 0; i < copper.Count; i++)
                        for (int j = i + 1; j < copper.Count; j++)
                        {
                            var (one, two) = (copper[i], copper[j]);
                            if (one.Name != "montaj deliği" && two.Name != "montaj deliği") continue;
                            if (one.Net.Length > 0 && one.Net == two.Net) continue;
                            if (!Touch(one, two, -0.02)) continue;
                            shorts++;
                            Assert.True(reported.Any(v => v.Layer == layer && v.Message.Contains(one.Name) && v.Message.Contains(two.Name)), $"board {trial}, {layer}: {one.Name} ({one.Net}) touches {two.Name} ({two.Net}) and the check says nothing");
                        }

                    foreach (var v in reported.Where(v => v.Layer == layer && v.Message.Contains("montaj deliği")))
                    {
                        said++;
                        var ends = v.Message.Split(':')[0].Split(" ↔ ");
                        Assert.True(copper.Any(a => a.Name == ends[0] && copper.Any(c => !ReferenceEquals(a, c) && c.Name == ends[1] && a.Net != c.Net | a.Net.Length == 0 && Touch(a, c, 0.03))), $"board {trial}: said, but nothing touches: {v.Message}");
                    }
                }
            }

            _out.WriteLine($"{shorts} shorts at mounting holes, {said} said");
            Assert.True(shorts > 200, shorts.ToString());
        }

        [Fact]
        public void APadBesideAHoleKeepsTheClearanceOfItsKind()
        {
            BoardDocument With(double gap, double ring)
            {
                var b = new BoardDocument { Width = 40, Height = 30 };
                var c = new BoardComponent { RefDes = "R1", FootprintId = "AXIAL-400", X = 20, Y = 15 };
                foreach (var p in FootprintLibrary.Get(c.FootprintId)!.Pads) c.PadNets[p.Name] = "N" + p.Name;
                b.Components.Add(c);
                var first = b.Pads().OrderBy(p => p.X).First();
                double r = Math.Max(3.2, ring) / 2;
                b.MountingHoles.Add(new MountingHole { X = first.X - first.Width / 2 - gap - r, Y = first.Y, Drill = 3.2, PadDiameter = ring, Net = ring > 0 ? first.Net + "x" : string.Empty });
                return b;
            }

            List<string> Rules(BoardDocument b) => DesignRuleChecker.Check(b).Where(v => v.Rule.Contains("elik") || v.Rule == "Kısa devre").Select(v => v.Rule).Distinct().ToList();
            Assert.Equal(new[] { "Kısa devre" }, Rules(With(-0.1, 6)));
            Assert.Equal(new[] { "Ped-delik aralığı" }, Rules(With(0.1, 6)));
            Assert.Empty(Rules(With(0.21, 6)));
            Assert.Equal(new[] { "Delik aralığı" }, Rules(With(0.05, 0)));   // no copper of its own: the drill's clearance (0.25 mm)
            Assert.Empty(Rules(With(0.26, 0)));

            // the pad's own net may touch it
            var same = With(-0.1, 6);
            same.MountingHoles[0].Net = same.Pads().OrderBy(p => p.X).First().Net;
            Assert.Empty(Rules(same));
        }

        private static BoardDocument TwoTracks(double width, int vias, double drill, double branch = 0)
        {
            var b = new BoardDocument { Width = 60, Height = 30 };
            foreach (var (name, x) in new[] { ("J1", 8.0), ("J2", 52.0) })
            {
                var c = new BoardComponent { RefDes = name, FootprintId = "AXIAL-400", X = x, Y = 15, Rotation = 90 };
                foreach (var p in FootprintLibrary.Get(c.FootprintId)!.Pads) c.PadNets[p.Name] = "PWR";
                b.Components.Add(c);
            }

            b.Tracks.Add(new Track { Net = "PWR", Layer = CopperLayer.Top, X1 = 8, Y1 = 15, X2 = 30, Y2 = 15, Width = width });
            b.Tracks.Add(new Track { Net = "PWR", Layer = CopperLayer.Bottom, X1 = 30, Y1 = 15, X2 = 52, Y2 = 15, Width = width });
            for (int i = 0; i < vias; i++) b.Vias.Add(new Via { Net = "PWR", X = 30, Y = 15 + 0.9 * (i - (vias - 1) / 2.0), Drill = drill, Diameter = drill + 0.3 });
            if (branch > 0)
            {
                b.Tracks.Add(new Track { Net = "PWR", Layer = CopperLayer.Top, X1 = 20, Y1 = 15, X2 = 20, Y2 = 25, Width = branch });
                b.Tracks.Add(new Track { Net = "PWR", Layer = CopperLayer.Bottom, X1 = 20, Y1 = 25, X2 = 26, Y2 = 25, Width = branch });
                b.Vias.Add(new Via { Net = "PWR", X = 20, Y = 25, Drill = drill, Diameter = drill + 0.3 });
            }

            return b;
        }

        [Fact]
        public void AViaTooSmallForTheNetsCurrentIsAnError()
        {
            var amps = new Dictionary<string, double> { ["PWR"] = 5 };
            List<DrcViolation> Hot(BoardDocument b) => DesignRuleChecker.Check(b, amps).Where(v => v.Rule == "Akım kapasitesi").ToList();

            // 5 A in 5 mm tracks through one 0.3 mm via: the via's wall is a 1 mm track 20 µm thick, 1.6 A by IPC-2221
            var one = Hot(TwoTracks(5, 1, 0.3));
            Assert.Single(one);
            _out.WriteLine(one[0].Message);
            Assert.Equal(30, one[0].X, 6);
            Assert.InRange(TwoTracks(5, 1, 0.3).CurrentCapacity(new Via { Drill = 0.3 }), 1.5, 1.7);

            // three share it and are still short of it, four carry it
            Assert.Single(Hot(TwoTracks(5, 3, 0.3)));
            Assert.Empty(Hot(TwoTracks(5, 4, 0.3)));
            Assert.Empty(Hot(TwoTracks(5, 1, 1.6)));

            // a thin branch is its tracks' finding: nothing that comes through them is too much for the via
            var branch = Hot(TwoTracks(5, 4, 0.3, 0.3));
            Assert.Equal(2, branch.Count);
            Assert.All(branch, v => Assert.NotNull(v.Layer));

            // without currents nothing is asked of a via
            Assert.DoesNotContain(DesignRuleChecker.Check(TwoTracks(5, 1, 0.3)), v => v.Rule == "Akım kapasitesi");
        }

        [Fact]
        public void ViasBetweenTwoPoursShareTheCurrent()
        {
            var b = TwoTracks(5, 0, 0.3);
            b.Tracks.Clear();
            b.Zones.Add(new Zone { Net = "PWR", Layer = CopperLayer.Top });
            b.Zones.Add(new Zone { Net = "PWR", Layer = CopperLayer.Bottom });
            var amps = new Dictionary<string, double> { ["PWR"] = 5 };
            for (int i = 0; i < 6; i++) b.Vias.Add(new Via { Net = "PWR", X = 15 + 5 * i, Y = 24, Drill = 0.3, Diameter = 0.6 });
            ZoneFiller.FillAll(b);
            Assert.DoesNotContain(DesignRuleChecker.Check(b, amps), v => v.Rule == "Akım kapasitesi");   // and the leads' own holes join the pours too
        }

        [Fact]
        public void AStackThickerThanTheBoardIsNotReady()
        {
            var b = GerberCheckTests.RoutedBoard();
            foreach (var (layers, thickness, fits) in new[] { (12, 1.6, false), (20, 1.6, false), (4, 1.6, true), (12, 2.0, true), (2, 0.8, true) })
            {
                b.Stackup.CopperLayers = layers;
                b.Stackup.Thickness = thickness;
                Assert.Equal(!fits, DesignRuleChecker.Check(b).Any(v => v.Rule == "Katman dizilimi" && v.Severity == DrcSeverity.Error));
                Assert.Equal(fits ? ReadinessState.Pass : ReadinessState.Fail, FabReadiness.Check(b, "motor").Single(i => i.Name == "Katman dizilimi").State);
            }
        }

        [Fact]
        public void APartWhoseFootprintIsNotKnownStaysAndIsAnError()
        {
            var sch = DesignAndPcbTests.MotorDriverSchematic();
            string own = "KENDI-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var part = sch.Parts.First(p => PartLibrary.Default.Find(p.PartId)!.ResolveFootprint(p.Parameters) == "AXIAL-400" || p.RefDes.StartsWith("R", StringComparison.Ordinal));
            var board = BoardDocument.Synchronize(sch, PartLibrary.Default);
            AutoPlacer.Place(board);
            Assert.True(new AutoRouter(board).Route().Complete);
            Assert.DoesNotContain(DesignRuleChecker.Check(board), v => v.Rule == "Ayak izi yok");
            int parts = board.Components.Count, tracks = board.Tracks.Count;
            var at = board.Find(part.RefDes)!;
            var (x, y) = (at.X, at.Y);

            // the same project where that footprint was never made
            part.Parameters["footprint"] = own;
            board = BoardDocument.Synchronize(sch, PartLibrary.Default, board);
            Assert.Equal(parts, board.Components.Count);
            Assert.Equal(tracks, board.Tracks.Count);
            Assert.Equal((x, y), (board.Find(part.RefDes)!.X, board.Find(part.RefDes)!.Y));
            var missing = Assert.Single(DesignRuleChecker.Check(board), v => v.Rule == "Ayak izi yok");
            Assert.Contains(part.RefDes, missing.Message);
            Assert.Contains(own, missing.Message);
            var ready = FabReadiness.Check(board, "motor");
            Assert.False(FabReadiness.Ready(ready));
            Assert.Contains(part.RefDes, ready.Single(i => i.Name == "Malzeme listesi (BOM)").Detail);

            // and the project says so when it is opened there
            var project = new RobotTwin.CoreSim.Formats.ProjectPackage();
            foreach (var each in sch.Parts) project.Schematic.Parts.Add(each);
            var told = Assert.Single(ProjectCheck.Check(project, new ProjectEnvironment()), i => i.Text.Contains(own));
            Assert.Equal(part.RefDes, told.Subject);
            Assert.Equal(IssueLevel.Note, told.Level);   // no board drawn yet: it can still be drawn and run
            project.Schematic.Board = board;
            Assert.Equal(IssueLevel.Error, Assert.Single(ProjectCheck.Check(project, new ProjectEnvironment()), i => i.Text.Contains(own)).Level);
        }

        [Fact]
        public void EveryPartOfTheLibraryHasAKnownFootprintOrNone()
        {
            var unknown = PartLibrary.Default.Parts.Where(d => !string.IsNullOrWhiteSpace(d.Footprint) && FootprintLibrary.Get(d.Footprint) == null).Select(d => d.Id + ": " + d.Footprint).ToList();
            Assert.True(unknown.Count == 0, string.Join("\n", unknown));
        }
    }
}
