using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [d5-5] [d20-17] Parts grow with their temperature. A rigid part's collision shape is its drawn size at the room's
    /// temperature scaled by 1 + α·(T − T_room) (its material's linear expansion; a box, a sphere, a cylinder and a convex
    /// hull: a mesh or a part of several pieces keeps its size). A hinge on a plain bearing (a bronze or plastic bush, a pin
    /// in a printed hole) is a shaft in a bore with a running clearance: when the shaft grows more than its bore (heated,
    /// or of a material that expands more), the clearance closes and past it the fit presses with Lamé's pressure,
    /// p = δ / (d·[(1/E_h)·((D² + d²)/(D² − d²) + ν_h) + (1/E_s)·(1 − ν_s)]) for a solid shaft in a hub twice its bore,
    /// and the bearing's friction holds the joint with μ·p·π·d·L·d/2 (L the bore): a hot shaft seizes in a cold bush.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly List<(WorldJoint World, SceneJoint Scene)> _fitJoints = new List<(WorldJoint, SceneJoint)>();
        private readonly Dictionary<SceneBody, (CollisionShape Drawn, double Scale)> _drawn = new Dictionary<SceneBody, (CollisionShape, double)>();

        /// <summary>[d5-5] How much a part's size has to move before its shape is built again (relative).</summary>
        private const double ExpansionStep = 2e-5;

        /// <summary>[d20-17] A plain bearing's running clearance on its diameter, as a share of the bore (H7/f7-like: 0.25 %).</summary>
        internal const double BushClearance = 0.0025;

        /// <summary>[d5-5] Each rigid part's shape at its temperature: built again when it has grown or shrunk by a step.</summary>
        private void ExpandSolids()
        {
            foreach (var n in _thermalNodes) Expand(n);
        }

        /// <summary>[d5-5] One part's shape at its temperature.</summary>
        private void Expand(ThermalNode n)
        {
            if (n.Inner) return;
            double alpha = n.Material.Alpha;
            if (!(alpha > 0)) return;
            double scale = 1 + alpha * (n.T - _ambient);
            // a temperature or a room that is not a number (or one past any material's melting) gives no size: the part
            // keeps the one it had; growth stays within ±10 % (α·ΔT of any solid short of melting is a few per cent)
            if (!double.IsFinite(scale)) return;
            scale = Math.Clamp(scale, 0.9, 1.1);
            foreach (var b in n.Solids)
            {
                if (b.Shape is not { } shape || b.Pieces != null) continue;
                if (!_drawn.TryGetValue(b, out var drawn)) _drawn[b] = drawn = (shape, 1);
                if (Math.Abs(scale - drawn.Scale) < ExpansionStep) continue;
                if (Grown(drawn.Drawn, scale) is not { } grown) continue;
                b.Shape = grown;
                _drawn[b] = (drawn.Drawn, scale);
                Scene.WakeAlone(b);
            }
        }

        /// <summary>A shape scaled about its origin, built by its own kind's factory; null for a kind that is not scaled.</summary>
        private static CollisionShape? Grown(CollisionShape s, double k) => s.Kind switch
        {
            ShapeKind.Box => CollisionShape.Box(s.HalfExtents * (2 * k)),
            ShapeKind.Sphere => CollisionShape.Sphere(s.Radius * k),
            ShapeKind.Cylinder => CollisionShape.Cylinder(s.Radius * k, 2 * s.HalfHeight * k),
            ShapeKind.ConvexHull => CollisionShape.ConvexHull(Scaled(s.Vertices, k)),
            _ => null
        };

        private static List<Vec3> Scaled(IReadOnlyList<Vec3> v, double k)
        {
            var list = new List<Vec3>(v.Count);
            foreach (var p in v) list.Add(p * k);
            return list;
        }

        /// <summary>
        /// [d20-17] Each hinge on a plain bearing: its fit's friction from how far its shaft has outgrown its bore (the child's
        /// expansion over the parent's at their temperatures), 0 while the clearance is open.
        /// </summary>
        private void SeizeFits()
        {
            foreach (var (wj, sj) in _fitJoints)
            {
                if (wj.Kind != WorldJointKind.Hinge || Bearings.Find(wj.Bearing) is not { Linear: false } bearing || bearing.Mu < 0.01) continue;   // a rolling bearing has no bush to close
                double d = (wj.BearingBore > 0 ? wj.BearingBore : bearing.Bore) / 1000;
                // the shaft is the smaller of the two (whichever the hinge names its child)
                var a = sj.ChildBody;
                var b = sj.ParentBody;
                if (b != null && Size(b) < Size(a)) (a, b) = (b, a);
                var shaft = NodeOf(a);
                var hub = b != null ? NodeOf(b) : null;
                if (shaft == null) continue;
                double grows = shaft.Material.Alpha * (shaft.T - _ambient) - (hub != null ? hub.Material.Alpha * (hub.T - _ambient) : 0);
                double interference = grows * d - FitClearance(wj, d);
                if (!(interference > 0))
                {
                    sj.FitFriction = 0;
                    continue;
                }

                var hm = hub?.Material ?? shaft.Material;
                double ratio = (4 + 1.0) / (4 - 1.0);   // (D² + d²)/(D² − d²) with D = 2d
                double p = interference / (d * ((ratio + hm.Nu) / hm.E + (1 - shaft.Material.Nu) / shaft.Material.E));
                double friction = bearing.Mu * p * Math.PI * d * d * d / 2;   // L = d
                sj.FitFriction = double.IsFinite(friction) ? friction : 0;
            }
        }

        /// <summary>[tolerans-analiz] A plain bearing's diametral clearance (m): its ISO 286 fit's mean, else the bush's usual share of the bore.</summary>
        internal static double FitClearance(WorldJoint j, double bore)
        {
            if (!string.IsNullOrWhiteSpace(j.Fit))
                try
                {
                    var f = IsoFits.Fit(bore, j.Fit!);
                    return (f.Min + f.Max) / 2;
                }
                catch (ArgumentException)
                {
                }

            return BushClearance * bore;
        }

        private ThermalNode? NodeOf(SceneBody b) => _thermalByBody.TryGetValue(b, out var n) ? n : null;

        private static double Size(SceneBody b) => b.EffectiveShape?.BoundingRadius ?? double.MaxValue;
    }
}
