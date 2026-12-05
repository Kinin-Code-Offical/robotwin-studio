using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [sivi-olcum] Measuring a liquid: how much of it a container holds (its mass, its volume at its temperature's density,
    /// and the volume its particles' cells make), how dense its inside particles are against its rest density (the solver's
    /// compression), and the flow through a measuring section (a disc anywhere): the particles crossing it each step, by the
    /// side they were on before the step's motion, signed along its normal, averaged over a window.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class LiquidSection
        {
            public Vec3 Centre, Normal;
            public double Radius, Total;
            public readonly Queue<(double Time, double Mass, double Volume)> Recent = new Queue<(double, double, double)>();
            public double RecentMass, RecentVolume;
        }

        private readonly Dictionary<string, LiquidSection> _sections = new Dictionary<string, LiquidSection>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The span (s) a section's flow is averaged over.</summary>
        public const double SectionWindow = 0.1;

        /// <summary>[sivi-olcum] Sets (or moves) a measuring section: a disc at <paramref name="centre"/> across <paramref name="normal"/>, of <paramref name="radius"/> m.</summary>
        public void AddLiquidSection(string id, Vec3 centre, Vec3 normal, double radius)
        {
            double l = normal.Length;
            if (!(l > 0) || !(radius > 0)) throw new ArgumentException("a section needs a normal and a radius");
            _sections[id] = new LiquidSection { Centre = centre, Normal = normal / l, Radius = radius };
        }

        public bool RemoveLiquidSection(string id) => _sections.Remove(id);

        /// <summary>[sivi-olcum] A section's flow along its normal over its window (kg/s, m³/s) and all that has crossed it (kg); null for none.</summary>
        public (double MassFlow, double VolumeFlow, double Total)? LiquidSectionFlow(string id)
        {
            if (!_sections.TryGetValue(id, out var s)) return null;
            double span = Math.Min(SectionWindow, Math.Max(Scene.Time, 1e-9));
            return (s.RecentMass / span, s.RecentVolume / span, s.Total);
        }

        private void MeasureLiquidSections(double dt)
        {
            if (_sections.Count == 0 || _liquids.Count == 0) return;
            double now = Scene.Time;
            foreach (var s in _sections.Values)
            {
                double mass = 0, volume = 0;
                foreach (var l in _liquids)
                {
                    var b = l.Body;
                    double m = b.Mass, rho = b.RestDensity;
                    for (int i = 0; i < b.Count; i++)
                    {
                        var x = b.Position(i);
                        var rel = x - s.Centre;
                        double after = rel.Dot(s.Normal);
                        double before = after - b.Velocity(i).Dot(s.Normal) * dt;
                        if ((before < 0) == (after < 0)) continue;
                        // where it crossed: within the disc
                        var along = rel - s.Normal * after;
                        if (along.LengthSquared > s.Radius * s.Radius) continue;
                        double sign = after >= 0 ? 1 : -1;
                        mass += sign * m;
                        volume += sign * m / rho;
                    }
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
            LiquidItem? liquid = null;
            foreach (var l in _liquids)
                if (string.Equals(l.Object.Id, liquidId, StringComparison.OrdinalIgnoreCase)) liquid = l;
            if (liquid == null || !_items.TryGetValue(containerId, out var c) || PoseOf(containerId) is not { } pose) return null;
            var (hx, hy, hz) = LocalHalfSizes(c);
            var o = c.Object;
            double wall = Param(o, "tube.wall", 0);
            bool tube = o.Shape == "cylinder" && wall > 0;
            double bore = Math.Max(0, hx - wall), floor = Param(o, "tube.bottom", 0);
            var b = liquid.Body;
            int n = 0;
            for (int i = 0; i < b.Count; i++)
            {
                var local = pose.Orientation.InverseRotate(b.Position(i) - c.Body.Position);
                if (Math.Abs(local.Z) > hz || local.Z < -hz + floor) continue;
                if (tube ? local.X * local.X + local.Y * local.Y > bore * bore : Math.Abs(local.X) > hx || Math.Abs(local.Y) > hy) continue;
                n++;
            }

            double mass = n * b.Mass;
            return (mass, mass / b.RestDensity, n, n * b.Mass / b.RestDensity);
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
