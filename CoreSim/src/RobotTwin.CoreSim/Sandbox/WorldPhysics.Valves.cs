using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-aktuator] A direct-acting solenoid valve for liquids: its coil (a copper resistance in the circuit, drawing less as
    /// it warms) pulls the plunger in above 70 % of its rated voltage and lets it go under 30 % (a solenoid holds at less than
    /// it needs to pull in); normally closed, or open. In the world its body is the seat in the passage it sits in: shut, it
    /// holds the liquid as any wall does; open, the liquid passes through it, as fast as the passage lets it (an orifice's
    /// √(2gh) and its contraction, the particles' own).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A solenoid's pull-in and drop-out voltages, as fractions of its rated voltage.</summary>
        public const double PullIn = 0.7, DropOut = 0.3;

        private sealed class ValveUnit
        {
            public Resistor Coil = null!;
            public SceneBody Seat = null!;
            public string ObjectId = string.Empty;
            public bool NormallyOpen, Energised, Open;
            public double Rated;
        }

        private readonly List<ValveUnit> _valves = new List<ValveUnit>();

        private void BuildValves(WorldDocument world)
        {
            foreach (var o in world.Objects)
            {
                if (!string.Equals(o.PartId, "solenoid-valve", StringComparison.OrdinalIgnoreCase) || !_items.TryGetValue(o.Id, out var it)) continue;
                if (_circuit?.ComponentRef(o.Id) is not { } r) continue;
                var coil = _circuit.Compiled.DevicesOf(r).OfType<Resistor>().FirstOrDefault();
                if (coil == null) continue;
                var p = ParamsOf(o);
                var v = new ValveUnit
                {
                    Coil = coil, Seat = it.Body, ObjectId = o.Id, Rated = Math.Max(0.1, Read(p, "voltage", 12)),
                    NormallyOpen = p.TryGetValue("normally", out var n) && n.Trim().Equals("NO", StringComparison.OrdinalIgnoreCase)
                };
                _valves.Add(v);
                Seat(v, v.NormallyOpen);
            }
        }

        /// <summary>The coils pull in or let go; a valve that opens lets the liquids through its seat, one that shuts holds them.</summary>
        private void StepValves()
        {
            foreach (var v in _valves)
            {
                double volts = Math.Abs(v.Coil.Voltage);
                v.Energised = v.Energised ? volts >= DropOut * v.Rated : volts >= PullIn * v.Rated;
                bool open = v.NormallyOpen ? !v.Energised : v.Energised;
                if (open != v.Open) Seat(v, open);
            }
        }

        private void Seat(ValveUnit v, bool open)
        {
            v.Open = open;
            foreach (var l in _liquids)
            {
                if (open) (l.Body.Ignore ??= new HashSet<SceneBody>()).Add(v.Seat);
                else l.Body.Ignore?.Remove(v.Seat);
            }
        }

        /// <summary>Whether a solenoid valve is open now (null when the object is no valve).</summary>
        public bool? ValveOpen(string objectId) => _valves.FirstOrDefault(v => string.Equals(v.ObjectId, objectId, StringComparison.OrdinalIgnoreCase))?.Open;
    }
}
