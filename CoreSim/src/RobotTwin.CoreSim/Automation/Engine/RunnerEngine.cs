using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [per-surec] The engine in the app's own process: answers from a <see cref="WorldRunner"/>'s world. Whoever calls it keeps the run
    /// still meanwhile, as with the world itself (the app holds the simulation's gate).
    /// </summary>
    public sealed partial class RunnerEngine : IEngine
    {
        private readonly WorldRunner _run;
        private readonly WorldPhysics _world;

        public RunnerEngine(WorldRunner run)
        {
            _run = run;
            _world = run.Physics ?? throw new InvalidOperationException("the run has no world");
            View = new PhysicsView(_world);
            Telemetry = new RunnerTelemetry(run, _world);
            Circuit = new RunnerCircuit(run);
            Radio = run.Radio is { } air ? new RunnerRadio(air) : null;
            Sensing = run.Sensing is { } sensing ? new RunnerSensing(run, sensing) : null;
            Scripts = _world.Sdk is { } sdk ? new RunnerScripts(sdk) : null;
        }

        public IEngineView View { get; }
        public IEngineTelemetry Telemetry { get; }
        public IEngineCircuit Circuit { get; }
        public IEngineRadio? Radio { get; }
        public IEngineSensing? Sensing { get; }
        public IEngineScripts? Scripts { get; }

        // ---------------------------------------------------------------- where things stand

        public (Vec3 Position, Quat Orientation)? PoseOf(string objectId) => _world.PoseOf(objectId);
        public (Vec3 Position, Quat Orientation, Vec3 Velocity, Vec3 AngularVelocity)? MotionOf(string objectId) => _world.MotionOf(objectId);
        public double PortAngle(string objectId) => _world.PortAngle(objectId);
        public (double Angle, double Speed)? PortMotion(string objectId) => _world.PortMotion(objectId);
        public double? JointValue(string jointId) => _world.JointValue(jointId);
        public ChainReading ChainOf(IReadOnlyCollection<string> objectIds) => _world.ChainOf(objectIds);

        // ---------------------------------------------------------------- what the run was built with

        public IReadOnlyList<string> InputIssues => _world.InputIssues.ToList();
        public IReadOnlyList<ConsistencyIssue> LockedJoints() => _world.LockedJoints();
        public IReadOnlyList<ShellFitIssue> ShellFit() => _world.ShellFit(_run.World);

        // ---------------------------------------------------------------- joints, drives and switches

        public bool SetJointTarget(string jointId, double value) => _world.SetJointTarget(jointId, value);
        public (double Target, double Now)? JointDriveState(string jointId) => _world.JointDriveState(jointId);
        public void HoldServo(string objectId, double? degrees) => _world.HoldServo(objectId, degrees);
        public bool ServoHeld(string objectId) => _world.HeldServos.Contains(objectId);
        public (double Load, double SpeedA, double SpeedB)? CouplingState(string id) => _world.CouplingState(id);
        public double? BearingState(string jointId) => _world.BearingState(jointId);
        public (double Load, double Position)? SpringState(string jointId) => _world.SpringState(jointId);
        public double HubSpeed(string objectId) => _world.HubSpeed(objectId);
        public (double Rpm, double Thrust, double Torque, double Power)? PropReadout(string objectId) => _world.PropReadout(objectId);
        public (double Normal, double Traction, bool Contact)? RollerReadout(string objectId) => _world.RollerReadout(objectId);
        public bool? SwitchState(string objectId) => _world.SwitchState(objectId);
        public bool SetSwitch(string objectId, bool closed) => _world.SetSwitch(objectId, closed);

        // ---------------------------------------------------------------- loads and breaking

        public void SetTimedLoads(IEnumerable<TimedLoad>? loads) => _world.SetTimedLoads(loads);
        public int TimedLoadCount => _world.TimedLoads.Count;
        public double? TimedLoadEventAt(string id) => _world.TimedLoadEventAt(id);
        public (Vec3 Force, Vec3 Torque, Vec3 Point, double Level)? TimedLoadNow(string id) => _world.TimedLoadNow(id);
        public Vec3? TimedLoadValue(string id) => _world.TimedLoadValue(id);
        public bool BeginPull(string objectId, Vec3 point) => _world.BeginPull(objectId, point);
        public void MovePull(Vec3 target) => _world.MovePull(target);
        public TimedLoad? EndPull() => _world.EndPull();
        public PullReading? Pull => _world.Pull is { } p ? new PullReading(p.ObjectId, p.Point, p.Target, p.Force) : null;
        public void SetFracture(bool on) => _world.Fracture = on;
        public FlexReading? FlexStateOf(string objectId) => _world.FlexStateOf(objectId);

        public IReadOnlyList<HingeReading> LivingHingesOf(string objectId) =>
            (_world.LivingHingesOf(objectId) ?? Array.Empty<LivingHinge>())
            .Select(h => new HingeReading(h.Broken, h.BrokenBy, h.Angle, h.SetAngle, h.Strain, h.PeakStrain, h.Cycles, h.Damage)).ToList();

        public IReadOnlyList<string> TriggerOccupants(string triggerId) => _world.TriggerOccupants(triggerId).ToList();

        // ---------------------------------------------------------------- heat, gas, liquid, air

        public double TemperatureOf(string objectId) => _world.TemperatureOf(objectId);
        public double TemperatureAtLocal(string objectId, Vec3 objectLocal) => _world.TemperatureAtLocal(objectId, objectLocal);

        public PartHeat? HeatOf(string objectId)
        {
            if (_world.MaterialOf(objectId) is not { } material) return null;
            double t = _world.TemperatureOf(objectId);
            return new PartHeat(t, _world.HeatOf(objectId), _world.AirSpeedOver(objectId), material.Name, _world.MaterialStateOf(objectId), material.ModulusFactor(t), material.GlassTransition);
        }

        public IReadOnlyList<(string Label, double T)> PartTemperatures(string objectId) => _world.PartTemperatures(objectId);
        public IReadOnlyList<(string OtherId, string OtherPart, double ConductanceWK, double FlowW)> HeatLinksOf(string objectId) => _world.HeatLinksOf(objectId);
        public double HeatSourcePower(string objectId) => _world.HeatSourcePower(objectId);
        public GasReadout? GasOf(string objectId) => _world.GasOf(objectId);

        public LiquidReading? LiquidOf(string objectId) => _world.Liquids.FirstOrDefault(l => l.Object.Id == objectId) is { } liquid ? Reading(liquid.Body) : null;
        internal static LiquidReading Reading(LiquidBody l) => new LiquidReading(l.Count, l.Spacing, l.MaxCompression, l.Asleep, l.LastSubsteps);

        public double LiquidSourceEmitted(string objectId) => _world.LiquidSourceEmitted(objectId);
        public double WingDeflection(string objectId) => _world.WingDeflection(objectId);
        public double? WingForce(string objectId) => _world.WingLoads(objectId)?.Force.Length;

        public LinkageReading? LinkageOf(string wingId) => _world.LinkageOf(wingId) is { } l
            ? new LinkageReading(l.Horn, l.Command, l.ServoLoad, l.StallTorque, l.RodForce, l.BlownBack) : null;

        public (bool Deployed, double Open, Vec3 Attach, Vec3 Pull, double Diameter)? ParachuteOf(string objectId) => _world.ParachuteOf(objectId);

        public (bool A, bool B) PlugState(string cableId) => _world.PlugState(cableId);

        public CableReading? CableOf(string cableId) => _world.RopeOf(cableId) is { } rope
            ? new CableReading(rope.Broken, rope.A.Attached, rope.B.Attached, rope.A.Tension, rope.B.Tension, rope.Pull, rope.PullOutForce, rope.PlasticStrain, rope.YieldForce, rope.BreakingForce, rope.A.Slid, rope.B.Slid) : null;
    }
}
