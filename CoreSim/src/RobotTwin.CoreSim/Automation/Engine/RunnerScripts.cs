using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sdk;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] The scripts and the air of a run in this process.</summary>
    internal sealed class RunnerScripts : IEngineScripts
    {
        private readonly WorldSdkRuntime _sdk;

        public RunnerScripts(WorldSdkRuntime sdk) => _sdk = sdk;

        public double AirDensity => _sdk.AirDensity;
        public IReadOnlyList<Vec3> WindAt(IReadOnlyList<Vec3> points) => points.Select(_sdk.WindAt).ToList();
        public AeroReadout? AirOn(string objectId) => _sdk.Readout(objectId);

        public IReadOnlyList<(string Name, double Value)> Published(string prefix, int most) =>
            _sdk.Published.Where(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Take(most).Select(kv => (kv.Key, kv.Value)).ToList();

        public IReadOnlyList<SdkRunnerStatus> Status => _sdk.Status;
    }
}
