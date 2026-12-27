using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-aktuator] A direct-acting solenoid valve for liquids: its coil (<see cref="ValveCoil"/>: copper that draws less as
    /// it warms, and an inductance) pulls the plunger in and lets it go by its current (a solenoid holds at less than
    /// it needs to pull in); normally closed, or open. In the world its body is the seat in the passage it sits in: shut, it
    /// holds the liquid as any wall does; open, the liquid passes through it, as fast as the passage lets it (an orifice's
    /// √(2gh) and its contraction, the particles' own).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class ValveUnit
        {
            public Coil Coil = null!;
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
                var coil = _circuit.Compiled.DevicesOf(r).OfType<Coil>().FirstOrDefault();
                if (coil == null) continue;
                var p = ParamsOf(o);
                var v = new ValveUnit
                {
                    Coil = coil, Seat = it.Body, ObjectId = o.Id, Rated = Math.Max(1e-3, Read(p, "current", 0.25)),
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
                v.Energised = ValveCoil.Holds(v.Coil, v.Rated, v.Energised);   // [valf-bobini] by its current: a coil switched off throws its voltage up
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
