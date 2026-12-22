using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-ir] A world's infrared remotes with their keys pressed by the API as a finger presses them in the app: the key's NEC
    /// frame goes out on the 38 kHz carrier, and every receiver that sees the remote puts it on its pin for its board to read.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>The keys' names here, in the order of <see cref="WorldRadio.RemoteKeys"/> (whose labels are signs and words of the remote's own face).</summary>
        private static readonly string[] IrKeyNames =
        {
            "ch-", "ch", "ch+", "prev", "next", "play", "vol-", "vol+", "eq", "0", "100+", "200+", "1", "2", "3", "4", "5", "6", "7", "8", "9",
        };

        private static IEnumerable<(string Name, byte Command)> IrKeys => IrKeyNames.Zip(WorldRadio.RemoteKeys, (name, key) => (name, key.Command));

        private void AddIrMethods()
        {
            Add("ir.list", "{} → {remotes[{id, name, address}], receivers[{id, name, powered, active}], keys{name: command}} — the world's infrared remotes, the receiver modules (active: one sees a carrier now) and the remote's keys with their NEC commands", _ =>
            {
                var w = WorldOnly("ir.list");
                return new JsonObject
                {
                    ["remotes"] = new JsonArray(Remotes(w).Select(e => (JsonNode)new JsonObject { ["id"] = e.Id, ["name"] = e.Name, ["address"] = (int)AddressOf(w, e) }).ToArray()),
                    ["receivers"] = new JsonArray((w.Radio?.Ir.Receivers ?? new List<IrReceiver>()).Select(r => (JsonNode)new JsonObject
                    {
                        ["id"] = r.Id, ["name"] = r.Name, ["powered"] = r.IsPowered(), ["active"] = r.Active,
                    }).ToArray()),
                    ["keys"] = new JsonObject(IrKeys.Select(k => new KeyValuePair<string, JsonNode?>(k.Name, (int)k.Command))),
                };
            });
            Add("ir.send", "{id?, key? (a name of ir.list's keys: play, vol+, 5 …), command? (0…255, instead of key)} → {id, address, command, start_s, end_s, seen_by[{id, name, signal, powered}]} — presses a remote's key: its NEC frame goes out in the coming steps, after the remote's last one (a frame every 108 ms); seen_by: the receivers it reaches as they stand now (signal 1: just readable)", p =>
            {
                var w = WorldOnly("ir.send");
                var remote = RemoteOf(w, J.Str(p, "id"));
                int? command = J.Int(p, "command", 0, 255);
                if (J.Str(p, "key") is { } key)
                {
                    if (command != null) throw ApiException.BadParam("command", "give key or command, not both");
                    var hit = IrKeys.Where(k => string.Equals(k.Name, key.Trim(), StringComparison.OrdinalIgnoreCase)).Select(k => (int?)k.Command).FirstOrDefault()
                        ?? WorldRadio.RemoteKeys.Where(k => string.Equals(k.Label, key.Trim(), StringComparison.OrdinalIgnoreCase)).Select(k => (int?)k.Command).FirstOrDefault();
                    command = hit ?? throw ApiException.UnknownName("key", key, IrKeyNames, "key", "unknown_key");
                }

                if (command is not { } code) throw ApiException.BadParam("key", "give a key's name (ir.list lists them) or a command");
                byte address = AddressOf(w, remote);
                var ir = w.Radio!.Ir;
                var (start, end) = ir.PressKey(remote, w.Time, address, (byte)code);
                _inputs.Note(w.Time, InputEvent.Ir, remote.Id, code);
                return new JsonObject
                {
                    ["id"] = remote.Id, ["address"] = (int)address, ["command"] = code, ["start_s"] = J.N(start), ["end_s"] = J.N(end),
                    ["seen_by"] = new JsonArray(ir.Receivers.Select(r => (Receiver: r, Signal: ir.Signal(remote, r))).Where(x => x.Signal >= 1).Select(x => (JsonNode)new JsonObject
                    {
                        ["id"] = x.Receiver.Id, ["name"] = x.Receiver.Name, ["signal"] = J.N(x.Signal), ["powered"] = x.Receiver.IsPowered(),
                    }).ToArray()),
                };
            });
        }

        /// <summary>The remotes: an IR LED on a board is driven by its program, not by a key.</summary>
        private static IEnumerable<IrEmitter> Remotes(WorldRunner w) => w.Radio?.Ir.Emitters.Where(e => e.LiveCarrier == null) ?? Enumerable.Empty<IrEmitter>();

        private static byte AddressOf(WorldRunner w, IrEmitter remote) =>
            WorldRadio.ParseByte(w.World.Find(remote.Id) is { } o && o.Parameters.TryGetValue("address", out var a) ? a : null);

        private IrEmitter RemoteOf(WorldRunner w, string? key)
        {
            var remotes = Remotes(w).ToList();
            if (key == null)
            {
                if (remotes.Count == 1) return remotes[0];
                if (remotes.Count == 0) throw ApiException.Missing("remote", "(none in this world)");
                throw ApiException.BadParam("id", "the world has " + remotes.Count + " remotes: " + string.Join(", ", remotes.Select(x => x.Name)));
            }

            string id = ObjectId(key);
            return remotes.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.BadParam("id", "it is not an infrared remote" + (remotes.Count > 0 ? " (the world's: " + string.Join(", ", remotes.Select(x => x.Name)) + ")" : string.Empty));
        }
    }
}
