using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Fluids
{
    /// <summary>Submerged part of a body under a plane: volume (m³) and centre of buoyancy (world).</summary>
    public readonly struct Submersion
    {
        public Submersion(double volume, Vec3 centroid, double fraction)
        {
            Volume = volume;
            Centroid = centroid;
            Fraction = fraction;
        }

        public double Volume { get; }
        public Vec3 Centroid { get; }

        /// <summary>Submerged volume / total volume.</summary>
        public double Fraction { get; }
    }

    /// <summary>
    /// [fluid] Closed-surface description of a collision shape for exact submerged-volume computation:
    /// spheres analytically (spherical cap), everything else as a closed triangle mesh (boxes exactly,
    /// cylinders as a 32-gon prism with the radius corrected to the true cross-section area, convex
    /// hulls and meshes from their triangles). Cached per shape.
    /// </summary>
    public sealed class HydroShape
    {
        private static readonly ConditionalWeakTable<CollisionShape, HydroShape> Cache = new ConditionalWeakTable<CollisionShape, HydroShape>();

        internal Vec3[] V = Array.Empty<Vec3>();
        internal int[] T = Array.Empty<int>();

        /// <summary>
        /// [ortak-kose] The corners in the world, of the shape this thread asked for last. A shape is one for all the worlds that have the
        /// part (a ready part's is made once): kept with it, the corners of one world's part were written over by another's, and two
        /// underwater worlds run at once each floated on the other's.
        /// </summary>
        [ThreadStatic] private static Vec3[]? t_world;

        public bool IsSphere { get; private set; }
        public double Radius { get; private set; }
        public double Volume { get; private set; }

        /// <summary>Drag area C_D·A (m²) for flow along the body x, y, z axes (fully immersed, Newton regime).</summary>
        public Vec3 DragArea { get; private set; }

        /// <summary>
        /// [suda-surukleme] Which way it is round, as <see cref="RigidBody.DragRound"/>: 3 a ball, 0/1/2 about that axis, −1 flat faces. A round
        /// section shows the flow the same width however it is turned; a block shows it two faces at once.
        /// </summary>
        public int Round { get; private set; } = -1;

        /// <summary>[suda-surukleme] C_D·A (m²) for the flow along the unit direction <paramref name="u"/> of the body's frame.</summary>
        public double DragAreaAlong(Vec3 u)
        {
            double x = Math.Abs(u.X) * DragArea.X, y = Math.Abs(u.Y) * DragArea.Y, z = Math.Abs(u.Z) * DragArea.Z;
            return Round switch
            {
                3 => Math.Sqrt(x * x + y * y + z * z),
                0 => x + Math.Sqrt(y * y + z * z),
                1 => y + Math.Sqrt(x * x + z * z),
                2 => z + Math.Sqrt(x * x + y * y),
                _ => x + y + z
            };
        }

        /// <summary>Equivalent-sphere diameter (m), the length of the Reynolds number.</summary>
        public double Length { get; private set; }

        public int TriangleCount => T.Length / 3;

        public static HydroShape For(CollisionShape shape)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(shape, out var h)) return h;
                h = Build(shape);
                Cache.Add(shape, h);
                return h;
            }
        }

        /// <summary>The area of its shadow along a direction (m²), exact for a convex surface.</summary>
        private double Shadow(Vec3 u)
        {
            double sum = 0;
            for (int i = 0; i + 2 < T.Length; i += 3) sum += Math.Abs((V[T[i + 1]] - V[T[i]]).Cross(V[T[i + 2]] - V[T[i]]).Dot(u));
            return sum / 4;
        }

        /// <summary>A model's own: its shadow at 45° between two axes keeps the width where that section is round, and shows both faces where it is flat.</summary>
        private int RoundAxis()
        {
            Vec3[] e = { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ };
            var round = new bool[3];
            for (int k = 0; k < 3; k++)
            {
                Vec3 p = e[(k + 1) % 3], q = e[(k + 2) % 3];
                double a = Shadow(p), b = Shadow(q), seen = (Shadow((p + q) / Math.Sqrt(2)) + Shadow((p - q) / Math.Sqrt(2))) / 2;
                round[k] = Math.Abs(seen - Math.Sqrt((a * a + b * b) / 2)) < Math.Abs(seen - (a + b) / Math.Sqrt(2));
            }

            return round[0] && round[1] && round[2] ? 3 : Array.IndexOf(round, true);
        }

        private static HydroShape Build(CollisionShape s)
        {
            var h = new HydroShape();
            switch (s.Kind)
            {
                case ShapeKind.Sphere:
                    h.IsSphere = true;
                    h.Round = 3;
                    h.Radius = s.Radius;
                    h.Volume = 4.0 / 3 * Math.PI * s.Radius * s.Radius * s.Radius;
                    double a = Math.PI * s.Radius * s.Radius * 0.47;
                    h.DragArea = new Vec3(a, a, a);
                    break;
                case ShapeKind.Box:
                {
                    var e = s.HalfExtents;
                    h.SetMesh(BoxMesh(e));
                    // Flat-faced block: C_D ≈ 1.05 (cube face-on, Hoerner).
                    h.DragArea = new Vec3(4 * e.Y * e.Z, 4 * e.X * e.Z, 4 * e.X * e.Y) * 1.05;
                    break;
                }

                case ShapeKind.Cylinder:
                {
                    double r = s.Radius, hh = s.HalfHeight;
                    h.SetMesh(CylinderMesh(r, hh, 32));
                    // Side-on C_D ≈ 1.0 (subcritical), end-on C_D ≈ 0.82 for L/D ≈ 1–2 (Hoerner, Fluid-Dynamic Drag, ch. 3).
                    double side = 2 * r * 2 * hh * 1.0;
                    h.DragArea = new Vec3(side, side, Math.PI * r * r * 0.82);
                    h.Round = 2;
                    break;
                }

                default:
                {
                    MeshModel? mesh = s.Mesh;
                    if (mesh == null && s.Vertices.Count >= 4)
                    {
                        var hull = ConvexHull.Compute(s.Vertices);
                        if (!hull.IsDegenerate) mesh = hull.ToMesh();
                    }

                    if (mesh != null) h.SetMesh(mesh);
                    var b = h.Bounds();
                    var sz = b.Max - b.Min;
                    h.DragArea = new Vec3(sz.Y * sz.Z, sz.X * sz.Z, sz.X * sz.Y) * 1.0;
                    h.Round = h.RoundAxis();
                    break;
                }
            }

            if (!h.IsSphere)
            {
                if (h.ComputeVolume() < 0)
                {
                    // Inward-wound mesh: flip so that submerged tetrahedra count positive.
                    for (int i = 0; i < h.T.Length; i += 3) (h.T[i + 1], h.T[i + 2]) = (h.T[i + 2], h.T[i + 1]);
                }

                h.Volume = Math.Abs(h.ComputeVolume());
                if (h.Volume <= 0) h.Volume = s.Volume;
            }

            h.Length = 2 * Math.Pow(3 * Math.Max(1e-12, h.Volume) / (4 * Math.PI), 1.0 / 3);
            return h;
        }

        private void SetMesh(MeshModel m)
        {
            V = m.Vertices.ToArray();
            T = m.Indices.ToArray();
        }

        private (Vec3 Min, Vec3 Max) Bounds()
        {
            if (V.Length == 0) return (Vec3.Zero, Vec3.Zero);
            var lo = V[0];
            var hi = V[0];
            foreach (var v in V)
            {
                lo = Vec3.Min(lo, v);
                hi = Vec3.Max(hi, v);
            }

            return (lo, hi);
        }

        private double ComputeVolume()
        {
            double vol = 0;
            for (int i = 0; i < T.Length; i += 3) vol += V[T[i]].Dot(V[T[i + 1]].Cross(V[T[i + 2]])) / 6;
            return vol;
        }

        private static MeshModel BoxMesh(Vec3 e)
        {
            var m = new MeshModel();
            for (int i = 0; i < 8; i++) m.AddVertex(new Vec3((i & 1) != 0 ? e.X : -e.X, (i & 2) != 0 ? e.Y : -e.Y, (i & 4) != 0 ? e.Z : -e.Z));
            int[] q =
            {
                0, 2, 3, 1,   // -z
                4, 5, 7, 6,   // +z
                0, 1, 5, 4,   // -y
                2, 6, 7, 3,   // +y
                0, 4, 6, 2,   // -x
                1, 3, 7, 5    // +x
            };
            for (int f = 0; f < 6; f++)
            {
                m.AddTriangle(q[4 * f], q[4 * f + 1], q[4 * f + 2]);
                m.AddTriangle(q[4 * f], q[4 * f + 2], q[4 * f + 3]);
            }

            return m;
        }

        private static MeshModel CylinderMesh(double r, double hh, int n)
        {
            // Radius scaled so the n-gon has the circle's area: r' = r·√(2π/(n·sin(2π/n))).
            double rr = r * Math.Sqrt(2 * Math.PI / (n * Math.Sin(2 * Math.PI / n)));
            var m = new MeshModel();
            int top = m.AddVertex(new Vec3(0, 0, hh)), bot = m.AddVertex(new Vec3(0, 0, -hh));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                m.AddVertex(new Vec3(rr * Math.Cos(a), rr * Math.Sin(a), hh));
                m.AddVertex(new Vec3(rr * Math.Cos(a), rr * Math.Sin(a), -hh));
            }

            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int t0 = 2 + 2 * i, b0 = 3 + 2 * i, t1 = 2 + 2 * j, b1 = 3 + 2 * j;
                m.AddTriangle(top, t0, t1);
                m.AddTriangle(bot, b1, b0);
                m.AddTriangle(t0, b0, b1);
                m.AddTriangle(t0, b1, t1);
            }

            return m;
        }

        /// <summary>
        /// Submerged volume and centroid below the plane through <paramref name="planePoint"/> with upward
        /// normal <paramref name="n"/>. Mesh shapes: every triangle is clipped to the submerged half-space and
        /// the signed tetrahedra it forms with a point on the plane are summed (the water-plane lid adds
        /// none) — exact for any closed polyhedron. Spheres: spherical cap.
        /// </summary>
        public Submersion Submerge(Vec3 position, Quat orientation, Vec3 planePoint, Vec3 n)
        {
            if (IsSphere)
            {
                double zc = (position - planePoint).Dot(n);
                double r = Radius;
                double hcap = Math.Max(0, Math.Min(2 * r, r - zc));
                if (hcap <= 0) return new Submersion(0, position, 0);
                double vol = Math.PI * hcap * hcap * (3 * r - hcap) / 3;
                double off = hcap >= 2 * r ? 0 : 3 * (2 * r - hcap) * (2 * r - hcap) / (4 * (3 * r - hcap));
                return new Submersion(vol, position - n * off, vol / Volume);
            }

            if (T.Length == 0) return new Submersion(0, position, 0);
            var world = t_world;
            if (world == null || world.Length < V.Length) t_world = world = new Vec3[V.Length];
            for (int i = 0; i < V.Length; i++) world[i] = position + orientation.Rotate(V[i]);
            var o = planePoint;
            double total = 0;
            var moment = Vec3.Zero;
            Span<Vec3> poly = stackalloc Vec3[4];
            for (int t = 0; t < T.Length; t += 3)
            {
                var a = world[T[t]];
                var b = world[T[t + 1]];
                var c = world[T[t + 2]];
                double da = (a - o).Dot(n), db = (b - o).Dot(n), dc = (c - o).Dot(n);
                if (da >= 0 && db >= 0 && dc >= 0) continue;
                int k;
                if (da <= 0 && db <= 0 && dc <= 0)
                {
                    poly[0] = a;
                    poly[1] = b;
                    poly[2] = c;
                    k = 3;
                }
                else
                {
                    k = 0;
                    Clip(a, da, b, db, poly, ref k);
                    Clip(b, db, c, dc, poly, ref k);
                    Clip(c, dc, a, da, poly, ref k);
                }

                for (int j = 1; j + 1 < k; j++)
                {
                    var p0 = poly[0] - o;
                    var p1 = poly[j] - o;
                    var p2 = poly[j + 1] - o;
                    double v = p0.Dot(p1.Cross(p2)) / 6;
                    total += v;
                    moment += (p0 + p1 + p2) * (v / 4);
                }
            }

            if (total <= 1e-15) return new Submersion(0, position, 0);
            return new Submersion(total, o + moment / total, Math.Min(1, total / Volume));
        }

        private static void Clip(Vec3 p, double dp, Vec3 q, double dq, Span<Vec3> poly, ref int k)
        {
            // Sutherland–Hodgman edge step for the half-space d ≤ 0.
            if (dp <= 0 && k < poly.Length) poly[k++] = p;
            if ((dp < 0 && dq > 0) || (dp > 0 && dq < 0))
            {
                double t = dp / (dp - dq);
                if (k < poly.Length) poly[k++] = p + (q - p) * t;
            }
        }

        /// <summary>
        /// [su-donus] What the water's push against its turning is about <paramref name="com"/>, for ½ρ = 1: over the wet part of every face
        /// that goes into the water, −∫ r × n (ω × r · n)² dA, exact (after <see cref="Submerge"/>, the corners in the world). Taken at the
        /// middle of each triangle, a box, whose faces are two triangles each, was pushed to one side of the way it turned (a boat
        /// pitching over waves rolled and yawed by itself, to the side its faces happened to be split), a square plate turning about its
        /// middle met a seventh of its water, and a face was wet or dry as a whole.
        /// </summary>
        internal Vec3 SpinPush(Vec3 com, Vec3 w, Vec3 planePoint, Vec3 n)
        {
            var world = t_world!;
            var push = Vec3.Zero;
            Span<Vec3> wet = stackalloc Vec3[5];
            Span<Vec3> into = stackalloc Vec3[6];
            Span<double> depth = stackalloc double[5];
            for (int t = 0; t < T.Length; t += 3)
            {
                Vec3 a = world[T[t]], b = world[T[t + 1]], c = world[T[t + 2]];
                var cross = (b - a).Cross(c - a);
                double twice = cross.Length;
                if (!(twice > 0)) continue;
                var fn = cross / twice;
                double va = w.Cross(a - com).Dot(fn), vb = w.Cross(b - com).Dot(fn), vc = w.Cross(c - com).Dot(fn);
                if (va <= 0 && vb <= 0 && vc <= 0) continue;
                double da = (a - planePoint).Dot(n), db = (b - planePoint).Dot(n), dc = (c - planePoint).Dot(n);
                if (da >= 0 && db >= 0 && dc >= 0) continue;
                int k = 0;
                Clip(a, da, b, db, wet, ref k);
                Clip(b, db, c, dc, wet, ref k);
                Clip(c, dc, a, da, wet, ref k);
                // of that, what goes into the water
                for (int i = 0; i < k; i++) depth[i] = -w.Cross(wet[i] - com).Dot(fn);
                int m = 0;
                for (int i = 0; i < k; i++) Clip(wet[i], depth[i], wet[(i + 1) % k], depth[(i + 1) % k], into, ref m);
                var arm = Vec3.Zero;   // ∫ r v² dA
                for (int j = 1; j + 1 < m; j++)
                {
                    Vec3 p = into[0] - com, q = into[j] - com, s = into[j + 1] - com;
                    double area = (q - p).Cross(s - p).Dot(fn) / 2;
                    double f = w.Cross(p).Dot(fn), g = w.Cross(q).Dot(fn), h = w.Cross(s).Dot(fn);
                    double ff = f * f, gg = g * g, hh = h * h, fg = f * g, gh = g * h, hf = h * f;
                    arm += (p * (3 * ff + gg + hh + 2 * fg + 2 * hf + gh) + q * (3 * gg + ff + hh + 2 * fg + 2 * gh + hf) + s * (3 * hh + ff + gg + 2 * gh + 2 * hf + fg)) * (area / 30);
                }

                push += fn.Cross(arm);
            }

            return push;
        }
    }

    /// <summary>What the water did to a body in the last step.</summary>
    public struct HydroReadout
    {
        public double SubmergedVolume, Fraction, Depth, Reynolds;
        public Vec3 Buoyancy, Drag, CenterOfBuoyancy;

        /// <summary>[dalga-ivmesi] What the water speeding up in its waves pushes it with (N).</summary>
        public Vec3 Waves;
        public double AddedMass;
    }

    /// <summary>
    /// [fluid] Forces of a liquid on a rigid body, applied once per physics step:
    /// <list type="bullet">
    /// <item>Buoyancy F_b = −ρ·g·V_sub at the centre of buoyancy (Archimedes) from the exactly clipped
    /// submerged volume; waves tilt the clipping plane to the local surface slope.</item>
    /// <item>[dalga-ivmesi] The waves' own push (Froude–Krylov) and that on the water it carries: (1 + C_a)·ρ·V_sub times the water's acceleration.</item>
    /// <item>Drag F = −½ρ·C_D(Re)·A·|u|·u relative to the moving water (current + wave orbital velocity),
    /// C_D·A of the shape from the side it is met on (a ball's the same from every side), scaled by the submerged fraction; C_D(Re) follows Schiller–Naumann
    /// 24/Re·(1 + 0.15Re^0.687) in the viscous range (glycerin, honey, small bodies), never below the shape's
    /// Newton-regime value. Limited so it cannot reverse the velocity within a step.</item>
    /// <item>Rotational damping: every wet place of a face pushing into the liquid by its rotation gets ½ρ·(ω×r·n)², summed over the faces.</item>
    /// <item>Added mass m_a = C_a·ρ·V_sub (C_a = 0.5, the sphere value, used for all shapes): implemented by
    /// scaling the hydro and gravity forces by m/(m + m_a), i.e. (m + m_a)·a = F for free motion in the liquid.</item>
    /// </list>
    /// </summary>
    public static class HydroForces
    {
        public const double AddedMassCoefficient = 0.5;

        public static double SchillerNaumann(double re) => re < 1e-6 ? 1e6 : re < 1000 ? 24 / re * (1 + 0.15 * Math.Pow(re, 0.687)) : 0.44;

        /// <param name="at">[f-acik-su] Where the shape's centre sits (world), when not at the body's centre of mass: a hollow
        /// hull's outer box above its floor.</param>
        /// <param name="addedMass">False when the caller adds the water's mass itself (over a whole jointed assembly, whose
        /// parts' weights and buoyancies balance only together).</param>
        public static HydroReadout Apply(RigidBody b, HydroShape shape, WaterBody w, double time, double dt, Vec3 gravity, Vec3? at = null, bool addedMass = true)
        {
            var r = new HydroReadout();
            if (b.IsStatic) return r;
            var pos = at ?? b.Position;
            var com = b.Position;
            if (!w.ContainsXY(pos.X, pos.Y) || pos.Z < w.Min.Z - shape.Length) return r;
            double eta = w.SurfaceAt(pos.X, pos.Y, time);
            var n = w.NormalAt(pos.X, pos.Y, time);
            var sub = shape.Submerge(pos, b.Orientation, new Vec3(pos.X, pos.Y, eta), n);
            r.Depth = eta - pos.Z;
            if (sub.Volume <= 0) return r;
            double rho = w.Liquid.Density;
            r.SubmergedVolume = sub.Volume;
            r.Fraction = sub.Fraction;
            r.CenterOfBuoyancy = sub.Centroid;
            var fb = gravity * (-rho * sub.Volume);
            b.AddForceAtPoint(fb, sub.Centroid);
            r.Buoyancy = fb;

            double ma = AddedMassCoefficient * rho * sub.Volume;
            r.AddedMass = ma;
            // [dalga-ivmesi] the water of its waves, speeding up, pushes what floats in it as it would the water in its place, and the water it
            // carries along with it: what floats rides the waves with the water, up and down and to and fro. With its buoyancy
            // alone a buoy went over the crests a tenth higher than the water did, and stayed where it was while the water swung past.
            var waves = w.AccelerationAt(sub.Centroid, time) * (rho * sub.Volume + ma);
            if (waves.LengthSquared > 0) b.AddForceAtPoint(waves, sub.Centroid);
            r.Waves = waves;
            double meff = b.Mass + ma;
            var rel = b.Velocity + b.AngularVelocity.Cross(sub.Centroid - com) - w.VelocityAt(sub.Centroid, time);
            double sp = rel.Length;
            var fd = Vec3.Zero;
            if (sp > 1e-9)
            {
                var lb = b.Orientation.InverseRotate(rel) / sp;
                double cda = shape.DragAreaAlong(lb);
                double re = rho * sp * shape.Length / Math.Max(1e-9, w.Liquid.Viscosity);
                r.Reynolds = re;
                double fre = Math.Max(1.0, SchillerNaumann(re) / 0.47);
                double k = 0.5 * rho * cda * fre * sub.Fraction * sp;
                // [su-donus] where the water is, not at the body's middle: taken there with the speed of the wet part's middle, a rocking hull's
                // drag pushed it along and gave it speed out of its rocking. No more than stops that place in a step.
                var arm = (sub.Centroid - com).Cross(rel / sp);
                k = Math.Min(k, 1 / ((1 / meff + arm.Dot(b.InverseInertiaWorld() * arm)) * Math.Max(1e-6, dt)));
                fd = rel * -k;
                b.AddForceAtPoint(fd, sub.Centroid);
            }

            r.Drag = fd;
            // Face-wise rotational damping (meshes); spheres: Stokes-like rotational drag 8πμr³ω.
            var wv = b.AngularVelocity;
            if (wv.LengthSquared > 1e-10)
            {
                if (shape.IsSphere)
                {
                    b.AddTorque(wv * (-8 * Math.PI * w.Liquid.Viscosity * Math.Pow(shape.Radius, 3) * sub.Fraction));
                }
                else
                {
                    var torque = shape.SpinPush(com, wv, new Vec3(pos.X, pos.Y, eta), n) * (0.5 * rho);
                    // Limit to what would stop the spin within a step about the weakest axis.
                    double imin = Math.Min(b.Inertia.X, Math.Min(b.Inertia.Y, b.Inertia.Z));
                    double tmax = imin * wv.Length / Math.Max(1e-6, dt);
                    if (torque.Length > tmax) torque = torque * (tmax / torque.Length);
                    b.AddTorque(torque);
                }
            }

            // Added mass: (m + m_a)·a = m·g + F_hydro  ⇒  extra = −m_a/(m + m_a)·(m·g + F_hydro).
            if (!addedMass) return r;
            var free = gravity * b.Mass + fb + fd + waves;
            b.AddForce(free * (-ma / meff));
            return r;
        }
    }
}
