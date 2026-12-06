using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-plastik] A flexible beam in the world and the FEM's J2 plasticity yield as beam theory says, from the first yield
    /// on (the plastic hinge the world's beams had kept nothing below the plastic moment, 1.5·My): an S235 cantilever 10 × 10 mm
    /// across loaded slowly at its tip to 1.2·My at the root and let go keeps the set beam theory gives for its bilinear steel.
    /// </summary>
    public class FlexYieldTests
    {
        private const double S = 0.01;
        private readonly ITestOutputHelper _out;

        public FlexYieldTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// Beam theory for a square (b = h = S) of bilinear material (E, σy, tangent Et = E·H/(E + H) past it) bent to curvature
        /// κ: the elastic core to ye = σy/(E·κ), the fibres beyond at σy + Et·(κ·y − σy/E).
        /// </summary>
        private static double Moment(StructuralMaterial m, double kappa)
        {
            double c = S / 2, et = m.E * m.Hardening / (m.E + m.Hardening), ye = Math.Min(c, m.Yield / (m.E * kappa));
            double core = m.E * kappa * ye * ye * ye / 3;
            double outer = (m.Yield - et * m.Yield / m.E) * (c * c - ye * ye) / 2 + et * kappa * (c * c * c - ye * ye * ye) / 3;
            return 2 * S * (core + outer);
        }

        /// <summary>Theory's tip set of a cantilever <paramref name="length"/> long loaded at <paramref name="at"/>: the curvature each section keeps, κ(M) − M/EI, times its arm to the tip.</summary>
        private static double TheorySet(StructuralMaterial m, double force, double at, double length)
        {
            double ei = m.E * Math.Pow(S, 4) / 12, sum = 0;
            const int n = 4000;
            for (int i = 0; i < n; i++)
            {
                double x = (i + 0.5) * at / n, moment = force * (at - x);
                double lo = 0, hi = 1;
                while (Moment(m, hi) < moment) hi *= 2;
                for (int it = 0; it < 80; it++)
                {
                    double mid = (lo + hi) / 2;
                    if (Moment(m, mid) < moment) lo = mid;
                    else hi = mid;
                }

                sum += Math.Max(0, (lo + hi) / 2 - moment / ei) * (length - x) * at / n;
            }

            return sum;
        }

        /// <summary>
        /// The world: a 400 × 10 × 10 mm bar in 20 pieces clamped at its −x end, pushed down at its tip piece by a force put on
        /// over 1.5 s, held, taken off over 1.5 s.
        /// </summary>
        [Fact]
        public void AFlexibleBeamKeepsTheSetBeamTheoryGives()
        {
            const double L = 0.4;
            var steel = StructuralMaterial.For("ÇELİK");
            double my = steel.Yield * S * S * S / 6;
            var w = new WorldDocument();
            var bar = w.AddBody("box", L, S, S, new WorldPose { Z = 0.5 }, "ÇELİK");
            bar.MassKg = steel.Density * L * S * S;
            bar.IsStatic = true;
            bar.Parameters[WorldPhysics.FlexKey] = "true";
            bar.Parameters[WorldPhysics.FlexDampingKey] = "0.05";
            bar.Parameters[WorldPhysics.FlexSegmentsKey] = "20";
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            var tip = p.Scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Position.X).Last();
            double at = tip.Position.X + L / 2;   // the tip piece's centre, from the clamped end
            double force = 1.2 * my / at, loadedTip = 0;
            for (int i = 0; i < 6000; i++)
            {
                double t = i * 1e-3, share = t < 1.5 ? t / 1.5 : t < 3 ? 1 : t < 4.5 ? 1 - (t - 3) / 1.5 : 0;
                tip.AddForce(new Vec3(0, 0, -force * share));
                p.Advance(1e-3, null);
                if (i == 2999) loadedTip = p.FlexStateOf(bar.Id)!.Value.TipDeflection;
            }

            var after = p.FlexStateOf(bar.Id)!.Value;
            double theory = TheorySet(steel, force, at, L);
            _out.WriteLine($"world: tip {loadedTip * 1e3:0.000} mm under {force:0} N, set {after.ResidualTip * 1e6:0.0} µm (theory {theory * 1e6:0.0}); plastic work {p.FlexPlasticity(bar.Id)!.Value.PlasticWork * 1e3:0.000} mJ");
            Assert.InRange(after.ResidualTip, 0.85 * theory, 1.15 * theory);
            ValidationRecord.Row("flex.yield-set", theory * 1e6, after.ResidualTip * 1e6, "µm", 1, 1);
        }

        /// <summary>
        /// The FEM: a 200 × 10 × 10 mm bar, the force on its tip face; its root face held along the bar, its middle line
        /// sideways and its centre up and down, free to narrow as a beam's section is (a face held whole would hold the root's
        /// sides from narrowing, its stress triaxial and its von Mises lower: it yields a quarter less there than beam theory).
        /// </summary>
        [Fact]
        public void TheFemKeepsTheSetBeamTheoryGives()
        {
            const double L = 0.2;
            var steel = StructuralMaterial.For("ÇELİK");
            double my = steel.Yield * S * S * S / 6, force = 1.2 * my / L;
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, S, S), 40, 2, 8, 2);
            var model = new ElasticModel(mesh, steel);
            model.FixNodes(q => q.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(q => q.X < 1e-9 && Math.Abs(q.Y - S / 2) < 1e-9, x: false, y: true, z: false);
            model.FixNodes(q => q.X < 1e-9 && Math.Abs(q.Y - S / 2) < 1e-9 && Math.Abs(q.Z - S / 2) < 1e-9, x: false, y: false, z: true);
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > L - 1e-9, new Vec3(0, 0, -force / (S * S)));
            var sol = model.SolvePlastic(f, model.Fixed, 10);
            var ends = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).ToArray();
            double set = -ends.Average(i => sol.Permanent[3 * i + 2]), theory = TheorySet(steel, force, L, L);
            _out.WriteLine($"FEM: set {set * 1e6:0.0} µm (theory {theory * 1e6:0.0}); converged {sol.Converged}, {sol.Iterations} iterations");
            Assert.True(sol.Converged);
            Assert.InRange(set, 0.95 * theory, 1.05 * theory);
        }

        /// <summary>
        /// [fem-plastik] A thick bar asked for more pieces than its substep can follow (200 × 10 × 10 mm in 20: each piece would
        /// swing past the flexible substep's floor, and it blew up under 2 N) is cut in fewer: it stays put and bends as beam
        /// theory says, F·L³/(3·E·I) at the tip.
        /// </summary>
        [Fact]
        public void AThickBarCutTooFineIsCutAsFineAsItsSubstepFollows()
        {
            const double L = 0.2;
            var steel = StructuralMaterial.For("ÇELİK");
            var w = new WorldDocument();
            var bar = w.AddBody("box", L, S, S, new WorldPose { Z = 0.5 }, "ÇELİK");
            bar.MassKg = steel.Density * L * S * S;
            bar.IsStatic = true;
            bar.Parameters[WorldPhysics.FlexKey] = "true";
            bar.Parameters[WorldPhysics.FlexDampingKey] = "0.05";
            bar.Parameters[WorldPhysics.FlexSegmentsKey] = "20";
            int n = WorldPhysics.FlexSegments(bar);
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            var tip = p.Scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Position.X).Last();
            double at = tip.Position.X + L / 2, force = 50;
            for (int i = 0; i < 2000; i++)
            {
                tip.AddForce(new Vec3(0, 0, -force * Math.Min(1, i * 1e-3)));
                p.Advance(1e-3, null);
            }

            double ei = steel.E * Math.Pow(S, 4) / 12, theory = force * at * at * (3 * L - at) / (6 * ei);   // the tip, loaded at `at`
            double tipNow = p.FlexStateOf(bar.Id)!.Value.TipDeflection;
            _out.WriteLine($"asked 20 pieces, cut in {n}: tip {tipNow * 1e3:0.0000} mm under {force} N (theory {theory * 1e3:0.0000})");
            Assert.InRange(n, 2, 19);
            Assert.InRange(tipNow, 0.95 * theory, 1.05 * theory);
        }
    }
}
