using RobotTwin.CoreSim.Industrial;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [plc-kitaplik] --selftest: every entry of the PLC page's library compiles as it is put in, a ladder's list has what a rung can hold,
    /// and an error leads to its line of the program, its rung, or its line of the ladder's variables.
    /// </summary>
    internal static class PlcLibrarySelfTest
    {
        public static string Check()
        {
            var text = Of(new PlcWorkspace(null, "PLC", "VAR\n A : BOOL;\nEND_VAR\nA := Yok;\n", _ => 0, () => "", () => 0, _ => { }, () => { }));
            var rung = Of(Ladder("VAR\n A : BOOL;\nEND_VAR", ""));
            var said = Of(Ladder("VAR\n A : BOOL;\n B : YOK;\nEND_VAR", "A"));
            string found = "";
            if (text.Broken.Length > 0) found += "does not compile: " + text.Broken + "; ";
            if (text.Listed.Split(',').Length < 50) found += "a text's list: " + text.Listed + "; ";
            if (rung.Listed != "TON,TOF,TP,CTU,R_TRIG,F_TRIG") found += "a ladder's list: " + rung.Listed + "; ";
            if (text.Line != "A := Yok;") found += "a text's error led to '" + text.Line + "'; ";
            if (rung.Rung != 2) found += "a rung's error led to rung " + rung.Rung + "; ";
            if (said.Line != " B : YOK;") found += "a variable's error led to '" + said.Line + "'; ";
            return found + Unread();
        }

        /// <summary>[cizim-okunmadi] A drawing that cannot be read is asked about, and opens nothing when the question is closed; one that can is opened.</summary>
        private static string Unread()
        {
            var (answers, asked, found) = (Dialog.Unanswered, 0, "");
            Dialog.Unanswered = _ => asked++;
            try
            {
                foreach (var (kept, opens) in new[] { ("{\"Rungs\":[", false), (new LdProgram().Save(), true), ("", true) })
                {
                    var plc = new RobotTwin.CoreSim.Sandbox.WorldObject { Name = "PLC" };
                    (plc.Parameters["ladder"], plc.Parameters["fbd"]) = (kept, kept.Length > 20 && opens ? new FbdProgram().Save() : kept);
                    int before = asked;
                    if ((DrawnProgram.Ladder(null, plc) != null) != opens) found += "a ladder kept as '" + kept + "' " + (opens ? "did not open; " : "opened empty; ");
                    if ((DrawnProgram.Blocks(null, plc) != null) != opens) found += "a block diagram kept as '" + kept + "' " + (opens ? "did not open; " : "opened empty; ");
                    if (asked - before != (opens ? 0 : 2)) found += (asked - before) + " questions for '" + kept + "'; ";
                }
            }
            finally
            {
                Dialog.Unanswered = answers;
            }

            return found;
        }

        private static (string Listed, string Broken, int Rung, string Line) Of(PlcWorkspace page)
        {
            var found = page.CheckForSelfTest();
            page.Close();
            return found;
        }

        private static PlcWorkspace Ladder(string variables, string second)
        {
            var ladder = new LdProgram { Declarations = variables };
            foreach (string coil in new[] { "A", second })
            {
                var rung = new LdRung();
                rung.Cells.Add(new LdCell { Row = 0, Col = 7, Kind = LdKind.Coil, Operand = coil });
                ladder.Rungs.Add(rung);
            }

            return new PlcWorkspace(null, "PLC", ladder, _ => 0, () => "", () => 0, _ => { }, () => { });
        }
    }
}
