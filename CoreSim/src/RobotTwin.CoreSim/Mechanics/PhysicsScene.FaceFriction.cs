using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuz-surtunme] A face on a face is held by its corners, which carries any load and any tilt rightly, and rubs all over: its
    /// pressure is spread over the face, so turning it about its normal is braked at the mean distance of the face from its middle,
    /// not at its corners' (a disc 2/3 of its rim's, a square 0.54, a line half). Rubbing at the corners a spinning steel block of
    /// 60 mm stopped after 8.2 degrees where an even pressure gives 15.3. Each corner's friction, in the cone of its own load, acts
    /// that much nearer the middle of the load; its sliding force and its moment under a straight slide are the same.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Whether a face's friction acts over the face (false: at the corners that carry it).</summary>
        public bool FaceFriction { get; set; } = true;

        private const int MostFacePoints = 32;

        /// <summary>The relative velocity where a contact's friction acts.</summary>
        private Vec3 FrictionVelocity(in Contact c)
        {
            var v = RelativeVelocity(c);
            if (c.In.LengthSquared == 0) return v;
            var w = _state[c.SA].W;
            if (c.B >= 0) w -= _state[c.SB].W;
            return v + w.Cross(c.In);
        }

        /// <summary>What a contact's friction gives on A besides itself at the contact's point: a couple about the normal.</summary>
        private static Vec3 FrictionCouple(in Contact c) => c.In.LengthSquared == 0 ? Vec3.Zero : c.In.Cross(c.T1 * c.Pt1 + c.T2 * c.Pt2);

        private void SpreadFaceFriction()
        {
            if (!FaceFriction) return;
            for (int i = 0; i < _contactCount;)
            {
                ref var first = ref _contacts[i];
                int n = 1;
                bool flat = first.TreadCount == 0 && first.Mu > 0;
                while (i + n < _contactCount)
                {
                    ref var c = ref _contacts[i + n];
                    if (c.A != first.A || c.B != first.B) break;
                    // (a tread's points come before its patch; the points of two pieces of a body are not one face)
                    flat &= c.TreadCount == 0 && c.Mu > 0 && ((c.Key ^ first.Key) & ~0x1FFFL) == 0 && c.N.Dot(first.N) > 1 - 1e-9;
                    n++;
                }

                // a body in pieces stands on the ground by its hull's corners: a table's feet, a tube's rim
                if (flat && n >= 2 && n <= MostFacePoints && (first.B >= 0 || Bodies[first.A].Pieces == null)) SpreadFace(i, n);
                i += n;
            }
        }

        private void SpreadFace(int start, int n)
        {
            ref var first = ref _contacts[start];
            var u = first.N.AnyPerpendicular();
            var v = first.N.Cross(u);
            Span<double> x = stackalloc double[n], y = stackalloc double[n];
            double load = 0, lx = 0, ly = 0, mx = 0, my = 0;
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[start + q];
                var d = c.RA - first.RA;
                (x[q], y[q]) = (d.Dot(u), d.Dot(v));
                load += c.Pn;
                lx += c.Pn * x[q];
                ly += c.Pn * y[q];
                mx += x[q] / n;
                my += y[q] / n;
            }

            double near = Nearer(x, y, n, mx, my, RoundFace(in first));
            if (!(near < 1)) return;
            // about the middle of the load as the last substep had it: straight sliding then gives no moment it did not
            if (load > 0) (mx, my) = (lx / load, ly / load);
            for (int q = 0; q < n; q++)
            {
                ref var c = ref _contacts[start + q];
                c.Nearer = 1 - near;
                c.In = (u * (mx - x[q]) + v * (my - y[q])) * c.Nearer;
                ref var sa = ref _state[c.SA];
                bool b = c.B >= 0;
                double invM = b ? _state[c.SB].InvMass : 0;
                var invI = b ? _state[c.SB].InvI : Mat3.Zero;
                c.MassT1 = TangentMass(sa.InvMass, sa.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T1, b);
                c.MassT2 = TangentMass(sa.InvMass, sa.InvI, c.RA + c.In, invM, invI, c.RB + c.In, c.T2, b);
            }
        }

        /// <summary>
        /// The middle of each face's load follows its normals' solve: friction about where the load was would turn a body that only
        /// slides (a cylinder landing at 1 m/s came to turn 0.7 degrees on its way). What the friction given so far would have
        /// given from there is put right by a couple, the same on both bodies.
        /// </summary>
        private void CentreFaceFriction(int t, int run, int[]? index)
        {
            int Idx(int q) => index == null ? t + q : index[t + q];
            for (int q = 0; q < run;)
            {
                ref var first = ref _contacts[Idx(q)];
                int n = 1;
                while (q + n < run && _contacts[Idx(q + n)].A == first.A && _contacts[Idx(q + n)].B == first.B) n++;
                if (first.Nearer > 0)
                {
                    double load = 0;
                    Vec3 middle = Vec3.Zero, rub = Vec3.Zero;
                    for (int k = q; k < q + n; k++)
                    {
                        ref var c = ref _contacts[Idx(k)];
                        load += c.Pn;
                        middle += (c.RA - first.RA) * c.Pn;
                        rub += c.T1 * c.Pt1 + c.T2 * c.Pt2;
                    }

                    if (load > 0)
                    {
                        var by = middle * (first.Nearer / load) - first.In;
                        by -= first.N * by.Dot(first.N);
                        if (by.LengthSquared > 1e-24)
                        {
                            for (int k = q; k < q + n; k++) _contacts[Idx(k)].In += by;
                            ApplyAngular(first.SA, first.SB, by.Cross(rub));
                        }
                    }
                }

                q += n;
            }
        }

        /// <summary>A cylinder standing on its end: its rim's six points stand for a disc, not for a hexagon.</summary>
        private double RoundFace(in Contact c)
        {
            double r = 0;
            for (int e = 0; e < 2; e++)
            {
                int body = e == 0 ? c.A : c.B;
                if (body < 0) continue;
                if (Bodies[body].Pieces != null || _shapes[body] is not { Kind: ShapeKind.Cylinder } shape) continue;
                double up = AxleOf(body).Dot(c.N);
                if (!(Math.Abs(up) > 1 - 1e-6)) continue;
                double wide = shape.EndOf(up > 0 == (e == 1)).R;
                r = r == 0 ? wide : Math.Min(r, wide);
            }

            return r;
        }

        /// <summary>
        /// How far from the middle an evenly pressed face rubs on the whole, over how far its corners are: the mean distance of the
        /// points' convex outline from its centre (each edge's triangle: d/6·[t·√(d² + t²) + d²·asinh(t/d)]), over the points' own.
        /// </summary>
        private static double Nearer(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int n, double mx, double my, double round)
        {
            double corners = 0, far = 0;
            for (int q = 0; q < n; q++)
            {
                double r = Math.Sqrt((x[q] - mx) * (x[q] - mx) + (y[q] - my) * (y[q] - my));
                corners += r / n;
                far = Math.Max(far, r);
            }

            if (!(corners > 1e-9)) return 1;
            if (round > 0 && n >= 5 && far < 1.01 * round && corners > 0.99 * round) return 2.0 / 3;

            // the outline, by angle about the mean point (it is inside)
            Span<double> angle = stackalloc double[n];
            Span<int> order = stackalloc int[n];
            for (int q = 0; q < n; q++)
            {
                angle[q] = Math.Atan2(y[q] - my, x[q] - mx);
                int k = q;
                while (k > 0 && angle[order[k - 1]] > angle[q])
                {
                    order[k] = order[k - 1];
                    k--;
                }

                order[k] = q;
            }

            double area = 0, cx = 0, cy = 0;
            for (int q = 0; q < n; q++)
            {
                int a = order[q], b = order[(q + 1) % n];
                double cross = (x[a] - mx) * (y[b] - my) - (x[b] - mx) * (y[a] - my);
                area += cross / 2;
                cx += cross * (x[a] + x[b] - 2 * mx) / 6;
                cy += cross * (y[a] + y[b] - 2 * my) / 6;
            }

            // an edge, or a strip far thinner than it is long: a line rubs at half its ends' distance
            if (area < 1e-3 * far * far) return 0.5;
            (cx, cy) = (mx + cx / area, my + cy / area);
            double sum = 0;
            for (int q = 0; q < n; q++)
            {
                int a = order[q], b = order[(q + 1) % n];
                double ex = x[b] - x[a], ey = y[b] - y[a], l = Math.Sqrt(ex * ex + ey * ey);
                if (l < 1e-12) continue;
                (ex, ey) = (ex / l, ey / l);
                double d = (x[a] - cx) * ey - (y[a] - cy) * ex, t0 = (x[a] - cx) * ex + (y[a] - cy) * ey, t1 = t0 + l;
                if (!(d > 1e-12)) continue;
                double F(double t) => t * Math.Sqrt(d * d + t * t) + d * d * Math.Log((t + Math.Sqrt(d * d + t * t)) / d);
                sum += d / 6 * (F(t1) - F(t0));
            }

            return Math.Max(0.5, Math.Min(1, sum / area / corners));
        }
    }
}
