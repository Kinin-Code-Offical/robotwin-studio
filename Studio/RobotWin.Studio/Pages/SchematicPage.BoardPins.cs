using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Instruments;
using RobotWin.Studio.Editor;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    public partial class SchematicPage
    {
        // ================================================================ board pin panel

        private void OnSerialSend(object sender, RoutedEventArgs e)
        {
            if (SerialInput.Text.Length == 0) return;
            W.Simulation.SendSerial(SerialInput.Text + "\n");
            SerialInput.Clear();
        }

        private void OnSerialKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) OnSerialSend(sender, e);
        }

        private void OnSerialClear(object sender, RoutedEventArgs e) => SerialOutput.Clear();

        private void BuildPinPanel()
        {
            PinPanel.Children.Clear();
            _pinRows.Clear();
            var boards = W.Schematic.Parts.Where(p => W.Library.Find(p.PartId)?.Symbol == SymbolKind.Board).ToList();
            if (boards.Count == 0)
            {
                PinPanel.Children.Add(Hint("Devrede Arduino kartı yok."));
                return;
            }

            foreach (var board in boards)
            {
                PinPanel.Children.Add(FirmwareBar(board));
                var cosim = W.Simulation.FirmwareOf(board.RefDes);
                if (!W.Simulation.IsActive)
                {
                    PinPanel.Children.Add(Hint(board.Parameters.ContainsKey("firmware")
                        ? "ATmega328P · gerçek komut seti"
                        : "Firmware yok"));
                    continue;
                }

                var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                var def = W.Library.Get(board.PartId);
                foreach (var pin in def.Pins.Where(p => W.Simulation.BoardPin(board.RefDes, p.Name) != null))
                {
                    wrap.Children.Add(PinCard(board.RefDes, pin.Name, cosim == null));
                }

                PinPanel.Children.Add(wrap);
            }

            UpdatePinPanel();
        }

        private UIElement FirmwareBar(SchematicPart board)
        {
            var bar = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            bool running = W.Simulation.IsActive;
            var load = new Button { Content = "HEX yükle…", IsEnabled = !running, ToolTip = null };
            load.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("Intel HEX (*.hex)|*.hex"), Title = RobotWin.Studio.Shell.Lang.T(board.RefDes + " için firmware seçin") };
                if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
                try
                {
                    RobotTwin.CoreSim.Firmware.IntelHex.Parse(System.IO.File.ReadAllText(dlg.FileName));
                }
                catch (System.IO.InvalidDataException ex)
                {
                    ShowToast("Geçersiz HEX dosyası: " + Lang.Of(ex));
                    return;
                }

                W.BeginChange();
                board.Parameters["firmware"] = dlg.FileName;
                W.CommitChange($"{board.RefDes}: firmware {System.IO.Path.GetFileName(dlg.FileName)}");
                BuildPinPanel();
            };
            var remove = new Button { Content = "Kaldır", Margin = new Thickness(6, 0, 0, 0), IsEnabled = !running && board.Parameters.ContainsKey("firmware") };
            remove.Click += (_, _) =>
            {
                W.BeginChange();
                board.Parameters.Remove("firmware");
                W.CommitChange($"{board.RefDes}: firmware kaldırıldı");
                BuildPinPanel();
            };
            var reset = new Button { Content = "Sıfırla", ToolTip = "Kartı sıfırlar (RESET düğmesi)", Margin = new Thickness(6, 0, 0, 0), IsEnabled = W.Simulation.FirmwareOf(board.RefDes) != null };
            reset.Click += (_, _) => W.Simulation.ResetBoard(board.RefDes);
            buttons.Children.Add(load);
            buttons.Children.Add(remove);
            buttons.Children.Add(reset);
            bar.Children.Add(buttons);

            var title = new StackPanel();
            title.Children.Add(new TextBlock { Text = board.RefDes + " · " + W.Library.Get(board.PartId).Name, Style = (Style)FindResource("Text.Subtitle") });
            string fw = board.Parameters.TryGetValue("firmware", out var f) ? f : string.Empty;
            string name = fw.Length == 0 ? "Firmware yok — pinler elle sürülür" : "Firmware: " + System.IO.Path.GetFileName(fw.Replace("builtin:", string.Empty));
            var cosim = W.Simulation.FirmwareOf(board.RefDes);
            if (cosim != null) name += $"   ·   {cosim.Mcu.Cycles / 1e6:0.0} M döngü";
            title.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 2, 0, 0) });
            if (cosim is { InBrownOut: true })
            {
                // [cip-durumu] a burnt chip stands still too, and so does one whose supply is not wired at all
                bool burnt = W.Simulation.Compiled!.DevicesOf(board.RefDes).Any(d => d is ChipLoad { IsFailed: true });
                double vcc = cosim.Mcu.Vcc;
                title.Children.Add(new TextBlock
                {
                    Text = Shell.Lang.T(burnt ? "Çip yanmış" : "Çip çalışmıyor: beslemesi düşük") + (burnt || !(vcc < RobotTwin.CoreSim.Firmware.FirmwareCoSimulation.BrownOutVoltage) ? string.Empty : " (" + vcc.ToString("0.0", CultureInfo.CurrentCulture) + " V)"),
                    Style = (Style)FindResource("Text.Caption"), Foreground = (Brush)FindResource("B.Danger"), Margin = new Thickness(0, 2, 0, 0)
                });
            }

            bar.Children.Add(title);
            return bar;
        }

        private UIElement PinCard(string board, string pin, bool manual = true)
        {
            var card = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = (Brush)FindResource("B.Border"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 8, 8),
                Width = 228
            };
            var stack = new StackPanel();
            var head = new DockPanel();
            var name = new TextBlock { Text = pin, Foreground = (Brush)FindResource("B.Text"), FontSize = 13 };
            var volts = new TextBlock { Foreground = (Brush)FindResource("B.Text"), FontFamily = (FontFamily)FindResource("F.Mono"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            var level = new TextBlock { Foreground = (Brush)FindResource("B.TextMuted"), FontSize = 12, Margin = new Thickness(8, 1, 0, 0) };
            DockPanel.SetDock(volts, Dock.Right);
            head.Children.Add(volts);
            head.Children.Add(name);
            head.Children.Add(level);
            stack.Children.Add(head);

            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            var buttons = new List<ToggleButton>();
            void ModeButton(string text, Action apply, bool initial)
            {
                var b = new ToggleButton { Content = text, Style = (Style)FindResource("Chip"), Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2), FontSize = 12, IsChecked = initial };
                b.Click += (_, _) =>
                {
                    foreach (var other in buttons) other.IsChecked = ReferenceEquals(other, b);
                    apply();
                };
                buttons.Add(b);
                modes.Children.Add(b);
            }

            var slider = new Slider { Minimum = 0, Maximum = 255, Value = 128, SmallChange = 1, LargeChange = 16, VerticalAlignment = VerticalAlignment.Center };
            var pwmRow = new DockPanel { Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
            var duty = RobotWin.Studio.Theme.SliderInput.Create(slider, "0.#", " %", v => v / 2.55, x => x * 2.55, width: 64);   // [slider-input] the duty typed
            duty.ToolTip = "Görev oranı (%): yazıp Enter";
            DockPanel.SetDock(duty, Dock.Right);
            pwmRow.Children.Add(duty);
            pwmRow.Children.Add(slider);
            ModeButton("IN", () => { pwmRow.Visibility = Visibility.Collapsed; W.Simulation.SetBoardPin(board, pin, PinMode.Input); }, true);
            ModeButton("IN↑", () => { pwmRow.Visibility = Visibility.Collapsed; W.Simulation.SetBoardPin(board, pin, PinMode.InputPullup); }, false);
            ModeButton("LOW", () => { pwmRow.Visibility = Visibility.Collapsed; W.Simulation.SetBoardPin(board, pin, PinMode.OutputLow); }, false);
            ModeButton("HIGH", () => { pwmRow.Visibility = Visibility.Collapsed; W.Simulation.SetBoardPin(board, pin, PinMode.OutputHigh); }, false);
            ModeButton("PWM", () => { pwmRow.Visibility = Visibility.Visible; W.Simulation.SetBoardPwm(board, pin, slider.Value / 255.0); }, false);
            slider.ValueChanged += (_, _) => W.Simulation.SetBoardPwm(board, pin, slider.Value / 255.0);
            if (manual)
            {
                stack.Children.Add(modes);
                stack.Children.Add(pwmRow);
            }
            card.Child = stack;
            _pinRows[board + "." + pin] = (volts, level);
            return card;
        }

        private void UpdatePinPanel()
        {
            if (_pinRows.Count == 0 || !IsVisible) return;
            foreach (var kv in _pinRows)
            {
                int dot = kv.Key.IndexOf('.');
                string board = kv.Key.Substring(0, dot), pin = kv.Key.Substring(dot + 1);
                var dev = W.Simulation.BoardPin(board, pin);
                if (dev == null) continue;
                kv.Value.Volts.Text = SiValue.Shown(dev.Voltage, "V", 3);
                string mode = dev.Mode switch
                {
                    PinMode.OutputHigh => "çıkış ",
                    PinMode.OutputLow => "çıkış ",
                    PinMode.InputPullup => "giriş↑ ",
                    _ => "giriş "
                };
                string level = mode + (dev.DigitalValue ? "HIGH" : "LOW");
                if (dev.PwmActive) level = $"PWM %{dev.PwmDuty * 100:F0}";
                if (dev.IsFailed) level = "HASARLI";
                kv.Value.Level.Text = level + (Math.Abs(dev.Current) > 1e-4 ? "  " + SiValue.Shown(dev.Current, "A", 3) : string.Empty);
            }
        }

        /// <summary>[u18] An explanation put away once read (Shell/Tips.cs).</summary>
        private FrameworkElement Tip(string text) => Shell.Tips.Wrap("schematic", text, Hint(text));

        private TextBlock Hint(string text) => new TextBlock { Text = text, Style = (Style)FindResource("Text.Body"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    }
}
