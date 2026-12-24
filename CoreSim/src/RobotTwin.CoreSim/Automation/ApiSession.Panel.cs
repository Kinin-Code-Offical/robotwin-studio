using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [panel-api] A world's operator panel without a window: its size, screens, elements and alarms put in and changed with
    /// world.edit (panel, screen, widget, alarm), read with panel.get, its alarms with alarm.list and acknowledged with
    /// alarm.acknowledge. An element's variable is written with plc.set, as a press on the panel writes it.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly (string Word, string Kind)[] WidgetKinds =
        {
            ("lamp", HmiWidget.Lamp), ("button", HmiWidget.Button), ("switch", HmiWidget.Switch), ("number", HmiWidget.Number), ("setpoint", HmiWidget.SetPoint),
            ("bar", HmiWidget.Bar), ("gauge", HmiWidget.Gauge), ("trend", HmiWidget.Trend), ("motor", HmiWidget.Motor), ("alarms", HmiWidget.Alarms),
            ("text", HmiWidget.Text), ("screen", HmiWidget.Navigate),
        };

        private static readonly (string Word, string Role)[] WidgetRoles =
        {
            ("start", HmiWidget.RoleStart), ("stop", HmiWidget.RoleStop), ("running", HmiWidget.RoleRunning), ("fault", HmiWidget.RoleFault), ("2", "2"), ("3", "3"), ("4", "4"),
        };

        private void RegisterPanel()
        {
            Add("panel.get", "→ {width, height, grid, screens[], widgets[{index, kind, label, screen, plc?, variable?, value?, min, max, unit, x, y, width, height, roles?, seconds?, target?}], alarms (how many are defined), problems[{element, variable, plc, problem}]} — the world's operator panel: its elements with their variables' values now, and those whose variable or PLC does not answer; world.edit's panel, screen, widget and alarm change it", p => PanelNow());
            Add("alarm.list", "{history?: integer} → {active, unacknowledged, alarms[{index, level, text, plc, variable, condition, threshold, active, acknowledged, count, raised_s?, cleared_s?, acknowledged_s?}], history?[{alarm, raised_s, cleared_s?, acknowledged_s?}]} — the panel's alarms, checked after every scan of their PLC: one row each, with how often it came and its latest times; history: that many of the latest occurrences, newest first", p => AlarmsNow(J.Int(p, "history", 0, HmiAlarmMonitor.MostKept) ?? 0));
            Add("alarm.acknowledge", "{alarm?: integer | string} → alarm.list — the operator has seen it: the alarm of that number or text, every one when none is named", p =>
            {
                var world = PanelWorld();
                var monitor = world.Physics!.PanelAlarms;
                var alarm = Placed(p ?? new JsonObject(), "alarm", world.Physics.PanelAlarmsWatched, a => a.Text);
                if (alarm == null) monitor.AcknowledgeAll(R.Time);
                else foreach (var e in monitor.History.Where(e => e.Alarm == alarm)) monitor.Acknowledge(e, R.Time);
                return AlarmsNow(0);
            });
        }

        private WorldRunner PanelWorld() =>
            R is WorldRunner { Physics: not null } w ? w : throw new ApiException(ApiException.Unsupported, "an operator panel needs a world with its physics", "unsupported", null);

        private JsonObject PanelNow()
        {
            var w = PanelWorld();
            var panel = w.World.HmiPanel ?? new HmiPanelSettings();
            var widgets = new JsonArray();
            foreach (var e in w.World.Hmi ?? new List<HmiWidget>())
            {
                var o = new JsonObject
                {
                    ["index"] = widgets.Count, ["kind"] = WidgetKinds.FirstOrDefault(k => k.Kind == e.Kind).Word ?? e.Kind, ["label"] = e.Label, ["screen"] = panel.ScreenOf(e),
                    ["min"] = J.N(e.Min), ["max"] = J.N(e.Max), ["unit"] = e.Unit, ["x"] = J.N(e.X), ["y"] = J.N(e.Y), ["width"] = J.N(e.Width), ["height"] = J.N(e.Height),
                };
                if (HmiWidget.Bound(e.Kind))
                {
                    var plc = w.Physics!.PanelPlc(e.Plc);
                    o["plc"] = plc?.Object.Id ?? e.Plc;
                    o["variable"] = e.Variable;
                    if (e.Variable.Length > 0) o["value"] = ValueOf(plc, e.Variable);
                    if (e.Roles is { Count: > 0 } roles)
                    {
                        var said = new JsonObject();
                        foreach (var (word, role) in WidgetRoles)
                            if (roles.TryGetValue(role, out var variable)) said[word] = new JsonObject { ["variable"] = variable, ["value"] = ValueOf(plc, variable) };
                        o["roles"] = said;
                    }
                }

                if (e.Kind == HmiWidget.Trend) o["seconds"] = J.N(e.Seconds);
                if (e.Kind == HmiWidget.Navigate) o["target"] = e.Target;
                widgets.Add(o);
            }

            return new JsonObject
            {
                ["width"] = J.N(panel.Width), ["height"] = J.N(panel.Height), ["grid"] = J.N(panel.Grid), ["screens"] = J.Strs(panel.ScreenNames),
                ["widgets"] = widgets, ["alarms"] = w.World.HmiAlarms?.Count ?? 0,
                ["problems"] = new JsonArray(HmiCheck.Panel(w.World).Select(f => (JsonNode)new JsonObject
                {
                    ["element"] = ElementWord(f.Element), ["variable"] = f.Variable, ["plc"] = f.PlcId, ["problem"] = f.English,
                }).ToArray()),
            };
        }

        /// <summary>An element without a label is called by its kind: the API's word for it.</summary>
        private static string ElementWord(string element) => WidgetKinds.FirstOrDefault(k => k.Kind == element).Word ?? element;

        private static JsonNode? ValueOf(MachinePlc? plc, string variable) =>
            plc?.Program is not { } program ? null : program.ReadText(variable.Trim()) is { } text ? JsonValue.Create(text) : J.N(program.Read(variable.Trim()));

        private JsonObject AlarmsNow(int history)
        {
            var w = PanelWorld();
            var monitor = w.Physics!.PanelAlarms;
            var all = w.Physics.PanelAlarmsWatched.ToList();
            var rows = new JsonArray();
            foreach (var a in all)
            {
                var last = monitor.History.LastOrDefault(e => e.Alarm == a);
                var o = new JsonObject
                {
                    ["index"] = rows.Count, ["level"] = a.Level == HmiAlarm.Message ? "message" : a.Level, ["text"] = a.Text, ["plc"] = w.Physics.PanelPlc(a.Plc)?.Object.Id ?? a.Plc,
                    ["variable"] = a.Variable, ["condition"] = a.Condition, ["threshold"] = J.N(a.Threshold), ["active"] = last is { Active: true },
                    ["acknowledged"] = monitor.History.All(e => e.Alarm != a || e.Acked), ["count"] = monitor.CountOf(a),
                };
                if (last != null) Times(o, last);
                rows.Add(o);
            }

            var said = new JsonObject
            {
                ["active"] = rows.Count(r => (bool)r!["active"]!), ["unacknowledged"] = rows.Count(r => !(bool)r!["acknowledged"]!), ["alarms"] = rows,
            };
            if (history > 0)
                said["history"] = new JsonArray(monitor.History.AsEnumerable().Reverse().Take(history).Select(e =>
                {
                    var o = new JsonObject { ["alarm"] = all.IndexOf(e.Alarm) };
                    Times(o, e);
                    return (JsonNode)o;
                }).ToArray());
            return said;
        }

        private static void Times(JsonObject o, HmiAlarmEvent e)
        {
            o["raised_s"] = J.N(e.Raised);
            if (!e.Active) o["cleared_s"] = J.N(e.Cleared);
            if (e.Acked) o["acknowledged_s"] = J.N(e.Acknowledged);
        }

        // ================================================================ editing

        /// <summary>One of the panel's elements or alarms by its number, or by its label or text when only one has it; null when the call names none.</summary>
        private static T? Placed<T>(JsonObject op, string param, IReadOnlyList<T> all, Func<T, string> name) where T : class
        {
            if (!(J.Get(op, param) is JsonValue given)) return null;
            if (!given.TryGetValue(out string? key))
            {
                if (all.Count == 0) throw ApiException.BadParam(param, "the panel has none");
                return all[J.Int(op, param, 0, all.Count - 1)!.Value];
            }

            var same = Enumerable.Range(0, all.Count).Where(i => string.Equals(name(all[i]), key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count > 1) throw ApiException.BadParam(param, "'" + key + "' is " + same.Count + " of them: give its number (" + string.Join(", ", same) + ")");
            return same.Count == 1 ? all[same[0]] : throw ApiException.Missing(param, key!, all.Select(name).Where(n => n.Length > 0));
        }

        /// <summary>The PLC an element or alarm is bound to: the one the edit names, the one it had, the world's only one.</summary>
        private static string PlcNamed(WorldDocument doc, JsonObject op, string had)
        {
            var plcs = doc.Objects.Where(o => o.PartId == CellParts.PlcId).ToList();
            if (J.Str(op, "plc") is { } key)
            {
                var o = ObjectNamed(doc, key, "plc");
                return o.PartId == CellParts.PlcId ? o.Id : throw ApiException.BadParam("plc", "'" + key + "' is not a PLC");
            }

            if (had.Length > 0) return had;
            if (plcs.Count > 1) throw ApiException.BadParam("plc", "which of the world's PLCs: " + string.Join(", ", plcs.Select(o => o.Name.Length > 0 ? o.Name : o.Id)));
            return plcs.Count == 1 ? plcs[0].Id : throw ApiException.BadParam("plc", "the world has no PLC: add one first");
        }

        private static JsonNode EditPanel(WorldDocument doc, JsonObject op)
        {
            if (J.Bool(op, "remove", false))
            {
                (doc.Hmi, doc.HmiPanel, doc.HmiAlarms) = (null, null, null);
                return "panel";
            }

            var panel = doc.HmiPanel ??= new HmiPanelSettings();
            panel.Width = J.Num(op, "width", 100, 10000) ?? panel.Width;
            panel.Height = J.Num(op, "height", 100, 10000) ?? panel.Height;
            panel.Grid = J.Num(op, "grid", 0, 200) ?? panel.Grid;
            return "panel";
        }

        private static JsonNode EditScreen(WorldDocument doc, JsonObject op)
        {
            string name = J.ReqStr(op, "screen").Trim();
            if (name.Length == 0) throw ApiException.BadParam("screen", "a screen's name");
            var panel = doc.HmiPanel ??= new HmiPanelSettings();
            var names = panel.ScreenNames.ToList();
            string? to = J.Str(op, "rename")?.Trim();
            if (J.Bool(op, "remove", false) || to != null)
            {
                if (!names.Contains(name)) throw ApiException.Missing("screen", name, names);
                if (to == null && names.Count == 1) throw ApiException.BadParam("screen", "a panel keeps at least one screen");
                if (to != null && (to.Length == 0 || names.Contains(to))) throw ApiException.BadParam("rename", to.Length == 0 ? "the screen's new name" : "there is a screen '" + to + "'");
                var widgets = doc.Hmi ?? new List<HmiWidget>();
                HmiLayout.RenameScreen(widgets, panel, name, to);
                if (widgets.Count == 0) doc.Hmi = null;
                return to ?? name;
            }

            if (names.Contains(name)) throw ApiException.BadParam("screen", "there is a screen '" + name + "'");
            names.Add(name);
            panel.Screens = names;
            return name;
        }

        private static JsonNode EditWidget(WorldDocument doc, JsonObject op)
        {
            var all = doc.Hmi ?? new List<HmiWidget>();
            var old = Placed(op, "widget", all, x => x.Label);
            if (J.Bool(op, "remove", false))
            {
                if (old == null) throw ApiException.BadParam("widget", "the element to take out: its number in panel.get, or its label");
                int was = all.IndexOf(old);
                all.RemoveAt(was);
                if (all.Count == 0) doc.Hmi = null;
                return was;
            }

            var panel = doc.HmiPanel ?? new HmiPanelSettings();
            var w = old?.Clone() ?? new HmiWidget();
            string words = string.Join(" | ", WidgetKinds.Select(k => k.Word));
            if (J.Str(op, "kind") is { } kind)
                w.Kind = WidgetKinds.FirstOrDefault(k => string.Equals(k.Word, kind, StringComparison.OrdinalIgnoreCase)).Kind ?? throw ApiException.BadParam("kind", "one of " + words);
            else if (old == null) throw ApiException.BadParam("kind", "one of " + words);
            w.Label = J.Str(op, "label") ?? w.Label;
            if (J.Str(op, "screen") is { } screen) w.Screen = ScreenNamed(panel, "screen", screen) == panel.ScreenNames[0] ? string.Empty : screen;
            if (J.Get(op, "target") != null)
            {
                if (w.Kind != HmiWidget.Navigate) throw ApiException.BadParam("target", "a screen button's (kind: screen)");
                w.Target = ScreenNamed(panel, "target", J.ReqStr(op, "target"));
            }

            if (HmiWidget.Bound(w.Kind))
            {
                w.Plc = PlcNamed(doc, op, w.Plc);
                w.Variable = J.Str(op, "variable")?.Trim() ?? w.Variable;
                if (J.Get(op, "roles") is { } given)
                {
                    if (!(given is JsonObject roles)) throw ApiException.BadParam("roles", "expected {role: variable}");
                    foreach (var pair in roles)
                    {
                        string role = WidgetRoles.FirstOrDefault(r => r.Word == pair.Key).Role
                            ?? throw ApiException.UnknownName("role", pair.Key, WidgetRoles.Select(r => r.Word), "roles", "unknown_role");
                        w.SetRole(role, pair.Value == null ? string.Empty : J.ReqStr(roles, pair.Key));
                    }
                }

                if (old == null && w.Variable.Length == 0 && w.Roles == null) throw ApiException.BadParam("variable", "the PLC's variable it shows (plc.get lists them)");
            }
            else if (J.Get(op, "variable") != null || J.Get(op, "plc") != null) throw ApiException.BadParam("variable", "this kind shows none");

            (w.Min, w.Max) = (J.Num(op, "min", -1e12, 1e12) ?? w.Min, J.Num(op, "max", -1e12, 1e12) ?? w.Max);
            if (w.Max <= w.Min) throw ApiException.BadParam("max", "above min (" + w.Min.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
            w.Unit = J.Str(op, "unit") ?? w.Unit;
            w.Seconds = J.Num(op, "seconds", 1, 86400) ?? w.Seconds;

            double? x = J.Num(op, "x", 0, 1e5), y = J.Num(op, "y", 0, 1e5), width = J.Num(op, "width", 1, 1e5), height = J.Num(op, "height", 1, 1e5);
            if (old != null) all[all.IndexOf(old)] = w;
            else all.Add(w);
            doc.Hmi = all;
            HmiLayout.Place(all, panel);   // one without a place goes in the first free row, as in the designer
            (w.X, w.Y, w.Width, w.Height) = (x ?? w.X, y ?? w.Y, width ?? w.Width, height ?? w.Height);
            return all.IndexOf(w);
        }

        private static string ScreenNamed(HmiPanelSettings panel, string param, string name) =>
            panel.ScreenNames.Contains(name) ? name : throw ApiException.Missing(param, name, panel.ScreenNames);

        private static JsonNode EditAlarm(WorldDocument doc, JsonObject op)
        {
            var all = doc.HmiAlarms ?? new List<HmiAlarm>();
            var a = Placed(op, "alarm", all, x => x.Text);
            if (J.Bool(op, "remove", false))
            {
                if (a == null) throw ApiException.BadParam("alarm", "the alarm to take out: its number in alarm.list, or its text");
                int was = all.IndexOf(a);
                all.RemoveAt(was);
                if (all.Count == 0) doc.HmiAlarms = null;
                return was;
            }

            bool added = a == null;
            a ??= new HmiAlarm();
            if (J.Str(op, "level") is { } level)
            {
                a.Level = string.Equals(level, "message", StringComparison.OrdinalIgnoreCase) ? HmiAlarm.Message
                    : HmiAlarm.Levels.FirstOrDefault(l => l != HmiAlarm.Message && string.Equals(l, level, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.BadParam("level", "one of HH | H | L | LL | message");
                if (added && (a.Level == HmiAlarm.Low || a.Level == HmiAlarm.LowLow)) a.Condition = "<=";   // a low alarm comes from above
            }

            if (J.Str(op, "condition") is { } condition)
                a.Condition = HmiAlarm.Conditions.Contains(condition.Trim()) ? condition.Trim() : throw ApiException.BadParam("condition", "one of " + string.Join(" | ", HmiAlarm.Conditions));
            a.Threshold = J.Num(op, "threshold", -1e12, 1e12) ?? a.Threshold;
            a.Text = J.Str(op, "text") ?? a.Text;
            a.Plc = PlcNamed(doc, op, a.Plc);
            a.Variable = J.Str(op, "variable")?.Trim() ?? a.Variable;
            if (a.Variable.Length == 0) throw ApiException.BadParam("variable", "the PLC's variable it watches (plc.get lists them)");
            if (added) all.Add(a);
            doc.HmiAlarms = all;
            return all.IndexOf(a);
        }

        /// <summary>What the panel's elements and alarms are bound to and does not answer, said once the whole edit stands (the program may be written after the element that shows it).</summary>
        private static void SayPanelProblems(WorldDocument doc, JsonArray ops)
        {
            if (!ops.Any(o => o is JsonObject op && J.Str(op, "op") is "panel" or "screen" or "widget" or "alarm")) return;
            foreach (var f in HmiCheck.Panel(doc)) (_warnings ??= new List<string>()).Add("panel: " + ElementWord(f.Element) + ": " + f.English);
        }
    }
}
