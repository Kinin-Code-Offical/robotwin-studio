using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Firmware.Devices;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>What a run's displays show, read as text and dots instead of from a picture.</summary>
    public sealed partial class ApiSession
    {
        private void AddDisplayMethods() =>
            Add("display.read", "{display?, rows=false} → {displays[{ref, name?, kind: graphic|character, width, height, powered, light, lit, version, text?[], rows?[]}]} — what each display shows now (display: one of them, by its object, name or designator): lit: how many dots are on; light: a panel's contrast or a backlight, 0–1; text: a character display's lines; rows: the dots, a string of # and . a row; version changes when the picture does", p =>
            {
                string? asked = J.Str(p, "display");
                bool rows = J.Bool(p, "rows", false);
                string? only = asked == null ? null : R is WorldRunner w ? w.PartRef(asked) : asked;
                var displays = new JsonArray();
                foreach (var (r, device) in R.I2cDeviceMap.OrderBy(d => d.Key, StringComparer.Ordinal))
                {
                    if ((only != null && !string.Equals(r, only, StringComparison.OrdinalIgnoreCase)) || DisplayFrame.Of(device) is not { } frame) continue;
                    var o = new JsonObject { ["ref"] = r };
                    if (R is WorldRunner world && world.World.Find(r.Split('/')[0]) is { } it) o["name"] = it.Name;
                    o["kind"] = frame.Kind.ToString().ToLowerInvariant();
                    o["width"] = frame.Width;
                    o["height"] = frame.Height;
                    o["powered"] = ((Firmware.ISuppliedDevice)device).Supplied;
                    o["light"] = J.N(frame.Light);
                    o["lit"] = frame.Dots.Count(d => d != 0);
                    o["version"] = frame.Version;
                    if (device is Pcf8574Lcd lcd) o["text"] = J.Strs(Enumerable.Range(0, lcd.Rows).Select(i => lcd.DisplayOn ? lcd.Line(i).TrimEnd() : string.Empty));
                    if (rows) o["rows"] = J.Strs(Enumerable.Range(0, frame.Height).Select(y => new string(Enumerable.Range(0, frame.Width).Select(x => frame[x, y] ? '#' : '.').ToArray())));
                    displays.Add(o);
                }

                if (asked != null && displays.Count == 0) throw new ApiException(ApiException.NotFound, $"No display '{asked}' on a board's I2C bus");
                return new JsonObject { ["displays"] = displays };
            });
    }
}
