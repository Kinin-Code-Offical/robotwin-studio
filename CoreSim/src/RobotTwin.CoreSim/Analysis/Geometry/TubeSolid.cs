using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Geometry
{
    /// <summary>[boru-gerilme] A tube along z about the origin, open at both ends, or a cup with a floor at its lower one.</summary>
    public sealed class TubeSolid : Solid
    {
        private readonly CylinderSolid _outside, _bore;

        /// <param name="bottom">How thick its floor is (m); 0: none.</param>
        public TubeSolid(double outer, double inner, double halfHeight, double bottom = 0)
        {
            (Outer, Inner, HalfHeight, Bottom) = (outer, inner, halfHeight, bottom);
            _outside = new CylinderSolid(Vec3.Zero, outer, halfHeight);
            double low = bottom > 0 ? bottom - halfHeight : -2 * halfHeight - outer, high = 2 * halfHeight + outer;
            _bore = new CylinderSolid(new Vec3(0, 0, (low + high) / 2), inner, (high - low) / 2);
        }

        public double Outer { get; }

        public double Inner { get; }

        public double HalfHeight { get; }

        public double Bottom { get; }

        public override Aabb Bounds => _outside.Bounds;

        public override double Distance(Vec3 p) => Math.Max(_outside.Distance(p), -_bore.Distance(p));

        public override bool SameAs(Solid other) => other is TubeSolid o && Math.Abs(Outer - o.Outer) < SameWithin && Math.Abs(Inner - o.Inner) < SameWithin
                                                    && Math.Abs(HalfHeight - o.HalfHeight) < SameWithin && Math.Abs(Bottom - o.Bottom) < SameWithin;

        public override IReadOnlyList<(int Axis, double At, double Area)> Flats => _outside.Flats;
    }
}
