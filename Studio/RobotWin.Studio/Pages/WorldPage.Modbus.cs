using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>[modbus] The remote I/O module's panel: where it listens, who is connected, its inputs and outputs.</summary>
    public partial class WorldPage
    {
        private void ModbusStatus(WorldObject o, ModbusReading? device, StringBuilder sb)
        {
            if (device == null)
            {
                var p = ParamsOf(o);
                string bind = p.TryGetValue("bind", out var b) && !string.IsNullOrWhiteSpace(b) ? b : "127.0.0.1";
                string port = p.TryGetValue("port", out var pt) && !string.IsNullOrWhiteSpace(pt) ? pt : "5020";
                string unit = p.TryGetValue("unit", out var u) && !string.IsNullOrWhiteSpace(u) ? u : "1";
                if (p.TryGetValue("bus", out var bus) && bus.Trim() == "rtu")
                {
                    // [rtu] the serial header
                    string baud = p.TryGetValue("baud", out var bd) && !string.IsNullOrWhiteSpace(bd) ? bd : "9600";
                    string format = p.TryGetValue("format", out var fm) && !string.IsNullOrWhiteSpace(fm) ? fm : "8E1";
                    sb.AppendLine($"Modbus RTU : {baud} baud {format} · adres {unit}");
                    sb.Append("Simülasyon durdu");
                    return;
                }

                sb.AppendLine($"Adres      : {bind}:{port} · birim {unit}");
                sb.Append("Simülasyon durdu");
                return;
            }

            if (device.Serial is { } rtu)
            {
                sb.AppendLine($"Modbus RTU : {rtu.Baud:0} baud {rtu.Format} · adres {device.Unit}");
                sb.AppendLine($"Yanıt      : {rtu.Answered} · CRC hatası {rtu.CrcErrors} · bozuk karakter {rtu.CharacterErrors}");
            }
            else
            {
                var server = device.Server;
                sb.AppendLine($"Adres      : {device.Bind}:{server?.Port ?? device.Port} · birim {device.Unit}" + (server == null ? " · açılamadı" : string.Empty));
                sb.AppendLine($"Bağlı      : {server?.Clients ?? 0} istemci");
            }
            string inputs = string.Concat(device.Inputs.Select(x => x ? '1' : '0')), outputs = string.Concat(device.Outputs.Select(x => x ? '1' : '0'));
            string ai = string.Join(" ", device.AnalogIn.Select(v => v.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture)));
            string ao = string.Join(" ", device.AnalogOut.Select(v => double.IsNaN(v) ? "—" : v.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture)));
            sb.AppendLine($"DI1–DI8    : {inputs}");
            sb.AppendLine($"DO1–DO8    : {outputs}");
            sb.AppendLine($"AI1–AI4    : {ai} V");
            sb.AppendLine($"AO1–AO2    : {ao} V");
            sb.Append($"İstek      : {device.Requests} · yazma {device.Writes}");
        }
    }
}
