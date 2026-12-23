using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [b50-kucuk-duzenleyiciler] What the six small editors copy, paste, duplicate and line up: a copy stands on its own
    /// (ids, a timer's memory, pad numbers), what belongs together inside it stays together, and the original is as it was.
    /// </summary>
    public class EditorPartsTests
    {
        private const string Vars = "VAR\n Start AT %IX0.0 : BOOL;\n Stop AT %IX0.1 : BOOL;\n Motor AT %QX0.0 : BOOL;\n Lamba AT %QX0.1 : BOOL;\nEND_VAR";

        /// <summary>Start through a 200 ms timer to the motor, and the timer's contact to the lamp.</summary>
        private static LdProgram Ladder()
        {
            var p = new LdProgram { Declarations = Vars };
            var rung = new LdRung { Comment = "Gecikmeli" };
            rung.Cells.Add(new LdCell { Row = 0, Col = 0, Kind = LdKind.Contact, Operand = "Start" });
            rung.Cells.Add(new LdCell { Row = 0, Col = 1, Kind = LdKind.Ton, Operand = "T1", Param = "T#200ms" });
            for (int c = 2; c < LdProgram.CoilColumn; c++) rung.Cells.Add(new LdCell { Row = 0, Col = c, Kind = LdKind.Wire });
            rung.Cells.Add(new LdCell { Row = 0, Col = LdProgram.CoilColumn, Kind = LdKind.Coil, Operand = "Motor" });
            rung.Cells.Add(new LdCell { Row = 1, Col = 0, Kind = LdKind.Contact, Operand = "T1.Q" });
            for (int c = 1; c < LdProgram.CoilColumn; c++) rung.Cells.Add(new LdCell { Row = 1, Col = c, Kind = LdKind.Wire });
            rung.Cells.Add(new LdCell { Row = 1, Col = LdProgram.CoilColumn, Kind = LdKind.Coil, Operand = "Lamba" });
            p.Rungs.Add(rung);
            return p;
        }

        [Fact]
        public void ACopiedRungHasATimerOfItsOwn()
        {
            var p = Ladder();
            string before = p.Save();
            Assert.Equal(1, p.Insert(1, p.Part(new[] { p.Rungs[0] })));
            Assert.Equal(2, p.Rungs.Count);
            Assert.Equal("T1", p.Rungs[0].At(0, 1)!.Operand);
            Assert.Equal("T2", p.Rungs[1].At(0, 1)!.Operand);
            Assert.Equal("T2.Q", p.Rungs[1].At(1, 0)!.Operand);   // its own contact follows
            Assert.Equal("Start", p.Rungs[1].At(0, 0)!.Operand);
            Assert.NotNull(p.Compile(out var errors));
            Assert.Empty(errors);

            p.Rungs[1].At(0, 1)!.Param = "T#5s";
            p.Rungs.RemoveAt(1);
            Assert.Equal(before, p.Save());   // the first rung did not change with the copy
        }

        [Fact]
        public void ARungCutAndPastedKeepsItsTimersName()
        {
            var p = Ladder();
            var cut = p.Part(new[] { p.Rungs[0] });
            p.Rungs.Clear();
            p.Insert(0, cut);
            Assert.Equal("T1", p.Rungs[0].At(0, 1)!.Operand);
        }

        [Fact]
        public void ARungPastedIntoAnotherProgramBringsItsVariables()
        {
            var from = Ladder();
            var to = new LdProgram { Declarations = "VAR\n Start AT %IX1.0 : BOOL;\nEND_VAR" };
            to.Insert(0, from.Part(new[] { from.Rungs[0] }));
            var names = StDeclarations.Read(to.Declarations);
            Assert.Equal("%IX1.0", names.Single(v => v.Name == "Start").Location);   // its own stays
            Assert.Contains(names, v => v.Name == "Motor");
            Assert.Contains(names, v => v.Name == "Lamba");
            Assert.DoesNotContain(names, v => v.Name == "Stop");   // not used by the rung
            Assert.NotNull(to.Compile(out var errors));
            Assert.Empty(errors);
        }

        [Fact]
        public void ACellGoesWhereItsKindBelongs()
        {
            var p = Ladder();
            var rung = new LdRung();
            p.Rungs.Add(rung);
            var ton = p.Put(rung, 0, 6, p.Part(p.Rungs[0].At(0, 1)!))!;
            Assert.Equal((6, "T2"), (ton.Col, ton.Operand));
            var coil = p.Put(rung, 0, 2, p.Part(p.Rungs[0].At(0, LdProgram.CoilColumn)!))!;
            Assert.Equal((LdProgram.CoilColumn, "Motor"), (coil.Col, coil.Operand));
            var contact = p.Put(rung, 0, LdProgram.CoilColumn, p.Part(p.Rungs[0].At(0, 0)!))!;
            Assert.Equal((LdProgram.CoilColumn - 1, "Start"), (contact.Col, contact.Operand));   // over the timer, not over the coil
            Assert.Equal(2, rung.Cells.Count);
            // a timer pasted over itself is still that timer
            var itself = p.Part(p.Rungs[0].At(0, 1)!);
            Assert.Equal("T1", p.Put(p.Rungs[0], 0, 1, itself)!.Operand);
        }

        [Fact]
        public void AContactsCopyStandsOnTheWireAfterIt()
        {
            var p = Ladder();
            var copy = p.Duplicate(p.Rungs[0], p.Rungs[0].At(0, 0)!)!;
            Assert.Equal((0, 2), (copy.Row, copy.Col));   // past the timer, in the wire's place
            Assert.Equal("Start", copy.Operand);
            Assert.Single(p.Rungs[0].Cells, c => c.Row == 0 && c.Col == 2);
            p.Compile(out var errors);
            Assert.Empty(errors);
        }

        [Fact]
        public void ACoilsCopyRunsOnTheSamePower()
        {
            var p = Ladder();
            p.Rungs[0].Cells.RemoveAll(c => c.Row == 1 || c.Kind == LdKind.Ton);
            p.Rungs[0].Cells.Add(new LdCell { Row = 0, Col = 1, Kind = LdKind.Wire });
            var copy = p.Duplicate(p.Rungs[0], p.Rungs[0].At(0, LdProgram.CoilColumn)!)!;
            Assert.Equal((1, LdProgram.CoilColumn), (copy.Row, copy.Col));
            copy.Operand = "Lamba";
            var st = p.Compile(out var errors);
            Assert.Empty(errors);
            st!.Inputs[0] = true;
            st.Scan(10);
            Assert.True(st.Outputs[0]);
            Assert.True(st.Outputs[1]);
        }

        [Fact]
        public void CopiedBlocksKeepTheirLinksAndGetTheirOwnMemory()
        {
            var fbd = new FbdProgram { Declarations = Vars };
            var net = new FbdNetwork();
            fbd.Networks.Add(net);
            var start = fbd.Add(net, "in", 0, 0, "Start");
            var ton = fbd.Add(net, "TON", 240, 0, "T1", "T#200ms");
            var motor = fbd.Add(net, "out", 480, 0, "Motor");
            fbd.Connect(net, start.Id, "OUT", ton.Id, "IN");
            fbd.Connect(net, ton.Id, "Q", motor.Id, "IN");

            var made = fbd.Insert(net, fbd.Part(net, new[] { ton.Id, motor.Id }), 300, 200);
            Assert.Equal(2, made.Count);
            Assert.Equal(5, net.Blocks.Count);
            Assert.Equal(5, net.Blocks.Select(b => b.Id).Distinct().Count());
            var copy = net.Block(made[0])!;
            Assert.Equal(("T2", "T#200ms", 300.0, 200.0), (copy.Name, copy.Value, copy.X, copy.Y));
            Assert.Equal((540.0, 200.0), (net.Block(made[1])!.X, net.Block(made[1])!.Y));
            var link = Assert.Single(net.Links, l => made.Contains(l.From) || made.Contains(l.To));   // the one inside; the one from Start is not copied
            Assert.Equal((made[0], "Q", made[1], "IN"), (link.From, link.Output, link.To, link.Input));

            var other = new FbdProgram();
            other.Networks.Add(new FbdNetwork());
            other.Insert(other.Networks[0], fbd.Part(net, new[] { start.Id, ton.Id, motor.Id }), 0, 0);
            Assert.Equal(new[] { "Motor", "Start" }, StDeclarations.Read(other.Declarations).Select(v => v.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.NotNull(other.Compile(out var errors));
            Assert.Empty(errors);
        }

        [Fact]
        public void CopiedNodesMeasureWhatTheOriginalsDo()
        {
            var g = new MeasureGraph();
            var ch = g.Add("channel", 0, 0, new Dictionary<string, string> { ["source"] = "a.x" });
            var rms = g.Add("reduce", 220, 40, new Dictionary<string, string> { ["how"] = "rms" });
            g.Connect(ch.Id, rms.Id);
            var made = g.Insert(g.Part(new[] { ch.Id, rms.Id }), 100, 300);
            Assert.Equal(4, g.Nodes.Count);
            Assert.Equal((100.0, 300.0), (g.Node(made[0])!.X, g.Node(made[0])!.Y));
            Assert.Equal((320.0, 340.0), (g.Node(made[1])!.X, g.Node(made[1])!.Y));
            Assert.Contains(g.Links, l => l.From == made[0] && l.To == made[1] && l.Input == "in");
            g.Node(made[0])!.Params["source"] = "b.x";
            Assert.Equal("a.x", ch.Param("source"));
            var r = g.Evaluate(name => new MeasureSeries(new[] { 0.0, 1, 2 }, name == "a.x" ? new[] { 3.0, 3, 3 } : new[] { 4.0, 4, 4 }));
            Assert.Equal(3, r.ValueOf(rms.Id), 9);
            Assert.Equal(4, r.ValueOf(made[1]), 9);
        }

        [Fact]
        public void PanelElementsLineUpAndSpreadEvenly()
        {
            HmiWidget At(double x, double y, double w, double h) => new HmiWidget { X = x, Y = y, Width = w, Height = h };
            var a = At(10, 10, 100, 40);
            var b = At(150, 30, 50, 60);
            var c = At(400, 20, 80, 20);
            var all = new[] { c, a, b };
            HmiLayout.Align(all, HmiAlign.Bottom);
            Assert.All(all, w => Assert.Equal(90, w.Y + w.Height));
            HmiLayout.Align(all, HmiAlign.Middle);
            Assert.All(all, w => Assert.Equal(60, w.Y + w.Height / 2));
            HmiLayout.Distribute(all, across: true);
            Assert.Equal((10.0, 400.0), (a.X, c.X));   // the outer ones stay
            Assert.Equal(b.X - (a.X + a.Width), c.X - (b.X + b.Width), 0.51);
            HmiLayout.Align(all, HmiAlign.Right);
            Assert.All(all, w => Assert.Equal(480, w.X + w.Width));
        }

        [Fact]
        public void PanelElementsGoOverTheOthersAndToAnotherScreen()
        {
            var panel = new HmiPanelSettings { Screens = new List<string> { "Ana", "Bakım" } };
            var list = Enumerable.Range(0, 4).Select(i => new HmiWidget { Label = i.ToString(), X = i * 100, Y = 10, Width = 90, Height = 40 }).ToList();
            HmiLayout.Reorder(list, new[] { list[2], list[0] }, front: true);
            Assert.Equal("1302", string.Concat(list.Select(w => w.Label)));
            HmiLayout.Reorder(list, new[] { list[3] }, front: false);
            Assert.Equal("2130", string.Concat(list.Select(w => w.Label)));

            var copies = HmiLayout.CopyTo(list.Where(w => w.Label is "0" or "1").ToList(), panel, "Bakım", 5000, -20);
            Assert.All(copies, w => Assert.Equal("Bakım", panel.ScreenOf(w)));
            Assert.All(list, w => Assert.Equal("Ana", panel.ScreenOf(w)));
            Assert.Equal(panel.Width, copies.Max(w => w.X + w.Width));   // kept on the panel, together
            Assert.Equal(100, Math.Abs(copies[0].X - copies[1].X));
            Assert.Equal(0, copies[0].Y);
        }

        [Fact]
        public void ACopiedShapeKeepsItsDimensionsAndNotItsPlace()
        {
            var s = ConstrainedSketch.From(new Sketch2D { Outer = new SketchShape { Kind = SketchShapeKind.Rectangle, Width = 40, Height = 20 } });
            Assert.True(s.Solve().Solved);
            int constraints = s.Constraints.Count, fixedPoints = s.Constraints.Count(c => c.Kind == SketchConstraintKind.Fix);
            var part = s.Part(s.Entities.Select(e => e.Id));
            Assert.Equal(constraints - fixedPoints, part.Constraints.Count);
            var made = s.Insert(part, 100, 50);
            Assert.Equal(4, made.Count);
            Assert.Equal(8, s.Entities.Count);
            Assert.Equal(8, s.Points.Count);
            Assert.True(s.Solve().Solved);
            var pts = made.Select(id => s.Point(s.Entity(id)!.Start)!).ToList();
            Assert.Equal((100, 50), (Math.Round(pts.Min(p => p.X), 6), Math.Round(pts.Min(p => p.Y), 6)));
            Assert.Equal((140, 70), (Math.Round(pts.Max(p => p.X), 6), Math.Round(pts.Max(p => p.Y), 6)));

            // the copy's dimension is its own: made longer, the original stays 40
            var width = s.Constraints.Last(c => c.Kind is SketchConstraintKind.Length or SketchConstraintKind.Distance or SketchConstraintKind.HorizontalDistance && Math.Abs(Math.Abs(c.Value) - 40) < 1e-9);
            width.Value = Math.Sign(width.Value) * 60;
            Assert.True(s.Solve().Solved);
            double Wide(IEnumerable<string> ids)
            {
                var xs = ids.SelectMany(id => new[] { s.Point(s.Entity(id)!.Start)!.X, s.Point(s.Entity(id)!.End)!.X }).ToList();
                return xs.Max() - xs.Min();
            }

            Assert.Equal(60, Wide(made), 6);
            Assert.Equal(40, Wide(s.Entities.Select(e => e.Id).Except(made)), 6);
        }

        [Fact]
        public void CopiedPadsTakeTheNextNumbers()
        {
            var fp = new Footprint { Id = "X" };
            for (int i = 1; i <= 3; i++) fp.Pads.Add(new Pad { Name = i.ToString(), X = i * 2.54, Y = 1, Width = 1, Height = 1 });
            fp.Silkscreen.Add(new Segment2(2, 0, 8, 0));
            var part = new Footprint { Id = "X" };
            part.Pads.AddRange(fp.Pads.Skip(1));
            part.Silkscreen.AddRange(fp.Silkscreen);
            // as it goes over the clipboard
            part = System.Text.Json.JsonSerializer.Deserialize<CustomFootprint>(System.Text.Json.JsonSerializer.Serialize(CustomFootprint.From(part)))!.ToFootprint();
            fp.Insert(part, 2, 10);
            Assert.Equal("1,2,3,4,5", string.Join(",", fp.Pads.Select(p => p.Name)));
            Assert.Equal(5.08, fp.Pads[3].X, 6);
            Assert.Equal(11, fp.Pads[3].Y, 6);
            Assert.Equal(2, fp.Silkscreen.Count);
            Assert.Equal((2, 10), (fp.Silkscreen[1].X1, fp.Silkscreen[1].Y1));
            var empty = new Footprint { Id = "Y" };
            empty.Insert(part, 0, 0);
            Assert.Equal("2,3", string.Join(",", empty.Pads.Select(p => p.Name)));   // none taken: as they were
        }
    }
}
