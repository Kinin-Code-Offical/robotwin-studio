using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [ara-referans] A plane, an axis or a point a part has no surface at: midway between two of its faces, where two of them
    /// meet, the axis through two holes' centres. Two features of one part give it, and it goes with the part.
    /// </summary>
    public static class MateReference
    {
        /// <summary>
        /// What two features of one part give between them, the likeliest first: at most one plane, one axis and one point. The same
        /// whichever is named first. Empty where they give nothing (a feature with itself).
        /// </summary>
        public static IReadOnlyList<MateFeature> Between(MateFeature a, MateFeature b)
        {
            var list = new List<MateFeature>(3);
            if (a.Kind > b.Kind) (a, b) = (b, a);
            Vec3 pa = a.Origin, pb = b.Origin, da = a.Direction.Normalized(), db = b.Direction.Normalized(), middle = (pa + pb) / 2;
            double near = 1e-9;   // m: the same place
            bool along = Math.Abs(da.Dot(db)) > 1 - 1e-9;
            switch (a.Kind, b.Kind)
            {
                case (MateFeatureKind.Plane, MateFeatureKind.Plane) when along:
                    if (Math.Abs((pb - pa).Dot(da)) > near) Plane(middle, da);
                    break;
                case (MateFeatureKind.Plane, MateFeatureKind.Plane):
                {
                    // where the two meet, nearest their middle; and the plane that mirrors one onto the other
                    var line = da.Cross(db).Normalized();
                    double c = da.Dot(db), s = 1 - c * c, ha = (pa - middle).Dot(da), hb = (pb - middle).Dot(db);
                    var on = middle + da * ((ha - hb * c) / s) + db * ((hb - ha * c) / s);
                    Axis(on, line);
                    Plane(on, (da - db).Normalized());
                    break;
                }

                case (MateFeatureKind.Axis, MateFeatureKind.Axis) when along:
                {
                    var apart = (pb - pa) - da * (pb - pa).Dot(da);
                    if (apart.Length <= near) break;
                    Axis(middle, da);
                    Plane(middle, da.Cross(apart).Normalized());
                    break;
                }

                case (MateFeatureKind.Axis, MateFeatureKind.Axis):
                {
                    // the middle of the shortest way between them, and the axis square to both there
                    var w = pa - pb;
                    double c = da.Dot(db), s = 1 - c * c, p = da.Dot(w), q = db.Dot(w);
                    var na = pa + da * ((c * q - p) / s);
                    var nb = pb + db * ((q - c * p) / s);
                    Point((na + nb) / 2);
                    Axis((na + nb) / 2, da.Cross(db).Normalized());
                    break;
                }

                case (MateFeatureKind.Plane, MateFeatureKind.Axis):
                {
                    double c = da.Dot(db);
                    if (Math.Abs(c) > 1e-6) Point(pb + db * ((pa - pb).Dot(da) / c));
                    else Plane(pb, da.Cross(db).Normalized());   // along the plane: the one through the axis, square to it
                    break;
                }

                case (MateFeatureKind.Point, MateFeatureKind.Point):
                    if ((pb - pa).Length <= near) break;
                    Point(middle);
                    Axis(middle, (pb - pa).Normalized());
                    Plane(middle, (pb - pa).Normalized());
                    break;
                case (MateFeatureKind.Axis, MateFeatureKind.Point):
                    Plane(pb, da);
                    if (((pb - pa) - da * (pb - pa).Dot(da)).Length > near) Axis(pb, da);
                    break;
                case (MateFeatureKind.Plane, MateFeatureKind.Point):
                    if (Math.Abs((pb - pa).Dot(da)) > near) Plane(pb, da);
                    Axis(pb, da);
                    break;
            }

            return list;

            void Plane(Vec3 p, Vec3 n) => list.Add(MateFeature.In(a.Object, MateFeatureKind.Plane, p, Sign(n)));
            void Axis(Vec3 p, Vec3 d) => list.Add(MateFeature.In(a.Object, MateFeatureKind.Axis, p, Sign(d)));
            void Point(Vec3 p) => list.Add(MateFeature.In(a.Object, MateFeatureKind.Point, p, Vec3.UnitZ));

            // the same way round whichever feature came first
            static Vec3 Sign(Vec3 d)
            {
                double lead = Math.Abs(d.X) > 1e-9 ? d.X : Math.Abs(d.Y) > 1e-9 ? d.Y : d.Z;
                return lead < 0 ? -d : d;
            }
        }

        /// <summary>A part's own references: the middle planes of its box, the axes through its middle, the middle itself.</summary>
        public static IReadOnlyList<MateFeature> OwnOf(string objectId, Vec3 min, Vec3 max)
        {
            var middle = (min + max) / 2;
            var list = new List<MateFeature>(7);
            foreach (var d in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }) list.Add(MateFeature.In(objectId, MateFeatureKind.Plane, middle, d));
            foreach (var d in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }) list.Add(MateFeature.In(objectId, MateFeatureKind.Axis, middle, d));
            list.Add(MateFeature.In(objectId, MateFeatureKind.Point, middle, Vec3.UnitZ));
            return list;
        }
    }
}
