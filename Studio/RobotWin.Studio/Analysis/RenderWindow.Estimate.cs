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
    /// [r-arayuz] What the next render will cost, before it starts: the last render's measured costs (each part of it) scaled
    /// to the settings now (the recording and the heat field with the time, the stress with its solves, each check with the
    /// time), the total and each part on one line under the settings. A part the last render did not measure says so
    /// instead of guessing; before any render the line says the estimate comes after the first one (and the air its own).
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly TextBlock _estimate = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 14, 0, 0) };
        private RenderCosts? _lastCosts;

        private void AttachEstimate(StackPanel left)
        {
            _estimate.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            left.Children.Add(_estimate);
            _duration.TextChanged += (_, _) => UpdateEstimate();
            _stressFps.TextChanged += (_, _) => UpdateEstimate();
            _accuracy.SelectionChanged += (_, _) => UpdateEstimate();
            // however they change: a click, a preset or a saved render's settings
            foreach (var box in new[] { _stressOn, _aero, _thermal, _modal, _stepCheck, _orderCheck, _meshCheck, _bands }.Concat(_parts.Children.OfType<CheckBox>()))
            {
                box.Checked += (_, _) => UpdateEstimate();
                box.Unchecked += (_, _) => UpdateEstimate();
            }

            UpdateEstimate();
        }

        /// <summary>A finished render's costs become the estimate's measure.</summary>
        private void NoteCosts(AnalysisResult r)
        {
            if (r.Costs != null && !r.Cancelled && r.Costs.SimSeconds > 0) _lastCosts = r.Costs;
            UpdateEstimate();
        }

        /// <summary>[hava-hiz] Whether the air goes on the graphics card: the setting lets it, and there is one (asked once a run).</summary>
        private static bool AirOnGpu => RobotTwin.CoreSim.Compute.GpuCompute.Preference != RobotTwin.CoreSim.Compute.ComputeDevice.Cpu && HasGpu.Value;

        private static readonly Lazy<bool> HasGpu = new Lazy<bool>(() =>
        {
            using var device = RobotWin.Studio.Render.GpuComputeDevice.TryCreate();
            return device != null;
        });

        private bool _treeAsked;

        private void UpdateEstimate()
        {
            // the tree on the left says the settings too; once for a preset's dozen changes
            if (!_treeAsked && _tree.Children.Count > 0)
            {
                _treeAsked = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _treeAsked = false;
                    BuildAnalysisTree();
                }));
            }

            var c = _lastCosts;
            double duration = Theme.NumberCheck.Of(_duration).Peek() is { Ok: true } d ? d.Value : double.NaN;
            var accuracy = _accuracy.SelectedItem is ComboBoxItem { Tag: AccuracyPreset a } ? a : AccuracyPreset.Fine;
            double airAlone = AnalysisRun.AirSeconds(accuracy, AirOnGpu);
            if (c == null || double.IsNaN(duration))
            {
                _estimate.Text = Shell.Lang.T("Tahmini süre ilk render'dan sonra ölçülür.") + (_aero.IsChecked == true
                    ? " " + string.Format(CultureInfo.CurrentCulture, Shell.Lang.T("Hava akışı ~{0} s."), airAlone)
                    : string.Empty);
                return;
            }

            double k = duration / Math.Max(1e-9, c.SimSeconds);
            var parts = new List<string>();
            var unmeasured = new List<string>();
            double total = c.Recording * k;
            parts.Add(string.Format(CultureInfo.CurrentCulture, Shell.Lang.T("kayıt ~{0}"), Clock(c.Recording * k)));
            void Part(bool on, double measured, double scale, string name)
            {
                if (!on) return;
                if (measured <= 0)
                {
                    unmeasured.Add(Shell.Lang.T(name));
                    return;
                }

                total += measured * scale;
                parts.Add(Shell.Lang.T(name) + " ~" + Clock(measured * scale));
            }

            int solves = _stressOn.IsChecked == true
                ? (int)Math.Ceiling(duration * (Theme.NumberCheck.Of(_stressFps).Peek() is { Ok: true } f ? f.Value : 15)) * _parts.Children.OfType<CheckBox>().Count(x => x.IsChecked == true)
                : 0;
            Part(_stressOn.IsChecked == true && solves > 0, c.StressSolves > 0 ? c.Stress : 0, c.StressSolves > 0 ? (double)solves / c.StressSolves : 0, "gerilme");
            Part(_aero.IsChecked == true, c.Air > 0 ? c.Air : airAlone, c.Air > 0 ? 1 : 1, "hava");   // the air spends its lattice budget, whatever the time
            Part(_thermal.IsChecked == true, c.Heat, k, "ısı");
            Part(_bands.IsChecked == true, c.Bands, k, "belirsizlik bantları");
            Part(_stepCheck.IsChecked == true, c.StepCheck, 1, "zaman adımı denetimi");
            Part(_orderCheck.IsChecked == true, c.OrderCheck, k, "sıra denetimi");
            string text = string.Format(CultureInfo.CurrentCulture, Shell.Lang.T("Tahmini süre ~{0}"), Clock(total)) + ": " + string.Join(" · ", parts);
            if (unmeasured.Count > 0) text += ". " + Shell.Lang.T("Son render'da ölçülmedi") + ": " + string.Join(", ", unmeasured);
            if (accuracy != c.Accuracy) text += ". " + Shell.Lang.T("Son render başka bir doğrulukla yapıldı: tahmin kaba.");
            _estimate.Text = text;
        }
    }
}
