using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Firmware;
using RobotWin.Studio.Firmware;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d8-9] The Bellek tab: an ATmega328P's data space (registers, I/O, SRAM with the stack marked), its flash and its
    /// EEPROM as hex and text, sixteen bytes a line, what changed since the last look in colour, read without touching the
    /// hardware (Firmware/AvrMemory, the same as the API's firmware.memory).
    /// </summary>
    public partial class CodePage
    {
        private const int MemoryRows = 128;   // 2 KB a page: the whole SRAM, a flash page

        private readonly DockPanel _memPane = new DockPanel { Margin = new Thickness(10, 6, 10, 6), Visibility = Visibility.Collapsed };
        private readonly ComboBox _memSpace = new ComboBox { Width = 120, ItemsSource = new[] { "SRAM", "Flash", "EEPROM" }, SelectedIndex = 0 };
        private readonly TextBox _memAddress = new TextBox { Width = 80, Text = "0100", Margin = new Thickness(8, 0, 0, 0) };
        private readonly TextBlock _memSummary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly StackPanel _memLines = new StackPanel();
        private readonly LookBack<byte> _memorySeen = new LookBack<byte>();
        private static readonly string[] MemorySpaces = { "data", "flash", "eeprom" };

        private string MemorySpace => MemorySpaces[Math.Max(0, _memSpace.SelectedIndex)];

        private FrameworkElement BuildMemoryPane()
        {
            _memSummary.SetResourceReference(StyleProperty, "Text.Caption");
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(_memSpace);
            _memAddress.FontFamily = (FontFamily)FindResource("F.Mono");
            left.Children.Add(_memAddress);
            Button Page(string glyph, int sign, string tip)
            {
                var b = new Button { Content = glyph, ToolTip = Shell.Lang.T(tip), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 0, 0, 0) };
                b.SetResourceReference(StyleProperty, "Btn.Ghost");
                b.Click += (_, _) =>
                {
                    if (_memChip)
                    {
                        long next = (long)ChipStart() + sign * MemoryRows * 16;
                        _memAddress.Text = Math.Max(0, Math.Min(uint.MaxValue - 0xFFF, next)).ToString("X8", CultureInfo.InvariantCulture);
                        ShowMemory();
                        return;
                    }

                    int size = AvrMemory.Size(MemorySpace);
                    _memAddress.Text = Math.Max(0, Math.Min(size - 16, MemoryStart() + sign * MemoryRows * 16)).ToString("X4", CultureInfo.InvariantCulture);
                    ShowMemory();
                };
                return b;
            }

            left.Children.Add(Page("▲", -1, "Önceki sayfa"));
            left.Children.Add(Page("▼", 1, "Sonraki sayfa"));
            DockPanel.SetDock(left, Dock.Left);
            bar.Children.Add(left);
            bar.Children.Add(_memSummary);
            DockPanel.SetDock(bar, Dock.Top);
            _memPane.Children.Add(bar);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _memLines };
            _memPane.Children.Add(scroll);

            _memSpace.SelectionChanged += (_, _) =>
            {
                _memAddress.Text = MemorySpace == "data" ? "0100" : "0000";
                ShowMemory();
            };
            _memAddress.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                ShowMemory();
                e.Handled = true;
            };
            return _memPane;
        }

        /// <summary>[d8-9] For checks: the Bellek tab's summary and how many lines it shows.</summary>
        internal (string Summary, int Lines) MemoryShown()
        {
            ShowMemory();
            return (_memSummary.Text, _memLines.Children.Count);
        }

        /// <summary>[d8-9] Brings the Bellek tab to the front.</summary>
        internal void ShowMemoryTab() => _dock?.Reveal("mem");

        /// <summary>[d8-9] The page shows an emulated ESP32's address space (not an ATmega328P's).</summary>
        private bool _memChip;

        private uint ChipStart()
        {
            if (!uint.TryParse(_memAddress.Text.Trim().Replace("0x", "").Replace("0X", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint at))
                at = RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.DramBase;
            return at & ~0xFu;
        }

        /// <summary>
        /// [d8-9] An ESP32 in the hardware-compatible mode: its address space from the typed address (its data RAM at first),
        /// "--" where a look would touch the hardware (the peripherals, the flash through the cache) or nothing is mapped.
        /// </summary>
        private void ShowChipMemory(DebugProgram p, RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc soc)
        {
            if (!_memChip) _memAddress.Text = RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.DramBase.ToString("X8", CultureInfo.InvariantCulture);
            _memChip = true;
            _memSpace.Visibility = Visibility.Collapsed;
            _memLines.Children.Clear();
            uint from = ChipStart();
            _memorySeen.At(p.Key, soc.Pro.Cycles);
            var normal = (Brush)FindResource("B.Text");
            var changed = (Brush)FindResource("B.Warning");
            var quiet = (Brush)FindResource("B.TextSecondary");
            var mono = (FontFamily)FindResource("F.Mono");
            int read = 0;
            for (int row = 0; row < MemoryRows; row++)
            {
                uint at = from + (uint)(row * 16);
                if (at < from) break;   // the end of the address space
                var line = new TextBlock { FontFamily = mono, FontSize = 12 };
                line.Inlines.Add(new Run(at.ToString("X8", CultureInfo.InvariantCulture) + "  ") { Foreground = quiet });
                var text = new char[16];
                for (int i = 0; i < 16; i++)
                {
                    uint a = at + (uint)i;
                    if (soc.Peek(a) is byte v)
                    {
                        read++;
                        Brush brush = _memorySeen.Changed("x" + a.ToString(CultureInfo.InvariantCulture), v) ? changed : normal;
                        line.Inlines.Add(new Run(v.ToString("X2", CultureInfo.InvariantCulture) + (i == 7 ? "  " : " ")) { Foreground = brush });
                        text[i] = v >= 0x20 && v < 0x7F ? (char)v : '·';
                    }
                    else
                    {
                        line.Inlines.Add(new Run("--" + (i == 7 ? "  " : " ")) { Foreground = quiet });
                        text[i] = ' ';
                    }
                }

                line.Inlines.Add(new Run(" " + new string(text)) { Foreground = quiet });
                _memLines.Children.Add(line);
            }

            _memSummary.Text = $"0x{from:X8} – 0x{from + MemoryRows * 16 - 1:X8} · {read.ToString(CultureInfo.CurrentCulture)} B";
        }

        private int MemoryStart()
        {
            int size = AvrMemory.Size(MemorySpace);
            if (!int.TryParse(_memAddress.Text.Trim().Replace("0x", "").Replace("0X", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int at)) at = 0;
            return Math.Max(0, Math.Min(size - 1, at)) & ~0xF;
        }

        private void ShowMemory()
        {
            if (DebugKey is { } chipKey && FirmwareDebugger.ProgramFor(chipKey) is { Chip.Chip: { } soc } chipProgram)
            {
                ShowChipMemory(chipProgram, soc);
                return;
            }

            _memSpace.Visibility = Visibility.Visible;
            var p = DebugKey is { } key && FirmwareDebugger.ProgramFor(key) is { IsAvr: true } avr ? avr : null;   // [d8-7] an emulated MCU's
            _memLines.Children.Clear();
            if (_memChip)
            {
                _memChip = false;   // back to an ATmega328P's spaces
                _memAddress.Text = MemorySpace == "data" ? "0100" : "0000";
            }

            if (p == null)
            {
                _memSummary.Text = string.Empty;
                return;
            }

            var mcu = p.Cosim.Mcu;
            string space = MemorySpace;
            int size = AvrMemory.Size(space), from = MemoryStart(), to = Math.Min(size, from + MemoryRows * 16);
            _memorySeen.At(p.Key, mcu.Cycles);
            var normal = (Brush)FindResource("B.Text");
            var changed = (Brush)FindResource("B.Warning");
            var quiet = (Brush)FindResource("B.TextSecondary");
            var stack = (Brush)FindResource("B.Accent");
            var mono = (FontFamily)FindResource("F.Mono");
            int sp = mcu.StackPointer;
            for (int row = from; row < to; row += 16)
            {
                var line = new TextBlock { FontFamily = mono, FontSize = 12 };
                line.Inlines.Add(new Run(row.ToString("X4", CultureInfo.InvariantCulture) + "  ") { Foreground = quiet });
                var text = new char[16];
                for (int i = 0; i < 16; i++)
                {
                    int a = row + i;
                    if (a >= size)
                    {
                        line.Inlines.Add(new Run("   "));
                        text[i] = ' ';
                        continue;
                    }

                    byte v = AvrMemory.Read(mcu, space, a);
                    Brush brush = _memorySeen.Changed(space + a, v) ? changed
                        : space == "data" && a > sp && a <= AvrMemory.RamEnd ? stack
                        : space == "data" && a < AvrMemory.RamStart ? quiet : normal;
                    line.Inlines.Add(new Run(v.ToString("X2", CultureInfo.InvariantCulture) + (i == 7 ? "  " : " ")) { Foreground = brush });
                    text[i] = v >= 0x20 && v < 0x7F ? (char)v : '·';
                }

                line.Inlines.Add(new Run(" " + new string(text)) { Foreground = quiet });
                _memLines.Children.Add(line);
            }

            var inv = CultureInfo.CurrentCulture;
            _memSummary.Text = space switch
            {
                "data" => Shell.Lang.T($"Yığın {AvrMemory.StackBytes(mcu).ToString(inv)} B (SP 0x{sp:X4}) · SRAM 0x0100–0x08FF"),
                "flash" => Shell.Lang.T($"Program {AvrMemory.ProgramBytes(mcu).ToString("N0", inv)} / {AvrMemory.Size("flash").ToString("N0", inv)} B"),
                _ => Shell.Lang.T($"Yazılmış {AvrMemory.EepromUsed(mcu).ToString(inv)} / {Atmega328P.EepromSize.ToString(inv)} B"),
            };
        }
    }
}
