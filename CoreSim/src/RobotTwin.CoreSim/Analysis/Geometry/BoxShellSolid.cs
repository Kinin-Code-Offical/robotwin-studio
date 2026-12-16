using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Geometry
{
    /// <summary>[kabuk-gerilme] A box open at its top: a floor and four walls as thick, with square holes through the walls. Every face lies straight along an axis.</summary>
    public sealed class BoxShellSolid : Solid
    {
        private readonly Aabb _outside;
        private readonly Solid _made;

        /// <param name="holes">The wall (0 +x, 1 −x, 2 +y, 3 −y), the hole's side, its middle along the wall and its middle's height (m).</param>
        public BoxShellSolid(Aabb outside, double wall, IReadOnlyList<(int Wall, double Side, double Along, double Height)> holes)
        {
            (_outside, Wall, Holes) = (outside, wall, holes);
            Vec3 lo = outside.Min, hi = outside.Max;
            double past = hi.Z - lo.Z;
            _made = Box(lo, hi).Minus(Box(new Vec3(lo.X + wall, lo.Y + wall, lo.Z + wall), new Vec3(hi.X - wall, hi.Y - wall, hi.Z + past)));
            foreach (var (k, side, along, height) in holes)
            {
                // from outside the wall to its inner face
                double face = k == 0 ? hi.X : k == 1 ? lo.X : k == 2 ? hi.Y : lo.Y, sign = k % 2 == 0 ? 1 : -1, near = face - sign * wall, far = face + sign * wall;
                Vec3 At(double across, double u, double z) => k < 2 ? new Vec3(across, u, z) : new Vec3(u, across, z);
                Vec3 a = At(near, along - side / 2, height - side / 2), b = At(far, along + side / 2, height + side / 2);
                _made = _made.Minus(Box(Vec3.Min(a, b), Vec3.Max(a, b)));
            }
        }

        public double Wall { get; }

        public IReadOnlyList<(int Wall, double Side, double Along, double Height)> Holes { get; }

        public override Aabb Bounds => _outside;

        public override double Distance(Vec3 p) => _made.Distance(p);

        public override bool SameAs(Solid other) =>
            other is BoxShellSolid o && (Bounds.Min - o.Bounds.Min).Length < SameWithin && (Bounds.Max - o.Bounds.Max).Length < SameWithin && Math.Abs(Wall - o.Wall) < SameWithin &&
            Holes.Count == o.Holes.Count && Holes.Zip(o.Holes, (a, b) => a.Wall == b.Wall && Math.Abs(a.Side - b.Side) + Math.Abs(a.Along - b.Along) + Math.Abs(a.Height - b.Height) < SameWithin).All(x => x);

        /// <summary>One face of its floor and of its walls together (m²).</summary>
        internal double Faces()
        {
            var s = Bounds.Size;
            return s.X * s.Y + 2 * (s.X + s.Y - 2 * Wall) * (s.Z - Wall);
        }

        /// <summary>Where its faces lie along an axis (0 x, 1 y, 2 z), from the lowest.</summary>
        internal List<double> Faces(int axis)
        {
            double lo = axis == 0 ? Bounds.Min.X : axis == 1 ? Bounds.Min.Y : Bounds.Min.Z, hi = axis == 0 ? Bounds.Max.X : axis == 1 ? Bounds.Max.Y : Bounds.Max.Z;
            var at = new List<double> { lo, lo + Wall, hi };
            if (axis < 2) at.Add(hi - Wall);
            foreach (var h in Holes)
            {
                double middle = axis == 2 ? h.Height : h.Along;
                if (axis == 2 || (h.Wall < 2) == (axis == 1)) at.AddRange(new[] { middle - h.Side / 2, middle + h.Side / 2 });
            }

            at.Sort();
            for (int i = at.Count - 1; i > 0; i--)
                if (at[i] - at[i - 1] < SameWithin) at.RemoveAt(i);
            return at;
        }
    }
}
