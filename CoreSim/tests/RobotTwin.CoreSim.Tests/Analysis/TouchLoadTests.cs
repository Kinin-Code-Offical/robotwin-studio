using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [hf-render] What presses on a part enters it over the face that touches, not over the elements the mesh happens to have:
    /// closed forms, the same stress on every mesh, and the touch's own total and moment.
    /// </summary>
    public sealed class TouchLoadTests
    {
        private readonly ITestOutputHelper _out;

        public TouchLoadTests(ITestOutputHelper output) => _out = output;

        private static ElasticModel Model(Solid solid, double h, string material = "ÇELİK") => new ElasticModel(TetMesh.FromSolid(solid, h, 2), StructuralMaterial.For(material)) { Tolerance = 1e-9 };

        private static TouchLoad Face(Vec3 into, double force, params Vec3[] corners)
        {
            var t = new TouchLoad(into);
            foreach (var c in corners) t.Places.Add((c, into * (force / corners.Length), Vec3.Zero));
            return t;
        }

        /// <summary>A block between two faces is pressed evenly, F/A all through it, though the engine hands over four corners.</summary>
        [Fact]
        public void ABlockBetweenTwoFacesIsPressedEvenly()
        {
            const double a = 0.05, F = 1000;
            foreach (double h in new[] { 0.0125, 0.00625 })
            {
                var lc = new FemLoadCase();
                Vec3[] At(double z) => new[] { new Vec3(-a / 2, -a / 2, z), new Vec3(a / 2, -a / 2, z), new Vec3(a / 2, a / 2, z), new Vec3(-a / 2, a / 2, z) };
                lc.Touches.Add(Face(Vec3.UnitZ, F, At(-a / 2)));
                lc.Touches.Add(Face(-Vec3.UnitZ, F, At(a / 2)));
                var sol = Model(Solid.Box(new Vec3(a, a, a)), h).Solve(lc);
                double even = F / (a * a), lo = sol.VonMises.Min(), hi = sol.VonMises.Max();
                _out.WriteLine($"{h * 1000} mm: {lo / even:F4} … {hi / even:F4} of F/A");
                Assert.InRange(lo / even, 0.999, 1.001);
                Assert.InRange(hi / even, 0.999, 1.001);
                if (h < 0.01) ValidationRecord.Row("fem.pressed-block", even / 1e6, hi / 1e6, "MPa", 4);
            }
        }

        /// <summary>A bar on two edges with a third pressed on its middle: the far side's stress is beam theory's, 3FL/(2bh²), and the sag the same on every mesh.</summary>
        [Fact]
        public void ABarOnTwoEdgesBendsAsBeamTheorySays()
        {
            const double L = 0.2, b = 0.02, t = 0.01, F = 100, span = 0.18;
            double theory = 3 * F * span / (2 * b * t * t), sag = 0;
            foreach (double h in new[] { 0.005, 0.0025 })
            {
                TouchLoad Edge(double x, double z, double into, double f) => Face(new Vec3(0, 0, into), f, new Vec3(x, -b / 2, z), new Vec3(x, b / 2, z));
                var lc = new FemLoadCase();
                lc.Touches.Add(Edge(-span / 2, -t / 2, 1, F / 2));
                lc.Touches.Add(Edge(span / 2, -t / 2, 1, F / 2));
                lc.Touches.Add(Edge(0, t / 2, -1, F));
                var m = Model(Solid.Box(new Vec3(L, b, t)), h);
                var sol = m.Solve(lc);
                double under = Enumerable.Range(0, m.Mesh.Nodes.Count).Where(n => Math.Abs(m.Mesh.Nodes[n].X) < 1e-6 && m.Mesh.Nodes[n].Z < -t / 2 + 1e-6).Average(n => sol.VonMises[n]);
                _out.WriteLine($"{h * 1000} mm: far side {under / 1e6:F2} MPa, beam theory {theory / 1e6:F2}; largest {sol.MaxVonMises / 1e6:F2}; moves {sol.MaxDisplacement * 1e6:F2} µm");
                Assert.InRange(under / theory, 0.95, 1.01);   // the pressed line is as wide as the bar is thick: 5 % less bending under it
                if (sag > 0) Assert.InRange(sol.MaxDisplacement / sag, 0.995, 1.005);
                if (sag > 0) ValidationRecord.Row("fem.three-edges", theory / 1e6, under / 1e6, "MPa", 2, 1);
                sag = sol.MaxDisplacement;
            }
        }

        /// <summary>
        /// The largest stress is the load's and the part's, not the mesh's: a ball on a plate, a wheel on its line, a joint on a round
        /// bar's axis and one on a square bar's. The loads of before (over one and a half elements) grow without bound.
        /// </summary>
        [Theory]
        [InlineData("point")]
        [InlineData("wheel")]
        [InlineData("round")]
        [InlineData("square")]
        public void TheLargestStressIsNotTheMeshs(string kind)
        {
            var lc = new FemLoadCase();
            Solid solid;
            double h0;
            switch (kind)
            {
                case "point":
                    solid = Solid.Box(new Vec3(0.1, 0.1, 0.012));
                    h0 = 0.006;
                    lc.Touches.Add(Face(-Vec3.UnitZ, 50, new Vec3(0.013, 0.007, 0.006)));
                    break;
                case "wheel":
                    solid = Solid.Cylinder(0.0325, 0.026);
                    h0 = 0.0065;
                    lc.Touches.Add(Face(Vec3.UnitX, 20, new Vec3(-0.0325, 0, -0.013), new Vec3(-0.0325, 0, 0.013)));
                    break;
                case "round":
                    solid = Solid.Cylinder(0.0075, 0.024);
                    h0 = 0.0019;
                    lc.Joints.Add(new JointLoad(new Vec3(0, 0, 0.004), new Vec3(30, 0, 5), new Vec3(0, 0.05, 0.02)));
                    break;
                default:
                    solid = Solid.Box(new Vec3(0.0085, 0.0085, 0.02));
                    h0 = 0.0012;
                    lc.Joints.Add(new JointLoad(new Vec3(0, 0, 0.006), new Vec3(0, 0, 5), new Vec3(0, 0, 0.01)));
                    break;
            }

            var peaks = new double[3];
            var moves = new double[3];
            var before = new double[3];
            for (int k = 0; k < 3; k++)
            {
                var m = Model(solid, h0 / Math.Pow(1.6, k));
                var sol = m.Solve(lc);
                (peaks[k], moves[k]) = (sol.MaxVonMises, sol.MaxDisplacement);
                if (kind != "point") continue;
                var old = new FemLoadCase();
                old.Loads.Add(new PointLoad(lc.Touches[0].Places[0].Point, lc.Touches[0].Places[0].Force));
                before[k] = m.Solve(old).MaxVonMises;
            }

            _out.WriteLine($"{kind}: {string.Join(" → ", peaks.Select(p => (p / 1e6).ToString("F4")))} MPa, {string.Join(" → ", moves.Select(p => (p * 1e9).ToString("F2")))} nm; before {string.Join(" → ", before.Select(p => (p / 1e6).ToString("F3")))}");
            Assert.InRange(peaks[1] / peaks[2], 0.9, 1.1);
            Assert.InRange(moves[1] / moves[2], 0.98, 1.02);
            if (kind == "point") Assert.True(before[2] > 1.8 * before[0]);
        }

        /// <summary>
        /// [cam-kiymik-yuku] A slab standing on the edge of a side that leans is strained as one whose side is upright. How thick the part is under a load was read straight in from the face, and by the
        /// edge of a side 9° off upright that is where the side is met: a splinter of glass that a 4 kg cylinder lay on read 352 MPa at its corner, and 5.6 as the box of its size.
        /// </summary>
        [Fact]
        public void AnEdgeWhoseSideLeansIsPressedAsAnUprightOne()
        {
            const double a = 0.006, b = 0.012, t = 0.003, F = 10;
            var coarse = new System.Collections.Generic.Dictionary<double, double>();
            foreach (double h in new[] { 0.0008, 0.0005 })
            {
                double upright = 0;
                foreach (double lean in new[] { 0.0, 3, 9, 15, 25, -9, -25 })
                {
                    double off = t * Math.Tan(lean * Math.PI / 180);   // the side at −b/2 leans in over the edge it stands on
                    var mesh = new RobotTwin.CoreSim.Mechanics.MeshModel();
                    foreach (double z in new[] { -t / 2, t / 2 })
                        foreach (var (x, y) in new[] { (-a / 2, -b / 2 + (z > 0 ? off : 0)), (a / 2, -b / 2 + (z > 0 ? off : 0)), (a / 2, b / 2), (-a / 2, b / 2) }) mesh.Vertices.Add(new Vec3(x, y, z));
                    foreach (int i in new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7 }) mesh.Indices.Add(i);
                    var lc = new FemLoadCase();
                    lc.Touches.Add(Face(Vec3.UnitZ, F / 2, new Vec3(-a / 2, -b / 2, -t / 2), new Vec3(a / 2, -b / 2, -t / 2)));
                    lc.Touches.Add(Face(Vec3.UnitZ, F / 2, new Vec3(-a / 2, b / 2, -t / 2), new Vec3(a / 2, b / 2, -t / 2)));
                    lc.Touches.Add(Face(-Vec3.UnitZ, F, new Vec3(-a / 2, 0, t / 2), new Vec3(a / 2, 0, t / 2)));
                    var sol = Model(new MeshSolid(mesh, Vec3.Zero), h, "CAM").Solve(lc);
                    if (lean == 0) upright = sol.MaxVonMises;
                    _out.WriteLine($"{h * 1000} mm, {lean}°: largest {sol.MaxVonMises / 1e6:F2} MPa, {sol.MaxVonMises / upright:F2} of the upright one's; moves {sol.MaxDisplacement * 1e6:F3} µm");
                    Assert.InRange(sol.MaxVonMises / upright, 0.95, lean < 10 ? 1.1 : 1.7);   // (a wedge of 65° bends a little under what its tip bears)
                    if (coarse.TryGetValue(lean, out double was)) Assert.InRange(sol.MaxVonMises / was, 0.9, 1.25);
                    coarse[lean] = sol.MaxVonMises;
                }
            }
        }

        /// <summary>Whatever touches, the nodes carry its exact force and moment: faces, edges and points anywhere on a box, pushed askew, with couples.</summary>
        [Fact]
        public void TheNodesCarryTheTouchsForceAndMoment()
        {
            var rng = new Random(20261215);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var mesh = TetMesh.FromSolid(Solid.Box(new Vec3(0.08, 0.05, 0.02)), 0.006, 2);
            for (int k = 0; k < 60; k++)
            {
                var into = new Vec3(0, 0, -1);
                var t = new TouchLoad(into);
                int places = 1 + k % 5;
                for (int p = 0; p < places; p++)
                {
                    double n = U(0, 10);
                    // some on the rim, a corner among them
                    double x = k % 3 == 0 ? (p % 2 == 0 ? -0.04 : 0.04) : U(-0.04, 0.04), y = k % 4 == 0 ? 0.025 : U(-0.025, 0.025);
                    t.Places.Add((new Vec3(x, y, 0.01), into * n + new Vec3(U(-0.5, 0.5), U(-0.5, 0.5), 0) * n, into * U(-0.01, 0.01)));
                }

                var f = new double[3 * mesh.Nodes.Count];
                ElasticModel.AddTouch(mesh, t, f);
                Vec3 sum = Vec3.Zero, turn = Vec3.Zero, force = Vec3.Zero, moment = Vec3.Zero;
                for (int i = 0; i < mesh.Nodes.Count; i++)
                {
                    var fi = new Vec3(f[3 * i], f[3 * i + 1], f[3 * i + 2]);
                    sum += fi;
                    turn += mesh.Nodes[i].Cross(fi);
                }

                foreach (var (p, fp, mp) in t.Places)
                {
                    force += fp;
                    moment += p.Cross(fp) + mp;
                }

                Assert.True((sum - force).Length < 1e-9 * t.Size, $"{k}: force off by {(sum - force).Length}");
                Assert.True((turn - moment).Length < 1e-9 * t.Size, $"{k}: moment off by {(turn - moment).Length}");
            }
        }

        /// <summary>A table's feet on one floor are four faces, each with its own share; a load at a face's edge presses the strip along that edge.</summary>
        [Fact]
        public void EachFootCarriesItsOwnAndAnEdgePressesItsStrip()
        {
            Solid table = Solid.Box(new Vec3(0.1, 0.1, 0.03));
            table = table.Minus(Solid.Box(new Vec3(-0.06, -0.03, -0.016), new Vec3(0.06, 0.03, 0))).Minus(Solid.Box(new Vec3(-0.03, -0.06, -0.016), new Vec3(0.03, 0.06, 0)));
            var mesh = TetMesh.FromSolid(table, 0.005, 2);
            double[] share = { 1, 2, 3, 4 };
            var t = new TouchLoad(Vec3.UnitZ);
            for (int leg = 0; leg < 4; leg++)
                for (int c = 0; c < 4; c++)
                    t.Places.Add((new Vec3((leg % 2 == 0 ? -1 : 1) * (c % 2 == 0 ? 0.05 : 0.03), (leg < 2 ? -1 : 1) * (c < 2 ? 0.05 : 0.03), -0.015), new Vec3(0, 0, share[leg] / 4), Vec3.Zero));
            var f = new double[3 * mesh.Nodes.Count];
            ElasticModel.AddTouch(mesh, t, f);
            for (int leg = 0; leg < 4; leg++)
            {
                double carried = Enumerable.Range(0, mesh.Nodes.Count).Where(n => Math.Sign(mesh.Nodes[n].X) == (leg % 2 == 0 ? -1 : 1) && Math.Sign(mesh.Nodes[n].Y) == (leg < 2 ? -1 : 1)).Sum(n => f[3 * n + 2]);
                Assert.Equal(share[leg], carried, 6);
            }

            var box = TetMesh.FromSolid(Solid.Box(new Vec3(0.1, 0.1, 0.02)), 0.005, 2);
            var tipped = new TouchLoad(Vec3.UnitZ);
            foreach (var (x, n) in new[] { (-0.05, 5.0), (0.05, 0.0) })
                foreach (double y in new[] { -0.05, 0.05 }) tipped.Places.Add((new Vec3(x, y, -0.01), new Vec3(0, 0, n), Vec3.Zero));
            f = new double[3 * box.Nodes.Count];
            ElasticModel.AddTouch(box, tipped, f);
            Assert.Equal(0, Enumerable.Range(0, box.Nodes.Count).Where(n => box.Nodes[n].X > -0.03).Max(n => Math.Abs(f[3 * n + 2])), 9);
        }

        /// <summary>
        /// In a world: a steel block that lies on a block lies on a floor, its faces pressed evenly by what is above them, ρgz at each
        /// height (nothing at the top), as the engine's corner contacts never said. Written to a file and read back, the touches are the same.
        /// </summary>
        [Fact]
        public void ABlockAtRestIsPressedByItsOwnWeight()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "steel");
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = AccuracyPreset.Standard, Firmware = false,
                Stress = true, StressObjects = { block.Id }, StressInstants = 2, StressTargetCells = 700, StressMethod = "tet"
            };
            var r = AnalysisRun.Run(w, s);
            var st = r.Stress.Single();
            var frame = st.Frames.Last();
            double foot = 7850 * 9.81 * 0.1;
            for (int n = 0; n < st.Nodes.Length / 3; n++) Assert.InRange(frame.VonMises[n] / foot, (0.05 - st.Nodes[3 * n + 2]) / 0.1 - 0.03, (0.05 - st.Nodes[3 * n + 2]) / 0.1 + 0.03);
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                (st.MeshChange, st.MeshGci, st.MeshChosen, st.MeshSettled) = (0.27, 0.4, true, false);
                r.Save(file);
                var read = AnalysisResult.Load(file);
                var mesh = read.Stress.Single();
                Assert.Equal((0.27, 0.4, true, false), (mesh.MeshChange, mesh.MeshGci, mesh.MeshChosen, mesh.MeshSettled));
                var (was, now) = (r.Loads[block.Id].Last(), read.Loads[block.Id].Last());
                Assert.Single(was.Touches);
                Assert.Equal(was.TouchOf, now.TouchOf);
                Assert.Equal(was.Touches, now.Touches);
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }
    }
}
