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
        /// Whether a body stands between two particles. Each must lie past the plane of the face the other is near: on the two sides of a flat wall that settles it, at
        /// an edge (over a glass's rim, through a hole) the way from one to the other is looked along.
        /// </summary>
        private bool Parted(int i, int j)
        {
            if (j < i) (i, j) = (j, i);   // the same answer from either
            double x = _p[3 * j] - _p[3 * i], y = _p[3 * j + 1] - _p[3 * i + 1], z = _p[3 * j + 2] - _p[3 * i + 2];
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
                    if (b == c && nx * mx + ny * my + nz * mz < -0.98) return true;
                    if (StandsBetween(b, i, x, y, z) || c != b && StandsBetween(c, i, x, y, z)) return true;
                }
            }

            return false;
        }

        private bool StandsBetween(int b, int i, double x, double y, double z)
        {
            var (at, turn) = _now[b];
            var way = new Vec3(x, y, z);
            double len = way.Length;
            return len > 1e-9 && _near[b].RaycastSolid(_nearShape[b], turn.InverseRotate(new Vec3(_p[3 * i], _p[3 * i + 1], _p[3 * i + 2]) - at), turn.InverseRotate(way / len), len, out _, out _);
        }
    }
}
