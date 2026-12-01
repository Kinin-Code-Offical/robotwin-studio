using System;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [u8] Where a failure came from, the same for the app's run and a headless or API run: a part of the circuit that
    /// burnt or broke, a cable, a machine or a PLC (STOP, a fault, a program that did not build), the mechanics (a joint or
    /// a part that broke or came off), a vehicle, or the solver that could not go on.
    /// </summary>
    public enum FaultArea
    {
        Circuit,
        Cable,
        Machine,
        Mechanics,
        Vehicle,
        Solver
    }

    public static class FaultAreas
    {
        /// <summary>The area's key in the API's events and status ("circuit", "cable", "machine", "mechanics", "vehicle", "solver").</summary>
        public static string Key(FaultArea area) => area switch
        {
            FaultArea.Circuit => "circuit",
            FaultArea.Cable => "cable",
            FaultArea.Machine => "machine",
            FaultArea.Mechanics => "mechanics",
            FaultArea.Vehicle => "vehicle",
            _ => "solver"
        };

        /// <summary>The area's name in the interface.</summary>
        public static string Name(FaultArea area) => area switch
        {
            FaultArea.Circuit => "Devre",
            FaultArea.Cable => "Kablo",
            FaultArea.Machine => "Makine",
            FaultArea.Mechanics => "Mekanik",
            FaultArea.Vehicle => "Taşıt",
            _ => "Simülasyon çözücüsü"
        };

        /// <summary>A circuit device's failure: a cable's own device ("cable:…") or a part's.</summary>
        public static FaultArea OfDevice(string deviceId) =>
            deviceId.StartsWith("cable:", StringComparison.Ordinal) ? FaultArea.Cable : FaultArea.Circuit;

        /// <summary>Something of the physics that broke: a cable ("cable:…") or the mechanics.</summary>
        public static FaultArea OfPhysics(string source) =>
            source.StartsWith("cable:", StringComparison.Ordinal) ? FaultArea.Cable : FaultArea.Mechanics;
    }
}
