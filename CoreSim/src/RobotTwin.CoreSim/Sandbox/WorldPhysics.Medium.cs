using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [d20-16] The fluid at a world point: a particle liquid where its particles are round the point (a tank, a glass),
        /// [f-acik-su] open water under its surface (a pool, a lake, the sea: no particles, so no liquid item), otherwise the
        /// air. Every model that works in "whatever it is in" asks here (a propeller's disc today).
        /// </summary>
        public (double Density, double Viscosity, LiquidItem? Liquid) MediumAt(Vec3 at, double reach = 0)
        {
            foreach (var it in _liquids)
                if (it.Body.Surrounds(at, reach)) return (it.Body.RestDensity, it.Body.DynamicViscosity, it);
            if (WaterAt(at) is { } open) return (open.Density, open.Viscosity, null);
            return (Scene.AirDensity, 1.81e-5, null);
        }

        /// <summary>[d20-16] Whether a body is a propeller's hub: an actuator disc to the liquid, not a solid.</summary>
        private bool IsPropDisc(SceneBody b)
        {
            foreach (var pm in _props)
                if (ReferenceEquals(pm.It.Body, b)) return true;
            return false;
        }

        /// <summary>
        /// [d20-16] The scene's propellers find their medium here, and what a disc in a liquid gives the water goes to its
        /// particles: the impulse that drives the body forward drives the water back, momentum for momentum.
        /// </summary>
        private void WireMedium()
        {
            Scene.LiquidDensityAt = (at, reach) => MediumAt(at, reach).Liquid is { } it ? it.Body.RestDensity : WaterAt(at) is { } open ? open.Density : (double?)null;   // [f-acik-su] a lake's too (nothing to push: it has no particles)
            // [pervane-kavitasyon] depth under an open water's surface (a particle liquid's is not known: none, the safe side for cavitation)
            Scene.LiquidDepthAt = at =>
            {
                foreach (var w in _waters)
                    if (w.Body.ContainsXY(at.X, at.Y) && at.Z >= w.Body.Min.Z && at.Z <= w.Body.SurfaceAt(at.X, at.Y, Scene.Time))
                        return w.Body.SurfaceAt(at.X, at.Y, Scene.Time) - at.Z;
                return null;
            };
            Scene.PushLiquid = (at, radius, impulse) =>
            {
                if (MediumAt(at, radius).Liquid is { } it) it.Body.Push(at, Math.Max(radius, 1.5 * it.Body.Spacing), impulse);
            };

            // A propeller's disc works on the water as an actuator disc (its thrust, its torque, the impulse it drives back),
            // not as the solid plate its hub's stand-in shape is: thin blades do not sweep the water before them, and a
            // gram-light disc struck by the particles round it every substep flew apart.
            foreach (var pm in _props)
                foreach (var it in _liquids)
                    (it.Body.Ignore ??= new System.Collections.Generic.HashSet<SceneBody>()).Add(pm.It.Body);
        }
    }
}
