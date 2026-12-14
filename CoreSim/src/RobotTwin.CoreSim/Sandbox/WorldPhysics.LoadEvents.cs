using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yuk-tetik] The events the timed loads wait for (<see cref="LoadTrigger"/>), looked for before each step in what the last
    /// one left: its contacts over the whole of it (a touch shorter than a step counts), who is inside the trigger zones, the
    /// circuit's voltages, what broke. A load starts in the step after its event, for a pin in the step that takes it past its level
    /// (the circuit goes before the bodies).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Parts have to be apart this long (s) before they can meet anew: a resting part's contact comes and goes within milliseconds.</summary>
        private const double ApartToMeet = 0.01;

        private readonly List<ContactSample> _eventContacts = new List<ContactSample>();
        private readonly HashSet<string> _broke = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>When the event a load waits for happened (s); null while it waits, and for a load that waits for none.</summary>
        public double? TimedLoadEventAt(string id)
        {
            foreach (var r in _timedLoads)
                if (string.Equals(r.Load.Id, id, StringComparison.OrdinalIgnoreCase)) return r.Load.When == null ? null : r.Fired;
            return null;
        }

        /// <summary>What the loads that wait need kept over the next steps: the contacts of a whole step, and what breaks.</summary>
        private void KeepForLoadEvents()
        {
            if (_timedLoads.Any(r => r.Load.When?.Event == LoadEvent.Contact)) Scene.KeepStepContacts = true;
            Scene.Reported = _timedLoads.Any(r => r.Load.When?.Event == LoadEvent.Break)
                ? e =>
                {
                    if (e.Kind is PhysicsEventKind.BodyBroken or PhysicsEventKind.JointBroken) _broke.Add(e.Source);
                }
                : null;
            if (Scene.Reported == null) _broke.Clear();
        }

        private void WatchLoadEvents()
        {
            bool read = false;
            double now = Scene.Time;
            foreach (var r in _timedLoads)
            {
                if (r.Load.When is not { } when) continue;
                bool waits = !r.Load.Off && (r.Item != null || r.Load.OfWorld || r.Joint != null) && (r.Fired == null || when.Again && now >= r.Fired.Value + r.Load.End - 1e-9);
                if (when.Event == LoadEvent.Contact && !read)
                {
                    read = true;
                    _eventContacts.Clear();
                    LastStepContacts(_eventContacts);
                }

                if (Happened(r, when, now) && waits) r.Fired = now;
            }

            _broke.Clear();
        }

        /// <summary>Whether what a load waits for has just happened; looked at in every step, so that what went on while the load acted is not new afterwards.</summary>
        private bool Happened(RunningLoad r, LoadTrigger when, double now)
        {
            switch (when.Event)
            {
                case LoadEvent.Contact:
                {
                    bool meets = ForceBetween(when.Of ?? r.Load.Target, when.With) is var f && f > 0 && f >= when.Level;
                    bool anew = meets && (r.MetAt is not { } last || now - last > ApartToMeet);
                    if (meets) r.MetAt = now;
                    return anew;
                }
                case LoadEvent.Enter:
                case LoadEvent.Exit:
                {
                    var inside = new HashSet<string>(TriggerOccupants(when.With!), StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrEmpty(when.Of)) inside.RemoveWhere(id => !string.Equals(id, when.Of, StringComparison.OrdinalIgnoreCase));
                    bool told = when.Event == LoadEvent.Enter ? inside.Any(id => r.Inside?.Contains(id) != true) : r.Inside?.Any(id => !inside.Contains(id)) == true;
                    r.Inside = inside;
                    return told;
                }
                case LoadEvent.Above:
                case LoadEvent.Below:
                {
                    if (PinVoltage(when.Pin!) is not { } v) return false;
                    bool past = when.Event == LoadEvent.Above ? v > when.Level : v < when.Level, anew = past && !r.Past;
                    r.Past = past;
                    return anew;
                }
                default:
                    return _broke.Contains(when.Of ?? r.Load.Target);
            }
        }

        /// <summary>The contact force of the last step between a part and another, "world" for the ground, or anything (N).</summary>
        private double ForceBetween(string of, string? with)
        {
            var sum = Vec3.Zero;
            double any = 0;
            foreach (var c in _eventContacts)
            {
                string? a = IdOfBody(c.A), b = IdOfBody(c.B);
                bool first = string.Equals(a, of, StringComparison.OrdinalIgnoreCase);
                if (!first && !string.Equals(b, of, StringComparison.OrdinalIgnoreCase)) continue;
                string? other = first ? b : a;
                if (string.Equals(other, of, StringComparison.OrdinalIgnoreCase)) continue;   // (its own pieces or solids)
                if (string.IsNullOrEmpty(with)) any += c.ForceOnA.Length;
                else if (string.Equals(other, with, StringComparison.OrdinalIgnoreCase)) sum += first ? c.ForceOnA : -c.ForceOnA;
            }

            return string.IsNullOrEmpty(with) ? any : sum.Length;
        }

        /// <summary>A pin's ("object:pin", the object by its id or name) or a net's voltage in the world's circuit after the last step; null when there is none.</summary>
        private double? PinVoltage(string pin)
        {
            if (_stepSim is not { } sim || _circuit == null) return null;
            int colon = pin.LastIndexOf(':');
            if (colon > 0)
            {
                string key = pin.Substring(0, colon);
                string? id = _items.TryGetValue(key, out var it) ? it.Object.Id : _items.Values.FirstOrDefault(i => string.Equals(i.Object.Name, key, StringComparison.OrdinalIgnoreCase))?.Object.Id;
                double v = _circuit.Voltage(sim, new CableEnd { ObjectId = id ?? key, Pin = pin.Substring(colon + 1) });
                if (!double.IsNaN(v)) return v;
            }

            return sim.Circuit.TryGetNode(pin, out int node) ? sim.NodeVoltage(node) : (double?)null;
        }
    }
}
