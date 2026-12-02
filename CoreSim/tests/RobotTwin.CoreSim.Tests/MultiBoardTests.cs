using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cok-kart] One schematic on two boards: a resistor on the main board drives an LED on a front panel through a two-pin
    /// harness (J1 on the main board, J2 on the panel). Each board's layout takes its own parts; the rules check sees a net that
    /// crosses without a harness, a harness that ties two nets together, and connectors of different sizes.
    /// </summary>
    public class MultiBoardTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static GridPoint Tip(Schematic s, SchematicPart part, string pin) =>
            s.PinPositions(Lib).First(x => ReferenceEquals(x.Part, part) && x.Pin.Name == pin).Position;

        private static void Label(Schematic s, SchematicPart part, string pin, string net) => s.Labels.Add(new NetLabel { Name = net, Position = Tip(s, part, pin) });

        private static Schematic TwoBoards(string panelConnector = "header-2")
        {
            var s = new Schematic();
            SchematicPart Add(string refDes, string partId, int x, string? board = null)
            {
                var p = new SchematicPart { RefDes = refDes, PartId = partId, Position = new GridPoint(x, 10), BoardName = board };
                s.Parts.Add(p);
                return p;
            }

            var r1 = Add("R1", "resistor", 10);
            var j1 = Add("J1", "header-2", 30);
            var j2 = Add("J2", panelConnector, 50, "Ön panel");
            var d1 = Add("D1", "led", 70, "Ön panel");
            var res = Lib.Get("resistor");
            var led = Lib.Get("led");
            // R1 → J1.1 ═ J2.1 → LED anode; the cathode back through J2.2 ═ J1.2 to ground
            Label(s, r1, res.Pins[1].Name, "LED_A");
            Label(s, j1, "1", "LED_A");
            Label(s, j2, "1", "LED_A");
            Label(s, d1, led.Pins[0].Name, "LED_A");
            Label(s, d1, led.Pins[1].Name, "LED_K");
            Label(s, j2, "2", "LED_K");
            Label(s, j1, "2", "LED_K");
            Label(s, r1, res.Pins[0].Name, "VCC");
            s.Harnesses.Add(new BoardHarness { Name = "Panel kablosu", A = "J1", B = "J2", LengthMm = 250 });
            return s;
        }

        private static string[] Codes(Schematic s) => ElectricalRulesChecker.Check(s, Lib).Select(v => v.Code).ToArray();

        [Fact]
        public void EachBoardLaysOutItsOwnPartsAndTheHarnessCarriesTheCrossingNets()
        {
            var s = TwoBoards();
            Assert.Equal(new[] { MultiBoard.DefaultMainName, "Ön panel" }, MultiBoard.Names(s));
            var main = MultiBoard.Document(s, Lib, null);
            var panel = MultiBoard.Document(s, Lib, "Ön panel");
            Assert.Equal(new[] { "J1", "R1" }, main.Components.Select(c => c.RefDes).OrderBy(x => x));
            Assert.Equal(new[] { "D1", "J2" }, panel.Components.Select(c => c.RefDes).OrderBy(x => x));
            Assert.Equal("Ön panel", panel.Name);
            Assert.Same(panel, MultiBoard.Document(s, Lib, "ön panel"));   // the same board, however it is written
            Assert.Contains("LED_A", panel.NetNames());   // the crossing net on both boards, at its connector
            Assert.Contains("LED_A", main.NetNames());

            // synchronising either board again keeps it to its own parts
            BoardDocument.Synchronize(s, Lib, panel);
            BoardDocument.Synchronize(s, Lib, main);
            Assert.Equal(2, panel.Components.Count);
            Assert.Equal(2, main.Components.Count);
            Assert.DoesNotContain(Codes(s), c => c.StartsWith("harness") || c == "net-crosses-boards");

            // saved and read back: the boards, their parts' places and the harness
            var back = Schematic.FromJson(s.ToJson());
            Assert.Equal("Ön panel", back.Parts.Single(p => p.RefDes == "D1").BoardName);
            Assert.Equal("Ön panel", back.ExtraBoards.Single().Name);
            Assert.Equal(2, back.ExtraBoards.Single().Document!.Components.Count);
            Assert.Equal("J2", back.Harnesses.Single().B);
        }

        [Fact]
        public void TheRulesCheckSeesWhatACableWouldDoWrong()
        {
            // no harness: two nets change boards with nothing to carry them
            var s = TwoBoards();
            s.Harnesses.Clear();
            var crossing = ElectricalRulesChecker.Check(s, Lib).Where(v => v.Code == "net-crosses-boards").ToList();
            Assert.Equal(new[] { "LED_A", "LED_K" }, crossing.Select(v => v.Net).OrderBy(x => x));
            Assert.All(crossing, v => Assert.Equal(ErcSeverity.Error, v.Severity));

            // a turned-over cable: J1.1 (LED_A) meets J2.2 (LED_K): the two nets would be shorted
            s = TwoBoards();
            s.Harnesses[0].Reversed = true;
            Assert.Contains("harness-shorts-nets", Codes(s));

            // a three-pin connector on the panel against the two-pin one
            s = TwoBoards("header-3");
            Assert.Contains("harness-pin-count", Codes(s));

            // both ends on one board; an end that is not there
            s = TwoBoards();
            s.Parts.Single(p => p.RefDes == "J2").BoardName = null;
            Assert.Contains("harness-same-board", Codes(s));
            s = TwoBoards();
            s.Harnesses[0].B = "J9";
            Assert.Contains("harness-end-missing", Codes(s));

            // one board only: none of this is asked
            var single = TwoBoards();
            foreach (var p in single.Parts) p.BoardName = null;
            single.Harnesses.Clear();
            Assert.False(MultiBoard.IsMulti(single));
            Assert.DoesNotContain(Codes(single), c => c.StartsWith("harness") || c == "net-crosses-boards");
        }
    }
}
