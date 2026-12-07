using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-yuvalar] Result slots, as the reference study found them in Blender: every render of this world (and the live
    /// run's own recording, and a saved one opened) is kept in a slot, the slot picker switches the replay between them at
    /// the same moment, and the charts draw the other slots' same channels dashed over the shown one, so two settings, two
    /// accuracies or two versions of a part compare on one axis. The pins stay where they are across slots.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private const int MaxSlots = 6;

        private sealed class Slot
        {
            public string Label = string.Empty;
            public string Short = string.Empty;
            public AnalysisResult Result = null!;
        }

        private readonly List<Slot> _slots = new List<Slot>();
        private readonly ComboBox _slotPick = new ComboBox { MinWidth = 120, ToolTip = "Sonuç yuvası" };
        private readonly CheckBox _compareSlots = new CheckBox { IsChecked = true, Content = "Öbür yuvalar grafikte", ToolTip = null };
        private int _slotNumber;
        private bool _switchingSlot;

        private FrameworkElement BuildSlots()
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            _slotPick.HorizontalAlignment = HorizontalAlignment.Stretch;
            _compareSlots.Margin = new Thickness(0, 6, 0, 0);
            _compareSlots.Foreground = Res("B.Text");
            row.Children.Add(_slotPick);
            row.Children.Add(_compareSlots);
            _slotPick.SelectionChanged += (_, _) =>
            {
                if (_switchingSlot || _slotPick.SelectedItem is not ComboBoxItem { Tag: Slot s } || ReferenceEquals(s.Result, _result)) return;
                double at = _t;
                _switchingSlot = true;
                try
                {
                    Show(s.Result);
                }
                finally
                {
                    _switchingSlot = false;
                }

                Seek(at);   // the same moment in the other slot
            };
            _compareSlots.Checked += (_, _) => PlotSelected();
            _compareSlots.Unchecked += (_, _) => PlotSelected();
            _slotRow = row;
            return row;
        }

        private FrameworkElement? _slotRow;

        /// <summary>A result into a new slot (past six the oldest goes) and the picker on it.</summary>
        private void AddSlot(AnalysisResult r)
        {
            _slotNumber++;
            var inv = CultureInfo.InvariantCulture;
            string what = r.Settings.Duration.ToString("0.##", inv) + " s";
            var slot = new Slot { Result = r, Short = "#" + _slotNumber, Label = Shell.Lang.T($"Yuva {_slotNumber} · {DateTime.Now:HH:mm} · {what}") };
            _slots.Add(slot);
            if (_slots.Count > MaxSlots) _slots.RemoveAt(0);
            _switchingSlot = true;
            try
            {
                _slotPick.Items.Clear();
                foreach (var s in _slots) _slotPick.Items.Add(new ComboBoxItem { Content = s.Label, Tag = s });
                _slotPick.SelectedIndex = _slots.Count - 1;
            }
            finally
            {
                _switchingSlot = false;
            }

            if (_slotRow != null) _slotRow.Visibility = _slots.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The other slots' same channels, dashed in the shown channel's colour, for the chart.</summary>
        /// <summary>
        /// [r-simulasyon] The channel's dense record (the windows after impacts and failures, every sub-step) over it, at its own
        /// times, a window apart from the next.
        /// </summary>
        private PlotSeries? DenseSeries(string name, string label, string unit, System.Windows.Media.Color color)
        {
            if (_result?.Dense is not { Count: > 1 } dense || dense.Find(name) is not { } d) return null;
            double step = double.PositiveInfinity;
            for (int i = 1; i < dense.Count; i++) step = Math.Min(step, dense.Time(i) - dense.Time(i - 1));
            var x = new List<double>(dense.Count + 8);
            var y = new List<double>(dense.Count + 8);
            for (int i = 0; i < dense.Count && i < d.Count; i++)
            {
                if (i > 0 && dense.Time(i) - dense.Time(i - 1) > 1.5 * step)
                {
                    x.Add(dense.Time(i));
                    y.Add(double.NaN);
                }

                x.Add(dense.Time(i));
                y.Add(d[i]);
            }

            return new PlotSeries { Name = label + " · " + Shell.Lang.T("yoğun kayıt"), Unit = unit, X = x.ToArray(), Y = y.ToArray(), Color = color, BreakAtNaN = true };
        }

        private IEnumerable<PlotSeries> SlotSeries(string channel, string label, string unit, System.Windows.Media.Color color)
        {
            if (_compareSlots.IsChecked != true || _slots.Count < 2) yield break;
            foreach (var s in _slots)
            {
                if (ReferenceEquals(s.Result, _result) || s.Result.Channels.Find(channel) is not { } c) continue;
                yield return new PlotSeries { Name = label + " · " + s.Short, Unit = unit, X = s.Result.Channels.TimeArray(), Y = c.ToArray(), Color = color, Dashed = true };
            }
        }

        /// <summary>
        /// The pins on a stress mesh after the result changed: the same part's mesh in the new result, the same triangle when
        /// the mesh is the same, else the node nearest the pin.
        /// </summary>
        private void RebindPins()
        {
            foreach (var p in _pins)
            {
                if (p.Stress is not { } old) continue;
                var st = _result?.Stress.FirstOrDefault(x => string.Equals(x.ObjectId, old.ObjectId, StringComparison.OrdinalIgnoreCase));
                p.Stress = st;
                if (st == null || ReferenceEquals(st, old) || st.NodeCount == old.NodeCount) continue;
                int best = 0;
                double near = double.MaxValue;
                for (int n = 0; n < st.NodeCount; n++)
                {
                    double d = (st.BodyOffset + st.BodyTurn.Rotate(st.Node(n)) - p.Local).Length;
                    if (d < near)
                    {
                        near = d;
                        best = n;
                    }
                }

                p.A = p.B = p.C = best;
                p.Wa = 1;
                p.Wb = p.Wc = 0;
            }
        }
    }
}
