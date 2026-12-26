using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gevrek-olcut] Glass, concrete, ceramic and acrylic break without flowing, pulled at a fraction of what they bear pressed: the criterion's own
    /// corners, and a bar pulled, pressed, bent and twisted against the hand's P/A, 6M/(b·h²) and 16T/(π·d³), by every solver there is.
    /// </summary>
    public class BrittleStrengthTests
    {
        private readonly ITestOutputHelper _out;

        public BrittleStrengthTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ItsCornersAreThePullThePressAndTheShear()
        {
            var b = new BrittleStrength(40e6, 700e6);
            Assert.Equal(1, b.Share(40e6, 0), 12);
            Assert.Equal(1, b.Share(40e6, 40e6), 12);        // pulled two ways, or all round: as one way
            Assert.Equal(1, b.Share(0, -700e6), 12);
            Assert.Equal(1, b.Beside(0, 40e6), 12);          // sheared, it parts across the pull at 45°
            Assert.Equal(0, b.Share(-500e6, -500e6), 12);    // pressed all round it does not break
            Assert.Equal(1, b.Share(-100e6, -800e6), 12);
            Assert.Equal(0.5, b.Share(20e6, 0), 12);

            // as strong pressed as pulled, it is the largest shear stress's
            var same = new BrittleStrength(50e6, 50e6);
            var rng = new Random(4);
            for (int i = 0; i < 200; i++)
            {
                double p = (rng.NextDouble() - 0.5) * 2e8, q = p - rng.NextDouble() * 1e8;
                Assert.Equal(Math.Max(Math.Max(p, 0), p - q) / 50e6, same.Share(p, q), 9);
            }

            // whatever the two are, pressed all round it holds, and each way alone it bears its own
            foreach (double times in new[] { 1, 1.5, 1.99, 2, 2.01, 3, 17 })
            {
                var s = new BrittleStrength(50e6, times * 50e6);
                Assert.Equal(0, s.Share(-1e9, -1e9), 9);
                Assert.Equal(1, s.Share(50e6, 0), 9);
                Assert.Equal(1, s.Share(0, -times * 50e6), 9);
                Assert.Equal(Math.Max(1, 2 / times), s.Beside(0, 50e6), 9);
            }
        }

        /// <summary>However the stress is turned it is the same; half-way between two that hold it holds; and the factor found is where the share is one.</summary>
        [Fact]
        public void ItIsOneSurfaceWhicheverWayItIsLookedAt() => OneSurface(new BrittleStrength(2.6e6, 25e6));

        [Fact]
        public void ItIsOneSurfaceWhereItBearsLittleMorePressed() => OneSurface(new BrittleStrength(3e6, 5e6));

        private static void OneSurface(BrittleStrength b)
        {
            var rng = new Random(11);
            double[] Any(double size) => Enumerable.Range(0, 6).Select(_ => (rng.NextDouble() - 0.5) * size).ToArray();
            double[] Turned(double[] s, Quat q)
            {
                var m = new[,] { { s[0], s[3], s[5] }, { s[3], s[1], s[4] }, { s[5], s[4], s[2] } };
                var e = new[] { q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitZ) };
                double At(int i, int j)
                {
                    double[] u = { e[i].X, e[i].Y, e[i].Z }, v = { e[j].X, e[j].Y, e[j].Z };
                    double sum = 0;
                    for (int r = 0; r < 3; r++)
                        for (int c = 0; c < 3; c++) sum += u[r] * m[r, c] * v[c];
                    return sum;
                }

                return new[] { At(0, 0), At(1, 1), At(2, 2), At(0, 1), At(1, 2), At(2, 0) };
            }

            int past = 0;
            for (int i = 0; i < 2000; i++)
            {
                double[] s = Any(2e7), t = Any(2e7), held = Any(2e6);
                var q = Quat.FromAxisAngle(new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized(), rng.NextDouble() * 6);
                double one = b.At(s, 0), other = b.At(t, 0);
                Assert.InRange(b.At(Turned(s, q), 0) - one, -1e-9 * (1 + one), 1e-9 * (1 + one));
                Assert.True(b.At(s.Zip(t, (x, y) => (x + y) / 2).ToArray(), 0) <= (one + other) / 2 + 1e-9);
                Assert.Equal(3 * one, b.At(s.Select(x => 3 * x).ToArray(), 0), 6);

                double alone = b.Factor(null, s, 0, double.PositiveInfinity), over = b.Factor(held, s, 0, double.PositiveInfinity);
                if (!double.IsInfinity(alone)) Assert.Equal(1, b.At(s.Select(x => alone * x).ToArray(), 0), 6);
                if (double.IsInfinity(over)) continue;
                past++;
                if (over > 0) Assert.Equal(1, b.At(s.Select((x, k) => held[k] + over * x).ToArray(), 0), 6);
                else Assert.True(b.At(held, 0) >= 1);
                Assert.Equal(Math.Min(over, 0.7 * over), b.Factor(held, s, 0, 0.7 * over), 9);
            }

            Assert.True(past > 1500);
        }

        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        /// <summary>A 60 × 10 × 10 mm bar pulled along x, free to grow thin: the same stress everywhere.</summary>
        private static (PolyMesh Mesh, PartStudy Study) Pulled(string material, double newton)
        {
            var o = new ModelObject { Name = "bar", Material = material };
            o.SetMesh(PrimitiveBuilder.Box(60, 10, 10));
            var mesh = o.LocalMesh();
            var study = new PartStudy { Material = material, ElementSize = 5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitX) }, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitY) }, X = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitZ) }, X = false, Y = false });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = newton, X = 1, Z = 0 });
            study.Of(o);
            return (mesh, study);
        }

        [Theory]
        [InlineData("BETON")]
        [InlineData("CAM")]
        [InlineData("SERAMİK")]
        [InlineData("AKRİLİK")]
        public void ABarBearsPressedAsManyTimesMoreAsItsMaterialDoes(string material)
        {
            var m = StructuralMaterial.For(material);
            double pulled = 0.5 * m.Ultimate * 1e-4, pressed = 0.5 * m.Crushes * 1e-4;
            foreach (var (newton, bears) in new[] { (pulled, m.Ultimate), (-pressed, m.Crushes) })
            {
                var (mesh, study) = Pulled(material, newton);
                study.LoadLimits = true;
                var r = PartStudyRunner.Run(mesh, study);
                _out.WriteLine($"{material} {newton:F0} N: safety {r.MinSafetyFactor:F5}, by the limit {r.LimitFactor:F5}");
                Assert.InRange(r.MinSafetyFactor, 1.9998, 2.0002);
                Assert.InRange(r.LimitFactor, 1.9998, 2.0002);
                Assert.True(r.Brittle && r.SplitsFirst);
                Assert.Equal(1 / r.MinSafetyFactor, r.Used.Max(), 9);
                if (material == "BETON" && newton < 0) ValidationRecord.Row("fem.concrete-pressed", bears * 1e-4 / 1000, -newton * r.MinSafetyFactor / 1000, "kN", 3, 1);

                study.LoadLimits = false;
                study.LargeDisplacement = true;
                double strain = Math.Abs(newton) / 1e-4 / m.E;   // (its section grows or shrinks by twice Poisson's share of it: half as much either way)
                Assert.InRange(PartStudyRunner.Run(mesh, study).MinSafetyFactor / r.MinSafetyFactor, 1 - 2 * strain - 1e-3, 1 + 2 * strain + 1e-3);
                study.LargeDisplacement = false;
                study.Kind = PartStudy.Plastic;
                Assert.Contains("Bu malzeme akmadan kırılır; akma hesabı onu akar sayar.", PartStudyRunner.Check(mesh, study).Warnings);
            }
        }

        /// <summary>A load that comes and goes wears a glass bar by what it pulls: pressed it lives as one pulled by T/C of it; ± it is the pull's half that tells.</summary>
        [Fact]
        public void PressedAgainAndAgainItHardlyWears()
        {
            var m = StructuralMaterial.For("CAM");
            const double s = 20e6;
            double Life(double pull, bool pulsating) => Fatigue.LifeMap(m, new[] { pull, 0, 0, 0, 0, 0 }, pulsating)[0];
            double Turned(double shear) => Fatigue.LifeMap(m, new[] { 0, 0, 0, shear, 0, 0 }, false)[0];
            _out.WriteLine($"0 → {s / 1e6:0} MPa: pulled {Life(s, true):E2}, pressed {Life(-s, true):E2}; ±: {Life(s, false):E2}; sheared ±: {Turned(s):E2}");
            Assert.InRange(Life(s, true) / Fatigue.CyclesToFailure(m, s / 2 / (1 - s / 2 / m.Ultimate)), 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(Life(-s, true) / Life(s * m.Ultimate / m.Crushes, true), 1 - 1e-9, 1 + 1e-9);
            Assert.True(Life(-s, true) > 1000 * Life(s, true));
            Assert.InRange(Life(s, false) / Fatigue.CyclesToFailure(m, s), 1 - 1e-9, 1 + 1e-9);
            Assert.Equal(Life(s, false), Life(-s, false));
            Assert.InRange(Turned(s) / Fatigue.CyclesToFailure(m, m.Ultimate * new BrittleStrength(m.Ultimate, m.Crushes).Share(s, -s)), 0.999999, 1.000001);   // (sheared: pulled one way, pressed the other)
        }

        /// <summary>Two loads at once, one held while the other grows: solving again at the largest it says, the part just breaks.</summary>
        [Fact]
        public void SolvingAgainAtTheLargestLoadItJustBreaks()
        {
            var o = new ModelObject { Name = "bar", Material = "BETON" };
            o.SetMesh(PrimitiveBuilder.Box(60, 10, 10));
            var mesh = o.LocalMesh();
            var study = new PartStudy { Material = "BETON", ElementSize = 5, LoadLimits = true };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitX) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = 300, X = -1, Z = 0 });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = 4, X = 0, Z = -1 });
            study.Of(o);
            var r = PartStudyRunner.Run(mesh, study);
            Assert.Equal(r.MinSafetyFactor, r.LimitFactor, 6);
            foreach (var limit in r.Limits)
            {
                var again = study.Clone();
                again.LoadLimits = false;
                again.Loads[limit.Load].Magnitude = limit.Magnitude;
                var at = PartStudyRunner.Run(mesh, again);
                _out.WriteLine($"{study.Loads[limit.Load].Magnitude} N → {limit.Magnitude:F2} N, safety there {at.MinSafetyFactor:F8}");
                Assert.InRange(at.MinSafetyFactor, 1 - 1e-5, 1 + 1e-5);
            }
        }

        /// <summary>A glass rod in a render, bent, twisted and pressed: by the beam and by the mesh, against the hand.</summary>
        [Theory]
        [InlineData("bent")]
        [InlineData("twisted")]
        [InlineData("pressed")]
        public void ARendersRodBreaksAtWhatTheHandSays(string how)
        {
            const double l = 0.2, a = 0.01;
            var m = StructuralMaterial.For("CAM");
            var part = new PartGeometry { ObjectId = "O1", Name = "rod", Solid = Solid.Box(new Vec3(l, a, a)), MaterialName = "CAM", Shape = "box", Size = new Vec3(l, a, a), Mass = l * a * a * m.Density };
            double Hand(double load) => how switch
            {
                "bent" => load / 2 * (l / 2) * 6 / (a * a * a) / m.Ultimate,                  // on two ends, pushed on its middle
                "twisted" => load * 0.05 / (0.208 * a * a * a) / m.Ultimate,                     // (its shear alone: σ1 = τ)
                _ => load / (a * a) / m.Crushes
            };
            double at = how == "pressed" ? 5000 : 60;
            var ls = new LoadSample { Time = 1, Mass = part.Mass };
            void Push(double x, double y, double z, Vec3 f) => ls.Loads.Add((new Vec3(x, y, z), f, LoadSample.KindContact));
            if (how == "bent")
            {
                Push(0, 0, a / 2, new Vec3(0, 0, -at));
                foreach (double x in new[] { -l / 2, l / 2 }) Push(x, 0, -a / 2, new Vec3(0, 0, at / 2));
            }
            else if (how == "twisted")
                foreach (double s in new[] { -1.0, 1.0 })
                {
                    Push(s * l / 2, 0.025, 0, new Vec3(0, 0, s * at));
                    Push(s * l / 2, -0.025, 0, new Vec3(0, 0, -s * at));
                }
            else
                foreach (double s in new[] { -1.0, 1.0 }) Push(s * l / 2, 0, 0, new Vec3(-s * at, 0, 0));

            var r = StressJob.Run(part, new AnalysisSettings { StressMethod = "beam", StressInstants = 1 }, new[] { ls }, default);
            var f = r.Frames.Single();
            _out.WriteLine($"{how}: {r.Method}, {1 / f.MinSafetyFactor:F4} of what it bears, by hand {Hand(at):F4}; von Mises {f.MaxVonMises / 1e6:F1} MPa");
            Assert.Equal("beam", r.Method);
            Assert.True(r.Brittle && f.SplitsFirst);
            Assert.InRange(1 / f.MinSafetyFactor / Hand(at), 0.93, 1.02);
        }

        /// <summary>A project's own material: as many times stronger pressed as its base until it is given; one made to stretch flows, and has none.</summary>
        [Fact]
        public void AnOwnMaterialKeepsItsBasesShareUntilGivenItsOwn()
        {
            var glass = StructuralMaterial.For("CAM");
            var own = ProjectMaterial.From("CAM", "Temperli cam");
            Assert.Equal(glass.Crushes, own.ToStructural().Crushes);
            own.Ultimate = own.Yield = 3 * glass.Ultimate;
            own.Crushes = 0;
            Assert.Equal(3 * glass.Crushes, own.ToStructural().Crushes, 3);
            own.Crushes = 900e6;
            Assert.Equal(900e6, own.ToStructural().Crushes);
            own.Elongation = 0.2;
            Assert.Equal(0, own.ToStructural().Crushes);
            Assert.Equal(0, ProjectMaterial.From("ÇELİK", "çelik 2").ToStructural().Crushes);

            using var s = new Automation.ApiSession();
            System.Text.Json.Nodes.JsonNode? Call(string method, string p) => s.Call(method, (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(p)!);
            Call("world.load", "{\"example\":\"empty\",\"world\":true}");
            Call("world.edit", "{\"ops\":[{\"op\":\"material\",\"name\":\"cam2\",\"base\":\"glass\",\"ultimate_pa\":1e8,\"crushes_pa\":8e8}]}");
            var told = Call("materials.list", "{\"own\":true}")!.AsArray().Single()!;
            Assert.Equal(8e8, (double)told["crushes_pa"]!);
            Call("world.edit", "{\"ops\":[{\"op\":\"material\",\"name\":\"cam2\",\"weibull\":7}]}");   // it was refused: the operation did not know the name
            Assert.Equal(7, (double)Call("materials.list", "{\"query\":\"cam2\"}")!.AsArray().Single()!["weibull"]!);
            Assert.Equal(1e8, (double)told["ultimate_pa"]!);
            var again = WorldDocument.FromJson(((Automation.WorldRunner)s.Runner!).World.ToJson());
            Assert.Equal(8e8, again.Materials!.Single().Crushes);
            Assert.Throws<Automation.ApiException>(() => Call("world.edit", "{\"ops\":[{\"op\":\"material\",\"name\":\"cam2\",\"crushes_pa\":1e7}]}"));
            Assert.Equal(124e6, (double)Call("materials.list", "{\"query\":\"acrylic\"}")!.AsArray().Single()!["crushes_pa"]!);
        }

        private static WorldDocument Space()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        /// <summary>A 40 × 40 × 150 mm concrete post on the ground of a world, a load on its head that rises: pulled it parts at T·A, pressed it bears C·A.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(-1)]
        public void AConcretePostBearsTenTimesMorePressedThanPulled(int way)
        {
            const double a = 0.04, h = 0.15;
            var m = StructuralMaterial.For("BETON");
            double expected = (way > 0 ? m.Ultimate : m.Crushes) * a * a;
            var w = Space();
            var block = w.AddBody("box", 0.2, 0.2, 0.1, new WorldPose { Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var post = w.AddBody("box", a, a, h, new WorldPose { Z = 1.1 }, "BETON");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = post.Id, ObjectB = block.Id, AnchorZ = 1.1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = post.Id, Kind = TimedLoadKind.Force, Z = way * 2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { 0, 0, h } } };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            double force = 0;
            while (p.Breaks.Count == 0 && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? now.Force.Length : 0;
                p.Advance(p.Step, null);
            }

            _out.WriteLine($"{(way > 0 ? "pulled" : "pressed")}: {force / 1000:F3} kN, by hand {expected / 1000:F3}; {p.Breaks.Count} breaks at {(p.Breaks.Count > 0 ? p.Breaks[0].Stress / 1e6 : 0):F1} MPa");
            Assert.NotEmpty(p.Breaks);
            Assert.InRange(force / expected, 0.985, 1.015);
            Assert.InRange(p.Breaks[0].Stress / (expected / a / a), 0.98, 1.02);
            ValidationRecord.Row(way > 0 ? "fracture.concrete-pulled" : "fracture.concrete-pressed", expected / 1000, force / 1000, "kN", 2, 2);
        }
    }
}
