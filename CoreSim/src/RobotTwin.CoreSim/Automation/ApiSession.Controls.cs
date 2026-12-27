using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [elle-isletme] A run's parts worked by hand through the API, in a circuit, a vehicle and a world alike: a button pressed, a knob
    /// turned, the light on a photoresistor of a bare circuit (docs/gelistirici/tasarim/elle-isletme-api.md).
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddControlMethods()
        {
            AddRepairMethod();
            AddDiagnoseMethod();
            AddCircuitEnergyMethod();   // [devre-enerjisi]
            AddCircuitSuppliesMethod();   // [besleme-api]
            Add("control.list", "→ [{id, name?, part, kind: button|switch|plug|knob|temperature|light|distance|level|load, value, unit?, min?, max?, quantity?, model?}] — what of the run is worked by hand: a button (value: pressed), "
                + "a switch (value: closed), a computer's USB cable (value: plugged in; pulled out, its board has neither its 5 V nor its serial port), a knob (0 … 1); in a circuit or a vehicle, where nothing of the run gives it, also what a thermistor, a photoresistor, a distance sensor or an analog module sees and the load on a motor", p =>
            {
                return new JsonArray(R.Hands().Select(h => (JsonNode)ControlJson(h)).ToArray());
            });
            Add("control.set", "{id, value: bool | number (in its unit)} → its row of control.list — works it: a button pressed (true) or let go, a switch closed or opened, a USB cable plugged in or pulled out, a knob turned, a sensor given its light, temperature or distance. It stays so until "
                + "the next (an action of sim.step too: {method: \"control.set\", params: {id, value}})", p =>
            {
                var h = ControlOf(J.ReqStr(p, "id"));
                double value = ControlValue(h.Hand, J.Get(p, "value"));
                R.Work(h.Id, h.Hand, value);
                if (!R.DryRun) _inputs.Note(R.Time, InputEvent.Control, R.ShortRef(h.Id), value);   // [api-girdi-oynat]
                return ControlJson(h);
            });
            // [d9-6] a button, switch or emergency stop worked by hand, as a click on it does (and kept so); [elle-isletme] in every run, on a board too
            Add("switch.set", "{id, closed: bool} → {id, closed} — a button, a switch or an emergency stop by its contact (an emergency stop pressed: closed=false); control.set works it by its cap", p =>
            {
                var h = ControlOf(J.ReqStr(p, "id"));
                bool closed = J.Get(p, "closed") is { } c ? (bool)c : throw ApiException.BadParam("closed", "true or false");
                if (!h.Hand.TwoState) throw ApiException.BadParam("id", "it has no contacts to work by hand (a button, a switch or an emergency stop); control.set gives it its " + h.Hand.Kind);
                double value = closed == (h.Hand.Closed == h.Hand.Value > 0.5) ? 1 : 0;
                R.Work(h.Id, h.Hand, value);
                _inputs.Note(R.Time, InputEvent.Control, R.ShortRef(h.Id), value);   // [api-girdi-oynat]
                return new JsonObject { ["id"] = R.ShortRef(h.Id), ["closed"] = h.Hand.Closed };
            });
            Add("switch.get", "{id} → {id, closed} — a part's contact, a relay's and a limit switch's too", p =>
            {
                string id = R.PartRef(J.ReqStr(p, "id"));
                if (R.HandOf(id, out _) is { } h && h.Hand.Closed is { } worked) return new JsonObject { ["id"] = R.ShortRef(h.Id), ["closed"] = worked };
                bool closed = R.ContactOf(id) ?? throw (R.Designators.Contains(id, StringComparer.OrdinalIgnoreCase) ? ApiException.BadParam("id", "it has no contacts") : ApiException.Missing("part", id, R.Designators));
                return new JsonObject { ["id"] = R.ShortRef(id), ["closed"] = closed };
            });
        }

        /// <summary>[parca-degistir] New parts in place of the damaged ones.</summary>
        private void AddRepairMethod()
        {
            Add("circuit.repair", "{ref?: \"O3\" | \"O1/R2\" | refdes} → {repaired: [ids]} — puts new parts in for the damaged ones of the running circuit, vehicle or world (a burnt resistor, a blown fuse, "
                + "a relay's contacts, a meter's fuse), or for the one named; one that is whole stays. What burnt it is still there: circuit.diagnose tells it", p =>
            {
                string? key = J.Str(p, "ref");
                var parts = R.DamagedParts;
                if (key != null)
                {
                    string id = R.PartRef(key);
                    parts = R.Designators.Where(d => string.Equals(d, id, StringComparison.OrdinalIgnoreCase)).Take(1).ToList();
                    if (parts.Count == 0) throw ApiException.Missing("part", key, R.Designators.Select(R.ShortRef));
                }

                var repaired = new JsonArray();
                foreach (string id in parts)
                {
                    if (!R.PutInNew(id)) continue;
                    _inputs.Note(R.Time, InputEvent.Repair, R.ShortRef(id));   // [api-girdi-oynat]
                    repaired.Add(R.ShortRef(id));
                }

                return new JsonObject { ["repaired"] = repaired };
            });
        }

        private static string ObjectOf(string partRef) => partRef.IndexOf('/') is var cut && cut > 0 ? partRef.Substring(0, cut) : partRef;

        private (string Id, PartDefinition Part, HandWorked Hand) ControlOf(string key)
        {
            string id = R.PartRef(key);
            if (R.HandOf(id, out string? why) is { } h) return h;
            var hands = R.Hands().Select(x => R.ShortRef(x.Id));
            throw why != null ? ApiException.BadParam("id", "'" + ApiException.Shown(key) + "' is not worked by hand: " + why + " (control.list tells what is)") : ApiException.Missing("control", key, hands);
        }

        private static double ControlValue(HandWorked hand, JsonNode? sent)
        {
            string state = hand.Kind == HandWorked.Button ? "true (pressed) or false (let go)" : hand.Kind == HandWorked.Plug ? "true (plugged in) or false (pulled out)" : "true (closed) or false (open)";
            if (hand.TwoState) return sent is JsonValue v && v.TryGetValue(out bool on) ? on ? 1 : 0 : throw ApiException.BadParam("value", state);
            string within = string.Format(CultureInfo.InvariantCulture, "a number, {0} … {1}{2}", hand.Min, hand.Max, hand.Unit.Length > 0 ? " " + hand.Unit : string.Empty);
            if (sent == null || sent.GetValueKind() != JsonValueKind.Number) throw ApiException.BadParam("value", within);
            double value = sent.GetValue<double>();
            return value >= hand.Min && value <= hand.Max ? value : throw ApiException.BadParam("value", within);
        }

        private JsonObject ControlJson((string Id, PartDefinition Part, HandWorked Hand) h)
        {
            var o = new JsonObject { ["id"] = R.ShortRef(h.Id) };
            if (R is WorldRunner w && w.World.Find(ObjectOf(h.Id)) is { } thing) o["name"] = thing.Name;
            (o["part"], o["kind"]) = (h.Part.Id, h.Hand.Kind);
            if (h.Hand.TwoState) o["value"] = h.Hand.Value > 0.5;
            else
            {
                o["value"] = J.N(h.Hand.Value);
                if (h.Hand.Unit.Length > 0) o["unit"] = h.Hand.Unit;
                (o["min"], o["max"]) = (h.Hand.Min, h.Hand.Max);
            }

            if (h.Hand.Quantity.Length > 0) o["quantity"] = h.Hand.Quantity;
            if (h.Hand.Model.Length > 0) o["model"] = h.Hand.Model;
            return o;
        }
    }
}
