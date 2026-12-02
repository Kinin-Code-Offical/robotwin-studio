using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [plc] The PLC's panel: its Structured Text program (checked as it is written), download into a running PLC,
    /// restart after a fault, and the live state: RUN/STOP, scans, the I/O bits and the program's variables.
    /// </summary>
    public partial class WorldPage
    {
        private void PlcPanel(WorldObject o)
        {
            if (o.Parameters.TryGetValue("language", out var language) && language.Trim() == CellParts.PlcLadder)
            {
                LadderPanel(o);
                return;
            }

            if (language?.Trim() == CellParts.PlcFbd)
            {
                FbdPanel(o);   // [plc-fbd]
                return;
            }

            Inspector.Children.Add(Caption("PLC programı (Yapısal Metin)"));
            o.Parameters.TryGetValue("program", out var text);
            var editor = Editor(string.IsNullOrWhiteSpace(text) ? CellParts.PlcExample : text!, 260);
            Inspector.Children.Add(editor);
            var check = Note(string.Empty);
            void Validate()
            {
                var program = StProgram.Compile(editor.Text.Replace("\r", string.Empty), out var errors);
                check.Text = program != null
                    ? $"Program geçerli: {program.Watch.Count()} değişken."
                    : string.Join("\n", errors.Take(4).Select(e => e.ToString()));
                check.Foreground = (Brush)FindResource(program != null ? "B.Success" : "B.Danger");
            }

            Validate();
            editor.TextChanged += (_, _) => Validate();
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(Small("Kaydet ve PLC'ye yükle", () =>
            {
                string source = editor.Text.Replace("\r", string.Empty);
                // [k31] a program that does not build is saved only when asked, and never loaded into the running PLC
                if (StProgram.Compile(source, out var built) == null && !ConfirmUnbuilt(o.Name, built)) return;
                Edit("PLC programı kaydedildi", () => o.Parameters["program"] = source);
                if (_session.State != SimState.Stopped && _session.Physics is { } ph)
                {
                    var errors = ph.LoadPlcProgram(o.Id, source);
                    W.Status = errors.Count == 0 ? "PLC programı yüklendi: RUN" : "PLC programı derlenmedi: yüklenmedi, PLC eski programıyla çalışıyor: " + errors[0];
                }
            }, "Dünya çalışıyorsa program PLC'ye de yüklenir ve soğuk başlar", true));
            row.Children.Add(Small("Yeniden başlat", () => _session.Physics?.RestartPlc(o.Id), "Hatadan sonra PLC'yi STOP'tan RUN'a alır (değişkenler baştan)"));
            row.Children.Add(Small("Çalışma alanı…", () => OpenPlcWorkspace(o), "Program, değişken tablosu, blok kütüphanesi, canlı izleme grafiği ve derleme konsolu tek pencerede"));
            Inspector.Children.Add(row);
            Inspector.Children.Add(check);
            Inspector.Children.Add(Caption("Durum"));
            StatusBlock();
            Inspector.Children.Add(Note("G/Ç: I0–I7 → %IX0.0–%IX0.7, Q0–Q7 ← %QX0.0–%QX0.7, %MW0–%MW255 bellek sözcükleri. Türler BOOL, INT, DINT, UINT, WORD, REAL, TIME; bloklar TON, TOF, TP, R_TRIG, F_TRIG, CTU, CTD, CTUD, SR, RS; Modbus istemcisi MB_READ, MB_WRITE."));
        }

        private World.PlcWorkspace? _plcWorkspace;

        /// <summary>[plc-workspace] The PLC's workspace (World/PlcWorkspace.cs): one at a time, brought forward when open.</summary>
        internal World.PlcWorkspace? OpenPlcWorkspace(WorldObject o)
        {
            if (_plcWorkspace is { IsLoaded: true })
            {
                _plcWorkspace.Activate();
                return _plcWorkspace;
            }

            double Read(string name) => _session.State == SimState.Stopped ? double.NaN : _session.Physics?.PlcOf(o.Id)?.Program?.Read(name) ?? double.NaN;
            string State()
            {
                var sb = new StringBuilder();
                PlcStatus(o, _session.State == SimState.Stopped ? null : _session.Physics, sb);
                return sb.ToString().Split('\n')[0].Trim();
            }

            void Report(System.Collections.Generic.List<StError> errors) =>
                W.Status = errors.Count == 0 ? "PLC programı yüklendi: RUN" : "PLC programı derlenmedi: yüklenmedi, PLC eski programıyla çalışıyor: " + errors[0];

            if (o.Parameters.TryGetValue("language", out var language) && language.Trim() == CellParts.PlcLadder)
            {
                // [plc-workspace] a ladder PLC: the rungs and their VAR blocks in the same workspace
                var ladder = LdProgram.Load(o.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
                _plcWorkspace = new World.PlcWorkspace(Window.GetWindow(this), o.Name, ladder, Read, State, () => _session.Time, saved =>
                {
                    string text = saved.Save();
                    Edit("Merdiven diyagramı kaydedildi", () => o.Parameters["ladder"] = text);
                    WarnUnbuilt(o.Name, saved.Compile(out var built) == null ? built : null);   // [k31]
                    if (_session.State != SimState.Stopped && _session.Physics is { } ph) Report(ph.LoadPlcLadder(o.Id, saved));
                }, () => _session.Physics?.RestartPlc(o.Id));
            }
            else
            {
                o.Parameters.TryGetValue("program", out var text);
                _plcWorkspace = new World.PlcWorkspace(Window.GetWindow(this), o.Name, string.IsNullOrWhiteSpace(text) ? CellParts.PlcExample : text!, Read, State, () => _session.Time, source =>
                {
                    Edit("PLC programı kaydedildi", () => o.Parameters["program"] = source);
                    WarnUnbuilt(o.Name, StProgram.Compile(source, out var built) == null ? built : null);   // [k31]
                    if (_session.State != SimState.Stopped && _session.Physics is { } ph) Report(ph.LoadPlcProgram(o.Id, source));
                }, () => _session.Physics?.RestartPlc(o.Id));
            }

            _plcWorkspace.Closed += (_, _) => _plcWorkspace = null;
            _plcWorkspace.Show();
            return _plcWorkspace;
        }

        /// <summary>
        /// [k31] Saving a program that does not build: asked first (the next run would start this PLC in STOP; a running
        /// PLC keeps its old program, as a real one refuses a download that does not compile).
        /// </summary>
        private bool ConfirmUnbuilt(string plc, System.Collections.Generic.List<StError> errors) =>
            Shell.Dialog.Show(Window.GetWindow(this), Shell.Lang.T("Program derlenmiyor"), UnbuiltText(plc, errors), Shell.Lang.T("Yine de kaydet"), Shell.Lang.T("Vazgeç")) == 0;

        /// <summary>[k31] After a save from an editor window: a program that does not build is said at once, not found at the next run.</summary>
        private void WarnUnbuilt(string plc, System.Collections.Generic.List<StError>? errors)
        {
            if (errors == null) return;
            Shell.Dialog.Show(Window.GetWindow(this), Shell.Lang.T("Program derlenmiyor"), UnbuiltText(plc, errors), Shell.Lang.T("Tamam"));
            Shell.ProblemsHub.Notify();
        }

        private static string UnbuiltText(string plc, System.Collections.Generic.List<StError> errors) =>
            string.Format(System.Globalization.CultureInfo.CurrentCulture, Shell.Lang.T("{0} programı derlenmiyor ({1} hata). İlki: {2}"), plc, errors.Count, errors.Count > 0 ? errors[0].ToString() : string.Empty)
            + "\n\n" + Shell.Lang.T("Böyle kalırsa dünya bir sonraki çalıştırmada bu PLC'yi STOP'ta başlatır; çalışan bir PLC eski programıyla devam eder. Sorunlar listesinde de görünür.");

        /// <summary>[plc-fbd] The FBD editor on a PLC's diagram, live while the world runs; saving loads it into a running PLC.</summary>
        internal FbdWindow OpenFbd(WorldObject o, System.Action? saved = null)
        {
            var fbd = FbdProgram.Load(o.Parameters.TryGetValue("fbd", out var json) ? json : string.Empty);
            return new FbdWindow(fbd, diagram =>
            {
                string text = diagram.Save();
                Edit("FBD kaydedildi", () => o.Parameters["fbd"] = text);
                WarnUnbuilt(o.Name, diagram.Compile(out var built) == null ? built : null);   // [k31]
                if (_session.State != SimState.Stopped && _session.Physics is { } ph)
                {
                    var errors = ph.LoadPlcFbd(o.Id, diagram);
                    W.Status = errors.Count == 0 ? "PLC programı yüklendi: RUN" : "PLC programı derlenmedi: yüklenmedi, PLC eski programıyla çalışıyor: " + errors[0];
                }

                saved?.Invoke();
            }, name => _session.State == SimState.Stopped ? double.NaN : _session.Physics?.PlcOf(o.Id)?.Program?.Read(name) ?? double.NaN, o.Name,
            () => PlcBand(o.Id), () => _session.Physics?.RestartPlc(o.Id))
            {
                Owner = Window.GetWindow(this)
            };
        }

        /// <summary>[plc-fbd] An FBD PLC: its check, the editor window, restart, and the same live state.</summary>
        private void FbdPanel(WorldObject o)
        {
            Inspector.Children.Add(Caption("PLC programı (FBD)"));
            var check = Note(string.Empty);
            void Validate()
            {
                var fbd = FbdProgram.Load(o.Parameters.TryGetValue("fbd", out var json) ? json : string.Empty);
                var program = fbd.Compile(out var errors);
                check.Text = program != null ? $"Diyagram geçerli: {fbd.Networks.Count} ağ." : string.Join("\n", errors.Take(4).Select(e => e.ToString()));
                check.Foreground = (Brush)FindResource(program != null ? "B.Success" : "B.Danger");
            }

            Validate();
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(Small("FBD düzenleyiciyi aç", () => OpenFbd(o, Validate).Show(), "Blokları yerleştirip bağlayın: mantık, karşılaştırma, aritmetik, zamanlayıcılar, sayıcılar, kenarlar", true));
            row.Children.Add(Small("Yeniden başlat", () => _session.Physics?.RestartPlc(o.Id), "Hatadan sonra PLC'yi STOP'tan RUN'a alır (değişkenler baştan)"));
            Inspector.Children.Add(row);
            Inspector.Children.Add(check);
            Inspector.Children.Add(Caption("Durum"));
        }

        /// <summary>[plc] A ladder PLC: its check, the editor window, restart, and the same live state.</summary>
        private void LadderPanel(WorldObject o)
        {
            Inspector.Children.Add(Caption("PLC programı (Merdiven)"));
            var check = Note(string.Empty);
            void Validate()
            {
                var ladder = LdProgram.Load(o.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
                var program = ladder.Compile(out var errors);
                check.Text = program != null ? $"Merdiven geçerli: {ladder.Rungs.Count} basamak." : string.Join("\n", errors.Take(4).Select(e => e.ToString()));
                check.Foreground = (Brush)FindResource(program != null ? "B.Success" : "B.Danger");
            }

            Validate();
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(Small("Merdiven düzenleyiciyi aç", () =>
            {
                var ladder = LdProgram.Load(o.Parameters.TryGetValue("ladder", out var json) ? json : string.Empty);
                var window = new LadderWindow(ladder, saved =>
                {
                    string text = saved.Save();
                    Edit("Merdiven diyagramı kaydedildi", () => o.Parameters["ladder"] = text);
                    WarnUnbuilt(o.Name, saved.Compile(out var built) == null ? built : null);   // [k31]
                    if (_session.State != SimState.Stopped && _session.Physics is { } ph)
                    {
                        var errors = ph.LoadPlcLadder(o.Id, saved);
                        W.Status = errors.Count == 0 ? "PLC programı yüklendi: RUN" : "PLC programı derlenmedi: yüklenmedi, PLC eski programıyla çalışıyor: " + errors[0];
                    }

                    Validate();
                }, name => _session.State == SimState.Stopped ? double.NaN : _session.Physics?.PlcOf(o.Id)?.Program?.Read(name) ?? double.NaN, o.Name,
                () => PlcBand(o.Id), () => _session.Physics?.RestartPlc(o.Id))
                {
                    Owner = Window.GetWindow(this)
                };
                window.Show();
            }, "Basamakları çizin: kontaklar, bobinler, zamanlayıcılar, sayıcılar ve paralel kollar", true));
            row.Children.Add(Small("Yeniden başlat", () => _session.Physics?.RestartPlc(o.Id), "Hatadan sonra PLC'yi STOP'tan RUN'a alır (değişkenler baştan)"));
            row.Children.Add(Small("Çalışma alanı…", () => OpenPlcWorkspace(o), "Merdiven, değişken tablosu, blok kütüphanesi, canlı izleme grafiği ve denetim konsolu tek pencerede"));
            Inspector.Children.Add(row);
            Inspector.Children.Add(check);
            Inspector.Children.Add(Caption("Durum"));
            StatusBlock();
        }

        private static void PlcStatus(WorldObject o, WorldPhysics? physics, StringBuilder sb)
        {
            var plc = physics?.PlcOf(o.Id);
            if (plc == null)
            {
                sb.Append("Dünya çalışırken PLC durumu burada görünür.");
                return;
            }

            var p = plc.Program;
            if (p == null)
            {
                sb.Append("STOP · program derlenmedi: " + (plc.Errors.FirstOrDefault()?.ToString() ?? string.Empty));
                return;
            }

            sb.AppendLine(p.Fault == null ? $"RUN · {p.Scans} tarama · çevrim {plc.ScanMicros:0.0} µs" : "STOP · " + p.Fault);
            if (plc.Modbus is { } mb) sb.AppendLine($"Modbus     : {mb.Bind}:{mb.Port} · {mb.Image.Requests} istek");   // [modbus]
            if (plc.OpcUa is { } ua) sb.AppendLine($"OPC UA     : opc.tcp://{ua.Bind}:{ua.Port} · {ua.Tags.Count} değişken");   // [opcua]
            sb.AppendLine("I0–I7      : " + string.Concat(Enumerable.Range(0, 8).Select(i => p.Inputs[i] ? '1' : '0')));
            sb.AppendLine("Q0–Q7      : " + string.Concat(Enumerable.Range(0, 8).Select(i => p.Outputs[i] ? '1' : '0')));
            // [cycle] The station's steps: where it is, its cycles, the step it spends longest in.
            if (!double.IsNaN(plc.CurrentStep))
            {
                double inStep = (physics!.Scene.Time - plc.StepSince);
                sb.AppendLine($"Adım       : {plc.CurrentStep:0} ({inStep:0.00} s)");
                if (plc.Cycles.Count > 0)
                    sb.AppendLine($"Çevrim     : {plc.Cycles.Count} · ort. {plc.Cycles.Average():0.00} s · son {plc.Cycles[plc.Cycles.Count - 1]:0.00} s");
                if (plc.Steps.Count > 0)
                {
                    double total = plc.Steps.Values.Sum(v => v.Seconds);
                    var worst = plc.Steps.OrderByDescending(kv => kv.Value.Seconds).First();
                    if (total > 0)
                        sb.AppendLine($"En uzun    : adım {worst.Key:0} · %{100 * worst.Value.Seconds / total:0} · ort. {worst.Value.Seconds / System.Math.Max(1, worst.Value.Visits):0.00} s");
                }
            }

            foreach (var (name, _, value) in p.Watch.Where(w => !w.Name.StartsWith("%", System.StringComparison.Ordinal)).Take(16))
                sb.AppendLine($"{name,-10} : {value}");
        }

        /// <summary>[u16-k18] A PLC's state for its ladder editor's band: RUN with its scans, STOP, or FAULT with why.</summary>
        private (string Text, string Kind) PlcBand(string id)
        {
            if (_session.State == SimState.Stopped) return ("Dünya durmuş: PLC çalışmıyor", "idle");
            if (_session.Physics?.PlcOf(id) is not { } plc) return ("PLC yok", "idle");
            if (plc.Running) return ("RUN", "run");
            if (plc.Program?.Fault is { } fault) return ("FAULT: " + fault, "fault");
            if (plc.Errors.Count > 0) return ("STOP: program derlenmedi: " + plc.Errors[0], "fault");
            return ("STOP: program yok", "stop");
        }
    }
}
