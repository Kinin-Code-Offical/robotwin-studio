using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-temas] Two plates clamped by a bolt's preload: two 40 × 40 × 5 mm steel plates, meshed apart and in contact, the
    /// preload pressed on a 16 mm washer's area on top of the one and under the other. The whole preload crosses the joint;
    /// the plates press together over a zone round the bolt and open toward their edges, the zone's diameter VDI 2230's
    /// pressure cone at the joint, d_w + l_K·tan φ (tan φ = 0.362 + 0.032·ln(β_L/2) + 0.153·ln y, β_L = l_K/d_w, y the
    /// plates' width over d_w).
    /// </summary>
    public class BoltedPlateTests
    {
        private readonly ITestOutputHelper _out;

        public BoltedPlateTests(ITestOutputHelper output) => _out = output;

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void APreloadPressesThePlatesTogetherOverItsPressureCone()
        {
            const double W = 0.04, T = 0.005, Dw = 0.016, Preload = 20000;
            var lower = TetMesh.Box(new Vec3(-W / 2, -W / 2, 0), new Vec3(W / 2, W / 2, T), 20, 20, 3, 2);
            var upper = TetMesh.Box(new Vec3(-W / 2, -W / 2, T), new Vec3(W / 2, W / 2, 2 * T), 16, 16, 3, 2);   // its own mesh
            var mesh = TetMesh.Combine(lower, upper, out int off);
            var model = new ElasticModel(mesh, new StructuralMaterial { Name = "steel", E = 210e9, Nu = 0.3, Yield = 640e6, Density = 7850 });
            // held only from moving as a whole: each plate's rigid motion in its plane, and the lower one's up and down
            var fixedDof = new bool[model.DofCount];
            void Hold(int node, bool x, bool y, bool z)
            {
                if (x) fixedDof[3 * node] = true;
                if (y) fixedDof[3 * node + 1] = true;
                if (z) fixedDof[3 * node + 2] = true;
            }

            int Near(int from, int count, Vec3 p) => Enumerable.Range(from, count).OrderBy(i => (mesh.Nodes[i] - p).Length).First();
            Hold(Near(0, lower.Nodes.Count, new Vec3(0, 0, 0)), true, true, true);
            Hold(Near(0, lower.Nodes.Count, new Vec3(W / 2, 0, 0)), false, true, true);
            Hold(Near(0, lower.Nodes.Count, new Vec3(0, W / 2, 0)), false, false, true);
            Hold(Near(off, upper.Nodes.Count, new Vec3(0, 0, 2 * T)), true, true, false);
            Hold(Near(off, upper.Nodes.Count, new Vec3(W / 2, 0, 2 * T)), false, true, false);
            var f = new double[model.DofCount];
            double area = Math.PI * Dw * Dw / 4;
            bool Washer(Vec3 p) => p.X * p.X + p.Y * p.Y < Dw * Dw / 4;
            var down = model.AddTraction(f, p => p.Z > 2 * T - 1e-9 && Washer(p), new Vec3(0, 0, -Preload / area));
            var up = model.AddTraction(f, p => p.Z < 1e-9 && Washer(p), new Vec3(0, 0, Preload / area));
            var pair = new ContactPair();
            pair.Slaves.AddRange(Enumerable.Range(off, upper.Nodes.Count).Where(i => Math.Abs(mesh.Nodes[i].Z - T) < 1e-9));
            pair.MasterFaces.AddRange(lower.Surface.Where(s => s.Take(3).All(i => Math.Abs(mesh.Nodes[i].Z - T) < 1e-9)));
            var sol = model.SolveContact(f, fixedDof, new[] { pair });
            // the pressed zone: where the joint's force falls, out to the radius holding 99 % of it
            var pressed = sol.Forces.Where(x => x.Normal > 0).Select(x => (R: Math.Sqrt(mesh.Nodes[x.Node].X * mesh.Nodes[x.Node].X + mesh.Nodes[x.Node].Y * mesh.Nodes[x.Node].Y), F: x.Normal)).OrderBy(x => x.R).ToList();
            double total = pressed.Sum(x => x.F), held = 0, zone = 0;
            foreach (var (r, fz) in pressed)
            {
                held += fz;
                zone = r;
                if (held >= 0.99 * total) break;
            }

            // the plates open at their edges: the upper plate's joint corner above the lower's
            int corner = Near(off, upper.Nodes.Count, new Vec3(W / 2, W / 2, T)), below = Near(0, lower.Nodes.Count, new Vec3(W / 2, W / 2, T));
            double open = sol.Displacement[3 * corner + 2] - sol.Displacement[3 * below + 2];
            double lk = 2 * T, beta = lk / Dw, y = W / Dw, tanPhi = 0.362 + 0.032 * Math.Log(beta / 2) + 0.153 * Math.Log(y);
            double cone = Dw + lk * tanPhi;   // at the joint, the plates' middle
            _out.WriteLine($"preload {Preload / 1000:F0} kN (on the plates {-down.Z:F0} / {up.Z:F0} N): across the joint {total:F1} N; pressed zone Ø {2 * zone * 1000:F2} mm (VDI 2230's cone at the joint Ø {cone * 1000:F2} mm, tan φ {tanPhi:F3}); the edges opened {open * 1e6:F2} µm; {sol.Iterations} rounds, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(total, -down.Z * 0.999, -down.Z * 1.001);   // what the washer's faces carry (its circle by their centres)
            Assert.True(open > 0, "the plates open toward their edges");
            Assert.InRange(2 * zone, 0.8 * cone, 1.25 * cone);
        }
    }
}
