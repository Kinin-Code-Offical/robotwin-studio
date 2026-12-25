using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>[kirilma-mekanigi] A crack in a part: a point where it opens on the surface (mm), its plane's normal, its front's direction, its length (mm).</summary>
    public sealed class CrackSpec
    {
        public Vec3 Point { get; set; }
        public Vec3 Normal { get; set; } = Vec3.UnitZ;
        public Vec3 Front { get; set; } = Vec3.UnitX;
        public double LengthMm { get; set; }

        /// <summary>
        /// [kirilma-mekanigi-2] The crack's length along the surface (mm, 2c): a semi-elliptical surface crack centred on
        /// <see cref="Point"/>, <see cref="LengthMm"/> deep (a); 0: an edge crack across the part with a straight front.
        /// </summary>
        public double SurfaceLengthMm { get; set; }
    }

    /// <summary>[kirilma-mekanigi] A load cycle for the crack's growth: the force's swing (N, the study's force its top) and Paris's law.</summary>
    public sealed class CrackCycles
    {
        public double DeltaForce { get; set; }

        /// <summary>Paris's C (m/cycle for ΔK in MPa·√m) and m; ΔK_th (Pa·√m, 0: none).</summary>
        public double ParisC { get; set; }

        public double ParisM { get; set; }
        public double Threshold { get; set; }
    }

    public sealed class PartCrackResult
    {
        /// <summary>Stress intensities (Pa·√m), averaged along the front, and J (J/m²).</summary>
        public double KI { get; set; }

        public double KII { get; set; }
        public double KIII { get; set; }
        public double J { get; set; }

        /// <summary>The intensity of the same energy release rate in mode I: √(K_I² + K_II² + K_III²/(1 − ν)).</summary>
        public double KEquivalent { get; set; }

        public double FrontLengthMm { get; set; }

        /// <summary>[kirilma-mekanigi-2] A surface crack's K_I along its front: at each parametric angle φ (°, 0 and 180 at the surface, 90 the deepest).</summary>
        public List<(double PhiDeg, double K)> FrontK { get; } = new List<(double, double)>();

        public double ElementSizeMm { get; set; }
        public double Toughness { get; set; } = double.NaN;
        public double Safety => double.IsNaN(Toughness) || KEquivalent <= 0 ? double.NaN : Toughness / KEquivalent;

        /// <summary>The crack's growth under the cycles: cycles at each length (mm).</summary>
        public List<(double Cycles, double LengthMm)> Growth { get; } = new List<(double, double)>();

        /// <summary>K_eq per newton of the study's force at each length the part was solved for (Pa·√m per N, mm).</summary>
        public List<(double LengthMm, double KPerNewton)> Curve { get; } = new List<(double, double)>();

        public double CyclesToFailure { get; set; } = double.NaN;
        public double CriticalLengthMm { get; set; } = double.NaN;

        /// <summary>
        /// The cracked part at the crack's first length, in the part's frame: the mesh's nodes (m; the crack's faces doubled),
        /// its boundary triangles (6 nodes each), the displacement (3 a node, m) and the von Mises stress (Pa) under the loads.
        /// </summary>
        public Vec3[] Nodes { get; set; } = Array.Empty<Vec3>();

        public int[] Surface { get; set; } = Array.Empty<int>();
        public int Elements { get; set; }
        public double[] Displacement { get; set; } = Array.Empty<double>();
        public double[] VonMises { get; set; } = Array.Empty<double>();
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// [kirilma-mekanigi] A part's crack solved as the part study solves the part (its faces held, its loads, its material):
    /// the part is turned so the crack's plane is z = 0 and its front runs along x, meshed with grid lines on that plane and
    /// along the front, finer round the front, and cut open on the plane behind the front (the nodes there doubled, the
    /// elements below taking the copies). K_I, K_II, K_III come from the interaction integral and J from the domain integral
    /// (<see cref="CrackIntegral"/>), averaged along the front. Under load cycles the part is solved again at longer cracks,
    /// and Paris's law da/dN = C·ΔK^m is integrated over K(a) from the crack's length to where K reaches K_IC (or the part's
    /// far side), each cycle's ΔK the swing's share of K.
    /// </summary>
    public static class PartCrack
    {
        /// <summary>The part's frame turned so the crack's normal is z and its front x; its growth into the part is y.</summary>
        private static (Vec3 Ex, Vec3 Ey, Vec3 Ez) Frame(CrackSpec c)
        {
            var ez = c.Normal.Normalized();
            var ex = (c.Front - ez * c.Front.Dot(ez)).Normalized();
            if (ex.Length < 1e-9) throw new ArgumentException("Çatlağın cephesi düzlemin normaliyle aynı yönde olamaz.");
            return (ex, ez.Cross(ex), ez);
        }

        private static Vec3 To((Vec3 Ex, Vec3 Ey, Vec3 Ez) f, Vec3 p) => new Vec3(p.Dot(f.Ex), p.Dot(f.Ey), p.Dot(f.Ez));

        public static PartCrackResult Run(PolyMesh part, PartStudy study, CrackSpec crack, double toughness = double.NaN, CrackCycles? cycles = null, CancellationToken cancel = default)
        {
            if (!(crack.LengthMm > 0)) throw new ArgumentException("Çatlağın boyu sıfırdan büyük olmalı.");
            var frame = Frame(crack);
            var solid0 = new MeshSolid(part.ToMeshModel(0.001), Vec3.Zero);
            // which way along the plane is into the part
            var mouth = crack.Point * 0.001;
            double probe = Math.Max(1e-4, crack.LengthMm * 0.001 * 0.25);
            if (solid0.Distance(mouth + frame.Ey * probe) > 0 && solid0.Distance(mouth - frame.Ey * probe) < 0) frame = (-frame.Ex, -frame.Ey, frame.Ez);

            // the problem turned into the crack's frame (the part, its loads' directions; its faces keep their numbers)
            var turned = part.Clone();
            for (int i = 0; i < turned.Vertices.Count; i++) turned.Vertices[i] = To(frame, part.Vertices[i]);
            var st = Turn(study, frame);
            var m0 = To(frame, mouth);
            var solid = new MeshSolid(turned.ToMeshModel(0.001), Vec3.Zero);
            double h = study.ElementSize > 0 ? study.ElementSize * 0.001 : PartStudyRunner.AutoSize(solid);
            // how far the part reaches from the mouth along the growth, on the crack's plane
            double reach = Reach(solid, m0, h);
            // K_IC: the one given, else the material's (none: NaN)
            if (double.IsNaN(toughness)) toughness = study.Stuff.FractureToughness;
            var result = new PartCrackResult { ElementSizeMm = h * 1000, Toughness = toughness };

            double a0 = crack.LengthMm * 0.001;
            if (a0 >= 0.95 * reach) throw new ArgumentException($"Çatlak ({crack.LengthMm:0.##} mm) parçanın oradaki kalınlığına ({reach * 1000:0.##} mm) ulaşıyor.");
            // [kirilma-mekanigi-2] a surface crack: a half-ellipse, its length along the surface in the part
            bool surface = crack.SurfaceLengthMm > 0;
            double c0 = crack.SurfaceLengthMm * 0.0005;
            if (surface)
            {
                var inside = m0 + new Vec3(0, Math.Min(h, a0) * 0.25, 0);
                if (solid.Distance(inside + new Vec3(c0, 0, 0)) >= 0 || solid.Distance(inside - new Vec3(c0, 0, 0)) >= 0)
                    throw new ArgumentException($"Çatlağın yüzeydeki boyu ({crack.SurfaceLengthMm:0.##} mm) parçadan taşıyor.");
            }

            var first = surface
                ? SolveSurface(turned, st, solid, m0, a0, c0, h, cancel, out double front, out double nu, out var mesh, out var sol, result.FrontK)
                : Solve(turned, st, solid, m0, a0, h, cancel, out front, out nu, out mesh, out sol);
            // the field back in the part's frame: p = Ex·x + Ey·y + Ez·z
            Vec3 Back(Vec3 p) => frame.Ex * p.X + frame.Ey * p.Y + frame.Ez * p.Z;
            result.Nodes = mesh.Nodes.Select(Back).ToArray();
            result.Surface = mesh.Surface.SelectMany(t => t).ToArray();
            result.Elements = mesh.Elements.Count;
            result.VonMises = sol.VonMises;
            result.Displacement = new double[sol.Displacement.Length];
            for (int i = 0; i + 2 < sol.Displacement.Length; i += 3)
            {
                var d = Back(new Vec3(sol.Displacement[i], sol.Displacement[i + 1], sol.Displacement[i + 2]));
                result.Displacement[i] = d.X;
                result.Displacement[i + 1] = d.Y;
                result.Displacement[i + 2] = d.Z;
            }
            result.KI = first.KI;
            result.KII = first.KII;
            result.KIII = first.KIII;
            result.J = first.J;
            result.KEquivalent = surface ? first.KI : Equivalent(first.KI, first.KII, first.KIII, nu);
            if (surface)
            {
                var top = result.FrontK.OrderByDescending(x => x.K).First();
                result.Notes.Add($"Yüzey çatlağı: K_I cephe boyunca, en büyüğü φ = {top.PhiDeg:0}°'de (90° en derin yeri); K_II ve K_III çözülmedi.");
            }
            result.FrontLengthMm = front * 1000;
            double force = study.Loads.Sum(l => l.Magnitude);
            if (force <= 0) force = 1;
            result.Curve.Add((a0 * 1000, result.KEquivalent / force));
            if (cycles == null) return result;

            // K at longer cracks, to where the part's far side is near
            double end = 0.85 * reach;
            int count = 6;
            for (int k = 1; k <= count; k++)
            {
                double a = a0 + (end - a0) * k / count;
                if (surface)
                {
                    // the surface crack keeps its shape (a/c) as it grows
                    var deeper = SolveSurface(turned, st, solid, m0, a, c0 * a / a0, h, cancel, out _, out _, out _, out _, new List<(double, double)>());
                    result.Curve.Add((a * 1000, deeper.KI / force));
                    continue;
                }

                var s = Solve(turned, st, solid, m0, a, h, cancel, out _, out _, out _, out _);
                result.Curve.Add((a * 1000, Equivalent(s.KI, s.KII, s.KIII, nu) / force));
            }

            Grow(result, cycles, force);
            return result;
        }

        public static double Equivalent(double ki, double kii, double kiii, double nu) => Math.Sqrt(ki * ki + kii * kii + kiii * kiii / (1 - nu));

        /// <summary>
        /// Paris's law integrated over the solved K(a) (each cycle's ΔK the swing's share of K at the study's force; K_max at
        /// the force itself): the cycles to each length, to the length where K_max reaches K_IC or the last solved.
        /// </summary>
        public static void Grow(PartCrackResult r, CrackCycles c, double force)
        {
            var curve = r.Curve.OrderBy(x => x.LengthMm).ToList();
            double KAt(double mm)
            {
                if (mm <= curve[0].LengthMm) return curve[0].KPerNewton;
                for (int i = 1; i < curve.Count; i++)
                    if (mm <= curve[i].LengthMm)
                    {
                        // K grows about as a power of the length between solved lengths: log–log in between
                        double t = Math.Log(mm / curve[i - 1].LengthMm) / Math.Log(curve[i].LengthMm / curve[i - 1].LengthMm);
                        return Math.Exp(Math.Log(curve[i - 1].KPerNewton) + t * (Math.Log(curve[i].KPerNewton) - Math.Log(curve[i - 1].KPerNewton)));
                    }

                return curve[curve.Count - 1].KPerNewton;
            }

            double a0 = curve[0].LengthMm, aEnd = curve[curve.Count - 1].LengthMm;
            if (!double.IsNaN(r.Toughness))
            {
                double ac = aEnd;
                for (int i = 0; i <= 2000; i++)
                {
                    double a = a0 + (aEnd - a0) * i / 2000;
                    if (KAt(a) * force >= r.Toughness)
                    {
                        ac = a;
                        break;
                    }
                }

                r.CriticalLengthMm = ac;
                if (ac <= a0)
                {
                    r.CyclesToFailure = 0;
                    r.Notes.Add("Başlangıçta K_max zaten K_IC'ye ulaşıyor: parça ilk çevrimde kırılır.");
                    r.Growth.Add((0, a0));
                    return;
                }

                aEnd = ac;
            }
            else r.Notes.Add("K_IC yok: büyüme çözülen son boya kadar izlendi.");

            if (c.Threshold > 0 && KAt(a0) * c.DeltaForce < c.Threshold)
            {
                r.CyclesToFailure = double.PositiveInfinity;
                r.Notes.Add("Başlangıçta ΔK, ΔK_th eşiğinin altında: çatlak büyümez.");
                r.Growth.Add((0, a0));
                return;
            }

            // dN = da / (C·ΔK^m), ΔK in MPa·√m, a in m; trapezoids on a fine grid
            const int steps = 400;
            double n = 0;
            r.Growth.Add((0, a0));
            double Rate(double mm) => c.ParisC * Math.Pow(KAt(mm) * c.DeltaForce / 1e6, c.ParisM);
            for (int i = 1; i <= steps; i++)
            {
                double x0 = a0 + (aEnd - a0) * (i - 1) / steps, x1 = a0 + (aEnd - a0) * i / steps;
                n += 0.5 * (1 / Rate(x0) + 1 / Rate(x1)) * (x1 - x0) * 1e-3;
                if (i % (steps / 20) == 0) r.Growth.Add((n, x1));
            }

            r.CyclesToFailure = n;
        }

        private static PartStudy Turn(PartStudy study, (Vec3 Ex, Vec3 Ey, Vec3 Ez) f)
        {
            var st = new PartStudy { Kind = PartStudy.Static, Material = study.Material, Solidity = study.Solidity, ElementSize = study.ElementSize, Gravity = false };   // each length a static solve
            foreach (var x in study.Fixtures) st.Fixtures.Add(x);
            foreach (var l in study.Loads)
            {
                var d = To(f, new Vec3(l.X, l.Y, l.Z));
                var turned = l.Clone();   // [fem-yukler] every kind's own fields, its direction and its place turned
                (turned.X, turned.Y, turned.Z) = (d.X, d.Y, d.Z);
                if (l.At is { Length: 3 } at)
                {
                    var p = To(f, new Vec3(at[0], at[1], at[2]));
                    turned.At = new[] { p.X, p.Y, p.Z };
                }

                st.Loads.Add(turned);
            }

            return st;
        }

        /// <summary>How far the part runs from the mouth along y on the plane z = mouth's z (m).</summary>
        private static double Reach(Solid solid, Vec3 mouth, double h)
        {
            double step = h / 8, y = 0, last = 0;
            var b = solid.Bounds;
            double far = (b.Max - b.Min).Length;
            bool inside = false;
            while (y < far)
            {
                y += step;
                bool now = solid.Distance(mouth + new Vec3(0, y, 0)) < 0;
                if (now) last = y;
                else if (inside) break;
                inside |= now;
            }

            return last;
        }

        /// <summary>
        /// [kirilma-mekanigi-2] A semi-elliptical surface crack a deep and 2c along the surface: the grid runs through the
        /// crack's plane and is fine round the whole front; the plane's nodes just inside the front are moved onto it, the
        /// mesh is cut open inside it, and J is taken along the front at every 10° of φ by the curved-front domain integral
        /// (<see cref="SurfaceCrack.J"/>), K_I = √(E'·J). Returns the largest K_I (and its J); K_II and K_III are not solved.
        /// </summary>
        private static (double KI, double KII, double KIII, double J) SolveSurface(PolyMesh turned, PartStudy study, Solid solid, Vec3 mouth, double a, double c, double h, CancellationToken cancel,
            out double frontLength, out double nu, out TetMesh mesh, out FemSolution sol, List<(double PhiDeg, double K)> profile)
        {
            double zc = mouth.Z;
            double bend = Math.Min(a * a / c, c * c / a);   // the front's tightest radius (where it meets the surface for a < c)
            double hf = Math.Min(h / 3, Math.Min(Math.Min(a, c) / 7, bend / 3));
            var crack = new SurfaceCrack(mouth.X, mouth.Y, zc, a, c);
            var b = solid.Bounds;
            var regions = new List<RefineRegion>
            {
                new RefineRegion(new Vec3(mouth.X - c - 4 * hf, mouth.Y - hf, zc - 4 * hf), new Vec3(mouth.X + c + 4 * hf, mouth.Y + a + 4 * hf, zc + 4 * hf), hf)
            };
            double tol = 1e-9 * (b.Max - b.Min).Length + 1e-12;
            TetMesh Mesher(Solid s, double hh)
            {
                var tm = TetMesh.FromSolid(s, hh, 2, 400000, regions, null, null, new[] { zc });
                crack.FitFront(tm, hf, tol);
                tm.SplitAlong(p => crack.Open(p, hf, tol), p => p.Z < zc);
                return tm;
            }

            var (model, lc, tm) = PartStudyRunner.PrepareWith(turned, study, Mesher, h, cancel);
            mesh = tm;
            sol = model.Solve(lc, cancel);
            nu = model.Material.Nu;
            frontLength = crack.Length;
            double inner = hf, outer = Math.Min(3.5 * hf, 0.45 * Math.Min(a, bend * 2)), window = 2.5 * hf;
            if (outer <= inner) outer = 1.5 * inner;
            double best = double.NegativeInfinity, bestJ = double.NaN;
            for (int deg = 10; deg <= 170; deg += 10)
            {
                cancel.ThrowIfCancellationRequested();
                double j = crack.J(model, sol.Displacement, deg * Math.PI / 180, inner, outer, window);
                double k = CrackIntegral.StressIntensity(Math.Max(0, j), model.Material.E, nu, true);
                profile.Add((deg, k));
                if (k > best)
                {
                    best = k;
                    bestJ = j;
                }
            }

            return (best, double.NaN, double.NaN, bestJ);
        }

        private static (double KI, double KII, double KIII, double J) Solve(PolyMesh turned, PartStudy study, Solid solid, Vec3 mouth, double a, double h, CancellationToken cancel,
            out double frontLength, out double nu, out TetMesh mesh, out FemSolution sol)
        {
            double zc = mouth.Z, yTip = mouth.Y + a;
            double hf = Math.Min(h / 3, a / 6);
            var b = solid.Bounds;
            var regions = new List<RefineRegion>
            {
                // finer across the front (y, z) only: along it (x) K is averaged, and its lines stay as they are (the span set off the part)
                new RefineRegion(new Vec3(b.Min.X - 2, yTip - 4 * hf, zc - 4 * hf), new Vec3(b.Min.X - 1, yTip + 4 * hf, zc + 4 * hf), hf)
            };
            double tol = 1e-9 * (b.Max - b.Min).Length + 1e-12;
            TetMesh Mesher(Solid s, double hh)
            {
                var tm = TetMesh.FromSolid(s, hh, 2, 400000, regions, null, new[] { yTip }, new[] { zc });
                tm.SplitAlong(p => Math.Abs(p.Z - zc) < tol && p.Y < yTip - tol, p => p.Z < zc);
                return tm;
            }

            var (model, lc, tm) = PartStudyRunner.PrepareWith(turned, study, Mesher, h, cancel);
            mesh = tm;
            sol = model.Solve(lc, cancel);
            var u = sol.Displacement;
            var front = mesh.Nodes.Where(p => Math.Abs(p.Z - zc) < tol && Math.Abs(p.Y - yTip) < tol).ToList();
            if (front.Count < 2) throw new InvalidOperationException("Çatlağın cephesinde düğüm yok: eleman boyunu küçültün.");
            double x0 = front.Min(p => p.X), x1 = front.Max(p => p.X);
            frontLength = x1 - x0;
            nu = model.Material.Nu;
            var tip = new Vec3((x0 + x1) / 2, yTip, zc);
            double inner = 1.5 * hf, outer = Math.Min(5 * hf, Math.Min(0.45 * a, 0.45 * Math.Max(hf, Reach(solid, mouth, h) - a)));
            if (outer <= inner) outer = inner * 1.5;
            var (ki, kii, kiii) = CrackIntegral.StressIntensitiesAll(model, u, tip, Vec3.UnitX, Vec3.UnitY, inner, outer, frontLength);
            double j = CrackIntegral.J(model, u, tip, Vec3.UnitX, Vec3.UnitY, inner, outer, frontLength);
            return (ki, kii, kiii, j);
        }
    }
}
