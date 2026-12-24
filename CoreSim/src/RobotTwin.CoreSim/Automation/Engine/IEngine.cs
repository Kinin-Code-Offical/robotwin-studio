using System.Collections.Generic;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [per-surec] All an app may ask of a running world and tell it (docs/gelistirici/tasarim/ayri-surec-motor.md, step 2). What crosses is
    /// a value or a part of the design: no object of the engine's own comes out, so the same calls can be answered from another process.
    /// </summary>
    public interface IEngine : IWorldState
    {
        IEngineArms Arms { get; }
        IEnginePlcs Plcs { get; }
        IEngineCircuit Circuit { get; }

        /// <summary>Null: nothing in the world is on the air.</summary>
        IEngineRadio? Radio { get; }

        /// <summary>Its sensors, cameras and sound.</summary>
        IEngineSensing? Sensing { get; }

        /// <summary>Its behaviours, scripts and force fields, and the air.</summary>
        IEngineScripts? Scripts { get; }

        /// <summary>What a scene draws of it.</summary>
        IEngineView View { get; }

        /// <summary>What it tells of its own work.</summary>
        IEngineTelemetry Telemetry { get; }

        // ---------------------------------------------------------------- what the run was built with

        /// <summary>[d19-9] The typed values the run could not use as they are and what it used for them.</summary>
        IReadOnlyList<string> InputIssues { get; }

        IReadOnlyList<ConsistencyIssue> LockedJoints();

        /// <summary>What does not fit in the world's shells as it stands now.</summary>
        IReadOnlyList<ShellFitIssue> ShellFit();

        // ---------------------------------------------------------------- joints, drives and switches

        bool SetJointTarget(string jointId, double value);
        (double Target, double Now)? JointDriveState(string jointId);

        /// <summary>Holds a servo at an angle in its firmware's place; null gives it back.</summary>
        void HoldServo(string objectId, double? degrees);

        bool ServoHeld(string objectId);
        (double Load, double SpeedA, double SpeedB)? CouplingState(string id);
        double? BearingState(string jointId);
        (double Load, double Position)? SpringState(string jointId);
        double HubSpeed(string objectId);
        (double Rpm, double Thrust, double Torque, double Power)? PropReadout(string objectId);
        (double Normal, double Traction, bool Contact)? RollerReadout(string objectId);

        /// <summary>Whether a switch part conducts; null for what is not one.</summary>
        bool? SwitchState(string objectId);

        /// <summary>Throws a launch or power switch; false for what is not one.</summary>
        bool SetSwitch(string objectId, bool closed);

        // ---------------------------------------------------------------- loads and breaking

        void SetTimedLoads(IEnumerable<TimedLoad>? loads);
        int TimedLoadCount { get; }

        /// <summary>When a load that waits for an event began (s); null before.</summary>
        double? TimedLoadEventAt(string id);

        /// <summary>What a load does now: N, N·m, where, and how much of its value is on (−1 … 1); null when it is not on.</summary>
        (Vec3 Force, Vec3 Torque, Vec3 Point, double Level)? TimedLoadNow(string id);

        /// <summary>A load's value now, in its unit, along the world's axes; null when it is not on.</summary>
        Vec3? TimedLoadValue(string id);

        /// <summary>Takes hold of an object at a point of the world; false when it cannot move. One pull at a time.</summary>
        bool BeginPull(string objectId, Vec3 point);

        void MovePull(Vec3 target);

        /// <summary>Lets go: the pull as a timed load, its force as it was; null when nothing was pulled.</summary>
        TimedLoad? EndPull();

        PullReading? Pull { get; }

        /// <summary>Whether what is struck hard enough breaks, from now on.</summary>
        void SetFracture(bool on);

        FlexReading? FlexStateOf(string objectId);
        IReadOnlyList<HingeReading> LivingHingesOf(string objectId);

        /// <summary>The objects inside a trigger volume.</summary>
        IReadOnlyList<string> TriggerOccupants(string triggerId);

        // ---------------------------------------------------------------- heat, gas, liquid, air

        double TemperatureOf(string objectId);
        double TemperatureAtLocal(string objectId, Vec3 objectLocal);

        /// <summary>A part's body in the heat network; null for what is not in it.</summary>
        PartHeat? HeatOf(string objectId);

        IReadOnlyList<(string Label, double T)> PartTemperatures(string objectId);
        IReadOnlyList<(string OtherId, string OtherPart, double ConductanceWK, double FlowW)> HeatLinksOf(string objectId);
        double HeatSourcePower(string objectId);
        GasReadout? GasOf(string objectId);
        LiquidReading? LiquidOf(string objectId);

        /// <summary>What a liquid's tap has let out (m³).</summary>
        double LiquidSourceEmitted(string objectId);

        /// <summary>A control surface's angle (°).</summary>
        double WingDeflection(string objectId);

        /// <summary>The air's force on a wing (N); null for what is not one.</summary>
        double? WingForce(string objectId);

        LinkageReading? LinkageOf(string wingId);

        /// <summary>A body's parachute: how far it is open (0–1), where it is tied and which way it pulls (world), its canopy (m).</summary>
        (bool Deployed, double Open, Vec3 Attach, Vec3 Pull, double Diameter)? ParachuteOf(string objectId);

        // ---------------------------------------------------------------- cables and machines

        CableReading? CableOf(string cableId);

        /// <summary>Whether each plug of a cable is still in its pin; true for a cable that is no rope.</summary>
        (bool A, bool B) PlugState(string cableId);

        ToolReading? ToolOf(string objectId);
        ConveyorReading? ConveyorOf(string objectId);

        /// <summary>Starts or stops a conveyor's belt; false for what is not one.</summary>
        bool SetConveyor(string objectId, bool running);

        /// <summary>Someone reaches through a light curtain for so long (s).</summary>
        void InterruptCurtain(string objectId, double seconds);

        CurtainReading? CurtainOf(string objectId);
        PhotoReading? PhotoOf(string objectId);
        LimitReading? LimitOf(string objectId);
        CompressorReading? CompressorOf(string objectId);
        CylinderReading? CylinderOf(string objectId);
        HydraulicUnitReading? HydraulicUnitOf(string objectId);
        HydraulicCylinderReading? HydraulicCylinderOf(string objectId);
        ModbusReading? ModbusOf(string objectId);
    }

    /// <summary>[per-surec] A running world's robot arms: their state and their pendant's keys. A key on what is not an arm does nothing.</summary>
    public interface IEngineArms
    {
        ArmReading? Of(string objectId);

        /// <summary>Starts the program, or goes on with one that is paused or was stopped by the safety input.</summary>
        void Start(string objectId);

        void Pause(string objectId);
        void Step(string objectId);
        void Stop(string objectId);
        void Reset(string objectId);
        void SetLoop(string objectId, bool on);

        /// <summary>The speed override, 0–1.</summary>
        void SetOverride(string objectId, double share);

        void SetTool(string objectId, bool close);
        void JogJoint(string objectId, int joint, double delta);
        void JogCartesian(string objectId, Vec3 delta, double turn);
        void MoveJ(string objectId, IReadOnlyList<double> joints, double speed);

        /// <summary>Loads a program with its taught points; not while one runs.</summary>
        void Load(string objectId, string program, string points);
    }

    /// <summary>[per-surec] A running world's PLCs: their state, their variables and their programs.</summary>
    public interface IEnginePlcs
    {
        PlcReading? Of(string objectId);

        /// <summary>A variable as a number; NaN for one the program does not have.</summary>
        double Read(string objectId, string variable);

        /// <summary>Sets a variable; false for one tied to an input or not there, null when the PLC has no program.</summary>
        bool? Write(string objectId, string variable, double value);

        /// <summary>From STOP to RUN with its variables as at the start.</summary>
        void Restart(string objectId);

        // A program that does not build is not loaded: the PLC goes on with the one it has.
        IReadOnlyList<StError> Load(string objectId, string structuredText);
        IReadOnlyList<StError> Load(string objectId, LdProgram ladder);
        IReadOnlyList<StError> Load(string objectId, FbdProgram blocks);

        /// <summary>[panel-pencere] The operator panel's alarms as the run itself has them. These three wait for no step.</summary>
        PanelAlarmsReading Alarms { get; }

        /// <summary>The operator has seen the occurrence of that number, or every one with null.</summary>
        void AcknowledgeAlarms(long? number);

        /// <summary>The panel's alarms were changed while it runs; those that stay keep what came of them.</summary>
        void WatchAlarms(IReadOnlyList<PanelAlarm> alarms);
    }
}
