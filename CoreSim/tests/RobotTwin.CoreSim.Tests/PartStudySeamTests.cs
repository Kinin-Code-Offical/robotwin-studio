using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// The Part page's study kinds added for the panels (docs/gelistirici/tasarim/test-api-0.14-kalan.md): each runs through
    /// <see cref="PartStudyRunner"/> as the other kinds do, gives what its solver gives, and is kept in the part's file.
    /// </summary>
    public sealed class PartStudySeamTests
    {
        private static (PolyMesh Part, int Root, int Tip) Bar(double len = 200, double b = 20, double t = 4)
        {
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", len);
            spec.Set("y", b);
            spec.Set("z", t);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(len / 2, b / 2, t / 2));
            int root = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X < -0.99);
            int tip = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X > 0.99);
            return (part, root, tip);
        }

        [Fact]
        public void ARandomVibrationStudyIsTheSolversAnswer()
        {
            var (part, root, _) = Bar();
            var study = new PartStudy
            {
                Kind = PartStudy.RandomVibration, Material = "ALÜMİNYUM", ElementSize = 4, Damping = 0.03,
                Random = new StudyRandom { Psd = { new StudyPsdPoint(20, 0.04), new StudyPsdPoint(200, 0.04) }, Axis = "z", Modes = 3 },
            };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            Assert.True(PartStudyRunner.Check(part, study).Ready);   // no loads: the shaking is the load
            var r = PartStudyRunner.Run(part, study);
            var direct = RandomVibration.Run(part, study, study.Random.Points(), Vec3.UnitZ, 3, 0.03);

            Assert.Equal(PartStudy.RandomVibration, r.Kind);
            Assert.Equal(direct.Frequencies, r.Modes);
            Assert.Equal(direct.RmsStress, r.RmsStress);
            Assert.Equal(direct.LifeHours, r.LifeHours);
            Assert.Equal(r.RmsStress, r.VonMises);
            Assert.Equal(direct.WorstNode, r.WorstNode);
            Assert.Equal(direct.HighestNode, r.HighestNode);
            Assert.Equal(Math.Sqrt(0.04 * 180), r.Grms, 9);
            Assert.Equal(3 * r.Nodes.Length, r.Displacement.Length);   // three components a node, as a static study's
            Assert.True(r.Surface.Length > 0 && r.Surface.Length % 6 == 0);
            Assert.Equal(r.RmsStress.Max(), r.MaxVonMises);
        }

        [Fact]
        public void ARandomVibrationStudyWithoutAPsdIsRefused()
        {
            var (part, root, _) = Bar();
            var study = new PartStudy { Kind = PartStudy.RandomVibration, Random = new StudyRandom() };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            Assert.Contains(PartStudyRunner.Check(part, study).Errors, e => e.Contains("PSD"));
            study.Random = StudyRandom.Default();
            Assert.True(PartStudyRunner.Check(part, study).Ready);
            Assert.Equal(14.1, Math.Sqrt(RandomVibration.MeanSquare(study.Random.Points())), 1);   // GEVS's 14.1 g rms
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ACrackStudyIsTheSolversAnswerWithTheCrackedPartsField()
        {
            // a 6 × 40 × 200 mm steel strip held at its bottom, its top pulled with 24 kN; a 4 mm edge crack across its middle
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", 6);
            spec.Set("y", 40);
            spec.Set("z", 200);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(3, 20, 100));
            int bottom = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).Z < -0.99);
            int top = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).Z > 0.99);
            var study = new PartStudy
            {
                Kind = PartStudy.Crack, Material = "ÇELİK", ElementSize = 2.5,
                CrackSetup = new StudyCrack { Point = new[] { 3.0, 0, 100 }, Normal = new[] { 0.0, 0, 1 }, Front = new[] { 1.0, 0, 0 }, LengthMm = 4, ToughnessMpa = 60, DeltaForce = 24000 },
            };
            study.Fixtures.Add(new StudyFixture { Faces = { bottom } });
            study.Loads.Add(new StudyLoad { Faces = { top }, Kind = StudyLoad.Force, Magnitude = 24000, X = 0, Y = 0, Z = 1 });
            Assert.True(PartStudyRunner.Check(part, study).Ready);
            var r = PartStudyRunner.Run(part, study);
            var steel = StructuralMaterial.For("ÇELİK");
            var direct = PartCrack.Run(part, study, study.CrackSetup.Spec(), 60e6, study.CrackSetup.Cycles(steel));

            Assert.Equal(PartStudy.Crack, r.Kind);
            Assert.Equal(direct.KI, r.KI);
            Assert.Equal(direct.KEquivalent, r.KEquivalent);
            Assert.Equal(60e6, r.Toughness);
            Assert.Equal(60e6 / direct.KEquivalent, r.CrackSafety, 12);
            Assert.Equal(direct.CyclesToFailure, r.CyclesToFailure);
            Assert.Equal(direct.Growth.Select(g => g.LengthMm), r.GrowthMm);
            Assert.Equal(direct.Curve[0].KPerNewton * 24000, r.CrackCurveK[0], 6);
            // the cracked part: its nodes in the part's frame, its stress highest at the front
            Assert.Equal(3 * r.Nodes.Length, r.Displacement.Length);
            Assert.All(r.Nodes, n => Assert.InRange(n.Z, -1e-9, 0.2 + 1e-9));
            int peak = Array.IndexOf(r.VonMises, r.VonMises.Max());
            Assert.InRange(r.Nodes[peak].Y, 0.002, 0.006);   // near the front, 4 mm in
            Assert.InRange(Math.Abs(r.Nodes[peak].Z - 0.1), 0, 0.003);

            // a swing over the force, or a front along the plane's normal, is refused
            study.CrackSetup.DeltaForce = 30000;
            Assert.Contains(PartStudyRunner.Check(part, study).Errors, e => e.Contains("salınım"));
            study.CrackSetup.DeltaForce = null;
            study.CrackSetup.Front = new[] { 0.0, 0, 1 };
            Assert.Contains(PartStudyRunner.Check(part, study).Errors, e => e.Contains("cephe"));
        }

        [Fact]
        public void APartsLaminateIsKeptAndGivesClassicalLaminationTheory()
        {
            // a [0/90]s T300/5208 cross-ply pulled with 100 N/mm along x
            var lam = new PartLaminate { N = new[] { 100.0, 0, 0 } };
            foreach (double a in new[] { 0.0, 90, 90, 0 }) lam.Plies.Add(new LaminatePly { Material = "T300/5208", AngleDeg = a });
            var r = lam.Analyze();
            var t = Lamina.Library["T300/5208"];
            var (q11, q12, q22, _) = t.Reduced;
            double h = 0.125;   // mm a ply
            double a11 = 2 * h * (q11 + q22) * 1e-6, a12 = 4 * h * q12 * 1e-6;   // Σ Q·t: Pa × mm = 1e-6 N/mm² × mm → N/mm
            Assert.Equal(0.5, r.ThicknessMm, 12);
            Assert.Equal(a11, r.A[0], 6);
            Assert.Equal(a12, r.A[1], 6);
            Assert.All(r.B, b => Assert.Equal(0, b, 6));   // symmetric: no coupling
            Assert.Equal(8, r.Plies.Count);   // each ply at its bottom and top
            Assert.True(r.FirstPly >= 0 && r.FirstPlyFactor > 1);
            Assert.Equal(100 * r.FirstPlyFactor, r.FirstN[0], 9);

            // kept on the part, in its file, and with a ply written out
            lam.Plies.Add(new LaminatePly { Material = "mine", AngleDeg = 45, ThicknessMm = 0.2, Custom = new LaminaData { E1Gpa = 140, E2Gpa = 9, G12Gpa = 5, XtMpa = 1500, XcMpa = 1200, YtMpa = 50, YcMpa = 200, SMpa = 70 } });
            var doc = new ModelDocument();
            doc.Objects.Add(new ModelObject { Id = "p", Name = "Plaka", Laminate = lam });
            var back = ModelDocument.FromJson(doc.ToJson()).Objects.Single().Laminate!;
            Assert.Equal(new[] { 0.0, 90, 90, 0, 45 }, back.Plies.Select(x => x.AngleDeg));
            Assert.Equal(140, back.Plies[4].Custom!.E1Gpa);
            Assert.Equal(new[] { 100.0, 0, 0 }, back.N);
            Assert.Equal(lam.Analyze().A, back.Analyze().A);
            Assert.Equal(5, doc.Objects[0].Clone().Laminate!.Plies.Count);
            Assert.Empty(PartLaminate.Faults(back));
            back.Plies[0].Material = "yok";
            Assert.NotEmpty(PartLaminate.Faults(back));
        }

        [Fact]
        public void AWorldsSteadyFlowIsKeptAndRunsAsTheDuctSolver()
        {
            // a 40 × 10 × 10 mm water duct, 2 mPa across it (DuctFlowTests' case), coarser for speed
            var cfd = new WorldCfd
            {
                Min = new[] { 0, 0, 0.01 }, Max = new[] { 0.04, 0.01, 0.02 }, CellMm = 1, Fluid = "water", MaxSteps = 30000,
                Faces = { new WorldCfdFace { Face = "x_min", Kind = FlowFace.Pressure, PressurePa = 0.002 }, new WorldCfdFace { Face = "x_max", Kind = FlowFace.Pressure } },
            };
            Assert.Empty(WorldCfd.Faults(cfd));
            var a = cfd.Run();
            var direct = DuctFlow.Solve(cfd.Spec());
            Assert.Equal(direct.Inflow[0], a.Faces[0].FlowM3s);
            Assert.Equal(direct.MeanPressure[0] - direct.MeanPressure[1], a.PressureDropPa, 12);
            Assert.Equal("wall", a.Faces[2].Kind);
            Assert.True(double.IsNaN(a.Faces[2].FlowM3s));
            Assert.Equal(1, a.CellMm, 9);

            // kept in the world's file; cfd.solve without a box runs the world's own
            var world = new WorldDocument { Cfd = cfd };
            var back = WorldDocument.FromJson(world.ToJson()).Cfd!;
            Assert.Equal("water", back.Fluid);
            Assert.Equal(0.002, back.Faces.Single(f => f.Face == "x_min").PressurePa);
            Assert.Equal(cfd.Spec().Cell, back.Spec().Cell);
            Assert.Null(WorldDocument.FromJson(new WorldDocument().ToJson()).Cfd);
            Assert.Equal(2, cfd.Clone().Faces.Count);

            // faults: no open face, a face twice
            Assert.Contains(WorldCfd.Faults(new WorldCfd()), e => e.Contains("Akış yok"));
            var twice = cfd.Clone();
            twice.Faces.Add(new WorldCfdFace { Face = "x_min", Kind = FlowFace.Wall });
            Assert.Contains(WorldCfd.Faults(twice), e => e.Contains("iki kez"));
        }

        [Fact]
        public void TheNewStudiesAndACreepLoadTableAreKeptInThePartsFile()
        {
            var doc = new ModelDocument();
            var o = new ModelObject { Id = "a", Name = "Çubuk" };
            var shaken = new PartStudy { Kind = PartStudy.RandomVibration, Random = new StudyRandom { Psd = { new StudyPsdPoint(20, 0.01), new StudyPsdPoint(500, 0.02) }, Axis = "custom", X = 1, Y = 1, Z = 0, Modes = 7 } };
            var creep = new PartStudy { Kind = PartStudy.Creep, CreepLaw = new StudyCreep { A = 1e-20, N = 3, Hours = 100, LoadHistory = new List<StudyLoadStep> { new StudyLoadStep(0, 1), new StudyLoadStep(50, 0) } } };
            var cracked = new PartStudy { Kind = PartStudy.Crack, CrackSetup = new StudyCrack { Point = new[] { 1.0, 2, 3 }, LengthMm = 4, DeltaForce = 100, ParisM = 3 } };
            doc.Studies = new List<PartStudy> { shaken, creep, cracked };
            doc.Objects.Add(o);

            var back = ModelDocument.FromJson(doc.ToJson()).Studies!;
            var r = back[0].Random!;
            Assert.Equal(new[] { 20.0, 500 }, r.Psd.Select(p => p.Hz));
            Assert.Equal(new[] { 0.01, 0.02 }, r.Psd.Select(p => p.G2));
            Assert.Equal(7, r.Modes);
            Assert.Equal(1 / Math.Sqrt(2), r.Direction().X, 12);
            var h = back[1].CreepLaw!.LoadHistory!;   // a table of tuples was written as {} and lost
            Assert.Equal(new[] { 0.0, 50 }, h.Select(x => x.Hours));
            Assert.Equal(new[] { 1.0, 0 }, h.Select(x => x.Factor));
            Assert.Equal(new[] { 0.0, 50 }, creep.Clone().CreepLaw!.LoadHistory!.Select(x => x.Hours));
            Assert.Equal(7, shaken.Clone().Random!.Modes);
            var c = back[2].CrackSetup!;
            Assert.Equal(new[] { 1.0, 2, 3 }, c.Point);
            Assert.Equal(4, c.LengthMm);
            Assert.Equal(100, c.DeltaForce);
            Assert.Equal(3, c.ParisM);
            Assert.Null(c.ParisC);
            Assert.Equal(new[] { 1.0, 2, 3 }, cracked.Clone().CrackSetup!.Point);
        }
    }
}
