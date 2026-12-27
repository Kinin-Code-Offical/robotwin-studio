using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using RobotTwin.CoreSim.Firmware.Debug;
using RobotWin.Studio.Firmware;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio
{
    /// <summary>[debug] The debugger at window level: a stop brings the code page forward; the end-to-end check.</summary>
    public partial class MainWindow
    {
        private void SetupDebugger()
        {
            // A board stopped at a breakpoint or after a step: show its code (unless the code page is already in view).
            FirmwareDebugger.Stopped += _ => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_current != "code" && _second != "code") Navigate("code");
            }));
        }

        /// <summary>
        /// --snapshot --fault debug-e2e-circuit: the same in the circuit simulation (Devre). The Blink example's code is
        /// built and loaded, a breakpoint goes on "digitalWrite(13, LOW);": the circuit stops with the program a second in
        /// (after delay(1000)), and goes round once more in two seconds.
        /// </summary>
        internal async void RunCircuitDebugCheck(string logPath)
        {
            var log = new StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            async Task<DebugProgram?> WaitStop(double seconds)
            {
                var start = DateTime.UtcNow;
                while ((DateTime.UtcNow - start).TotalSeconds < seconds)
                {
                    if (FirmwareDebugger.Halted is { } h) return h;
                    await Task.Delay(100);
                }

                return null;
            }

            try
            {
                var example = Examples.ExampleProjects.All.First(x => x.Id == "arduino-blink");
                W.Load(example.Build(), null);
                const string key = "p:U1";
                Navigate("code");
                Check(_code.ShowBoard(key), "Kod sayfası Blink'in Uno'sunu (U1) açtı");
                var lines = _code.EditorText.Replace("\r", string.Empty).Split('\n');
                int lowLine = Array.FindIndex(lines, l => l.Contains("digitalWrite(13, LOW);", StringComparison.Ordinal)) + 1;
                Check(lowLine > 0, $"satır bulundu: digitalWrite(13, LOW) → {lowLine}");
                FirmwareDebugger.Toggle(key, FirmwareDebugger.MainFile, lowLine);

                bool uploaded = false;
                void OnUp(Pages.CodeTarget t) => uploaded |= t.Key == key;
                _code.Uploaded += OnUp;
                _code.Upload();
                var t0 = DateTime.UtcNow;
                while (!uploaded && (DateTime.UtcNow - t0).TotalSeconds < 90) await Task.Delay(100);
                _code.Uploaded -= OnUp;
                Check(uploaded, "kod derlendi, karta yüklendi, devre çalışıyor");
                Check(FirmwareDebugger.ProgramFor(key)?.Info != null, "yazılımın satır bilgisi var");

                var p = await WaitStop(15);
                Check(p != null, "Uno devrede kesme noktasında durdu");
                if (p != null)
                {
                    Check(p.Owner is SimulationSession, "duran oturum devre simülasyonu");
                    Check(p.Debugger.Place is { } pl && pl.Line == lowLine, $"durduğu yer: {p.Debugger.Place}");
                    Check(W.Simulation.State == SimState.Paused, "devre simülasyonu da duraklatıldı");
                    double dt = Math.Abs(p.Time() - p.Cosim.ProgramTime);
                    Check(dt < 1e-9, $"tek saat: devre t = {p.Time():F9} s, program t = {p.Cosim.ProgramTime:F9} s");
                    Check(p.Time() > 0.99 && p.Time() < 1.05, $"ilk durak delay(1000)'den sonra: t = {p.Time():F4} s");
                    double first = p.Time();
                    FirmwareDebugger.Continue(p);
                    var q = await WaitStop(15);
                    Check(q != null && q.Debugger.Place is { } ql && ql.Line == lowLine, "Devam: bir tur sonra yine durdu");
                    double period = (q?.Time() ?? first) - first;
                    Check(Math.Abs(period - 2.0) < 0.01, $"bir tur {period:F4} s (iki delay(1000))");
                }
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }

        /// <summary>
        /// [d8-7] --snapshot --fault debug-e2e-fast: an ESP32 in the fast mode (the dimmer example, its sketch built for this
        /// computer): a breakpoint on loop()'s delay line stops the circuit at the sketch's instant; a step goes to the next
        /// line; continue stops there again one pass later.
        /// </summary>
        internal async void RunFastDebugCheck(string logPath)
        {
            var log = new StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            async Task<DebugProgram?> WaitStop(double seconds)
            {
                var start = DateTime.UtcNow;
                while ((DateTime.UtcNow - start).TotalSeconds < seconds)
                {
                    if (FirmwareDebugger.Halted is { } h) return h;
                    await Task.Delay(100);
                }

                return null;
            }

            try
            {
                var example = Examples.ExampleProjects.All.First(x => x.Id == "esp32-dimmer");
                W.Load(example.Build(), null);
                const string key = "p:U1";
                Navigate("code");
                Check(_code.ShowBoard(key), "Kod sayfası ESP32'yi (U1) açtı");
                var lines = _code.EditorText.Replace("\r", string.Empty).Split('\n');
                int loop = Array.FindIndex(lines, l => l.StartsWith("void loop", StringComparison.Ordinal));
                int delayLine = Array.FindIndex(lines, Math.Max(0, loop), l => l.TrimStart().StartsWith("delay(", StringComparison.Ordinal)) + 1;
                Check(loop >= 0 && delayLine > 0, $"loop() içinde delay satırı: {delayLine}");
                FirmwareDebugger.Toggle(key, FirmwareDebugger.MainFile, delayLine);

                bool uploaded = false;
                void OnUp(Pages.CodeTarget t) => uploaded |= t.Key == key;
                _code.Uploaded += OnUp;
                _code.Upload();
                var t0 = DateTime.UtcNow;
                while (!uploaded && (DateTime.UtcNow - t0).TotalSeconds < 240) await Task.Delay(100);
                _code.Uploaded -= OnUp;
                Check(uploaded, "çizim derlendi, karta yüklendi, devre çalışıyor");
                var running = FirmwareDebugger.ProgramFor(key);
                Check(running is { IsAvr: false, Fast: not null }, "hızlı modda çalışan çizim hata ayıklayıcıda");

                var p = await WaitStop(30);
                Check(p != null, "ESP32 kesme noktasında durdu");
                if (p != null)
                {
                    Check(p.Place is { } pl && pl.Line == delayLine, $"durduğu yer: {p.Place?.File}:{p.Place?.Line}");
                    Check(W.Simulation.State == SimState.Paused, "devre simülasyonu da duraklatıldı");
                    double dt = Math.Abs(p.Time() - p.Fast!.BreakTime);
                    Check(dt < 1e-9, $"tek saat: devre t = {p.Time():F9} s, çizim t = {p.Fast.BreakTime:F9} s");
                    double first = p.Time();

                    Check(FirmwareDebugger.Step(p, DebugStepKind.Over), "Adım");
                    var s = await WaitStop(15);
                    Check(s != null && s.StoppedByStep && s.Place is { } sl && sl.Line != delayLine, $"adımdan sonra: {s?.Place?.File}:{s?.Place?.Line}");

                    if (s != null) FirmwareDebugger.Continue(s);
                    var q = await WaitStop(15);
                    Check(q != null && q.Place is { } ql && ql.Line == delayLine && !q.StoppedByStep, "Devam: bir tur sonra yine durdu (kesme noktası)");
                    double period = (q?.Time() ?? first) - first;
                    Check(period > 0, $"bir tur {period:F4} s");
                }
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }

        /// <summary>
        /// [d8-9] --snapshot --fault debug-chip: the dimmer example's ESP32 runs the real-chip program RW_CHIP_ELF names (an
        /// ESP-IDF build: the board in the hardware-compatible mode, on the Xtensa emulator); the Code page's Yazmaçlar tab shows
        /// both cores and the Bellek tab the data RAM, both read while the chip runs. Leaves the Yazmaçlar tab in front.
        /// </summary>
        internal async void RunChipPanelCheck(string logPath)
        {
            var log = new StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            try
            {
                string? elf = Environment.GetEnvironmentVariable("RW_CHIP_ELF");
                Check(elf != null && File.Exists(elf), "RW_CHIP_ELF: " + elf);
                var schematic = Examples.ExampleProjects.All.First(x => x.Id == "esp32-dimmer").Build();
                schematic.Parts.First(x => x.RefDes == "U1").Parameters["firmware"] = elf ?? string.Empty;
                W.Load(schematic, null);
                Check(W.Simulation.Start(), "devre simülasyonu başladı");
                await Task.Delay(3000);
                const string key = "p:U1";
                var p = FirmwareDebugger.ProgramFor(key);
                Check(p?.Chip?.Chip != null, "U1 donanım uyumlu modda, emülatörde çalışıyor");
                Navigate("code");
                Check(_code.ShowBoard(key), "Kod sayfası U1'i açtı");
                var first = _code.RegistersShown();
                log.AppendLine("     " + first.Core.Replace("\n", "\n     "));
                Check(first.Core.StartsWith("PRO  PC 0x4", StringComparison.Ordinal) && first.Core.Contains("APP  PC 0x"), "iki çekirdeğin PC'si");
                ulong c0 = p!.Chip!.Chip!.Pro.Cycles;
                await Task.Delay(500);
                _code.RegistersShown();
                ulong c1 = p.Chip.Chip!.Pro.Cycles;
                Check(c1 > c0, $"çekirdek çalışıyor: {c0:N0} → {c1:N0} çevrim");
                var mem = _code.MemoryShown();
                log.AppendLine("     " + mem.Summary);
                Check(mem.Lines == 128 && mem.Summary.StartsWith("0x3FFAE000", StringComparison.Ordinal), $"Bellek: {mem.Lines} satır, veri RAM'inden");
                _code.ShowRegistersTab();
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }

        /// <summary>
        /// --snapshot --fault debug-e2e: the servo arm's code is built and loaded through the real app, a breakpoint goes on
        /// "angle += step;", the world runs until the Uno reaches it, then a step and a continue. Checks that the world stopped
        /// at the program's instant, the line, the variables, the step's line and the next stop's values; leaves it stopped.
        /// The Yazmaçlar and Zaman çizelgesi tabs are checked at the stops too; --fault debug-registers / debug-timeline
        /// leaves that tab in front.
        /// </summary>
        internal async Task RunDebugCheck(string logPath, string front = "e2e")
        {
            var log = new StringBuilder();
            int failures = 0;

            void Check(bool ok, string what)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what);
            }

            async Task<DebugProgram?> WaitStop(double seconds)
            {
                var start = DateTime.UtcNow;
                while ((DateTime.UtcNow - start).TotalSeconds < seconds)
                {
                    if (FirmwareDebugger.Halted is { } p) return p;
                    await Task.Delay(100);
                }

                return null;
            }

            try
            {
                var template = Examples.WorldTemplates.Find("servo-arm") ?? throw new InvalidOperationException("servo-arm şablonu yok");
                var world = template.Build();
                NewWorld(world);
                var uno = world.Objects.First(o => o.PartId == "arduino-uno");
                string key = "w:" + uno.Id;
                Navigate("code");
                Check(_code.ShowBoard(key), "Kod sayfası servo kolun Uno'sunu açtı");

                // The breakpoint goes on before the upload, so the first pass through loop() already stops.
                var lines = _code.EditorText.Replace("\r", string.Empty).Split('\n');
                int addLine = Array.FindIndex(lines, l => l.Contains("angle += step;", StringComparison.Ordinal)) + 1;
                int testLine = Array.FindIndex(lines, l => l.Contains("if (angle >= 180", StringComparison.Ordinal)) + 1;
                Check(addLine > 0 && testLine > addLine, $"satırlar bulundu: angle += step → {addLine}, if → {testLine}");
                FirmwareDebugger.Toggle(key, FirmwareDebugger.MainFile, addLine);

                bool uploaded = false;
                void OnUp(Pages.CodeTarget t) => uploaded |= t.Key == key;
                _code.Uploaded += OnUp;
                _code.Upload();
                var t0 = DateTime.UtcNow;
                while (!uploaded && (DateTime.UtcNow - t0).TotalSeconds < 300) await Task.Delay(100);
                _code.Uploaded -= OnUp;
                Check(uploaded, "kod derlendi ve karta yüklendi (dünya çalışıyor)");
                bool hasInfo = FirmwareDebugger.ProgramFor(key)?.Info != null;
                Check(hasInfo, "çalışan yazılımın satır ve değişken bilgisi var (ELF)");
                if (!hasInfo)
                {
                    // What ran instead: the status line, the programs the debugger knows and the world's first log lines.
                    log.AppendLine("     durum: " + W.Status + " · etkin sekme: " + W.ActiveDocument.Kind + " " + W.ActiveDocument.Title + " · dünya " + _world.SimulationState.State + " · aranan " + key + " · çalışanlar: "
                        + string.Join(", ", FirmwareDebugger.Running.Select(r => r.Key + (r.Info != null ? " (ELF)" : " (ELF yok)"))));
                    foreach (var e in _world.SessionLog.Take(8)) log.AppendLine("     günlük: " + e.Device + ": " + e.Message);
                }
                Check(FirmwareDebugger.Resolve(key, FirmwareDebugger.MainFile, addLine) == addLine, "kesme noktası satırın kendi kodunda");

                var p = await WaitStop(10);
                Check(p != null, "Uno kesme noktasında durdu");
                if (p != null)
                {
                    Check(p.Debugger.Place is { InSketch: true } pl && pl.Line == addLine, $"durduğu yer: {p.Debugger.Place}");
                    Check(_world.SimulationState.State == SimState.Paused, "dünya da duraklatıldı");
                    double dt = Math.Abs(p.Time() - p.Cosim.ProgramTime);
                    Check(dt < 1e-9, $"tek saat: dünya t = {p.Time():F9} s, program t = {p.Cosim.ProgramTime:F9} s (fark {dt * 1e9:F3} ns)");
                    var angle = p.Info!.Variables.First(v => v.Name == "angle");
                    var step = p.Info.Variables.First(v => v.Name == "step");
                    string a1 = FirmwareDebugInfo.Format(angle, p.Cosim.Mcu.ReadData), s1 = FirmwareDebugInfo.Format(step, p.Cosim.Mcu.ReadData);
                    Check(a1 == "0" && s1 == "2", $"değişkenler ilk durakta: angle = {a1}, step = {s1}");
                    Check(_current == "code" || _second == "code", "Kod sayfası önde");
                    Check(_code.ExecutionLineShown == addLine, "düzenleyici durduğu satırı gösteriyor");
                    var (core, regs, _) = _code.RegistersShown();
                    Check(core.StartsWith("PC 0x", StringComparison.Ordinal) && core.Contains("SREG 0x", StringComparison.Ordinal) && regs > 60, $"Yazmaçlar: {core} · {regs} G/Ç yazmacı");
                    Check(p.Cosim.Mcu.Peek(0x5F) == p.Cosim.Mcu.StatusRegister && (p.Cosim.Mcu.StatusRegister & 0x80) != 0, "SREG'in I bayrağı açık (Arduino çekirdeği kesmeleri açtı)");
                    if (p.Cosim.Mcu.Trace is { } trace)
                    {
                        var d9 = trace.Edges(9, 0, p.Cosim.Mcu.Cycles);
                        var ovf = trace.Interrupts(0, p.Cosim.Mcu.Cycles).Count(i => i.Vector == 16);
                        double width = d9.Count >= 2 ? (d9[1].Cycle - d9[0].Cycle) / p.Cosim.Mcu.ClockHz * 1e6 : 0;
                        Check(d9.Count >= 2 && width > 540 && width < 560 && ovf > 10, $"Zaman çizelgesi: D9'da {d9.Count} kenar, ilk darbe {width:F1} µs (0° = 544 µs), {ovf} TIMER0_OVF");
                    }
                    else Check(false, "Zaman çizelgesi: yonganın kaydı yok");

                    double before = p.Time();
                    Check(FirmwareDebugger.Step(p, DebugStepKind.Over), "Adım (F10)");
                    var q = await WaitStop(5);
                    Check(q != null && q.Debugger.Place is { } ql && ql.Line == testLine, $"adım bir sonraki satırda durdu: {q?.Debugger.Place}");
                    Check(q != null && FirmwareDebugInfo.Format(angle, q.Cosim.Mcu.ReadData) == "2", "angle += step çalıştı: angle = 2");
                    Check(q != null && q.Time() > before && q.Time() - before < 1e-3, $"adım {((q?.Time() ?? before) - before) * 1e6:F1} µs sürdü");
                    var (_, _, changed) = _code.RegistersShown();
                    var (_, _, again) = _code.RegistersShown();
                    Check(changed > 0 && again == changed, $"adımın değiştirdiği yazmaçlar renkli: {changed} (ikinci bakışta da {again})");

                    if (q != null)
                    {
                        double at = q.Time();
                        FirmwareDebugger.Continue(q);
                        var r = await WaitStop(5);
                        Check(r != null && r.Debugger.Place is { } rl && rl.Line == addLine, "Devam: döngüyü dolaşıp kesme noktasında yine durdu");
                        Check(r != null && FirmwareDebugInfo.Format(angle, r.Cosim.Mcu.ReadData) == "2", "ikinci durakta angle = 2 (henüz eklenmedi)");
                        Check(r != null && r.Time() - at > 0.015 && r.Time() - at < 0.03, $"bir döngü {((r?.Time() ?? at) - at) * 1000:F2} ms (delay(16) + iki darbe)");
                    }
                }
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("FAIL beklenmeyen hata: " + ex);
            }

            if (front == "registers") _code.ShowRegistersTab();
            if (front == "memory") _code.ShowMemoryTab();   // [d8-9]
            if (front == "unified") _code.ShowUnifiedDebug(true);   // [debug] code, variables, registers, timeline and serial at once
            if (front == "timeline") _code.ShowTimelineTab();
            if (front == "timeline-scope")   // [timebase] the scope's window taken over, its pointer marked
            {
                _code.ShowTimelineTab();
                _code.LinkTimelineForSnapshot();
            }
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
        }
    }
}
