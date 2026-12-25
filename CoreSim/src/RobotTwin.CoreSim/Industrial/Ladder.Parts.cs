using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    public sealed partial class LdRung
    {
        /// <summary>
        /// [b50-kucuk-duzenleyiciler] Where a cell's copy goes beside it: the next empty place to its right, and for a coil
        /// the coil column of the first row under it without one. Null when the row is full.
        /// </summary>
        public (int Row, int Col)? Beside(LdCell cell)
        {
            bool Empty(int row, int col) => At(row, col) is not { } c || c.Kind == LdKind.Empty;
            bool Free(int row, int col) => Empty(row, col) || At(row, col)!.Kind == LdKind.Wire;   // on the wire: in series with it
            if (LdProgram.IsCoil(cell.Kind))
            {
                int row = cell.Row + 1;
                while (!Empty(row, LdProgram.CoilColumn)) row++;
                return (row, LdProgram.CoilColumn);
            }

            for (int col = cell.Col + 1; col < LdProgram.CoilColumn; col++)
                if (Free(cell.Row, col)) return (cell.Row, col);
            return null;
        }

        /// <summary>[plc-api] The empty places between a row's last element and its coil become wire, as the editor draws them.</summary>
        public void WireCoils()
        {
            foreach (var coil in Cells.Where(c => LdProgram.IsCoil(c.Kind) && c.Col == LdProgram.CoilColumn).ToList())
            {
                int last = Cells.Where(c => c.Row == coil.Row && c.Col < coil.Col && c.Kind != LdKind.Empty).Select(c => c.Col).DefaultIfEmpty(-1).Max();
                for (int col = last + 1; col < coil.Col && last >= 0; col++)
                    if (At(coil.Row, col) == null) Cells.Add(new LdCell { Row = coil.Row, Col = col, Kind = LdKind.Wire });
            }
        }
    }

    public sealed partial class LdProgram
    {
        /// <summary>The coils' column; the logic is in the ones before it.</summary>
        public const int CoilColumn = 7;

        /// <summary>[b50-kucuk-duzenleyiciler] Rungs as a program of their own (to copy), with the declarations they were written with.</summary>
        public LdProgram Part(IEnumerable<LdRung> rungs)
        {
            var part = new LdProgram { Declarations = Declarations };
            part.Rungs.AddRange(rungs);
            return Load(part.Save());
        }

        /// <summary>One cell as a program of its own (to copy).</summary>
        public LdProgram Part(LdCell cell)
        {
            var part = new LdProgram { Declarations = Declarations };
            part.Rungs.Add(new LdRung { Cells = { cell } });
            return Load(part.Save());
        }

        /// <summary>
        /// Puts copied rungs in at <paramref name="at"/>: a timer or a counter whose name is taken gets the next free one,
        /// its contacts in the copy with it, and the variables this program does not declare yet come along. How many.
        /// </summary>
        public int Insert(int at, LdProgram part)
        {
            var from = Load(part.Save());
            Fresh(from);
            Rungs.InsertRange(Math.Max(0, Math.Min(Rungs.Count, at)), from.Rungs);
            return from.Rungs.Count;
        }

        /// <summary>Puts a copied cell on a place of a rung (a coil goes to the coil column, the rest before it); what was there goes. The cell put.</summary>
        public LdCell? Put(LdRung rung, int row, int col, LdProgram part)
        {
            var from = Load(part.Save());
            if (from.Rungs.SelectMany(r => r.Cells).FirstOrDefault(c => c.Kind != LdKind.Empty) is not { } cell) return null;
            col = IsCoil(cell.Kind) ? CoilColumn : Math.Max(0, Math.Min(CoilColumn - 1, col));
            bool link = rung.At(row, col)?.LinkDown == true;
            rung.Cells.RemoveAll(c => c.Row == row && c.Col == col);   // before the names: a block pasted over itself keeps its own
            Fresh(from);
            cell.Row = row;
            cell.Col = col;
            cell.LinkDown = link;   // the branch belongs to the place
            rung.Cells.Add(cell);
            return cell;
        }

        /// <summary>
        /// A cell's copy beside it (<see cref="LdRung.Beside"/>). A coil's copy, under it, is joined to what drives the coil when
        /// its own row is empty: two coils on one rung's power. Null when there is no room.
        /// </summary>
        public LdCell? Duplicate(LdRung rung, LdCell cell)
        {
            if (cell.Kind == LdKind.Empty || rung.Beside(cell) is not { } to) return null;
            bool alone = rung.Cells.All(c => c.Row != to.Row || c.Kind == LdKind.Empty);
            var made = Put(rung, to.Row, to.Col, Part(cell));
            if (IsCoil(cell.Kind) && alone && to.Row == cell.Row + 1 && rung.At(cell.Row, CoilColumn - 1) is { Kind: not LdKind.Empty } last) last.LinkDown = true;
            return made;
        }

        private void Fresh(LdProgram from)
        {
            var taken = new HashSet<string>(Rungs.SelectMany(r => r.Cells).Where(c => IsBlock(c.Kind)).Select(c => c.Operand.Trim())
                .Concat(StDeclarations.Names(Declarations)), StringComparer.OrdinalIgnoreCase);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var cells = from.Rungs.SelectMany(r => r.Cells).ToList();
            foreach (var c in cells.Where(c => IsBlock(c.Kind) && c.Operand.Trim().Length > 0))
            {
                string old = c.Operand.Trim(), name = InstanceNames.Free(old, taken);
                taken.Add(name);
                if (name != old) renamed[old] = name;
                c.Operand = name;
            }

            foreach (var c in cells)
            {
                if (!IsBlock(c.Kind)) c.Operand = InstanceNames.Follow(c.Operand, renamed);
                c.Param = InstanceNames.Follow(c.Param, renamed);
                c.Reset = InstanceNames.Follow(c.Reset, renamed);
            }

            Declarations = InstanceNames.Declared(Declarations, from.Declarations,
                cells.SelectMany(c => IsBlock(c.Kind) ? new[] { c.Param, c.Reset } : new[] { c.Operand, c.Param, c.Reset }));
        }
    }
}
