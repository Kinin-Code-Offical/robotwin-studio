using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [bas-isik] Bodies that run into one another with no edge between them, as a moulded shell or a casting does: each shape is its
    /// distance from a point (negative inside), <see cref="Join"/> and <see cref="Cut"/> round what they meet at, and
    /// <see cref="Skin"/> draws the surface where the distance is nought.
    /// </summary>
    internal static class Blend
    {
        /// <summary>A box with its corner at <paramref name="half"/> from its middle and its edges rounded to <paramref name="r"/>.</summary>
        public static double Box(Point3D p, Point3D c, Vector3D half, double r)
        {
            double x = Math.Abs(p.X - c.X) - half.X + r, y = Math.Abs(p.Y - c.Y) - half.Y + r, z = Math.Abs(p.Z - c.Z) - half.Z + r;
            double ox = Math.Max(x, 0), oy = Math.Max(y, 0), oz = Math.Max(z, 0);
            return Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(x, Math.Max(y, z)), 0) - r;
        }

        /// <summary>A rod with round ends, <paramref name="ra"/> thick at a and <paramref name="rb"/> at b.</summary>
        public static double Rod(Point3D p, Point3D a, Point3D b, double ra, double rb)
        {
            var ab = b - a;
            var ap = p - a;
            double t = Math.Min(1, Math.Max(0, Vector3D.DotProduct(ap, ab) / ab.LengthSquared));
            return (ap - ab * t).Length - (ra + (rb - ra) * t);
        }

        /// <summary>A drum about an axis through <paramref name="c"/> (a unit vector), its rims rounded to <paramref name="r"/>.</summary>
        public static double Drum(Point3D p, Point3D c, Vector3D axis, double radius, double halfHeight, double r)
        {
            var d = p - c;
            double h = Vector3D.DotProduct(d, axis);
            double x = (d - axis * h).Length - radius + r, y = Math.Abs(h) - halfHeight + r;
            double ox = Math.Max(x, 0), oy = Math.Max(y, 0);
            return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(x, y), 0) - r;
        }

        /// <summary>Both bodies, the corner between them filled over about <paramref name="k"/>.</summary>
        public static double Join(double a, double b, double k)
        {
            double h = Math.Max(k - Math.Abs(a - b), 0) / k;
            return Math.Min(a, b) - h * h * k * 0.25;
        }

        /// <summary>What the two have in common (cut <paramref name="a"/> by minus the distance of what is taken away), the new edge rounded over about <paramref name="k"/>.</summary>
        public static double Cut(double a, double b, double k) => -Join(-a, -b, k);

        /// <summary>
        /// The surface of a body given by its distance, over cells of <paramref name="cell"/>: one corner in each cell it goes
        /// through, moved on to it, and a face over each of the grid's edges it crosses; lit by the distance's own slope, so it is
        /// smooth however coarse the cells.
        /// </summary>
        public static void Skin(MeshBuilder m, Func<Point3D, double> f, Rect3D box, double cell)
        {
            int nx = (int)Math.Ceiling(box.SizeX / cell) + 2, ny = (int)Math.Ceiling(box.SizeY / cell) + 2, nz = (int)Math.Ceiling(box.SizeZ / cell) + 2;
            var o = new Point3D(box.X + (box.SizeX - nx * cell) / 2, box.Y + (box.SizeY - ny * cell) / 2, box.Z + (box.SizeZ - nz * cell) / 2);
            int sy = nx + 1, sz = sy * (ny + 1);
            var d = new double[sz * (nz + 1)];
            Point3D At(double i, double j, double k) => new Point3D(o.X + i * cell, o.Y + j * cell, o.Z + k * cell);
            for (int k = 0; k <= nz; k++)
                for (int j = 0; j <= ny; j++)
                    for (int i = 0; i <= nx; i++) d[k * sz + j * sy + i] = f(At(i, j, k));

            Vector3D Slope(Point3D p)
            {
                double e = cell * 0.01;
                var g = new Vector3D(
                    f(new Point3D(p.X + e, p.Y, p.Z)) - f(new Point3D(p.X - e, p.Y, p.Z)),
                    f(new Point3D(p.X, p.Y + e, p.Z)) - f(new Point3D(p.X, p.Y - e, p.Z)),
                    f(new Point3D(p.X, p.Y, p.Z + e)) - f(new Point3D(p.X, p.Y, p.Z - e)));
                double l = g.Length;
                return l > 1e-12 ? g * (1 / l) : new Vector3D(0, 0, 1);
            }

            var corner = new int[d.Length];
            var cube = new int[8];
            for (int c = 0; c < 8; c++) cube[c] = (c & 1) + (c >> 1 & 1) * sy + (c >> 2 & 1) * sz;
            for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        int at = k * sz + j * sy + i, crossed = 0;
                        double x = 0, y = 0, z = 0;
                        for (int c = 0; c < 8; c++)
                            for (int axis = 0; axis < 3; axis++)
                            {
                                if ((c >> axis & 1) != 0) continue;
                                double a = d[at + cube[c]], b = d[at + cube[c | 1 << axis]];
                                if (a < 0 == b < 0) continue;
                                double t = a / (a - b);
                                x += (c & 1) + (axis == 0 ? t : 0);
                                y += (c >> 1 & 1) + (axis == 1 ? t : 0);
                                z += (c >> 2 & 1) + (axis == 2 ? t : 0);
                                crossed++;
                            }

                        corner[at] = -1;
                        if (crossed == 0) continue;
                        var p = At(i + x / crossed, j + y / crossed, k + z / crossed);
                        for (int turn = 0; turn < 2; turn++)
                        {
                            double off = f(p);
                            p -= Slope(p) * Math.Max(-cell, Math.Min(cell, off));
                        }

                        corner[at] = m.V(p, Slope(p), new Point(0, 0));
                    }

            var step = new[] { 1, sy, sz };
            for (int k = 1; k < nz; k++)
                for (int j = 1; j < ny; j++)
                    for (int i = 1; i < nx; i++)
                    {
                        int at = k * sz + j * sy + i;
                        for (int axis = 0; axis < 3; axis++)
                        {
                            bool inside = d[at] < 0;
                            if (inside == d[at + step[axis]] < 0) continue;
                            int u = step[(axis + 1) % 3], v = step[(axis + 2) % 3];
                            int a = corner[at - u - v], b = corner[at - v], c = corner[at], e = corner[at - u];
                            if (a < 0 || b < 0 || c < 0 || e < 0) continue;
                            if (!inside) (b, e) = (e, b);
                            m.Tri(a, b, c);
                            m.Tri(a, c, e);
                        }
                    }
        }
    }
}
