using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sdk;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What an app reads of a run's behaviours, scripts and force fields, and of the air they move in (<see cref="IEngine.Scripts"/>).</summary>
    public interface IEngineScripts
    {
        /// <summary>kg/m³.</summary>
        double AirDensity { get; }

        /// <summary>The wind at each of the points (m/s), in their order.</summary>
        IReadOnlyList<Vec3> WindAt(IReadOnlyList<Vec3> points);

        /// <summary>The air on an object and what the scripts push it with.</summary>
        AeroReadout? AirOn(string objectId);

        /// <summary>The first values the scripts publish under names that begin with <paramref name="prefix"/>.</summary>
        IReadOnlyList<(string Name, double Value)> Published(string prefix, int most);

        /// <summary>Each behaviour and field: whether it runs, its errors and what a step of it takes.</summary>
        IReadOnlyList<SdkRunnerStatus> Status { get; }
    }
}
