using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What an app reads of a run's circuit (<see cref="IEngine.Circuit"/>): its parts by the world's objects they stand in.</summary>
    public interface IEngineCircuit
    {
        /// <summary>How many boards run a program.</summary>
        int ProgrammedBoards { get; }

        /// <summary>A component object's servo or motor; null for what is not one.</summary>
        ServoReading? ServoOf(string objectId);

        MotorReading? MotorOf(string objectId);

        /// <summary>A board's pin by its name, the board by its object's name or id, or its designator (none: the world's only board); null: no such one.</summary>
        PinReading? PinOf(string? board, string pin);

        /// <summary>What an object's parts really are where they differ from their data sheets (a clone, a drawn tolerance).</summary>
        IReadOnlyList<ToleranceDraw> DrawsOf(string objectId);

        /// <summary>How far an object's real current may be from the model's (a fraction): its widest part's, and why.</summary>
        (double Fraction, string Reason) CurrentSpreadOf(string objectId);

        /// <summary>
        /// What a display shows when that is not picture <paramref name="seen"/> any more: a component object's own (<paramref name="part"/>
        /// empty), or the part of a designed board by its designator; null: still the same, or no display.
        /// </summary>
        DisplayFrame? DisplayOf(string objectId, string part, int seen);

        /// <summary>
        /// [bas-isik] Writes the colours the lamps of a component's model shine in (sRGB, black for dark) into <paramref name="colours"/>, in
        /// the order of their names; false while all are dark.
        /// </summary>
        bool LampsOf(string objectId, IReadOnlyList<string> lamps, (byte R, byte G, byte B)[] colours);

        /// <summary>[supply] The run's power report as it stands: each part's supply, one line each; empty: nothing is watched.</summary>
        IReadOnlyList<string> SupplyReport();
    }

    /// <summary>A servo: degrees (its target NaN: no pulse came), s, A.</summary>
    public sealed record ServoReading(double AngleDeg, double TargetDeg, double PulseWidth, double Current);

    /// <summary>A DC motor at its output shaft: rpm, A, V, N·m, its winding's °C.</summary>
    public sealed record MotorReading(double Rpm, double Current, double Voltage, double Torque, double WindingC);

    /// <summary>A board's pin: V, its level and mode, A, Hz and the share of the time it is on (NaN: no PWM); whether a hand holds it.</summary>
    public sealed record PinReading(double Voltage, bool Level, string Mode, double Current, double PwmFrequency, double PwmDuty, bool Overridden);
}
