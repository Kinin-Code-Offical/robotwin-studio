using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    // [phys] An object marked "Sabit" is fixed to the table in the physics; show how: screw heads
    // on its top face (bodies) or two small clamp jaws at its ends (parts), so a stand that never
    // tips is visibly screwed down rather than mysteriously stable. A screw goes only where there is
    // something under it to hold: the floor, or the top of the part it sits on (a lid on a post is
    // screwed into the post, not at its corners over the air); a glass is held by cleats round its
    // foot; a fixed part that rests on nothing, level or tilted, shows no screws at all.
    public sealed partial class WorldScene
    {
        /// <summary>[phys] An object's box in the world: its model's (solid) bounds through its pose.</summary>
        private static Rect3D WorldBox(ObjectModel model, Matrix3D placed)
        {
            var b = model.CollisionBounds.IsEmpty ? model.Bounds : model.CollisionBounds;
            if (b.IsEmpty) return Rect3D.Empty;
            var box = Rect3D.Empty;
            foreach (double x in new[] { b.X, b.X + b.SizeX })
            foreach (double y in new[] { b.Y, b.Y + b.SizeY })
            foreach (double z in new[] { b.Z, b.Z + b.SizeZ })
                box.Union(placed.Transform(new Point3D(x, y, z)));
            return box;
        }

        /// <summary>
        /// [phys] Whether there is something to screw into under a world point at a height: the floor, or the top of another
        /// object's box within 3 mm of it. A part that is <paramref name="tilted"/> or on its side may be held by any face of
        /// another object (a wall).
        /// </summary>
        private static bool Held(WorldObject self, Point3D at, IReadOnlyList<(WorldObject Object, Rect3D Box)> others, bool tilted = false)
        {
            if (at.Z < 0.002) return true;
            foreach (var (o, box) in others)
            {
                if (ReferenceEquals(o, self) || box.IsEmpty) continue;
                if (tilted)
                {
                    const double near = 0.003;
                    if (at.X >= box.X - near && at.X <= box.X + box.SizeX + near && at.Y >= box.Y - near && at.Y <= box.Y + box.SizeY + near
                        && at.Z >= box.Z - near && at.Z <= box.Z + box.SizeZ + near) return true;
                    continue;
                }

                if (Math.Abs(box.Z + box.SizeZ - at.Z) > 0.003) continue;
                if (at.X >= box.X - 5e-4 && at.X <= box.X + box.SizeX + 5e-4 && at.Y >= box.Y - 5e-4 && at.Y <= box.Y + box.SizeY + 5e-4) return true;
            }

            return false;
        }

        private static Model3D? FixingMarks(WorldObject o, ObjectModel model, Matrix3D placed, IReadOnlyList<(WorldObject Object, Rect3D Box)> others)
        {
            if (!o.IsStatic) return null;
            if (DriveParts.Of(o) is { } drive) return DriveFixing(drive);   // [drive] its own way of being held
            var b = model.CollisionBounds.IsEmpty ? model.Bounds : model.CollisionBounds;
            if (b.IsEmpty || b.SizeX < 0.004 || b.SizeY < 0.004) return null;
            // upright (its own z up): its foot is its box's bottom face, and what is under it can be looked up
            var zAxis = placed.Transform(new Vector3D(0, 0, 1));
            bool upright = zAxis.Z > 0.999 * zAxis.Length;
            Point3D Foot(double x, double y) => placed.Transform(new Point3D(x, y, b.Z));
            bool HeldAt(double x, double y) => Held(o, Foot(x, y), others, tilted: !upright);
            var steel = M.Matte(Color.FromRgb(0x9A, 0x9C, 0xA2), 0.4);
            var slot = M.Matte(Color.FromRgb(0x2A, 0x2A, 0x2E));
            var g = new Model3DGroup();
            double top = b.Z + b.SizeZ;
            if (o.Kind == WorldObjectKind.Body && WorldPhysics.IsFlexible(o))
            {
                // [flex] [shell] a flexible body is held at its root end alone (a beam's −axis end, a plate's −u edge): its
                // screws there. At the far corners they marked a hold the physics does not have, and on a curved body (an arch,
                // a panel, a hook) they hung in the air where its straight box would end.
                var size = WorldPhysics.FlexSize(o);
                if (WorldPhysics.IsFlexRod(o))
                {
                    // a rod stands on its root: a collar round its foot
                    g.Children.Add(M.Model(M.Cylinder(size.X / 2 + 0.0015, 0.004, 2, 20, b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + 0.002), steel));
                    return g;
                }

                int axis = WorldPhysics.FlexPlateFor(o, size) is { } plate ? plate.AxisU : WorldPhysics.FlexLayout(size, WorldPhysics.FlexSegments(o)).Axis;
                if (axis == 2) return null;   // standing up: held at its foot, under it
                double inset = Math.Min(0.006, Math.Min(b.SizeX, b.SizeY) * 0.2);
                double r = Math.Min(0.0028, Math.Min(b.SizeX, b.SizeY) * 0.08);
                foreach (var side in new[] { -1, 1 })
                {
                    double x = axis == 0 ? b.X + inset : b.X + b.SizeX / 2 + side * (b.SizeX / 2 - inset);
                    double y = axis == 1 ? b.Y + inset : b.Y + b.SizeY / 2 + side * (b.SizeY / 2 - inset);
                    g.Children.Add(M.Model(M.Cylinder(r, 0.0012, 2, 16, x, y, top + 0.0006), steel));
                    g.Children.Add(M.Model(M.Box(x, y, top + 0.0013, r * 1.6, r * 0.35, 0.0004), slot));
                }

                return g;
            }

            if (o.Kind == WorldObjectKind.Body)
            {
                double inset = Math.Min(0.006, Math.Min(b.SizeX, b.SizeY) * 0.2);
                double r = Math.Min(0.0028, Math.Min(b.SizeX, b.SizeY) * 0.08);
                double cx = b.X + b.SizeX / 2, cy = b.Y + b.SizeY / 2;
                bool round = o.Shape is "cylinder" or "cylinder-z";
                bool hollow = o.Parameters.ContainsKey("tube.wall") || o.Parameters.ContainsKey("shell");
                if (round && hollow && upright)
                {
                    // a glass, a pot: three cleats round its foot, each screwed into what it stands on
                    double rad = Math.Min(b.SizeX, b.SizeY) / 2;
                    for (int k = 0; k < 3; k++)
                    {
                        double a = Math.PI / 2 + k * 2 * Math.PI / 3, ca = Math.Cos(a), sa = Math.Sin(a);
                        double x = cx + ca * (rad + 0.005), y = cy + sa * (rad + 0.005);
                        if (!HeldAt(x, y)) continue;
                        var cleat = M.Box(x - ca * 0.002, y - sa * 0.002, b.Z + 0.001, 0.010, 0.010, 0.002);
                        g.Children.Add(M.Model(cleat, steel));
                        g.Children.Add(M.Model(M.Cylinder(0.0022, 0.0012, 2, 16, x + ca * 0.0005, y + sa * 0.0005, b.Z + 0.0026), steel));
                        g.Children.Add(M.Model(M.Box(x + ca * 0.0005, y + sa * 0.0005, b.Z + 0.0033, 0.0035, 0.0008, 0.0004), slot));
                    }

                    return g.Children.Count > 0 ? g : null;
                }

                var spots = new List<(double X, double Y)>();
                double reach = round ? (Math.Min(b.SizeX, b.SizeY) / 2 - inset) / Math.Sqrt(2) : 0;
                foreach (var sx in new[] { -1, 1 })
                foreach (var sy in new[] { -1, 1 })
                {
                    double x = round ? cx + sx * reach : cx + sx * (b.SizeX / 2 - inset), y = round ? cy + sy * reach : cy + sy * (b.SizeY / 2 - inset);
                    if (HeldAt(x, y)) spots.Add((x, y));
                }

                if (spots.Count == 0 && upright)
                {
                    // its corners over the air: a screw into the middle of each part under it (a lid on its post)
                    var inverse = placed;
                    inverse.Invert();
                    var bottom = Foot(cx, cy);
                    foreach (var (other, box) in others)
                    {
                        if (ReferenceEquals(other, o) || box.IsEmpty || Math.Abs(box.Z + box.SizeZ - bottom.Z) > 0.003) continue;
                        var mid = inverse.Transform(new Point3D(box.X + box.SizeX / 2, box.Y + box.SizeY / 2, bottom.Z));
                        double x = Math.Max(b.X + inset, Math.Min(b.X + b.SizeX - inset, mid.X)), y = Math.Max(b.Y + inset, Math.Min(b.Y + b.SizeY - inset, mid.Y));
                        if (HeldAt(x, y)) spots.Add((x, y));
                    }
                }

                foreach (var (x, y) in spots)
                {
                    g.Children.Add(M.Model(M.Cylinder(r, 0.0012, 2, 16, x, y, top + 0.0006), steel));
                    g.Children.Add(M.Model(M.Box(x, y, top + 0.0013, r * 1.6, r * 0.35, 0.0004), slot));
                }

                if (spots.Count == 0) return null;
            }
            else if (b.SizeZ > 0.05)
            {
                // A tall part (a compressor, a cylinder on its stand) is bolted down by an angle bracket at each end: a
                // short upright against it and a foot on the floor with its bolt, not a jaw over its whole height.
                double y = b.Y + b.SizeY / 2, w = Math.Min(0.04, b.SizeY * 0.5), up = Math.Min(0.03, b.SizeZ * 0.3);
                foreach (var x in new[] { b.X - 0.002, b.X + b.SizeX + 0.002 })
                {
                    if (!HeldAt(x, y)) continue;   // no bracket over the air
                    double outward = x < b.X ? -1 : 1;
                    g.Children.Add(M.Model(M.Box(x, y, b.Z + up / 2, 0.003, w, up), steel));                          // upright
                    g.Children.Add(M.Model(M.Box(x + outward * 0.0125, y, b.Z + 0.0015, 0.025, w, 0.003), steel));    // foot
                    g.Children.Add(M.Model(M.Cylinder(0.0045, 0.003, 2, 6, x + outward * 0.015, y, b.Z + 0.003), steel));   // bolt head
                }
            }
            else
            {
                // Small clamp jaws over the ends that rest on something, from its foot to its top.
                double y = b.Y + b.SizeY / 2, w = Math.Min(0.01, b.SizeY * 0.6);
                foreach (var x in new[] { b.X - 0.002, b.X + b.SizeX + 0.002 })
                {
                    if (!HeldAt(x, y)) continue;
                    g.Children.Add(M.Model(M.Box(x, y, b.Z + b.SizeZ / 2 + 0.001, 0.003, w, b.SizeZ + 0.002), steel));
                    double inward = x < b.X ? 0.003 : -0.003;
                    g.Children.Add(M.Model(M.Box(x + inward, y, top + 0.0015, 0.008, w, 0.003), steel));
                }
            }

            return g.Children.Count > 0 ? g : null;
        }

        /// <summary>
        /// [drive] How a fixed drive part is held: a pillow block by two M6 bolts with washers in its base slots; a bearing
        /// pressed into its housing and a guide rod clamped in its blocks show nothing on themselves.
        /// </summary>
        private static Model3D? DriveFixing(DrivePartSpec s)
        {
            if (s.Kind != DrivePartKind.BearingHousing) return null;
            var steel = M.Matte(Color.FromRgb(0x9A, 0x9C, 0xA2), 0.4);
            var g = new Model3DGroup();
            foreach (double x in new[] { -0.021, 0.021 })
            {
                g.Children.Add(M.Model(M.Cylinder(0.006, 0.0012, 2, 24, x, 0, 0.0056), steel));   // washer on the base
                g.Children.Add(M.Model(M.Cylinder(0.0058, 0.004, 2, 6, x, 0, 0.0082), steel));   // hex head, 10 mm across flats
            }

            return g;
        }
    }
}
