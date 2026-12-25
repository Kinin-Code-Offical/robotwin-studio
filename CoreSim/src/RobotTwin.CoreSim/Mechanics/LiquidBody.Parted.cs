using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-duvar-arasi] Particles on the two sides of a wall are no neighbours: the kernel reaches two spacings, a glass's wall is thinner. The water in a glass
    /// and what the glass stood in pressed each other through it, each on top of the wall's own push, and passed each other heat.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>Whether a body's face is near enough particle i for the body to stand between it and a neighbour.</summary>
        private bool ByAWall(int i)
        {
            for (int s = i * Slots + 1; s < i * Slots + Slots; s++)
                if (_wb[s] >= 0 && _wd[s] < _h) return true;
            return false;
        }

        /// <summary>
        /// How much of particle j is seen from i past the bodies between them, 0 to 1. Each must lie past the plane of the face the other is near for a body to stand there at all:
        /// on the two sides of a flat wall that settles it, at an edge (over a glass's rim, through a hole, round a block's corner) the way from one to the other is looked along.
        /// [kenar-gorus] What goes round an edge comes into sight little by little, by how deep in the body the way to it goes. Seen whole or not at all, a neighbour at the edge of a block
        /// under water was there from one step to the next with a twentieth of the density, and threw the particle that lay on the face off it at a third of a metre a second: the still
        /// water round the block never came to rest, and pushed it by a third of its buoyancy more or less from step to step.
        /// </summary>
        private double Shows(int i, int j)
        {
            if (j < i) (i, j) = (j, i);   // the same answer from either
            double x = _p[3 * j] - _p[3 * i], y = _p[3 * j + 1] - _p[3 * i + 1], z = _p[3 * j + 2] - _p[3 * i + 2], shows = 1;
            for (int s = i * Slots + 1; s < i * Slots + Slots; s++)
            {
                int b = _wb[s];
                if (b < 0 || _wd[s] >= _h) continue;
                double nx = _wn[3 * s], ny = _wn[3 * s + 1], nz = _wn[3 * s + 2];
                if (-(x * nx + y * ny + z * nz) <= _wd[s]) continue;
                for (int o = j * Slots + 1; o < j * Slots + Slots; o++)
                {
                    int c = _wb[o];
                    if (c < 0 || _wd[o] >= _h) continue;
                    double mx = _wn[3 * o], my = _wn[3 * o + 1], mz = _wn[3 * o + 2];
                    if (x * mx + y * my + z * mz <= _wd[o]) continue;
                    double facing = nx * mx + ny * my + nz * mz, turned = 1;
                    if (b == c)
                    {
                        if (facing < Opposite) return 0;
                        turned = Math.Min(1, (facing - Opposite) / 0.28);   // (as one of the two rises over a wall's rim)
                    }

                    shows = Math.Min(shows, turned * Past(b, i, x, y, z));
                    if (c != b && shows > 0) shows = Math.Min(shows, Past(c, i, x, y, z));
                    if (shows <= 0) return 0;
                }
            }

            return shows < 1 ? shows * shows * (3 - 2 * shows) : 1;
        }

        private const double Opposite = -0.98;   // two faces of a wall, by their normals

        /// <summary>
        /// How much of what lies at the end of a way from particle i is seen past one body: all of it where the way is clear, none from half a spacing deep in it, or from
        /// nearly the middle of a wall thinner than that.
        /// </summary>
        private double Past(int b, int i, double x, double y, double z)
        {
            var (at, turn) = _now[b];
            var body = _near[b];
            var shape = _nearShape[b];
            var way = new Vec3(x, y, z);
            double len = way.Length, most = 0.5 * Spacing;
            if (len < 1e-9) return 1;
            Vec3 from = turn.InverseRotate(new Vec3(_p[3 * i], _p[3 * i + 1], _p[3 * i + 2]) - at), u = turn.InverseRotate(way / len);
            if (!body.RaycastSolid(shape, from, u, len, out double enters, out var n) || !body.RaycastSolid(shape, from + u * len, u * -1, len, out double leaves, out var m)) return 1;
            double inside = len - enters - leaves, a = Math.Abs(u.Dot(n)), c = Math.Abs(u.Dot(m));
            if (inside <= 0 || a + c < 1e-9) return 1;
            // the deepest point of the way between the two faces it goes through, or less where a third is nearer
            double deep = inside * a * c / (a + c);
            if (!_mirrored || deep >= most) return 0;
            deep = Math.Min(deep, Depth(from + u * (enters + inside * c / (a + c))));
            double thick = most + Math.Min(Depth(from + u * enters - n * most), Depth(from + u * (len - leaves) - m * most));
            return Math.Max(0, 1 - deep / Math.Min(most, 0.45 * Math.Max(1e-9, thick)));

            double Depth(Vec3 p) => body.SignedDistanceSolid(shape, p, double.MaxValue, out double d, out _) ? -d : -most;
        }
    }
}
