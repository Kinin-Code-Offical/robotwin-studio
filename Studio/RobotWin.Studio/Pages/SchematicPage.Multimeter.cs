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
        // ================================================================ multimeter panel

        private readonly List<Action> _meterRefresh = new List<Action>();

        private void BuildMeterPanel()
        {
            MeterPanel.Children.Clear();
            _meterRefresh.Clear();
            var sim = W.Simulation;
            var meters = W.Schematic.Parts.Where(p => W.Library.Find(p.PartId)?.Symbol == SymbolKind.Multimeter).ToList();

            MeterPanel.Children.Add(new TextBlock { Text = "Ölçü aleti", Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, 0, 0, 6) });
            var choose = new ComboBox { Margin = new Thickness(0, 0, 0, 10), MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 240 };
            choose.Items.Add("Prob multimetre (kırmızı / siyah uçlar)");
            foreach (var m in meters) choose.Items.Add($"{m.RefDes} · devredeki multimetre");
            choose.SelectedIndex = sim.MeterPart == null ? 0 : Math.Max(0, meters.FindIndex(m => m.RefDes == sim.MeterPart) + 1);
            choose.SelectionChanged += (_, _) =>
            {
                sim.MeterPart = choose.SelectedIndex <= 0 ? null : meters[choose.SelectedIndex - 1].RefDes;
                Meter.InvalidateVisual();
                BuildMeterPanel();
            };
            MeterPanel.Children.Add(choose);

            if (sim.MeterPart == null)
            {
                foreach (bool red in new[] { true, false })
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                    row.Children.Add(new System.Windows.Shapes.Ellipse
                    {
                        Width = 9,
                        Height = 9,
                        Fill = (Brush)FindResource(red ? "B.Danger" : "B.TextMuted"),
                        Margin = new Thickness(0, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    var text = new TextBlock { Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Width = 190 };
                    row.Children.Add(text);
                    var place = new Button { Content = "Tak", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
                    var remove = new Button { Content = "Çıkar", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 0, 0, 0) };
                    bool isRed = red;
                    place.Click += (_, _) => Canvas.BeginLeadPlacement(isRed);
                    remove.Click += (_, _) =>
                    {
                        sim.SetMeterLead(isRed, null, null);
                        BuildMeterPanel();
                    };
                    row.Children.Add(place);
                    row.Children.Add(remove);
                    _meterRefresh.Add(() =>
                    {
                        string? net = isRed ? sim.MeterRedNet : sim.MeterBlackNet;
                        text.Text = (isRed ? "Kırmızı uç: " : "Siyah uç (COM): ") + (net ?? "takılı değil");
                    });
                    MeterPanel.Children.Add(row);
                }

                MeterPanel.Children.Add(Tip("Uçları şemada bir kabloya veya pine takın: 'Tak'a basıp noktaya tıklayın (ya da kabloya sağ tıklayın). Kırmızı ucun takılı olduğu giriş (VΩ / mA / 10A) multimetrenin altındaki soketlerden seçilir."));
            }
            else
            {
            }

            var spec = new ContentControl { Margin = new Thickness(0, 10, 0, 0), MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Focusable = false };
            string specKey = string.Empty;
            var warning = new TextBlock { Foreground = (Brush)FindResource("B.Warning"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, FontSize = Shell.TypeScale.Body };
            _meterRefresh.Add(() =>
            {
                var meter = sim.ActiveMeter;
                var mode = meter?.Mode ?? sim.MeterMode;
                var (pct, digits) = MultimeterSpec.Accuracy(mode);
                string range = meter != null ? meter.Range.Label : MultimeterSpec.Ranges(mode)[0].Label;
                // its specification: values only (the meaning of each is in the guide)
                var extra = mode switch
                {
                    MultimeterMode.DcVoltage or MultimeterMode.AcVoltage => new (string, string?)[] { ("Giriş empedansı", "10 MΩ") },
                    MultimeterMode.DcCurrent or MultimeterMode.AcCurrent => new (string, string?)[] { ("Şönt", "mA 1,8 Ω · 10 A 0,03 Ω"), ("Yük gerilimi", meter != null ? SiValue.Format(meter.BurdenVoltage, "V") : null), ("Sigortalar", "F 440 mA · F 11 A") },
                    MultimeterMode.Resistance => new (string, string?)[] { ("Test gerilimi", "≤ 1 V") },
                    MultimeterMode.Continuity => new (string, string?)[] { ("Bip eşiği", "30 Ω") },
                    MultimeterMode.Diode => new (string, string?)[] { ("Test akımı", "≈ 1 mA"), ("Açık devre", "3,3 V") },
                    MultimeterMode.Capacitance => new (string, string?)[] { ("Yöntem", "şarj süresi") },
                    _ => new (string, string?)[] { ("Yöntem", "karşılıklı sayım") }
                };
                var rows = new System.Collections.Generic.List<(string, string?)>
                {
                    ("İşlev", MultimeterSpec.ModeName(mode)), ("Aralık", range),
                    ("Doğruluk", $"±({pct.ToString("0.##", CultureInfo.InvariantCulture)} % + {digits} sayım)"), ("Çözünürlük", "6000 sayım"), ("Okuma hızı", "3 /s")
                };
                rows.AddRange(extra);
                string key = string.Join("|", rows);
                if (key != specKey)
                {
                    specKey = key;
                    spec.Content = RobotWin.Studio.Theme.InfoTable.Build(rows.ToArray());
                }
                string? warn = meter?.Reading.Warning;
                if (meter != null && (meter.MilliAmpFuseBlown || meter.AmpFuseBlown)) warn = "Sigorta atık! Kırmızı uç akım girişindeyken iki noktaya paralel bağlandı (kısa devre). Sağ tık → 'Hasarlı parçaları onar' ile sigortayı değiştirin.";
                if (meter != null && sim.Compiled != null && (mode is MultimeterMode.Resistance or MultimeterMode.Continuity or MultimeterMode.Diode or MultimeterMode.Capacitance) &&
                    meter.IsConnected && Multimeter.CircuitIsEnergized(sim.Compiled.Circuit))
                {
                    warn ??= "Devre enerjili: Ω / diyot / kapasite ölçümü yalnızca enerjisiz devrede doğrudur.";
                }

                if (sim.MeterPart == null && sim.MeterJack != MultimeterJack.VoltOhm && !MultimeterSpec.IsCurrent(mode))
                {
                    warn ??= "Kırmızı uç akım girişinde ama fonksiyon akım değil.";
                }

                warning.Text = warn ?? string.Empty;
                warning.Visibility = warn == null ? Visibility.Collapsed : Visibility.Visible;
            });
            MeterPanel.Children.Add(spec);
            MeterPanel.Children.Add(warning);
            UpdateMeterPanel();
        }

        private void UpdateMeterPanel()
        {
            foreach (var r in _meterRefresh) r();
            Meter.InvalidateVisual();
        }
    }
}
