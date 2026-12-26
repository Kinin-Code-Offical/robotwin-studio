using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>[cok-kart] Another board of the same schematic: its name and its layout (made when it is first opened).</summary>
    public sealed class ExtraBoard
    {
        public string Name { get; set; } = string.Empty;
        public BoardDocument? Document { get; set; }
    }

    /// <summary>
    /// [cok-kart] A cable harness between two boards: connector <see cref="A"/> on one, <see cref="B"/> on the other, pin for
    /// pin in the order their parts list their pins (<see cref="Reversed"/>: the last of A to the first of B, as a ribbon cable
    /// turned over does), so many millimetres long in wires of <see cref="Awg"/>.
    /// </summary>
    public sealed class BoardHarness
    {
        public string Name { get; set; } = string.Empty;
        public string A { get; set; } = string.Empty;
        public string B { get; set; } = string.Empty;
        public bool Reversed { get; set; }
        public double LengthMm { get; set; } = 300;
        public int Awg { get; set; } = 26;
    }

    /// <summary>
    /// [cok-kart] One schematic, several boards: each part sits on the board its <see cref="SchematicPart.BoardName"/> names
    /// (none: the main board), each board has its own layout (the main one in <see cref="Schematic.Board"/>, the others in
    /// <see cref="Schematic.ExtraBoards"/>), and the nets that cross from one board to another go through harnesses between
    /// connectors. The electrical rules check sees that every crossing net goes through a harness, that a harness joins two
    /// boards with connectors of the same size, and that its wires do not tie two different nets together.
    /// </summary>
    public static class MultiBoard
    {
        /// <summary>The main board's name when the schematic does not give one.</summary>
        public const string DefaultMainName = "Ana kart";

        public static string MainName(Schematic s) => string.IsNullOrWhiteSpace(s.MainBoardName) ? NewNames.Of(DefaultMainName) : s.MainBoardName!;

        /// <summary>The board a part sits on.</summary>
        public static string BoardOf(Schematic s, SchematicPart p) => IsMain(s, p.BoardName?.Trim()) ? MainName(s) : p.BoardName!.Trim();

        /// <summary>Every board: the main one first, then the others in the order they were made or named by a part.</summary>
        public static List<string> Names(Schematic s)
        {
            var names = new List<string> { MainName(s) };
            foreach (var b in s.ExtraBoards)
                if (!names.Contains(b.Name, StringComparer.OrdinalIgnoreCase)) names.Add(b.Name);
            foreach (var p in s.Parts)
            {
                string n = BoardOf(s, p);
                if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
            }

            return names;
        }

        public static bool IsMulti(Schematic s) => Names(s).Count > 1;

        /// <summary>Whether it is the main board's name; one nobody named is called in the language asked for, and by its written name too.</summary>
        public static bool IsMain(Schematic s, string? name) => string.IsNullOrWhiteSpace(name) || string.Equals(name, MainName(s), StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(s.MainBoardName) && string.Equals(name, DefaultMainName, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether a part belongs on the board named <paramref name="name"/> (null: the main one).</summary>
        public static bool IsOn(Schematic s, SchematicPart p, string? name) =>
            string.Equals(BoardOf(s, p), IsMain(s, name) ? MainName(s) : name!.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>A board's layout, made (synchronised, sized and placed) the first time it is asked for.</summary>
        public static BoardDocument Document(Schematic s, PartLibrary library, string? name)
        {
            if (IsMain(s, name))
            {
                if (s.Board == null)
                {
                    s.Board = BoardDocument.Synchronize(s, library);
                    AutoPlacer.Place(s.Board);
                }

                return s.Board;
            }

            var extra = s.ExtraBoards.FirstOrDefault(b => string.Equals(b.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (extra == null) s.ExtraBoards.Add(extra = new ExtraBoard { Name = name!.Trim() });
            if (extra.Document == null)
            {
                extra.Document = BoardDocument.Synchronize(s, library, new BoardDocument { Name = extra.Name });
                AutoPlacer.Place(extra.Document);
            }

            return extra.Document;
        }

        /// <summary>[kart-secimi] A board's layout as it stands (null: the main one); null when it has none yet or there is no such board.</summary>
        public static BoardDocument? Existing(Schematic s, string? name) => IsMain(s, name)
            ? s.Board
            : s.ExtraBoards.FirstOrDefault(b => string.Equals(b.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase))?.Document;

        /// <summary>
        /// [kart-secimi] Another name for a board: its parts and its layout go with it. False when there is no board
        /// <paramref name="from"/>, or another one is called <paramref name="to"/> already.
        /// </summary>
        public static bool Rename(Schematic s, string? from, string to)
        {
            to = to.Trim();
            var names = Names(s);
            string was = IsMain(s, from) ? MainName(s) : from!.Trim();
            if (to.Length == 0 || !names.Contains(was, StringComparer.OrdinalIgnoreCase)) return false;
            if (!string.Equals(was, to, StringComparison.OrdinalIgnoreCase) && names.Contains(to, StringComparer.OrdinalIgnoreCase)) return false;
            bool main = IsMain(s, from);
            if (!main && IsMain(s, to)) return false;   // [api-metin] the main board's written name too, where nobody named it
            foreach (var p in s.Parts)
                if (!string.IsNullOrWhiteSpace(p.BoardName) && string.Equals(p.BoardName!.Trim(), was, StringComparison.OrdinalIgnoreCase)) p.BoardName = main ? null : to;
            if (main)
            {
                s.MainBoardName = to;
                return true;
            }

            foreach (var b in s.ExtraBoards.Where(b => string.Equals(b.Name, was, StringComparison.OrdinalIgnoreCase)))
            {
                b.Name = to;
                if (b.Document != null) b.Document.Name = to;
            }

            return true;
        }

        /// <summary>
        /// [kart-secimi] Takes a board out of the project: its layout goes, its parts are the main board's from then on (and are placed
        /// there when it is next brought up to date), and a harness that joined it to the main board has nothing left to join. The main
        /// board itself stays: false for it, and for a board there is none of.
        /// </summary>
        public static bool Remove(Schematic s, string? name)
        {
            if (IsMain(s, name) || !Names(s).Contains(name!.Trim(), StringComparer.OrdinalIgnoreCase)) return false;
            var gone = s.Parts.Where(p => IsOn(s, p, name)).ToList();
            foreach (var p in gone) p.BoardName = null;
            s.ExtraBoards.RemoveAll(b => string.Equals(b.Name, name!.Trim(), StringComparison.OrdinalIgnoreCase));
            s.Harnesses.RemoveAll(h => s.FindPart(h.A) is { } a && s.FindPart(h.B) is { } b && (gone.Contains(a) || gone.Contains(b)) &&
                                       string.Equals(BoardOf(s, a), BoardOf(s, b), StringComparison.OrdinalIgnoreCase));
            return true;
        }

        /// <summary>A harness's wires: each pin of A with the pin of B it is joined to.</summary>
        public static List<(string PinA, string PinB)> Wires(BoardHarness h, PartDefinition a, PartDefinition b)
        {
            var pa = a.Pins.Select(p => p.Name).ToList();
            var pb = b.Pins.Select(p => p.Name).ToList();
            if (h.Reversed) pb.Reverse();
            return pa.Zip(pb, (x, y) => (x, y)).ToList();
        }

        /// <summary>The kartlar arası rules (Erc.cs calls this for a schematic of more than one board).</summary>
        public static List<ErcViolation> Check(Schematic s, PartLibrary library, Netlist netlist)
        {
            var result = new List<ErcViolation>();
            var pinBoards = new Dictionary<(string, string), string>();
            foreach (var net in netlist.Nets)
                foreach (var c in net.Connections)
                    if (s.FindPart(c.RefDes) is { } p) pinBoards[(c.RefDes.ToUpperInvariant(), c.Pin.ToUpperInvariant())] = BoardOf(s, p);

            // each harness: two connectors on two boards, the same number of pins, no two nets tied together
            var bridges = new List<(string Net, string BoardA, string BoardB)>();
            foreach (var h in s.Harnesses)
            {
                string name = string.IsNullOrWhiteSpace(h.Name) ? h.A + "–" + h.B : h.Name;
                var pa = s.FindPart(h.A);
                var pb = s.FindPart(h.B);
                var da = pa != null ? library.Find(pa.PartId) : null;
                var db = pb != null ? library.Find(pb.PartId) : null;
                if (pa == null || pb == null || da == null || db == null)
                {
                    result.Add(new ErcViolation(ErcSeverity.Error, "harness-end-missing", $"{name}: demetin ucu bulunamadı ({(pa == null || da == null ? h.A : h.B)}).", pa?.Position ?? pb?.Position ?? default, pa?.RefDes ?? pb?.RefDes));
                    continue;
                }

                if (da.Symbol != SymbolKind.Connector || db.Symbol != SymbolKind.Connector)
                    result.Add(new ErcViolation(ErcSeverity.Warning, "harness-not-connector", $"{name}: demetin bir ucu konnektör değil ({(da.Symbol != SymbolKind.Connector ? h.A : h.B)}).", pa.Position, pa.RefDes));
                string ba = BoardOf(s, pa), bb = BoardOf(s, pb);
                if (string.Equals(ba, bb, StringComparison.OrdinalIgnoreCase))
                    result.Add(new ErcViolation(ErcSeverity.Warning, "harness-same-board", $"{name}: demetin iki ucu da aynı kartta ({ba}).", pa.Position, pa.RefDes));
                if (da.Pins.Count != db.Pins.Count)
                    result.Add(new ErcViolation(ErcSeverity.Error, "harness-pin-count", $"{name}: {h.A} {da.Pins.Count} pinli, {h.B} {db.Pins.Count} pinli; demetin telleri eşleşmiyor.", pa.Position, pa.RefDes));
                foreach (var (pinA, pinB) in Wires(h, da, db))
                {
                    var na = netlist.NetOf(h.A, pinA);
                    var nb = netlist.NetOf(h.B, pinB);
                    if (na != null && nb != null && !string.Equals(na.Name, nb.Name, StringComparison.OrdinalIgnoreCase))
                        result.Add(new ErcViolation(ErcSeverity.Error, "harness-shorts-nets", $"{name}: {h.A}.{pinA} ({na.Name}) ile {h.B}.{pinB} ({nb.Name}) aynı tele bağlı; iki ayrı hat kısa devre olur.", pa.Position, pa.RefDes, na.Name));
                    else if ((na == null) != (nb == null))
                        result.Add(new ErcViolation(ErcSeverity.Warning, "harness-open-end", $"{name}: {(na != null ? h.A + "." + pinA : h.B + "." + pinB)} ({(na ?? nb)!.Name}) demetle öbür kartta bağlı olmayan bir pine gidiyor.", pa.Position, pa.RefDes, (na ?? nb)!.Name));
                    else if (na != null) bridges.Add((na.Name, ba, bb));
                }
            }

            // every net with pins on more than one board: its boards joined through the harnesses' wires of that net
            foreach (var net in netlist.Nets)
            {
                var boards = net.Connections.Select(c => s.FindPart(c.RefDes)).Where(p => p != null).Select(p => BoardOf(s, p!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (boards.Count < 2) continue;
                var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { boards[0] };
                for (bool grew = true; grew;)
                {
                    grew = false;
                    foreach (var (n, a, b) in bridges)
                    {
                        if (!string.Equals(n, net.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        if (reached.Contains(a) && reached.Add(b)) grew = true;
                        if (reached.Contains(b) && reached.Add(a)) grew = true;
                    }
                }

                var cut = boards.Where(b => !reached.Contains(b)).ToList();
                if (cut.Count == 0) continue;
                var first = net.Connections.Select(c => s.FindPart(c.RefDes)).FirstOrDefault(p => p != null && cut.Contains(BoardOf(s, p!), StringComparer.OrdinalIgnoreCase));
                result.Add(new ErcViolation(ErcSeverity.Error, "net-crosses-boards", $"{net.Name} hattı {boards[0]} ile {string.Join(", ", cut)} arasında bir demetten geçmeden kart değiştiriyor.", first?.Position ?? default, first?.RefDes, net.Name));
            }

            return result;
        }
    }
}
