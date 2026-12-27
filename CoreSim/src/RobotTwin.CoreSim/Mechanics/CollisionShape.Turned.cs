using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuvarlak-zarf] A solid turned on a lathe, drawn as a mesh: a cell, a reel, a printed wheel. Its hull has a corner every few degrees, and rolling from the one onto the next it lands on
    /// every flat between them: a steel roller of 9.3 mm let go at 1 m/s went on at 0.35 m/s a second later as a hull of 64 sides, at 0.96 as a cylinder. What touches things is the round it was
    /// drawn for, through its corners: a cylinder about its own axle, wherever in the body that lies, with the rings its rounded edges and its ends are of.
    /// </summary>
    public sealed partial class CollisionShape
    {
        /// <summary>The fewest corners a ring is drawn with to be taken for round, and the widest gap between two (rad).</summary>
        private const int LeastAround = 16;
        private const double WidestGap = 2 * Math.PI / 12;

        /// <summary>How far a ring's corners may be off one radius, of it.</summary>
        private const double RoundTo = 1e-3;

        /// <summary>The most rings one is of.</summary>
        private const int MostRings = 32;

        /// <summary>
        /// The rings its outline goes through, by how far along its axle they are (0: the middle of its tread, the widest two), each with its radius; null for all but such a turned solid. Its
        /// <see cref="Radius"/> and <see cref="HalfHeight"/> are its tread's then.
        /// </summary>
        internal (double Z, double R)[]? Rings { get; private set; }

        /// <summary>Its axle and the middle of its tread in the body's frame; the body's own z axis and its origin for a cylinder.</summary>
        internal Vec3 Axle { get; private set; } = Vec3.UnitZ;
        internal Vec3 Middle { get; private set; }
        private Quat _lies = Quat.Identity;

        private CollisionShape? _asTurned;

        /// <summary>The shape as it was drawn, before it grew with its temperature.</summary>
        internal CollisionShape Drawn => _grownFrom ?? this;

        /// <summary>The round solid this hull is drawn for, itself where it is of none.</summary>
        internal CollisionShape AsTurned => _asTurned ??= FindTurned();

        /// <summary>Where its middle is and how its axle lies (along z) with its body at a place.</summary>
        internal void Stands(Vec3 position, Quat orientation, out Vec3 middle, out Quat lies)
        {
            (middle, lies) = (position, orientation);
            if (Rings == null) return;
            middle += orientation.Rotate(Middle);
            lies = orientation * _lies;
        }

        /// <summary>How far along its axle one of its flat ends is, and how wide.</summary>
        internal (double Z, double R) EndOf(bool high) => Rings is { } rings ? rings[high ? rings.Length - 1 : 0] : (high ? HalfHeight : -HalfHeight, Radius);

        private CollisionShape FindTurned()
        {
            if (_grownFrom is { } drawn)
            {
                var was = drawn.AsTurned;
                if (ReferenceEquals(was, drawn)) return this;
                return was.Rings == null ? Sphere(was.Radius * _grownBy)
                    : Turned(Array.ConvertAll(was.Rings, r => (r.Z * _grownBy, r.R * _grownBy)), was.Middle * _grownBy, was.Axle, was._lies, this);
            }

            var corners = AllCorners;
            if (Kind != ShapeKind.ConvexHull || corners.Count < 2 * LeastAround || Planes.Length < LeastAround + 2 || Array.IndexOf(Shared, true) >= 0 || Array.IndexOf(Caster, true) >= 0)
                return this;
            if (IsBall(corners, out double ball)) return Sphere(ball);
            var tried = new List<Vec3>();
            foreach (var p in Planes)
            {
                // its axle stands on a flat end, the only face so many corners are on
                double size = p.Normal.Length;
                if (!(size > 0.5)) continue;
                var axle = p.Normal / size;
                bool again = false;
                foreach (var t in tried) again |= Math.Abs(t.Dot(axle)) > 1 - 1e-9;
                if (again) continue;
                int on = 0;
                foreach (var v in corners)
                    if (p.Distance(v) > -1e-5 * LocalRadius) on++;
                if (on < LeastAround) continue;
                tried.Add(axle);
                if (About(axle, p, corners) is { } turned) return turned;
            }

            return this;
        }

        /// <summary>A ball's mesh about the body's origin: every corner as far from it, and no face much nearer.</summary>
        private bool IsBall(IReadOnlyList<Vec3> corners, out double radius)
        {
            radius = 0;
            double least = double.PositiveInfinity;
            foreach (var v in corners)
            {
                double r = v.Length;
                radius = Math.Max(radius, r);
                least = Math.Min(least, r);
            }

            if (!(least > radius * (1 - RoundTo))) return false;
            foreach (var p in Planes)
                if (!(p.Offset > radius * Math.Cos(Math.PI / LeastAround) * Math.Cos(Math.PI / LeastAround))) return false;
            return true;
        }

        /// <summary>The solid turned about an axle that stands on its flat end <paramref name="end"/>, or null where its corners lie on no rings about one.</summary>
        private CollisionShape? About(Vec3 axle, HullPlane end, IReadOnlyList<Vec3> corners)
        {
            var u = (Math.Abs(axle.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(axle).Normalized();
            var v = axle.Cross(u);
            // the middle of the end's outer corners: the circle through them (I. Kåsa's fit)
            double lowU = double.PositiveInfinity, highU = double.NegativeInfinity, lowV = lowU, highV = highU, far = 0;
            var rim = new List<(double U, double V)>();
            foreach (var c in corners)
            {
                if (!(end.Distance(c) > -1e-5 * LocalRadius)) continue;
                double cu = u.Dot(c), cv = v.Dot(c);
                rim.Add((cu, cv));
                (lowU, highU, lowV, highV) = (Math.Min(lowU, cu), Math.Max(highU, cu), Math.Min(lowV, cv), Math.Max(highV, cv));
            }

            double mu = (lowU + highU) / 2, mv = (lowV + highV) / 2;
            foreach (var (cu, cv) in rim) far = Math.Max(far, Math.Sqrt((cu - mu) * (cu - mu) + (cv - mv) * (cv - mv)));
            double suu = 0, suv = 0, svv = 0, sur = 0, svr = 0, su = 0, sv = 0, sr = 0;
            int n = 0;
            foreach (var (cu, cv) in rim)
            {
                double a = cu - mu, b = cv - mv, r2 = a * a + b * b;
                if (r2 < 0.81 * far * far) continue;
                (suu, suv, svv, sur, svr, su, sv, sr) = (suu + a * a, suv + a * b, svv + b * b, sur + a * r2, svr + b * r2, su + a, sv + b, sr + r2);
                n++;
            }

            if (n < LeastAround) return null;
            (suu, suv, svv, sur, svr) = (suu - su * su / n, suv - su * sv / n, svv - sv * sv / n, sur - su * sr / n, svr - sv * sr / n);
            double det = suu * svv - suv * suv;
            if (!(det > 1e-6 * suu * svv)) return null;
            mu += (sur * svv - svr * suv) / (2 * det);
            mv += (svr * suu - sur * suv) / (2 * det);

            var at = new (double Z, double R, double Way)[corners.Count];
            double widest = 0;
            for (int i = 0; i < at.Length; i++)
            {
                double cu = u.Dot(corners[i]) - mu, cv = v.Dot(corners[i]) - mv;
                at[i] = (axle.Dot(corners[i]), Math.Sqrt(cu * cu + cv * cv), Math.Atan2(cv, cu));
                widest = Math.Max(widest, at[i].R);
            }

            Array.Sort(at, (a, b) => a.Z.CompareTo(b.Z));
            var rings = new List<(double Z, double R)>();
            var ways = new List<double>();
            for (int from = 0, to; from < at.Length; from = to)
            {
                double most = 0, along = 0;
                for (to = from; to < at.Length && at[to].Z - at[from].Z < 1e-4 * widest; to++) most = Math.Max(most, at[to].R);
                ways.Clear();
                double least = most;
                for (int i = from; i < to; i++)
                {
                    if (at[i].R < 0.98 * most) continue;   // (inside the ring, on a flat end)
                    ways.Add(at[i].Way);
                    along += at[i].Z;
                    least = Math.Min(least, at[i].R);
                }

                if (ways.Count < LeastAround || least < most * (1 - RoundTo) || rings.Count == 4 * MostRings) return null;
                ways.Sort();
                double gap = ways[0] + 2 * Math.PI - ways[ways.Count - 1];
                for (int i = 1; i < ways.Count; i++) gap = Math.Max(gap, ways[i] - ways[i - 1]);
                if (gap > WidestGap) return null;
                rings.Add((along / ways.Count, most));
            }

            // its tread: the widest two rings (of what is widest at one alone, a barrel or a cone, the corners go on touching)
            int first = 0, last = rings.Count - 1;
            while (rings[first].R < widest * (1 - RoundTo)) first++;
            while (rings[last].R < widest * (1 - RoundTo)) last--;
            double half = (rings[last].Z - rings[first].Z) / 2, middle = (rings[last].Z + rings[first].Z) / 2;
            if (!(half > 5e-3 * widest)) return null;
            var outline = new List<(double Z, double R)>();
            for (int i = 0; i < first; i++) Out(rings[i]);
            Out((middle - half, widest));
            Out((middle + half, widest));
            for (int i = last + 1; i < rings.Count; i++) Out(rings[i]);
            if (outline.Count > MostRings) return null;
            for (int i = 0; i < outline.Count; i++) outline[i] = (outline[i].Z - middle, outline[i].R);
            var lies = Between(axle);
            return Turned(outline.ToArray(), u * mu + v * mv + axle * middle, axle, lies, this);

            // (a ring on the line between its neighbours, or behind it, is none of its outline)
            void Out((double Z, double R) ring)
            {
                while (outline.Count > 1)
                {
                    var (a, b) = (outline[outline.Count - 2], outline[outline.Count - 1]);
                    if ((b.R - a.R) * (ring.Z - a.Z) - (ring.R - a.R) * (b.Z - a.Z) > 1e-6 * widest * (ring.Z - a.Z)) break;
                    outline.RemoveAt(outline.Count - 1);
                }

                outline.Add(ring);
            }
        }

        /// <summary>The turn that lays z along a way.</summary>
        private static Quat Between(Vec3 axle)
        {
            var across = Vec3.UnitZ.Cross(axle);
            double s = across.Length, c = axle.Z;
            if (s < 1e-12) return c > 0 ? Quat.Identity : Quat.FromAxisAngle(Vec3.UnitX, Math.PI);
            return Quat.FromAxisAngle(across / s, Math.Atan2(s, c));
        }

        private static CollisionShape Turned((double Z, double R)[] rings, Vec3 middle, Vec3 axle, Quat lies, CollisionShape hull)
        {
            double radius = 0, half = 0;
            foreach (var r in rings) radius = Math.Max(radius, r.R);
            foreach (var r in rings)
                if (r.R == radius) half = Math.Max(half, r.Z);
            return new CollisionShape(ShapeKind.Cylinder)
            {
                Radius = radius, HalfHeight = half, Rings = rings, Middle = middle, Axle = axle, _lies = lies, Volume = hull.Volume, BoundingRadius = hull.BoundingRadius,
                LocalCentre = hull.LocalCentre, _localRadius = hull.LocalRadius, _localLow = hull._localLow, _localHigh = hull._localHigh, _localBox = hull._localBox
            };
        }

        /// <summary>The furthest place of a turned solid along a way (body frame).</summary>
        private Vec3 TurnedSupport(Vec3 way)
        {
            var d = _lies.InverseRotate(way);
            double out1 = Math.Sqrt(d.X * d.X + d.Y * d.Y), most = double.NegativeInfinity;
            (double Z, double R) at = default;
            foreach (var r in Rings!)
            {
                double far = r.Z * d.Z + r.R * out1;
                if (far >= most) (most, at) = (far, r);
            }

            double aside = out1 > 1e-9 * d.Length ? at.R / out1 : 0;
            return Middle + _lies.Rotate(new Vec3(d.X * aside, d.Y * aside, at.Z));
        }

        /// <summary>How far a place (body frame) is off a turned solid, or how deep in it, and the way out.</summary>
        private bool TurnedDistance(Vec3 q, double maxDistance, out double distance, out Vec3 normal)
        {
            var p = _lies.InverseRotate(q - Middle);
            double rho = Math.Sqrt(p.X * p.X + p.Y * p.Y);
            var rings = Rings!;
            var (low, high) = (rings[0], rings[rings.Length - 1]);
            // the face it is furthest out of
            double most = low.Z - p.Z, nr = 0, nz = -1;
            if (p.Z - high.Z > most) (most, nr, nz) = (p.Z - high.Z, 0, 1);
            for (int i = 0; i + 1 < rings.Length; i++)
            {
                double dz = rings[i + 1].Z - rings[i].Z, dr = rings[i + 1].R - rings[i].R, along = Math.Sqrt(dz * dz + dr * dr);
                double far = ((rho - rings[i].R) * dz - (p.Z - rings[i].Z) * dr) / along;
                if (far > most) (most, nr, nz) = (far, dz / along, -dr / along);
            }

            if (most > 0)
            {
                // outside: from its nearest place, on a face or an edge
                double least = double.PositiveInfinity, wr = 0, wz = 0;
                void Near(double r, double z)
                {
                    double d2 = (rho - r) * (rho - r) + (p.Z - z) * (p.Z - z);
                    if (d2 < least) (least, wr, wz) = (d2, rho - r, p.Z - z);
                }

                Near(Math.Min(rho, low.R), low.Z);
                Near(Math.Min(rho, high.R), high.Z);
                for (int i = 0; i + 1 < rings.Length; i++)
                {
                    double dz = rings[i + 1].Z - rings[i].Z, dr = rings[i + 1].R - rings[i].R;
                    double t = Math.Max(0, Math.Min(1, ((p.Z - rings[i].Z) * dz + (rho - rings[i].R) * dr) / (dz * dz + dr * dr)));
                    Near(rings[i].R + t * dr, rings[i].Z + t * dz);
                }

                double away = Math.Sqrt(least);
                if (away > most * (1 + 1e-9) && away > 1e-12) (most, nr, nz) = (away, wr / away, wz / away);   // (straight out of a face it is that face's way, to the last digit)
            }

            distance = most;
            normal = _lies.Rotate(rho > 1e-12 ? new Vec3(nr * p.X / rho, nr * p.Y / rho, nz) : new Vec3(nr, 0, nz));
            return distance < maxDistance;
        }

        private Aabb TurnedBounds(Vec3 position, Quat orientation)
        {
            var a = orientation.Rotate(Axle);
            var at = position + orientation.Rotate(Middle);
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo;
            double x = Math.Sqrt(Math.Max(0, 1 - a.X * a.X)), y = Math.Sqrt(Math.Max(0, 1 - a.Y * a.Y)), z = Math.Sqrt(Math.Max(0, 1 - a.Z * a.Z));
            foreach (var r in Rings!)
            {
                Vec3 c = a * r.Z, e = new Vec3(x * r.R, y * r.R, z * r.R);
                lo = new Vec3(Math.Min(lo.X, c.X - e.X), Math.Min(lo.Y, c.Y - e.Y), Math.Min(lo.Z, c.Z - e.Z));
                hi = new Vec3(Math.Max(hi.X, c.X + e.X), Math.Max(hi.Y, c.Y + e.Y), Math.Max(hi.Z, c.Z + e.Z));
            }

            return new Aabb(at + lo, at + hi);
        }

        /// <summary>The turned solid with every face moved in by <paramref name="skin"/>: its outline between its axle and what each face leaves of it.</summary>
        private CollisionShape TurnedCore(out double skin)
        {
            var rings = Rings!;
            var (low, high) = (rings[0], rings[rings.Length - 1]);
            skin = Math.Min(1e-3, 0.4 * Math.Min(Radius, (high.Z - low.Z) / 2));
            var left = new List<(double Z, double R)> { (low.Z + skin, 0), (low.Z + skin, Radius), (high.Z - skin, Radius), (high.Z - skin, 0) };
            var next = new List<(double Z, double R)>();
            for (int i = 0; i + 1 < rings.Length; i++)
            {
                double dz = rings[i + 1].Z - rings[i].Z, dr = rings[i + 1].R - rings[i].R, along = Math.Sqrt(dz * dz + dr * dr), nr = dz / along, nz = -dr / along;
                double most = nr * rings[i].R + nz * rings[i].Z - skin;
                next.Clear();
                for (int c = 0; c < left.Count; c++)
                {
                    var (a, b) = (left[c], left[(c + 1) % left.Count]);
                    double fa = nr * a.R + nz * a.Z - most, fb = nr * b.R + nz * b.Z - most;
                    if (fa <= 0) next.Add(a);
                    if (fa < 0 && fb > 0 || fa > 0 && fb < 0) next.Add((a.Z + (b.Z - a.Z) * fa / (fa - fb), a.R + (b.R - a.R) * fa / (fa - fb)));
                }

                (left, next) = (next, left);
            }

            left.RemoveAll(r => !(r.R > 0));
            if (left.Count < 2)
            {
                skin = 0;
                return this;
            }

            left.Sort((a, b) => a.Z.CompareTo(b.Z));
            return Turned(left.ToArray(), Middle, Axle, _lies, this);
        }

        /// <summary>Whether its tread ends in an edge of its own on the side of a way, its end narrower than it.</summary>
        private bool Tapers(Vec3 dir) => Rings != null && EndOf(dir.Z > 0).R < Radius;

        /// <summary>Of the edges between its tread and its end on the side of a way, the furthest that way.</summary>
        private (double Z, double R) LowestEdge(Vec3 dir, double aside)
        {
            var rings = Rings!;
            bool high = dir.Z > 0;
            double most = double.NegativeInfinity;
            (double Z, double R) at = EndOf(high);
            for (int i = 0; i < rings.Length; i++)
            {
                var r = rings[high ? rings.Length - 1 - i : i];
                if (r.R == Radius) break;
                double far = r.Z * dir.Z + r.R * aside;
                if (far > most) (most, at) = (far, r);
            }

            return at;
        }

        /// <summary>
        /// A turned solid's places towards a way (<paramref name="dir"/>, its axle along z), as <see cref="CylinderCandidates"/> has them: its tread's two edges and middle, then the furthest
        /// of the edges beside it on that side, and six about its end where it faces that way.
        /// </summary>
        private int TurnedCandidates(Vec3 dir, Span<Vec3> output)
        {
            int n = 0;
            double len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y), dl = dir.Length;
            var end = EndOf(dir.Z > 0);
            var edge = LowestEdge(dir, len);
            if (len > 1e-6 * Math.Max(dl, 1e-12))
            {
                double x = dir.X / len, y = dir.Y / len;
                output[n++] = new Vec3(x * Radius, y * Radius, HalfHeight);
                output[n++] = new Vec3(x * Radius, y * Radius, -HalfHeight);
                output[n++] = new Vec3(x * Radius, y * Radius, 0);
                output[n++] = new Vec3(x * edge.R, y * edge.R, edge.Z);
            }

            if (Math.Abs(dir.Z) > 0.2 * dl)
                for (int i = 0; i < 6; i++) output[n++] = new Vec3(end.R * Math.Cos(i * Math.PI / 3), end.R * Math.Sin(i * Math.PI / 3), end.Z);
            return n;
        }
    }
}
