using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [basliksiz-uretim] A new hinge's or slider's axis and point found from the parts themselves, as the app's joint tool
    /// finds them: a hinge turns about the moving part's own round axis or its thinnest side (a bar swings in its flat), else
    /// the holder's, at the middle of a small holder (a bearing, a pin) or else at the moving part's end nearest its holder;
    /// a slider runs along the moving part's longest side through its middle. One rule for the app and the API.
    /// </summary>
    public static class JointFrames
    {
        /// <summary>The axis and point (world, m) of a hinge or slider of <paramref name="child"/> on <paramref name="parent"/>.</summary>
        public static (Vec3 Axis, Vec3 Anchor) Moving(WorldObject child, WorldObject parent, WorldJointKind kind, (Vec3 Min, Vec3 Max) childBounds, (Vec3 Min, Vec3 Max) parentBounds)
        {
            var halfC = (childBounds.Max - childBounds.Min) * 0.5;
            var halfP = (parentBounds.Max - parentBounds.Min) * 0.5;
            var qc = child.Pose.Orientation;
            var centreC = child.Pose.Position + qc.Rotate((childBounds.Min + childBounds.Max) * 0.5);
            var centreP = parent.Pose.Position + parent.Pose.Orientation.Rotate((parentBounds.Min + parentBounds.Max) * 0.5);
            var sides = new[] { (Vec3.UnitX, halfC.X), (Vec3.UnitY, halfC.Y), (Vec3.UnitZ, halfC.Z) };
            var longest = sides.OrderByDescending(s => s.Item2).First();
            var longDir = qc.Rotate(longest.Item1).Normalized();
            if (kind == WorldJointKind.Slider) return (longDir, centreC);

            Vec3 axis = OwnAxis(child, halfC) is { } own ? qc.Rotate(own).Normalized()
                : OwnAxis(parent, halfP) is { } held ? parent.Pose.Orientation.Rotate(held).Normalized()
                : Vec3.UnitZ;
            double bigC = Math.Max(halfC.X, Math.Max(halfC.Y, halfC.Z)), bigP = Math.Max(halfP.X, Math.Max(halfP.Y, halfP.Z));
            if (bigP <= bigC / 3) return (axis, centreP);   // a bearing or a pin: it turns in its middle
            var e1 = centreC + longDir * longest.Item2;
            var e2 = centreC - longDir * longest.Item2;
            return (axis, (e1 - centreP).Length <= (e2 - centreP).Length ? e1 : e2);
        }

        /// <summary>
        /// [eklem-api] Where two parts meet (world, m): the middle of what their boxes share, or of the gap between them. A fixed
        /// joint's break torque is taken about it: about the held part's own middle its weight would never bend the joint.
        /// </summary>
        public static Vec3 Meeting(WorldObject child, WorldObject parent, (Vec3 Min, Vec3 Max) childBounds, (Vec3 Min, Vec3 Max) parentBounds)
        {
            var (a, b) = (World(child, childBounds), World(parent, parentBounds));
            double Middle(double min1, double max1, double min2, double max2) => (Math.Max(min1, min2) + Math.Min(max1, max2)) / 2;
            return new Vec3(Middle(a.Min.X, a.Max.X, b.Min.X, b.Max.X), Middle(a.Min.Y, a.Max.Y, b.Min.Y, b.Max.Y), Middle(a.Min.Z, a.Max.Z, b.Min.Z, b.Max.Z));
        }

        private static (Vec3 Min, Vec3 Max) World(WorldObject o, (Vec3 Min, Vec3 Max) box)
        {
            var q = o.Pose.Orientation;
            var half = (box.Max - box.Min) * 0.5;
            Vec3 x = q.Rotate(Vec3.UnitX) * half.X, y = q.Rotate(Vec3.UnitY) * half.Y, z = q.Rotate(Vec3.UnitZ) * half.Z;
            var reach = new Vec3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
            var middle = o.Pose.Position + q.Rotate((box.Min + box.Max) * 0.5);
            return (middle - reach, middle + reach);
        }

        /// <summary>A part's own turning axis (its frame): a mate's axis, a round part's axis, or a plate's thin side; null for a block.</summary>
        public static Vec3? OwnAxis(WorldObject o, Vec3 half)
        {
            if (WorldMates.AxisOf(o) is { } axis) return axis.Direction.Normalized();
            var sizes = new[] { (Vec3.UnitX, half.X), (Vec3.UnitY, half.Y), (Vec3.UnitZ, half.Z) };
            for (int k = 0; k < 3; k++)
            {
                // round: the other two sides alike (a wheel 65 × 65 × 26 turns about its 26)
                var (s1, s2) = (sizes[(k + 1) % 3].Item2, sizes[(k + 2) % 3].Item2);
                if (Math.Abs(s1 - s2) <= 0.05 * Math.Max(s1, s2) && Math.Abs(sizes[k].Item2 - s1) > 0.15 * s1) return sizes[k].Item1;
            }

            var thin = sizes.OrderBy(x => x.Item2).ToList();
            return thin[0].Item2 < 0.6 * thin[1].Item2 ? thin[0].Item1 : null;   // a plate lies flat on it
        }
    }
}
