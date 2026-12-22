using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox.Radio;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-radyo] What is on the air of a world, as the app's radio panel lists it: every radio with its state and its traffic,
    /// the links that are up with their signal, and the servers behind the router with what happened on them. What changes is told
    /// by the radio_ events.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddRadioMethods() =>
            Add("radio.list", "{} → {nodes[{id, name, kind: esp32|pico_w|gamepad|access_point|beacon|bt_module, on, state, mac, channel, sent_per_s, received_per_s, lost, network? {ssid, status: connecting|connected|not_found|refused|lost, ip, rssi_dbm}}], links[{a, b, tech: wifi|ble|bluetooth, rssi_dbm, distance_m}], servers[{id, name, ip, mqtt_clients, mqtt_published, http_requests, ntp_requests, log[]}]} — the radios of the world, the links that are up and the servers behind the router (log: the last 20 lines); what changes comes as the events radio_connected, radio_lost, radio_failed and radio_info", _ =>
            {
                var w = WorldOnly("radio.list");
                var nodes = new JsonArray();
                var links = new JsonArray();
                var servers = new JsonArray();
                if (w.Radio is { } radio)
                {
                    foreach (var n in radio.Nodes) nodes.Add(RadioJson(radio, n));
                    foreach (var l in radio.Links())
                        links.Add(new JsonObject
                        {
                            ["a"] = l.A.Id, ["b"] = l.B.Id, ["tech"] = l.Tech.ToString().ToLowerInvariant(),
                            ["rssi_dbm"] = J.N(l.RssiDbm), ["distance_m"] = J.N((l.A.Position() - l.B.Position()).Length),
                        });
                    foreach (var s in radio.Servers)
                        servers.Add(new JsonObject
                        {
                            ["id"] = s.Id, ["name"] = s.Name, ["ip"] = RadioMedium.FormatIp(s.Ip),
                            ["mqtt_clients"] = s.Broker.Clients.Count, ["mqtt_published"] = s.Broker.Published,
                            ["http_requests"] = s.HttpRequests, ["ntp_requests"] = s.NtpRequests, ["log"] = J.Strs(s.LogTail(20, english: true)),
                        });
                }

                return new JsonObject { ["nodes"] = nodes, ["links"] = links, ["servers"] = servers };
            });

        private static JsonObject RadioJson(RadioMedium radio, RadioNode n)
        {
            bool bluetooth = n.Kind is RadioNodeKind.Gamepad or RadioNodeKind.Beacon or RadioNodeKind.BtModule;
            var o = new JsonObject
            {
                ["id"] = n.Id, ["name"] = n.Name, ["kind"] = SnakeCase(n.Kind.ToString()), ["on"] = n is GamepadNode pad ? pad.PoweredOn : n.IsOn(),
                ["state"] = n.StatusEnglish ?? n.Status, ["mac"] = bluetooth ? n.BluetoothMacText : n.MacText, ["channel"] = n.Channel,
                ["sent_per_s"] = J.N(n.Stats.TxRate(radio.Time)), ["received_per_s"] = J.N(n.Stats.RxRate(radio.Time)), ["lost"] = n.Stats.LostPackets,
            };
            if (n is Esp32RadioNode { StaSsid: { } ssid } board)
            {
                bool up = board.StaStatus == 3;
                o["network"] = new JsonObject
                {
                    ["ssid"] = ssid,
                    ["status"] = board.StaStatus switch { 1 => "not_found", 3 => "connected", 4 => "refused", 5 => "lost", _ => "connecting" },
                    ["ip"] = up ? RadioMedium.FormatIp(board.StaIp) : null, ["rssi_dbm"] = up ? J.N(radio.StationRssi(board)) : null,
                };
            }

            return o;
        }
    }
}
