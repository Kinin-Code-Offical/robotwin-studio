using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [crossprobe] The selected part's simulation values on the PCB too (the roadmap's "her yöne CrossProbe … simülasyon
    /// değerleri"): while the circuit runs, the selection panel lists what flows through the part, its temperature, the
    /// rating it is closest to and its pads' voltages (<see cref="PartLive"/>), a few times a second. Comes and goes with the
    /// simulation.
    /// </summary>
    public partial class PcbPage
    {
        private TextBlock? _liveText;
        private string? _liveRef;
        private readonly Stopwatch _pcbLiveClock = Stopwatch.StartNew();

        private void HookLive()
        {
            W.Simulation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SimulationSession.State) && Canvas.SelectedComponent != null) UpdateSelection();
            };
            W.Simulation.Updated += (_, _) =>
            {
                if (Canvas.HeatLayer == BoardHeatLayer.Power) AverageHeat();
                if ((_liveText == null && Canvas.HeatLayer == BoardHeatLayer.Off) || _pcbLiveClock.ElapsedMilliseconds < 200) return;
                _pcbLiveClock.Restart();
                RefreshPcbLive();
                if (Canvas.HeatLayer != BoardHeatLayer.Off) Canvas.InvalidateVisual();
            };
            Canvas.PartHeat = PartHeat;
        }

        /// <summary>
        /// [d7-7] A part's temperature (its hottest device) and the power its devices lose, from the running circuit; null
        /// when the circuit is not running or the part is not in it. A source's power is what it gives, not what it loses,
        /// and is left out.
        /// </summary>
        private (double TempC, double Watts)? PartHeat(string refDes)
        {
            var sim = W.Simulation;
            if (!sim.IsActive || sim.Simulator == null || sim.Compiled?.DevicesOf(refDes) is not { Count: > 0 } devices) return null;
            double temp = double.NaN;
            foreach (var d in devices)
                if (sim.Simulator.Signals.TryGetValue(d.Id + ":T", out var t) && double.IsFinite(t) && (double.IsNaN(temp) || t > temp)) temp = t;
            double watts = _heatAvg.TryGetValue(refDes, out var avg) ? avg.Watts : LossNow(refDes) ?? 0;
            return (double.IsNaN(temp) ? sim.Simulator.Options.AmbientTempC : temp, watts);
        }

        /// <summary>[d7-7] Each part's loss averaged over about a second of simulated time: a PWM'd switch reads its mean, not the instant.</summary>
        private readonly System.Collections.Generic.Dictionary<string, (double Time, double Watts)> _heatAvg = new System.Collections.Generic.Dictionary<string, (double, double)>();

        private void AverageHeat()
        {
            var sim = W.Simulation;
            if (!sim.IsActive || Canvas.Board is not { } board) return;
            double now = sim.Time;
            foreach (var c in board.Components)
            {
                if (LossNow(c.RefDes) is not { } w) continue;
                if (_heatAvg.TryGetValue(c.RefDes, out var a) && now >= a.Time)
                {
                    double k = Math.Min(1, (now - a.Time) / 1.0);
                    _heatAvg[c.RefDes] = (now, a.Watts + (w - a.Watts) * k);
                }
                else
                {
                    _heatAvg[c.RefDes] = (now, w);
                }
            }
        }

        /// <summary>
        /// [d7-7] The power a part's devices lose now (W): their P or PLOSS, a motor's copper, friction and gear losses, a
        /// cell's I²R; a source's P is what it gives, not what it loses.
        /// </summary>
        private double? LossNow(string refDes)
        {
            var sim = W.Simulation;
            if (sim.Simulator == null || sim.Compiled?.DevicesOf(refDes) is not { Count: > 0 } devices) return null;
            double watts = 0;
            var signals = sim.Simulator.Signals;
            foreach (var d in devices)
            {
                switch (d)
                {
                    case RobotTwin.CoreSim.Analog.Devices.DcMotor m:
                        watts += m.CopperLoss + m.FrictionLoss + m.GearLoss;
                        continue;
                    case RobotTwin.CoreSim.Analog.Devices.VoltageSource:
                        if (signals.TryGetValue(d.Id + ":I", out var i) && signals.TryGetValue(d.Id + ":RINT", out var r) && double.IsFinite(i * i * r)) watts += i * i * r;
                        continue;
                }

                if (signals.TryGetValue(d.Id + ":PLOSS", out var loss) && double.IsFinite(loss)) watts += Math.Abs(loss);
                else if (signals.TryGetValue(d.Id + ":P", out var p) && double.IsFinite(p)) watts += Math.Abs(p);
            }

            return watts;
        }

        /// <summary>[d7-7] The heat layer's switch in the layers panel: off, every part's temperature, or the power it loses.</summary>
        private void HeatLayerRow()
        {
            LayersPanel.Children.Add(PcbForms.Overline("Isı katmanı"));
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (layer, label) in new[] { (BoardHeatLayer.Off, "Kapalı"), (BoardHeatLayer.Temperature, "Sıcaklık"), (BoardHeatLayer.Power, "Güç kaybı") })
            {
                var chip = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "pcbheat", IsChecked = Canvas.HeatLayer == layer, Margin = new Thickness(0, 0, 4, 4) };
                var l = layer;
                chip.Checked += (_, _) =>
                {
                    Canvas.HeatLayer = l;
                    Canvas.InvalidateVisual();
                };
                row.Children.Add(chip);
            }

            LayersPanel.Children.Add(row);
            LayersPanel.Children.Add(Tip("Devre çalışırken her parça sıcaklığına ya da kaybettiği güce göre boyanır; bantlar sabittir (85 °C ticari, 125 °C endüstriyel sınır; 125 mW 0805, ¼ W).", 4));
        }

        /// <summary>The live lines of a selected part, under its place on the board (only while the simulation runs).</summary>
        private void LiveRows(Panel host, BoardComponent c)
        {
            _liveText = null;
            _liveRef = null;
            if (!W.Simulation.IsActive) return;
            host.Children.Add(PcbForms.Caption(Shell.Lang.T("Canlı değerler"), 4));
            _liveText = new TextBlock { Style = PcbForms.S("Text.Mono"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
            _liveRef = c.RefDes;
            host.Children.Add(_liveText);
            RefreshPcbLive();
        }

        private void RefreshPcbLive()
        {
            if (_liveText == null || _liveRef == null) return;
            if (Canvas.SelectedComponent is not { } c || c.RefDes != _liveRef)
            {
                _liveText = null;
                return;
            }

            var lines = PartLive.Lines(W.Simulation, c.RefDes, c.PadNets);
            _liveText.Text = lines.Count > 0 ? string.Join("\n", lines) : Shell.Lang.T("Bu parça devrede simüle edilmiyor.");
        }

        /// <summary>[d7-7] --snapshot --fault heat / heat-power: the heat layer on, after the run's steps.</summary>
        internal void ShowHeatForSnapshot(bool temperature)
        {
            Canvas.HeatLayer = temperature ? BoardHeatLayer.Temperature : BoardHeatLayer.Power;
            Canvas.InvalidateVisual();
        }

        /// <summary>--snapshot: the panel built again after the run's steps (its values as they stand).</summary>
        internal void RefreshLiveForSnapshot() => UpdateSelection();
    }
}
