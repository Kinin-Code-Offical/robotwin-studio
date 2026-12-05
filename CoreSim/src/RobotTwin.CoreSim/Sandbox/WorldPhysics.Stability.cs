using System;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kaldirma-merkezi] Where a floating part is held up. In open water: its submerged volume and centre of buoyancy (its
    /// hull clipped exactly at the water's surface), its centre of gravity, and its metacentric heights about its own two
    /// horizontal axes: BM from the centre of buoyancy's shift as the water plane is heeled by a milliradian at constant
    /// displacement (I_waterplane / V for any hull), GM = BM − BG. In a particle liquid: the push and twist the liquid puts
    /// on the part and the centre of pressure on its line of action (r = F × M / |F|² from its centre).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>[kaldirma-merkezi] A part in open water: null when it is not in any.</summary>
        public (double Volume, Vec3 Buoyancy, Vec3 Gravity, double GmAboutX, double GmAboutY, double Waterline)? WaterStability(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Body == null || PoseOf(objectId) is not { } pose) return null;
            var body = it.Body;
            HydroShape? hull;
            Vec3 at = body.Position;
            if (IsShell(it.Object) && !_flooded.Contains(objectId) && Hull(it) is { } shell)
            {
                hull = shell;
                at = HullFrame(it).Centre;
            }
            else hull = body.EffectiveShape is { } shape ? HydroShape.For(shape) : null;
            if (hull == null) return null;
            foreach (var w in _waters)
            {
                var water = w.Body;
                var p = body.Position;
                if (!water.ContainsXY(p.X, p.Y) || p.Z > water.Max.Z + 1 || p.Z < water.Min.Z - 1) continue;
                double level = water.SurfaceAt(p.X, p.Y, Scene.Time);
                var plane = new Vec3(p.X, p.Y, level);
                var up = Vec3.UnitZ;
                var upright = hull.Submerge(at, body.Orientation, plane, up);
                if (!(upright.Volume > 0)) continue;
                double Gm(Vec3 axisLocal)
                {
                    var axis = pose.Orientation.Rotate(axisLocal);
                    axis = (axis - up * axis.Dot(up)).Normalized();
                    const double Heel = 1e-3;
                    var tilted = Quat.FromAxisAngle(axis, Heel).Rotate(up);
                    // the plane's offset that keeps the displacement: secant on its height
                    double s0 = 0, s1 = 1e-4, v0 = hull.Submerge(at, body.Orientation, plane, tilted).Volume - upright.Volume;
                    for (int k = 0; k < 30 && Math.Abs(v0) > 1e-12 * upright.Volume; k++)
                    {
                        double v1 = hull.Submerge(at, body.Orientation, plane + tilted * s1, tilted).Volume - upright.Volume;
                        if (v1 == v0) break;
                        double s2 = s1 - v1 * (s1 - s0) / (v1 - v0);
                        s0 = s1;
                        v0 = v1;
                        s1 = s2;
                    }

                    var heeled = hull.Submerge(at, body.Orientation, plane + tilted * s0, tilted);
                    var across = axis.Cross(up);
                    double bm = Math.Abs((heeled.Centroid - upright.Centroid).Dot(across)) / Heel;
                    double bg = (body.Position - upright.Centroid).Dot(up);
                    return bm - bg;
                }

                return (upright.Volume, upright.Centroid, body.Position, Gm(Vec3.UnitX), Gm(Vec3.UnitY), level);
            }

            return null;
        }

        /// <summary>
        /// [kaldirma-merkezi] The particle liquids' push on a part in the last step (N), their twist about its centre (N·m) and
        /// the centre of pressure on its line of action; null when no liquid touched it.
        /// </summary>
        public (Vec3 Force, Vec3 Torque, Vec3 CentreOfPressure)? LiquidPush(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Body == null) return null;
            var centre = it.Body.Position;
            Vec3 force = Vec3.Zero, torque = Vec3.Zero;
            bool any = false;
            foreach (var l in _liquids)
                foreach (var b in SolidsOf(it))
                {
                    if (!l.Body.LastForces.TryGetValue(b, out var f)) continue;
                    l.Body.LastTorques.TryGetValue(b, out var m);
                    force += f;
                    torque += m + (b.Position - centre).Cross(f);
                    any = true;
                }

            if (!any) return null;
            return (force, torque, centre + CentreOfPressure(force, torque));
        }

        /// <summary>The point on a force's line of action nearest the point its moment is taken about (relative to it): F × M / |F|².</summary>
        public static Vec3 CentreOfPressure(Vec3 force, Vec3 moment)
        {
            double f2 = force.LengthSquared;
            return f2 > 0 ? force.Cross(moment) / f2 : Vec3.Zero;
        }
    }
}
