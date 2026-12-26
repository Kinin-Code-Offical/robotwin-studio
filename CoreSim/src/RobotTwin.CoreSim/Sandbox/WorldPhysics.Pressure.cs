using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [havacilik-i2c] The absolute pressure (Pa) round an object at <paramref name="at"/>: the air's there or, under a liquid's
        /// surface, the liquid's on top of the air's: an open water's with its waves, or a poured one's that stands above it. What
        /// lies in a dry hull has the hull's air round it, not the water outside.
        /// </summary>
        public double PressureAround(string objectId, Vec3 at)
        {
            var sky = _world.Sdk?.Atmosphere;
            _items.TryGetValue(objectId, out var it);
            if (_waters.Count > 0 && (it?.Body == null || it.Body.IsStatic || HydroOf(objectId) is { SubmergedVolume: > 0 }))
                foreach (var w in _waters)
                {
                    double head = w.Body.PressureAt(at, Scene.Time) - w.Body.SurfacePressure;
                    if (head > 0) return RobotTwin.CoreSim.Sdk.Atmosphere.PressureIn(sky, w.Body.SurfaceZ) + head;
                }

            double air = RobotTwin.CoreSim.Sdk.Atmosphere.PressureIn(sky, at.Z);
            return _liquids.Count == 0 ? air : air + StandingOver(at, it?.Body?.Shape.BoundingRadius ?? 0);
        }

        /// <summary>
        /// The weight (Pa) of the poured liquids standing over a place that a body of radius <paramref name="reach"/> fills: up the
        /// column of particles there, each layer by its own density, as far as they follow one another. (The pushes on the body's
        /// own surface do not tell it: on a small one those on two faces fall into one cell and cancel, half of it was left.)
        /// </summary>
        private double StandingOver(Vec3 at, double reach)
        {
            List<(double Z, double Density, double Spacing)>? column = null;
            foreach (var l in _liquids)
            {
                var b = l.Body;
                double r = 2.5 * b.Spacing;
                for (int i = 0; i < b.Count; i++)
                {
                    var p = b.Position(i);
                    if (p.Z < at.Z || (p.X - at.X) * (p.X - at.X) + (p.Y - at.Y) * (p.Y - at.Y) > r * r) continue;
                    (column ??= new List<(double, double, double)>()).Add((p.Z, b.RestDensity, b.Spacing));
                }
            }

            if (column == null) return 0;
            column.Sort();
            double below = at.Z, sum = 0, density = 0, spacing = 0;
            bool first = true;
            foreach (var p in column)
            {
                if (p.Z - below > (first ? reach + 1.5 * p.Spacing : 2.2 * p.Spacing)) break;   // the air between it and what is higher up
                sum += p.Density * (p.Z - below);
                (below, density, spacing, first) = (p.Z, p.Density, p.Spacing, false);
            }

            return Scene.Gravity.Length * (sum + density * spacing / 2);
        }
    }
}
