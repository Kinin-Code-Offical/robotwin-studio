using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [analysis] The world's machines and fluid power as channels ("Makineler/&lt;name&gt;"): pneumatic and hydraulic
    /// cylinders (position, speed, chamber pressures, force, air or oil flow, valve), compressors and hydraulic units (tank
    /// or line pressure, pump and relief flow, motor, oil temperature), grippers and vacuum cups, conveyors, light curtains,
    /// photoelectric sensors, limit switches, PLCs (step, scan time), robot arms (axis angles), pressure vessels (pressure,
    /// temperature, thrust, mass flow) and wings (airspeed, angle of attack, lift coefficient, force, stall). Everything
    /// the live panels show is recorded, plotted and exported with the rest of the run.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private readonly List<(Channel Ch, Func<double> Read)> _machines = new List<(Channel, Func<double>)>();

        private void DiscoverMachines()
        {
            var ph = _runner.Physics;
            if (ph == null) return;
            // one list with the automation API (Sandbox/MachineQuantities.cs): what the render records is what a script reads
            foreach (var q in MachineQuantities.Of(ph, _runner.World))
            {
                string name = string.IsNullOrWhiteSpace(q.Object.Name) ? q.Object.Id : q.Object.Name;
                var quantity = q;
                _machines.Add((_store.Get("machine/" + q.Object.Id + "/" + q.Key, name + " · " + q.Label, q.Unit, "Makineler/" + name), quantity.Read));
            }
        }

        private readonly HashSet<string> _spawnSeen = new HashSet<string>(System.StringComparer.Ordinal);

        private void SampleMachines()
        {
            foreach (var (ch, read) in _machines) _store.Set(ch, read());

            // parts a feeder brings in during the run (cartons on a conveyor): their pose and size from when they appear, NaN
            // after they are taken away, so the render shows them as they came and went
            var ph = _runner.Physics;
            if (ph == null) return;
            foreach (var s in ph.SpawnedParts)
            {
                string id = s.Id, g = "Sahne/Gelen parçalar";
                var sp = s;
                if (_spawnSeen.Add(id))
                {
                    foreach (var (key, unit, read) in new (string, string, System.Func<double>)[]
                             {
                                 ("px", "m", () => sp.Body.Position.X), ("py", "m", () => sp.Body.Position.Y), ("pz", "m", () => sp.Body.Position.Z),
                                 ("qw", "", () => sp.Body.Orientation.W), ("qx", "", () => sp.Body.Orientation.X), ("qy", "", () => sp.Body.Orientation.Y),
                                 ("qz", "", () => sp.Body.Orientation.Z), ("sx", "m", () => sp.Size.X), ("sy", "m", () => sp.Size.Y), ("sz", "m", () => sp.Size.Z)
                             })
                        _spawnChannels.Add((sp, _store.Get("spawn/" + id + "/" + key, id + " · " + key, unit, g), read));
                }
            }

            var alive = new HashSet<SpawnedPart>(ph.SpawnedParts);
            foreach (var (part, ch, read) in _spawnChannels)
                if (alive.Contains(part)) _store.Set(ch, read());
        }

        private readonly List<(SpawnedPart Part, Channel Ch, System.Func<double> Read)> _spawnChannels = new List<(SpawnedPart, Channel, System.Func<double>)>();
    }
}
