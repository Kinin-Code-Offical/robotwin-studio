using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Automation
{
    /// <summary>
    /// [b50-kucuk-duzenleyiciler] --selftest: in each small editor something is picked, the right-click menu has the common
    /// commands, and copy, paste, duplicate, cut and delete change how much there is by what was picked.
    /// </summary>
    internal static class EditorMenusCheck
    {
        private static readonly string[] Common = { "Kes", "Kopyala", "Yapıştır", "Çoğalt", "Sil" };

        /// <summary>What does not hold; empty when all is well.</summary>
        public static string Check()
        {
            var wrong = new List<string>();
            bool was = EditClipboard.Private;
            EditClipboard.Private = true;   // the user's clipboard is left alone
            try
            {
                var graph = new MeasureGraph();
                graph.Connect(graph.Add("channel", 0, 0).Id, graph.Add("abs", 200, 0).Id, "in");
                var measure = new World.MeasureGraphWindow(null, graph, new List<string>(), null, "selftest");
                Try("measure", measure.Canvas.Commands, () => measure.Canvas.Commands.SelectAll!(), () => measure.Canvas.Nodes.Count, 2, wrong);

                var fbd = new FbdProgram();
                fbd.Networks.Add(new FbdNetwork());
                fbd.Connect(fbd.Networks[0], fbd.Add(fbd.Networks[0], "in", 0, 0).Id, "OUT", fbd.Add(fbd.Networks[0], "out", 200, 0).Id, "IN");
                var blocks = new Pages.FbdWindow(fbd, _ => { }, null, "selftest");
                blocks.ShowForSnapshot(0);
                Try("fbd", blocks.Canvas.Commands, () => blocks.Canvas.Commands.SelectAll!(), () => blocks.Canvas.Nodes.Count, 2, wrong);
                blocks.SaveNow();   // changes left in it would be asked about as the app ends
                blocks.Close();

                var ladder = new LdProgram();
                ladder.Rungs.Add(new LdRung());
                ladder.Rungs[0].Cells.Add(new LdCell { Kind = LdKind.Contact, Operand = "Start" });
                ladder.Rungs[0].Cells.Add(new LdCell { Kind = LdKind.Coil, Operand = "Motor", Col = LdProgram.CoilColumn });
                var rungs = new Pages.LadderEditor(ladder, null, embedded: false);
                Try("ladder rung", rungs.Commands, () => rungs.PickForCheck(null, 0), () => rungs.Ladder.Rungs.Count, 1, wrong);
                Try("ladder cell", rungs.Commands, () => rungs.PickForCheck((0, 0, 0), null), () => rungs.Ladder.Rungs[0].Cells.Count(c => c.Kind != LdKind.Empty), 1, wrong, pastesOver: true);

                var world = new WorldDocument();
                var hmi = new World.HmiDesigner(null, world, (_, act) => act(), _ => { });
                hmi.AddForCheck(HmiWidget.Text, 80, 40);
                hmi.AddForCheck(HmiWidget.Text, 80, 120);
                Try("hmi", hmi.Commands, () => hmi.Commands.SelectAll!(), () => hmi.Shown.Count, 2, wrong);

                var footprint = new Pcb.FootprintEditorWindow(FootprintLibrary.Get("DIP-8")).Drawing;
                int Items() => footprint.Footprint.Pads.Count + footprint.Footprint.Silkscreen.Count;
                Try("footprint", footprint.Commands, () => footprint.Pick(footprint.Footprint.Pads.Take(3).Cast<object>().Append(("silk", 0))), Items, 4, wrong);

                var sketch = new Modeling.SketchEditorWindow(null!, ConstrainedSketch.Bracket(), _ => { });
                int all = sketch.Current.Entities.Count;
                Try("sketch", sketch.Commands, () => sketch.Commands.SelectAll!(), () => sketch.Current.Entities.Count, all, wrong);
            }
            finally
            {
                EditClipboard.Private = was;
            }

            return string.Join("; ", wrong);
        }

        /// <param name="pastesOver">A pasted ladder cell takes the picked place instead of standing beside it.</param>
        private static void Try(string name, EditCommands c, Action pick, Func<int> count, int picked, List<string> wrong, bool pastesOver = false)
        {
            void Hold(string what, int expected)
            {
                if (count() != expected) wrong.Add($"{name}: {what} {count()} ({expected})");
            }

            pick();
            var menu = c.Menu();
            var texts = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
            foreach (string text in Common)
                if (!texts.Contains(Lang.T(text))) wrong.Add($"{name}: menu without {text}");
            int n = count();
            c.Press(Key.D, ModifierKeys.Control);
            Hold("duplicate", n + picked);
            c.Press(Key.Delete, ModifierKeys.None);   // what was made is what is picked
            Hold("delete", n);
            pick();
            c.Press(Key.C, ModifierKeys.Control);
            Hold("copy", n);
            c.Press(Key.V, ModifierKeys.Control);
            Hold("paste", pastesOver ? n : n + picked);
            c.Press(Key.X, ModifierKeys.Control);
            Hold("cut", pastesOver ? n - picked : n);
            c.Press(Key.V, ModifierKeys.Control);
            Hold("paste after cut", pastesOver ? n : n + picked);
        }
    }
}
