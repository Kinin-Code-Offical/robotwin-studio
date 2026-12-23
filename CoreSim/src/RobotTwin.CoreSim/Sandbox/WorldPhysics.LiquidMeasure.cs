using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [sivi-olcum] Measuring a liquid: how much of it a container holds (its mass, its volume at its temperature's density,
    /// and the volume its particles' cells make), how dense its inside particles are against its rest density (the solver's
    /// compression), and the flow through a measuring section (a disc anywhere): the particles crossing it each substep, from
    /// where they stood to where they stand (<see cref="LiquidGate"/>), signed along its normal, averaged over a window.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class LiquidSection
        {
            public Vec3 Centre, Normal;
            public double Radius, Total;
            public readonly Queue<(double Time, double Mass, double Volume)> Recent = new Queue<(double, double, double)>();
            public double RecentMass, RecentVolume;
            public readonly List<(LiquidBody Body, LiquidGate Gate)> Gates = new List<(LiquidBody, LiquidGate)>();

            /// <summary>[sivi-kesit-sayimi] The liquid's own count of what goes through; one that came to be since is counted from here on.</summary>
            public LiquidGate Through(LiquidBody liquid)
            {
                foreach (var (body, gate) in Gates)
                    if (ReferenceEquals(body, liquid)) return gate;
                var made = new LiquidGate(Centre, Normal, Radius);
                liquid.Watch(made);
                Gates.Add((liquid, made));
                return made;
            }
        }

        private readonly Dictionary<string, LiquidSection> _sections = new Dictionary<string, LiquidSection>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The span (s) a section's flow is averaged over.</summary>
        public const double SectionWindow = 0.1;

        /// <summary>[sivi-olcum] Sets (or moves) a measuring section: a disc at <paramref name="centre"/> across <paramref name="normal"/>, of <paramref name="radius"/> m.</summary>
        public void AddLiquidSection(string id, Vec3 centre, Vec3 normal, double radius)
        {
            double l = normal.Length;
            if (!(l > 0) || !(radius > 0)) throw new ArgumentException("a section needs a normal and a radius");
            RemoveLiquidSection(id);
            var s = _sections[id] = new LiquidSection { Centre = centre, Normal = normal / l, Radius = radius };
            foreach (var liquid in _liquids) s.Through(liquid.Body);
        }

        public bool RemoveLiquidSection(string id)
        {
            if (!_sections.TryGetValue(id, out var s)) return false;
            foreach (var (body, gate) in s.Gates) body.Unwatch(gate);
            return _sections.Remove(id);
        }

        /// <summary>[sivi-olcum] A section's flow along its normal over its window (kg/s, m³/s) and all that has crossed it (kg); null for none.</summary>
        public (double MassFlow, double VolumeFlow, double Total)? LiquidSectionFlow(string id)
        {
            if (!_sections.TryGetValue(id, out var s)) return null;
            double span = Math.Min(SectionWindow, Math.Max(Scene.Time, 1e-9));
            return (s.RecentMass / span, s.RecentVolume / span, s.Total);
        }

        private void MeasureLiquidSections()
        {
            if (_sections.Count == 0 || _liquids.Count == 0) return;
            double now = Scene.Time;
            foreach (var s in _sections.Values)
            {
                double mass = 0, volume = 0;
                foreach (var l in _liquids)
                {
                    double m = s.Through(l.Body).Take();
                    mass += m;
                    volume += m / l.Body.RestDensity;
                }

                s.Total += mass;
                s.Recent.Enqueue((now, mass, volume));
                s.RecentMass += mass;
                s.RecentVolume += volume;
                while (s.Recent.Count > 0 && s.Recent.Peek().Time <= now - SectionWindow)
                {
                    var old = s.Recent.Dequeue();
                    s.RecentMass -= old.Mass;
                    s.RecentVolume -= old.Volume;
                }
            }
        }

        /// <summary>
        /// [sivi-olcum] How much of a liquid a container holds: its mass (kg), its volume at the liquid's density at its
        /// temperature (m³), its particles and the volume their cells make (m³). Inside is within the container's own box (a
        /// tube's or a glass's bore and height); null when either is not in the world.
        /// </summary>
        public (double Mass, double Volume, int Particles, double CellVolume)? LiquidIn(string liquidId, string containerId)
        {
            var them = _liquids.FindAll(l => string.Equals((l.Of ?? l).Object.Id, liquidId, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Object.Id, liquidId, StringComparison.OrdinalIgnoreCase));   // [sivi-iki-boy] what of it came into another too
            if (them.Count == 0 || !_items.TryGetValue(containerId, out var c) || PoseOf(containerId) is not { } pose) return null;
            var (hx, hy, hz) = LocalHalfSizes(c);
            var o = c.Object;
            double wall = Param(o, "tube.wall", 0);
            bool tube = o.Shape == "cylinder" && wall > 0;
            double bore = Math.Max(0, hx - wall), floor = Param(o, "tube.bottom", 0);
            int n = 0;
            double mass = 0, volume = 0;
            foreach (var l in them)
            {
                var b = l.Body;
                int own = 0;
                for (int i = 0; i < b.Count; i++)
                {
                    var local = pose.Orientation.InverseRotate(b.Position(i) - c.Body.Position);
                    if (Math.Abs(local.Z) > hz || local.Z < -hz + floor) continue;
                    if (tube ? local.X * local.X + local.Y * local.Y > bore * bore : Math.Abs(local.X) > hx || Math.Abs(local.Y) > hy) continue;
                    own++;
                }

                n += own;
                mass += own * b.Mass;
                volume += own * b.Mass / b.RestDensity;
            }

            return (mass, volume, n, volume);
        }

        /// <summary>
        /// [sivi-olcum] How far a liquid's inside particles (those with as many neighbours as most) are from its rest density:
        /// the mean and the largest of ρ/ρ0 − 1 (its solver's compression); null for a liquid not in the world or empty.
        /// </summary>
        public (double Mean, double Largest, int Inside)? LiquidDensityError(string liquidId)
        {
            foreach (var l in _liquids)
            {
                if (!string.Equals(l.Object.Id, liquidId, StringComparison.OrdinalIgnoreCase)) continue;
                var b = l.Body;
                if (b.Count == 0) return null;
                int most = 0;
                for (int i = 0; i < b.Count; i++) most = Math.Max(most, b.NeighboursOf(i));
                double sum = 0, largest = 0;
                int inside = 0;
                for (int i = 0; i < b.Count; i++)
                {
                    if (b.NeighboursOf(i) < 0.8 * most) continue;   // at its surface or a wall: fewer neighbours, lower density by design
                    double e = b.DensityOf(i) / b.RestDensity - 1;
                    if (!double.IsFinite(e)) continue;
                    sum += e;
                    largest = Math.Max(largest, Math.Abs(e));
                    inside++;
                }

                return inside == 0 ? null : (sum / inside, largest, inside);
            }

            return null;
        }
    }
}
