using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ariza-api] circuit.diagnose: the app's fault finding for a program: what is wrong with a circuit, why it matters and
    /// what to do, of the run (a circuit, a vehicle, a world's boards and parts with their cables) or of the draft.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] DiagnosedOf = { "run", "draft" };
        private static readonly string[] SeverityNames = { "info", "warning", "error" };   // DiagnosisSeverity's order

        private void AddDiagnoseMethod()
        {
            Add("circuit.diagnose", "{of?: run|draft, severity?: error|warning|info = info, ref?: \"O3\" | \"O1/R2\" | refdes} → {of, errors, warnings, infos, findings[{severity, code, parts[], net?, "
                + "margin_percent?, title, detail, suggestion}]} — what is wrong with the circuit, why it matters and what to do: a shorted supply, an LED without a resistor, a part the wrong way round, "
                + "a floating input, a coil without its diode, a part over its rating or near it, and why one burnt. Of the run (its parts' largest loads since it began) or, with nothing running, of the "
                + "draft's drawing; severity: the least that is told", p =>
            {
                string? key = J.Str(p, "ref");
                int least = Named(p!, "severity", SeverityNames, 0);
                bool running = Named(p!, "of", DiagnosedOf, Runner?.Compiled is { DevicesByPart: { Count: > 0 } } || _draft == null ? 0 : 1) == 0;
                List<Diagnosis> found;
                Func<string, string> named = id => id;
                if (running)
                {
                    found = R.Diagnose();
                    named = R.ShortRef;
                    if (key != null) key = R.ShortRef(R.PartRef(key));
                }
                else found = CircuitDiagnostics.Analyze(Chosen, _host.Library);

                var rows = found.Select(d => (d, parts: d.Parts.Select(named).ToList()))
                    .Where(x => key == null || x.parts.Contains(key, StringComparer.OrdinalIgnoreCase)).ToList();
                if (key != null && rows.Count == 0)
                {
                    var known = running ? R.Designators.Select(R.ShortRef).ToList() : Chosen.Parts.Select(x => x.RefDes).ToList();
                    if (!known.Contains(key, StringComparer.OrdinalIgnoreCase)) throw ApiException.Missing("part", key, known);
                }

                var list = new JsonArray();
                foreach (var (d, parts) in rows)
                {
                    if ((int)d.Severity < least) continue;
                    var said = d.InEnglish();
                    var row = new JsonObject { ["severity"] = SeverityNames[(int)d.Severity], ["code"] = d.Code, ["parts"] = J.Strs(parts) };
                    if (d.Net != null) row["net"] = d.Net;
                    if (d.MarginPercent is { } margin) row["margin_percent"] = J.N(margin);
                    (row["title"], row["detail"], row["suggestion"]) = (said.Title, said.Detail, said.Suggestion);
                    list.Add(row);
                }

                int Count(DiagnosisSeverity s) => rows.Count(x => x.d.Severity == s);
                return new JsonObject
                {
                    ["of"] = DiagnosedOf[running ? 0 : 1], ["errors"] = Count(DiagnosisSeverity.Error), ["warnings"] = Count(DiagnosisSeverity.Warning),
                    ["infos"] = Count(DiagnosisSeverity.Info), ["findings"] = list
                };
            });
        }
    }
}
