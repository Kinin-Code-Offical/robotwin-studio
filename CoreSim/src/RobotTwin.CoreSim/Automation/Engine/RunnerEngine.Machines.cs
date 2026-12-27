using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] The cell's machines as values, and the commands of its arms and PLCs.</summary>
    public sealed partial class RunnerEngine : IEngineArms, IEnginePlcs
    {
        public IEngineArms Arms => this;
        public IEnginePlcs Plcs => this;

        // ---------------------------------------------------------------- tools and sensors

        public ToolReading? ToolOf(string objectId) => _world.ToolOf(objectId) is { } tool ? Read(tool) : null;

        private static ToolReading Read(MachineTool t) => new ToolReading(
            t.IsVacuum, t.Ejector, t.AirSource?.Object.Name, t.VacuumTarget, t.AirUsed, t.Command, t.Holding, t.HeldBody != null,
            t.Pressure, t.HoldForce, t.Load, t.CupTravel, t.FingerTravel.Sum(), t.TotalStroke);

        public bool SetConveyor(string objectId, bool running)
        {
            if (_world.ConveyorOf(objectId) is not { } belt) return false;
            belt.SetRunning(running);
            return true;
        }

        public void InterruptCurtain(string objectId, double seconds) => _world.InterruptCurtain(objectId, seconds);

        public ConveyorReading? ConveyorOf(string objectId) => _world.ConveyorOf(objectId) is { } c
            ? new ConveyorReading(c.Running, c.SensorOn, _world.SpawnedParts.Count(s => s.Source == objectId)) : null;

        public CurtainReading? CurtainOf(string objectId) => _world.CurtainOf(objectId) is { } c
            ? new CurtainReading(c.Blocked, c.Beams.Count, c.Beams.Count(b => b.Cut)) : null;

        public PhotoReading? PhotoOf(string objectId) => _world.PhotoOf(objectId) is { } p ? new PhotoReading(p.Present, p.Output, p.Distance) : null;
        public LimitReading? LimitOf(string objectId) => _world.LimitOf(objectId) is { } l ? new LimitReading(l.Pressed, l.Travel) : null;

        // ---------------------------------------------------------------- air and oil

        public CompressorReading? CompressorOf(string objectId) => _world.CompressorOf(objectId) is { } c
            ? new CompressorReading(c.Pressure, c.Running, c.Seconds > 0 ? c.RunSeconds / c.Seconds : 0, c.Starts, c.AirPumped, c.AirDrawn, _world.AirPressure) : null;

        public CylinderReading? CylinderOf(string objectId) => _world.CylinderOf(objectId) is { } c
            ? new CylinderReading(c.Energised, c.Rotary, c.TableAngle, c.Position, c.Speed, c.Extended, c.Retracted, c.SingleActing, c.SpringForce,
                c.PressureA, c.PressureB, c.Force, c.SupplyPressure, c.Source?.Object.Name, c.Bistable, c.AirUsed, _world.AirPressure) : null;

        public HydraulicUnitReading? HydraulicUnitOf(string objectId) => _world.HydraulicUnitOf(objectId) is { } u
            ? new HydraulicUnitReading(u.Pressure, u.ActiveRelief, u.Running, u.PumpFlow, u.ReliefFlow, u.MotorWatts, u.OilTemperature) : null;

        public HydraulicCylinderReading? HydraulicCylinderOf(string objectId) => _world.HydraulicCylinderOf(objectId) is { } c
            ? new HydraulicCylinderReading(c.Spool, c.Position, c.Speed, c.Extended, c.Retracted, c.PressureA, c.PressureB, c.Force, c.Flow, c.Unit?.Object.Name) : null;

        // ---------------------------------------------------------------- Modbus

        public ModbusReading? ModbusOf(string objectId)
        {
            if (_world.ModbusDevices.FirstOrDefault(d => d.Object.Id == objectId) is not { } device) return null;
            var image = device.Image;
            var server = _run.Modbus?.Servers.FirstOrDefault(s => s.Units.ContainsValue(image));
            bool[] inputs, outputs;
            double[] analog;
            long requests, writes;
            lock (image.Gate)   // a client's request comes on the server's own thread
            {
                inputs = image.DiscreteInputs.ToArray();
                outputs = image.Coils.ToArray();
                analog = image.InputRegisters.Skip(1).Take(4).Select(mv => mv / 1000.0).ToArray();
                requests = image.Requests;
                writes = image.Writes;
            }

            return new ModbusReading(device.Bind, device.Port, device.Unit, server == null ? null : (server.Port, server.Clients),
                device.Rtu is { } rtu ? (rtu.Line.Baud, rtu.Line.Format.ToString(), rtu.Answered, rtu.CrcErrors, rtu.CharacterErrors) : null,
                inputs, outputs, analog, new[] { WorldPhysics.AnalogOutputVolts(device, 0), WorldPhysics.AnalogOutputVolts(device, 1) }, requests, writes);
        }

        // ---------------------------------------------------------------- robot arms

        private ArmController? Controller(string objectId) => _world.ArmOf(objectId)?.Controller;

        ArmReading? IEngineArms.Of(string objectId)
        {
            if (_world.ArmOf(objectId) is not { } arm) return null;
            var c = arm.Controller;
            return new ArmReading(arm.Model, c.State, c.FaultText, c.CycleCount, c.LastCycleTime, c.PalletIndex, c.PalletCount, c.Override, c.LastTorque,
                c.PayloadKg, c.Tool, c.TcpMeasured, arm.Measured, c.Reference.ToArray(), c.JointLoad.ToArray(),
                c.CurrentInstruction is { } i ? (i.Line, i.Text) : null, c.PathWarning, c.DigitalIn.ToArray(), c.DigitalOut.ToArray(), c.SafetyOk,
                arm.Tool is { } tool ? Read(tool) : null);
        }

        void IEngineArms.Start(string objectId)
        {
            if (Controller(objectId) is not { } c) return;
            if (c.State == ArmState.Paused || c.State == ArmState.SafetyStop) c.Resume();
            else c.Start();
        }

        void IEngineArms.Pause(string objectId) => Controller(objectId)?.Pause();
        void IEngineArms.Step(string objectId) => Controller(objectId)?.Step();
        void IEngineArms.Stop(string objectId) => Controller(objectId)?.Stop();
        void IEngineArms.Reset(string objectId) => Controller(objectId)?.Reset();
        void IEngineArms.SetTool(string objectId, bool close) => Controller(objectId)?.SetTool(close);
        void IEngineArms.JogJoint(string objectId, int joint, double delta) => Controller(objectId)?.JogJoint(joint, delta);
        void IEngineArms.JogCartesian(string objectId, Vec3 delta, double turn) => Controller(objectId)?.JogCartesian(delta, turn);
        void IEngineArms.MoveJ(string objectId, IReadOnlyList<double> joints, double speed) => Controller(objectId)?.MoveJ(joints, speed);

        void IEngineArms.SetLoop(string objectId, bool on)
        {
            if (Controller(objectId) is { } c) c.Loop = on;
        }

        void IEngineArms.SetOverride(string objectId, double share)
        {
            if (Controller(objectId) is { } c) c.Override = share;
        }

        void IEngineArms.Load(string objectId, string program, string points)
        {
            if (_world.ArmOf(objectId) is { } arm && arm.Controller.State != ArmState.Running) arm.Controller.Load(ArmProgram.Parse(program, points, arm.Model));
        }

        // ---------------------------------------------------------------- PLCs

        PlcReading? IEnginePlcs.Of(string objectId)
        {
            if (_world.PlcOf(objectId) is not { } plc) return null;
            var error = plc.Errors.Count > 0 ? plc.Errors[0] : null;
            if (plc.Program is not { } p)
                return new PlcReading(false, error, null, null, 0, plc.ScanMicros, null, null, Array.Empty<bool>(), Array.Empty<bool>(), null, Array.Empty<(string, string)>());
            return new PlcReading(true, error, p.Fault, p.FaultEnglish, p.Scans, plc.ScanMicros,
                plc.Modbus is { } mb ? (mb.Bind, mb.Port, mb.Image.Requests) : null,
                plc.OpcUa is { } ua ? (ua.Bind, ua.Port, ua.Tags.Count) : null,
                p.Inputs.Take(8).ToArray(), p.Outputs.Take(8).ToArray(), StationOf(plc),
                p.Watch.Where(w => !w.Name.StartsWith("%", StringComparison.Ordinal)).Take(16).Select(w => (p.Spelled(w.Name), w.Value)).ToList());
        }

        private PlcStation? StationOf(MachinePlc plc)
        {
            if (double.IsNaN(plc.CurrentStep)) return null;
            (double, double, double)? longest = null;
            double total = plc.Steps.Values.Sum(v => v.Seconds);
            if (total > 0)
            {
                var worst = plc.Steps.OrderByDescending(kv => kv.Value.Seconds).First();
                longest = (worst.Key, worst.Value.Seconds / total, worst.Value.Seconds / Math.Max(1, worst.Value.Visits));
            }

            return new PlcStation(plc.CurrentStep, _world.Scene.Time - plc.StepSince, plc.Cycles.Count,
                plc.Cycles.Count > 0 ? plc.Cycles.Average() : 0, plc.Cycles.Count > 0 ? plc.Cycles[plc.Cycles.Count - 1] : 0, longest);
        }

        double IEnginePlcs.Read(string objectId, string variable) => _world.PlcOf(objectId)?.Program?.Read(variable) ?? double.NaN;
        bool? IEnginePlcs.Write(string objectId, string variable, double value) => _world.PlcOf(objectId)?.Program?.Write(variable, value);
        void IEnginePlcs.Restart(string objectId) => _world.RestartPlc(objectId);
        IReadOnlyList<StError> IEnginePlcs.Load(string objectId, string structuredText) => _world.LoadPlcProgram(objectId, structuredText);
        IReadOnlyList<StError> IEnginePlcs.Load(string objectId, LdProgram ladder) => _world.LoadPlcLadder(objectId, ladder);
        IReadOnlyList<StError> IEnginePlcs.Load(string objectId, FbdProgram blocks) => _world.LoadPlcFbd(objectId, blocks);
        PanelAlarmsReading IEnginePlcs.Alarms => _world.PanelAlarms.Read();
        void IEnginePlcs.AcknowledgeAlarms(long? number) => _world.PanelAlarms.Acknowledge(number, _world.Scene.Time);
        void IEnginePlcs.WatchAlarms(IReadOnlyList<PanelAlarm> alarms) => _world.WatchPanelAlarms(alarms);
    }
}
