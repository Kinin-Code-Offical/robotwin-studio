using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage
    {
        /// <summary>--selftest [parca-tablosu]: what is typed in one picked row goes to the picked rows it is for, in one step; what can't be read changes nothing.</summary>
        internal string PartTableCheck()
        {
            var sheet = new Schematic { Title = "table" };
            sheet.AddPart(W.Library, "resistor", new GridPoint(0, 0));
            sheet.AddPart(W.Library, "resistor", new GridPoint(0, 10));
            sheet.AddPart(W.Library, "resistor", new GridPoint(0, 20));
            sheet.AddPart(W.Library, "capacitor", new GridPoint(0, 30));
            W.Load(sheet, null);
            OnShown();
            string Values() => string.Join(" ", W.Schematic.Parts.Select(p => W.Schematic.ResolveParameters(W.Library, p)[W.Library.Get(p.PartId).ValueKey!]));
            string Rows(System.Func<BoardComponent, object> of) => string.Join(" ", Board.Components.OrderBy(c => c.RefDes, Annotator.NaturalComparer).Select(of));
            string first = Values();
            ShowPartTable();
            var wrong = new List<string>();
            void Same(string what, string expected, string found)
            {
                if (expected != found) wrong.Add($"{what}: {found}, not {expected}");
            }

            try
            {
                _partTable!.UpdateLayout();
                Same("rows", "C1 R1 R2 R3", string.Join(" ", _partRows!.Items.Cast<string>()));
                Canvas.SetSelection(Board.Components.Where(c => c.RefDes != "R3"));
                Same("picked on the board", "C1 R1 R2", string.Join(" ", _partRows.SelectedItems.Cast<string>().OrderBy(n => n)));
                UIElement Cell(string row, int column) => ((Grid)((ListBoxItem)_partRows.ItemContainerGenerator.ContainerFromItem(row)).Content).Children[column];
                void Type(string row, int column, string text)
                {
                    var box = (TextBox)Cell(row, column);
                    box.Text = text;
                    box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                }

                string capacitor = first.Split(' ')[3], third = first.Split(' ')[2];
                Type("R1", 1, "four");
                Same("a value that can't be read", first, Values());
                Type("R1", 1, "4k7");
                Same("a value for the resistors", $"4k7 4k7 {third} {capacitor}", Values());
                W.Undo();
                Same("one step back", first, Values());

                Canvas.SetSelection(Board.Components.Where(c => c.RefDes is "R1" or "R2"));
                string y = Rows(c => c.Y);
                Type("R2", 3, "12,5");
                Same("x of the two", "12.5 12.5", string.Join(" ", new[] { "R1", "R2" }.Select(n => System.FormattableString.Invariant($"{Board.Find(n)!.X}"))));
                Same("y as it was", y, Rows(c => c.Y));
                ((ComboBox)Cell("R1", 5)).SelectedIndex = 1;
                Same("a quarter turn", "90 90", string.Join(" ", new[] { "R1", "R2" }.Select(n => Board.Find(n)!.Rotation)));
                Board.Find("R1")!.Locked = true;
                Type("R2", 3, "20");
                Same("a locked part stays", "12.5 20", string.Join(" ", new[] { "R1", "R2" }.Select(n => System.FormattableString.Invariant($"{Board.Find(n)!.X}"))));
            }
            finally
            {
                _partTable?.Close();
            }

            return string.Join("; ", wrong);
        }
    }
}
