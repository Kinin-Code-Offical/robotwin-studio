using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-kumanda] A world's wireless controller held by the API as a hand holds it in the app: triggers, sticks and buttons go
    /// into the controller's report, the radio carries it to the board it is paired with at the controller's report rate, and
    /// what the board sends back (lightbar, player lights, rumble) comes out. The report stays as it was set until the next call.
    /// </summary>
    public sealed partial class ApiSession
    {
        // the PS layout's names, then the letters and names other controllers print on the same buttons
        private static readonly (string Name, ushort Mask)[] PadButtons =
        {
            ("cross", GamepadState.ButtonA), ("circle", GamepadState.ButtonB), ("square", GamepadState.ButtonX), ("triangle", GamepadState.ButtonY),
            ("l1", GamepadState.ButtonL1), ("r1", GamepadState.ButtonR1), ("l2", GamepadState.ButtonL2), ("r2", GamepadState.ButtonR2),
            ("l3", GamepadState.ButtonThumbL), ("r3", GamepadState.ButtonThumbR),
            ("a", GamepadState.ButtonA), ("b", GamepadState.ButtonB), ("x", GamepadState.ButtonX), ("y", GamepadState.ButtonY),
        };

        private static readonly (string Name, byte Mask)[] PadDpad =
        {
            ("dpad_up", GamepadState.DpadUp), ("dpad_down", GamepadState.DpadDown), ("dpad_left", GamepadState.DpadLeft), ("dpad_right", GamepadState.DpadRight),
        };

        private static readonly (string Name, byte Mask)[] PadMisc =
        {
            ("ps", GamepadState.MiscSystem), ("create", GamepadState.MiscSelect), ("options", GamepadState.MiscStart), ("touchpad", GamepadState.MiscCapture),
            ("home", GamepadState.MiscSystem), ("select", GamepadState.MiscSelect), ("start", GamepadState.MiscStart),
        };

        /// <summary>A trigger counts as pressed past this (the app's virtual controller and its keys do the same).</summary>
        private const int TriggerPressed = 100;

        /// <summary>
        /// [api-girdi-oynat] What the API gave the running world as a hand gives it in the app (a controller's report, a
        /// controller switched on or off or put to pairing, text written to a board's serial, a switch worked by hand), stamped
        /// with the simulation time it went in at: analysis.run's <c>inputs: "session"</c> replays it at the same instants,
        /// as the app's render replays a live run's. A world loaded anew starts it empty; a checkpoint carries its own.
        /// </summary>
        private InputJournal _inputs = new InputJournal();

        /// <summary>The inputs analysis.run and analysis.resume are asked to replay: the session's own, or a journal file's.</summary>
        private InputJournal? InputsOf(JsonObject? p)
        {
            if (J.Get(p, "inputs") is not { } given) return null;
            string which = given is JsonValue v && v.TryGetValue(out string? text) && text != null ? text : throw ApiException.BadParam("inputs", "\"session\" or the path of an input journal (.json)");
            if (which == "session") return InputJournal.FromJson(_inputs.ToJson());   // a copy: the session's goes on
            if (!which.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadParam("inputs", "\"session\" or the path of an input journal (.json)");
            string path = SafePath(which);
            if (!System.IO.File.Exists(path)) throw ApiException.BadParam("inputs", "an existing input journal file, or \"session\"");
            try
            {
                return InputJournal.Load(path);
            }
            catch (System.Text.Json.JsonException e)
            {
                throw ApiException.BadParam("inputs", "not an input journal: " + e.Message);
            }
        }

        /// <summary>analysis.run's answer on the inputs it replayed: how many of each kind, the last one's time, and those past the run's end.</summary>
        private static JsonObject InputsAnswer(InputJournal journal, double seconds) => new JsonObject
        {
            ["events"] = journal.Count,
            ["kinds"] = new JsonObject(journal.Events.GroupBy(e => e.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new KeyValuePair<string, JsonNode?>(g.Key, g.Count()))),
            ["last_s"] = journal.Count > 0 ? J.N(journal.Events[journal.Count - 1].Time) : null,
            ["after_end"] = journal.Events.Count(e => e.Time > seconds + 1e-12),
        };

        private void AddGamepadMethods()
        {
            Add("gamepad.list", "{} → [{id, name, model, powered, pairing, paired_with, status}] — the world's wireless controllers", _ =>
            {
                var w = WorldOnly("gamepad.list");
                return new JsonArray(Pads(w).Select(x => (JsonNode)PadState(w, x)).ToArray());
            });
            Add("gamepad.get", "{id?} → {id, name, model, powered, pairing, paired_with, status, throttle, brake, left, right, buttons, lightbar, player_leds, rumble{weak, strong, on}} — the controller's report now and what its board shows on it", p =>
            {
                var w = WorldOnly("gamepad.get");
                return PadState(w, PadOf(w, J.Str(p, "id")));
            });
            Add("gamepad.set", "{id?, throttle? (R2, 0…1), brake? (L2, 0…1), left? [x, y], right? [x, y] (−1…1, left and up −1), buttons? [held: cross, circle, square, triangle, l1, r1, l2, r2, l3, r3, dpad_up … dpad_right, ps, create, options, touchpad; a, b, x, y, home, select, start too], release?: true (all let go first), power?, pairing?: true} → gamepad.get — held as a hand holds it until the next call: what is not given stays", SetPad);
        }

        private static IEnumerable<GamepadNode> Pads(WorldRunner w) => w.Radio?.Nodes.OfType<GamepadNode>() ?? Enumerable.Empty<GamepadNode>();

        private GamepadNode PadOf(WorldRunner w, string? key)
        {
            var pads = Pads(w).ToList();
            if (key == null)
            {
                if (pads.Count == 1) return pads[0];
                if (pads.Count == 0) throw ApiException.Missing("gamepad", "(none in this world)");
                throw ApiException.BadParam("id", "the world has " + pads.Count + " controllers: " + string.Join(", ", pads.Select(x => x.Name)));
            }

            string id = ObjectId(key);
            return pads.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.BadParam("id", "it is not a wireless controller" + (pads.Count > 0 ? " (the world's: " + string.Join(", ", pads.Select(x => x.Name)) + ")" : string.Empty));
        }

        private JsonNode SetPad(JsonObject? p)
        {
            var w = WorldOnly("gamepad.set");
            var pad = PadOf(w, J.Str(p, "id"));
            var s = pad.Input.Clone();   // the whole report checked first, then put in at once
            if (J.Bool(p, "release", false)) s.Clear();
            if (J.Has(p, "left")) (s.AxisX, s.AxisY) = Stick(p, "left");
            if (J.Has(p, "right")) (s.AxisRX, s.AxisRY) = Stick(p, "right");
            if (J.Has(p, "buttons"))
            {
                s.Buttons = 0;
                s.Dpad = 0;
                s.MiscButtons = 0;
                foreach (string name in J.StrList(p, "buttons"))
                {
                    string b = name.Trim().ToLowerInvariant();
                    int i;
                    if ((i = Array.FindIndex(PadButtons, x => x.Name == b)) >= 0) s.Set(PadButtons[i].Mask, true);
                    else if ((i = Array.FindIndex(PadDpad, x => x.Name == b)) >= 0) s.SetDpad(PadDpad[i].Mask, true);
                    else if ((i = Array.FindIndex(PadMisc, x => x.Name == b)) >= 0) s.SetMisc(PadMisc[i].Mask, true);
                    else throw ApiException.UnknownName("button", name, PadButtons.Select(x => x.Name).Concat(PadDpad.Select(x => x.Name)).Concat(PadMisc.Select(x => x.Name)), "buttons", "unknown_button");
                }

                // the triggers are travel: one named among the held buttons and given none is pressed all the way, as a key
                // presses it; one left out keeps its travel (throttle 0 or release lets it go)
                if (s.Pressed(GamepadState.ButtonL2) && !J.Has(p, "brake") && s.Brake <= TriggerPressed) s.Brake = 1023;
                if (s.Pressed(GamepadState.ButtonR2) && !J.Has(p, "throttle") && s.Throttle <= TriggerPressed) s.Throttle = 1023;
            }

            if (J.Num(p, "throttle", 0, 1) is { } throttle) s.Throttle = GamepadState.Trigger(throttle);
            if (J.Num(p, "brake", 0, 1) is { } brake) s.Brake = GamepadState.Trigger(brake);
            s.Set(GamepadState.ButtonL2, s.Brake > TriggerPressed);
            s.Set(GamepadState.ButtonR2, s.Throttle > TriggerPressed);

            pad.Input.CopyFrom(s);
            _inputs.AddPad(w.Time, pad.Id, pad.Input);   // [api-girdi-oynat] kept only when it changed
            if (J.Has(p, "power"))
            {
                bool on = J.Bool(p, "power", pad.PoweredOn);
                if (on != pad.PoweredOn) _inputs.Note(w.Time, InputEvent.GamepadPower, pad.Id, on ? 1 : 0);
                pad.PoweredOn = on;
            }

            if (J.Bool(p, "pairing", false))
            {
                w.Radio!.StartPairing(pad);
                _inputs.Note(w.Time, InputEvent.Pairing, pad.Id);
            }

            return PadState(w, pad);
        }

        private static (int X, int Y) Stick(JsonObject? p, string name)
        {
            if (J.Get(p, name) is not JsonArray a || a.Count != 2) throw ApiException.BadParam(name, "[x, y], each −1 … 1 (left and up −1)");
            double x = J.Item(a, 0, name), y = J.Item(a, 1, name);
            if (Math.Abs(x) > 1 || Math.Abs(y) > 1) throw ApiException.BadParam(name, "each of x and y −1 … 1");
            return (GamepadState.Axis(x), GamepadState.Axis(y));
        }

        private static double StickValue(int v) => v < 0 ? v / 511.0 : v / 512.0;

        private JsonObject PadState(WorldRunner w, GamepadNode pad)
        {
            var s = pad.Input;
            var f = pad.Feedback;
            var held = new List<string>();
            foreach (var b in PadButtons.Take(10)) if (s.Pressed(b.Mask)) held.Add(b.Name);
            foreach (var d in PadDpad) if ((s.Dpad & d.Mask) != 0) held.Add(d.Name);
            foreach (var m in PadMisc.Take(4)) if ((s.MiscButtons & m.Mask) != 0) held.Add(m.Name);
            return new JsonObject
            {
                ["id"] = pad.Id,
                ["name"] = pad.Name,
                ["model"] = pad.Model.ToString(),
                ["powered"] = pad.PoweredOn,
                ["pairing"] = pad.PairingMode,
                ["paired_with"] = pad.Host?.Id,
                ["status"] = pad.StatusEnglish ?? pad.Status,
                ["throttle"] = J.N(s.Throttle / 1023.0),
                ["brake"] = J.N(s.Brake / 1023.0),
                ["left"] = new JsonArray(J.N(StickValue(s.AxisX)), J.N(StickValue(s.AxisY))),
                ["right"] = new JsonArray(J.N(StickValue(s.AxisRX)), J.N(StickValue(s.AxisRY))),
                ["buttons"] = J.Strs(held),
                ["lightbar"] = new JsonArray(f.Red, f.Green, f.Blue),
                ["player_leds"] = f.PlayerLeds,
                ["rumble"] = new JsonObject { ["weak"] = f.WeakMotor, ["strong"] = f.StrongMotor, ["on"] = f.Rumbling(w.Time) },
            };
        }
    }
}
