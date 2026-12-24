using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] The circuit of a run in this process.</summary>
    internal sealed class RunnerCircuit : IEngineCircuit
    {
        private readonly WorldRunner _run;

        public RunnerCircuit(WorldRunner run) => _run = run;

        private WorldCircuit? Circuit => _run.Circuit;

        public int ProgrammedBoards => Circuit?.Programmables.Count ?? 0;

        public ServoReading? ServoOf(string objectId) =>
            DeviceOf<Servo>(objectId) is { } s ? new ServoReading(s.AngleDeg, s.TargetAngleDeg, s.PulseWidth, s.SupplyCurrent) : null;

        public MotorReading? MotorOf(string objectId) =>
            DeviceOf<DcMotor>(objectId) is { } m ? new MotorReading(m.OutputRpm, m.Current, m.Voltage, m.OutputTorque, m.Thermal.TemperatureC) : null;

        private T? DeviceOf<T>(string objectId) where T : class =>
            Circuit?.ComponentRef(objectId) is { } r ? Circuit.Compiled.DevicesOf(r).OfType<T>().FirstOrDefault() : null;

        public PinReading? PinOf(string? board, string pin)
        {
            if (Circuit is not { } circuit) return null;
            bool Is(string? name) => string.Equals(name, board, StringComparison.OrdinalIgnoreCase);
            var boards = circuit.Programmables;
            var b = board == null
                ? boards.Count == 1 ? boards[0] : null
                : boards.FirstOrDefault(p => Is(p.RefDes) || Is(p.ObjectId) || Is(_run.World.Find(p.ObjectId)?.Name) || p.RefDes.EndsWith("/" + board, StringComparison.OrdinalIgnoreCase));
            if (b == null) return null;
            var dev = circuit.Compiled.Device<DigitalPin>(b.RefDes + "." + pin) ?? circuit.Compiled.Device<DigitalPin>(b.RefDes + "." + pin.ToUpperInvariant());
            return dev == null ? null : Observations.PinState(dev, _run.PinOverridden(dev));
        }

        public IReadOnlyList<ToleranceDraw> DrawsOf(string objectId) =>
            (Circuit?.Draws ?? Enumerable.Empty<KeyValuePair<string, List<ToleranceDraw>>>()).Where(kv => Of(objectId, kv.Key)).SelectMany(kv => kv.Value).ToList();

        public (double Fraction, string Reason) CurrentSpreadOf(string objectId)
        {
            (double Fraction, string Reason) widest = (0, string.Empty);
            if (Circuit is not { } circuit) return widest;
            foreach (var (part, id) in circuit.PartDefinitions)
            {
                if (!Of(objectId, part) || _run.Library.Find(id) is not { } def || !circuit.PartParameters.TryGetValue(part, out var p)) continue;
                var spread = ToleranceModel.CurrentSpread(def, p);
                if (spread.Fraction > widest.Fraction) widest = spread;
            }

            return widest;
        }

        private static bool Of(string objectId, string designator) => designator.StartsWith(WorldCircuit.Prefix(objectId), StringComparison.OrdinalIgnoreCase);

        public DisplayFrame? DisplayOf(string objectId, string part, int seen) =>
            (part.Length > 0 ? Circuit?.FullRefDes(objectId, part) : Circuit?.ComponentRef(objectId)) is { } r ? DisplayFrame.Of(_run.I2cDevice(r), seen) : null;

        public bool LampsOf(string objectId, IReadOnlyList<string> lamps, (byte R, byte G, byte B)[] colours)
        {
            if (_run.World.Find(objectId) is { } o) return _run.LampsOf(o, lamps, colours);
            Array.Clear(colours, 0, colours.Length);
            return false;
        }

        public IReadOnlyList<string> SupplyReport()
        {
            if (_run.Supply is not { } supply) return Array.Empty<string>();
            supply.Finish(_run.Time);
            return supply.Report();
        }
    }
}
