using System.Collections.Generic;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;

namespace RobotTwin.CoreSim.Automation
{
    // [per-surec] What an engine answers with (IEngine): values taken at one moment, nothing in them follows the run.

    /// <summary>A part's body in the heat network: °C, W made in it, m/s of air over it; its material, that material's state and how much of its stiffness is left (0–1).</summary>
    public sealed record PartHeat(double TemperatureC, double HeatW, double AirSpeed, string Material, string State, double Stiffness, double GlassTransition);

    /// <summary>A living hinge's band: rad, strains as fractions, folds and the share of its life used.</summary>
    public sealed record HingeReading(bool Broken, string? BrokenBy, double Angle, double SetAngle, double Strain, double PeakStrain, double Cycles, double Damage);

    /// <summary>A control surface's rod and servo: rad, N·m, N.</summary>
    public sealed record LinkageReading(double Horn, double Command, double ServoLoad, double StallTorque, double RodForce, bool BlownBack);

    /// <summary>A cable as a rope: N at its ends and in its wire, what each end holds against, the wire's own strength, and how far each plug has slid out of its socket (m).</summary>
    public sealed record CableReading(bool Broken, bool AttachedA, bool AttachedB, double TensionA, double TensionB, double Pull, double PullOutForce, double PlasticStrain, double YieldForce, double BreakingForce, double SlidA, double SlidB);

    /// <summary>A liquid body: its particles and their spacing (m), the most it is pressed together, whether it lies still.</summary>
    public sealed record LiquidReading(int Particles, double Spacing, double MaxCompression, bool Asleep, int Substeps);

    // ---------------------------------------------------------------- what is drawn

    /// <summary>A body as it moves: m, m/s, kg; whether it can move at all.</summary>
    public sealed record BodyReading(Vec3 Centre, Vec3 Velocity, double Mass, bool Moves);

    /// <summary>A cloth's particles, <paramref name="Nx"/> by <paramref name="Ny"/>, three numbers each (m).</summary>
    public sealed record SheetReading(int Nx, int Ny, float[] Xyz);

    /// <summary>A liquid's particles, three numbers each (m, m/s), its kind and their spacing (m).</summary>
    public sealed record LiquidParticles(string ObjectId, string Kind, double Spacing, float[] Positions, float[] Velocities);

    /// <summary>A puff of vapour: m, kg/m³ over the room's, 0–1 across its middle, °C.</summary>
    public readonly record struct PuffReading(Vec3 Position, double Radius, string Species, double VapourDensity, double MistDensity, double Opacity, double Temperature);

    /// <summary>What blows out of a vessel's nozzle and what the nozzle does meanwhile: m, m/s, kg/s, N.</summary>
    public sealed record JetReading(
        Vec3 At, Vec3 Direction, Vec3 NozzleVelocity, double ExitDiameter, double MassFlow, double ExitVelocity, double Thrust, double SmokeRate, bool Hot, bool Water);

    /// <summary>A shape bodies touch with, in its body's frame.</summary>
    public sealed record ShapeReading(ShapeKind Kind, Vec3 HalfExtents, double Radius, double HalfHeight, IReadOnlyList<Vec3> Vertices);

    /// <summary>A body's shape: one, or the convex pieces a hollow one was cut into (<paramref name="Cut"/>).</summary>
    public sealed record CollisionReading(string BodyId, bool Fixed, bool Cut, IReadOnlyList<ShapeReading> Shapes, Vec3 Position, Quat Orientation);

    /// <summary>A part pulled by hand: where it is held, where that point is wanted (m) and the force on it (N).</summary>
    public sealed record PullReading(string ObjectId, Vec3 Point, Vec3 Target, Vec3 Force);

    // ---------------------------------------------------------------- what the run tells of its work

    /// <summary>How the mechanics step (s): theirs, the longest substep allowed; with adaptive steps the last one's finest and coarsest and the largest error a body was left with (m/s).</summary>
    public sealed record StepReading(double Step, double MaxSubstep, bool Adaptive, double Finest, double Coarsest, double Error);

    // ---------------------------------------------------------------- the cell's machines

    /// <summary>A robot arm: its controller's state, its axes as measured (rad / m) and each drive's load (0–1).</summary>
    public sealed record ArmReading(
        ArmModel Model, ArmState State, string Fault, int Cycles, double LastCycleTime, int PalletIndex, int PalletCount, double Override,
        (double Ratio, int Axis, double Slowed) Torque, double PayloadKg, Transform3 ToolFrame, Transform3 Tcp, IReadOnlyList<double> Measured,
        IReadOnlyList<double> Reference, IReadOnlyList<double> JointLoad, (int Line, string Text)? Instruction, string PathWarning,
        IReadOnlyList<bool> DigitalIn, IReadOnlyList<bool> DigitalOut, bool SafetyOk, ToolReading? Tool);

    /// <summary>A gripper or a suction cup: kPa of vacuum, N, m; what is blown for it in normal litres.</summary>
    public sealed record ToolReading(
        bool IsVacuum, bool Ejector, string? AirSource, double VacuumTarget, double AirUsed, bool Command, bool Holding, bool Touching,
        double Pressure, double HoldForce, double Load, double CupTravel, double FingerTravel, double Stroke);

    /// <summary>A conveyor: its belt, its photocell and how many of its parts are in the scene.</summary>
    public sealed record ConveyorReading(bool Running, bool SensorOn, int Parts);

    /// <summary>A light curtain: how many beams it has and how many are cut.</summary>
    public sealed record CurtainReading(bool Blocked, int Beams, int Cut);

    /// <summary>A photoelectric sensor: what it sees, its output, how far its light got (m; NaN: nothing met).</summary>
    public sealed record PhotoReading(bool Present, bool Output, double Distance);

    /// <summary>A limit switch: its contact and its roller's travel (m).</summary>
    public sealed record LimitReading(bool Pressed, double Travel);

    /// <summary>A compressor and its tank: Pa, the share of the time its motor ran, normal litres in and out.</summary>
    public sealed record CompressorReading(double Pressure, bool Running, double Duty, int Starts, double AirPumped, double AirDrawn, double Air = 101325)
    {
        /// <summary>[hava-basinci] What the tank's gauge shows (Pa): over the air it stands in.</summary>
        public double Gauge => Pressure - Air;
    }

    /// <summary>A pneumatic cylinder or rotary table: Pa, m or rad, m/s, N, normal litres.</summary>
    public sealed record CylinderReading(
        bool Energised, bool Rotary, double TableAngle, double Position, double Speed, bool Extended, bool Retracted, bool SingleActing, double SpringForce,
        double PressureA, double PressureB, double Force, double SupplyPressure, string? Source, bool Bistable, double AirUsed, double Air = 101325)
    {
        /// <summary>[hava-basinci] What the gauges on its ports and its supply show (Pa): over the air it stands in.</summary>
        public double GaugeA => PressureA - Air;

        public double GaugeB => PressureB - Air;

        public double GaugeSupply => SupplyPressure - Air;
    }

    /// <summary>A hydraulic unit: Pa, m³/s, W, °C.</summary>
    public sealed record HydraulicUnitReading(double Pressure, double ActiveRelief, bool Running, double PumpFlow, double ReliefFlow, double MotorWatts, double OilTemperature);

    /// <summary>A hydraulic cylinder: its valve (−1, 0, 1), Pa, m, m/s, N, m³/s.</summary>
    public sealed record HydraulicCylinderReading(int Spool, double Position, double Speed, bool Extended, bool Retracted, double PressureA, double PressureB, double Force, double Flow, string? Unit);

    /// <summary>A PLC: its program's state, its inputs and outputs, its watched variables and where its station's time goes.</summary>
    public sealed record PlcReading(
        bool Built, StError? Error, string? Fault, string? FaultEnglish, long Scans, double ScanMicros,
        (string Bind, int Port, long Requests)? Modbus, (string Bind, int Port, int Tags)? OpcUa,
        IReadOnlyList<bool> Inputs, IReadOnlyList<bool> Outputs, PlcStation? Station, IReadOnlyList<(string Name, string Value)> Watch)
    {
        public bool Running => Built && Fault == null;
    }

    /// <summary>A station's steps: the one it is in and for how long (s), its cycles, and the step it spends longest in.</summary>
    public sealed record PlcStation(double Step, double InStep, int Cycles, double MeanCycle, double LastCycle, (double Step, double Share, double Mean)? Longest);

    /// <summary>A Modbus module: where it listens or its serial line, its inputs and outputs, its analog values in volts.</summary>
    public sealed record ModbusReading(
        string Bind, int Port, int Unit, (int Port, int Clients)? Server, (double Baud, string Format, long Answered, long CrcErrors, long CharacterErrors)? Serial,
        IReadOnlyList<bool> Inputs, IReadOnlyList<bool> Outputs, IReadOnlyList<double> AnalogIn, IReadOnlyList<double> AnalogOut, long Requests, long Writes);
}
