using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [k10-k14] A part's quantities (a parameter with a unit and a number for its default: resistance, capacitance,
    /// voltage, a time …) are typed through <see cref="NumberInput"/>: "abc" in a resistance is refused with the reason
    /// under the box instead of being stored and later read as the simulation's default.
    /// </summary>
    public partial class SchematicPage
    {
        /// <summary>A parameter that holds a quantity (it has a unit and its default reads as a number) or [okunmayan-deger] a count.</summary>
        internal static bool IsQuantity(ParameterDefinition p) => PartValues.IsQuantity(p) || PartValues.IsCount(p);

        /// <summary>Resistance, capacitance and inductance are never negative.</summary>
        internal static double QuantityMin(string unit) => unit.Trim() is "Ω" or "F" or "H" ? 0 : double.NegativeInfinity;

        internal static NumberCheck QuantityCheck(TextBox box, ParameterDefinition p) =>
            NumberCheck.Attach(box, p.Unit, t => NumberInput.Read(t, p.Unit, QuantityMin(p.Unit)));

        /// <summary>--selftest: a battery's boxes. A word in the number of cells is not taken; how it was kept is asked for once it has some cycles.</summary>
        internal string InspectorCheck()
        {
            var sheet = new Schematic { Title = "battery" };
            sheet.AddPart(W.Library, "bat-18650", new GridPoint(0, 0));
            W.Load(sheet, null);
            var cell = W.Schematic.Parts.Single();
            var def = W.Library.Get(cell.PartId);
            Canvas.SelectForSnapshot(new[] { cell.RefDes });
            Grid? Row(string key)
            {
                string label = def.Parameters.Single(p => p.Key == key).Label;
                bool Is(string text) => text.StartsWith(label, StringComparison.Ordinal) || text.StartsWith(Shell.Lang.T(label), StringComparison.Ordinal);
                return Inspector.Children.OfType<Grid>().FirstOrDefault(g => g.Children.OfType<TextBlock>().Any(t => Is(t.Text)));
            }

            string Typed(string key, string text)
            {
                if (Row(key)?.Children.OfType<TextBox>().FirstOrDefault() is not { } box) return "no box for " + key;
                box.Text = text;
                box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                return cell.Parameters.TryGetValue(key, out var v) ? v : "-";
            }

            var wrong = new List<string>();
            void Same(string what, string expected, string found)
            {
                if (expected != found) wrong.Add($"{what}: {found}, not {expected}");
            }

            string Past() => string.Join(" ", new[] { "age_temp", "age_soc", "age_depth" }.Where(k => Row(k) != null));
            Same("a new cell's past", "", Past());
            Same("two in words", "-", Typed("cells", "two"));
            Same("two", "2", Typed("cells", "2"));
            Same("its cycles", "300", Typed("age_cycles", "300"));
            Same("a used cell's past", "age_temp age_soc age_depth", Past());
            return string.Join("; ", wrong);
        }
    }
}
