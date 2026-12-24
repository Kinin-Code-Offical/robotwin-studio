using System.Collections.Generic;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What a run tells of its own work, for the performance indicator, the benches and the checks (<see cref="IEngine.Telemetry"/>).</summary>
    public interface IEngineTelemetry
    {
        /// <summary>The seconds and bytes each part of the physics has taken so far: a copy.</summary>
        PhysicsTimes Times { get; }

        StepReading Step { get; }

        /// <summary>Every liquid by its name, those the run made too.</summary>
        IReadOnlyList<(string Name, LiquidReading Liquid)> Liquids { get; }

        /// <summary>What the cables took since the world was built (s), and what laying them at the start took (ms).</summary>
        double CableSeconds { get; }

        (double Exits, double Routes, double Laying, double Relaxing) CableStart { get; }

        /// <summary>How often the thermal views were cast, and how often only for what had moved.</summary>
        (int All, int InPart) ViewCasts { get; }

        /// <summary>The bodies' steps beside the circuit: their ticks on each processor.</summary>
        IReadOnlyList<long> BodiesTicksByProcessor();

        /// <summary>Whether a step of the bodies is under way beside the circuit.</summary>
        bool StepUnderWay { get; }

        /// <summary>[split] In how many parts the circuit is solved, and how often two had to be joined again; none: no circuit.</summary>
        (int Parts, int Rejoins) CircuitParts { get; }

        /// <summary>The fastest body's speed (m/s).</summary>
        double TopSpeed { get; }

        /// <summary>What the run stands at, each value by its bits: two runs that did the same give the same.</summary>
        SortedDictionary<string, long> Digest();

        /// <summary>The bodies, liquids and cables as they stand and what the checks find in them, as text for a developer.</summary>
        string Report();
    }
}
