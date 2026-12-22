using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[montaj-kipleri] Parts joined together take a blow as one elastic thing.</summary>
    public sealed class JoinedBlowTests
    {
        private readonly ITestOutputHelper _out;

        public JoinedBlowTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.3, B = 0.02, T = 0.006;

        private static SceneBody Body(string id, double length, double x)
        {
            var steel = StructuralMaterial.For("ÇELİK");
            double m = steel.Density * length * B * T;
            return new SceneBody
            {
                Id = id, Mass = m, Position = new Vec3(x, 0, 0), Inertia = new Vec3(m * (B * B + T * T) / 12, m * (length * length + T * T) / 12, m * (length * length + B * B) / 12)
            };
        }

        private static PartGeometry Part(string id, double length) => new PartGeometry
        {
            ObjectId = id, Name = id, Solid = Solid.Box(new Vec3(length, B, T)), MaterialName = "ÇELİK", Size = new Vec3(length, B, T) * 0.5, Mass = StructuralMaterial.For("ÇELİK").Density * length * B * T
        };

        /// <summary>The hit both bars take: at x on the underside, from an edge of a contact's spring.</summary>
        private static JoinedBlow.Hit Hit(string body, double x, double spring, double speed, double mass)
        {
            double force = speed * Math.Sqrt(spring * mass), lasts = Math.PI * Math.Sqrt(mass / spring);
            var hit = new JoinedBlow.Hit { Body = body, Normal = Vec3.UnitZ, Force = force, Time = lasts, Speed = speed, Mass = mass };
            foreach (double y in new[] { -B / 2, B / 2 }) hit.Places.Add((new Vec3(x, y, -T / 2), Vec3.UnitZ * (force / 2)));
            return hit;
        }

        private static LoadSample Sample(JoinedBlow.Hit hit, double bodyX, double mass)
        {
            var ls = new LoadSample { Time = 1, Mass = mass, BlowAt = hit.Time / 2 };
            ls.Touches.Add(Vec3.UnitZ);
            foreach (var (at, f) in hit.Places)
            {
                ls.Loads.Add((at - new Vec3(bodyX, 0, 0), f, LoadSample.KindContact));
                ls.TouchOf.Add(1);
                ls.Blows.Add(new LoadSample.Blow(f, hit.Time, 0, hit.Speed, hit.Mass / 2));
            }

            return ls;
        }

        private static double Far(StressResult r, double x)
        {
            int n = Enumerable.Range(0, r.Nodes.Length / 3).OrderBy(k => Math.Abs(r.Nodes[3 * k] - x) + Math.Abs(r.Nodes[3 * k + 1]) + Math.Abs(r.Nodes[3 * k + 2] - T / 2)).First();
            return r.Frames[0].VonMises[n];
        }

        /// <summary>
        /// A bar made of two halves held together by a weld is struck a quarter of the way along: the push, and the stress across from it and
        /// in the other half, are a whole bar's.
        /// </summary>
        [Fact]
        public void TwoHalvesHeldTogetherAreStruckAsOneBar()
        {
            const double spring = 1e6, speed = 2, x = -L / 4;
            var settings = new AnalysisSettings { StressMethod = "tet", StressElementSize = 0.004, StressInstants = 1 };
            SceneBody whole = Body("W", L, 0), left = Body("A", L / 2, -L / 4), right = Body("B", L / 2, L / 4);
            double mass = 1 / (1 / whole.Mass + x * x / whole.Inertia.Y);   // what a bar stops a quarter of the way along

            var alone = Hit("W", x, spring, speed, mass);
            var one = StressJob.Run(Part("W", L), settings, new[] { Sample(alone, 0, whole.Mass) }, default);

            var blow = new JoinedBlow();
            blow.Bodies.Add(new JoinedBlow.Body(left));
            blow.Bodies.Add(new JoinedBlow.Body(right));
            blow.Ties.Add(new JoinedBlow.Tie("A", "B", Vec3.Zero, JointKind.Fixed, Vec3.UnitX));
            var hit = Hit("A", x, spring, speed, mass);
            blow.Hits.Add(hit);
            var parts = new Dictionary<string, PartGeometry> { ["A"] = Part("A", L / 2), ["B"] = Part("B", L / 2) };
            var models = new StressModels(parts.Values);
            models.Joined = new StressJob.JoinedParts(parts, new[] { blow }, p => StressJob.ResponseOf(p, settings, models, default), models.FirstOf, default);
            var struck = Sample(hit, -L / 4, left.Mass);
            struck.Joined.Add((blow, 0));
            var other = new LoadSample { Time = 1, Mass = right.Mass, BlowAt = hit.Time / 2 };
            other.Loads.Add((new Vec3(-L / 4, 0, 0), Vec3.UnitZ, LoadSample.KindJoint));
            other.TouchOf.Add(0);
            other.Blows.Add(new LoadSample.Blow(Vec3.UnitZ, hit.Time, 0));
            other.Joined.Add((blow, 0));
            var a = StressJob.Run(parts["A"], settings, new[] { struck }, default, null, models);
            var b = StressJob.Run(parts["B"], settings, new[] { other }, default, null, models);

            var solution = models.Joined.Solve(blow);
            double first = StressJob.ResponseOf(parts["A"], settings, models, default) == null ? 0 : solution.Pressed[0].Course.Peak;
            double across = Far(one, x), joined = Far(a, 0), inOther = Far(b, -L / 4 + 0.06), there = Far(one, 0.06);
            _out.WriteLine(one.Notes.First(n => n.StartsWith("Darbe")));
            _out.WriteLine(a.Notes.First(n => n.StartsWith("Darbe")));
            _out.WriteLine($"across from the blow {joined / 1e6:0.0} MPa, one bar {across / 1e6:0.0}; 60 mm past the middle {inOther / 1e6:0.0}, one bar {there / 1e6:0.0} (each at its own hardest moment); peak {first:0.000} of a rigid bar's");
            ValidationRecord.Row("fem.blow-joined", across / 1e6, joined / 1e6, "MPa", 1);
            Assert.InRange(joined / across, 0.93, 1.07);
            Assert.InRange(a.Frames[0].MaxVonMises / one.Frames[0].MaxVonMises, 0.9, 1.1);
        }

        /// <summary>The joined halves' own frequencies are the whole bar's, f₁ = 4.730²/(2π·L²)·√(EI/ρA) and on; and a blow has to stop the same mass.</summary>
        [Fact]
        public void TwoHalvesHeldTogetherRingAsOneBar()
        {
            var settings = new AnalysisSettings { StressElementSize = 0.004 };
            SceneBody left = Body("A", L / 2, -L / 4), right = Body("B", L / 2, L / 4), whole = Body("W", L, 0);
            var parts = new Dictionary<string, PartGeometry> { ["A"] = Part("A", L / 2), ["B"] = Part("B", L / 2) };
            var models = new StressModels(parts.Values);
            var members = new List<PartAssembly.Member>();
            var ties = new[] { new PartAssembly.Tie(0, 1, Vec3.Zero, JointKind.Fixed, Vec3.UnitX) };
            foreach (var (body, at) in new[] { (left, new Vec3(L / 4, 0, 0)), (right, new Vec3(-L / 4, 0, 0)) })
            {
                var response = StressJob.ResponseOf(parts[body.Id], settings, models, default)!;
                var anchored = response.Anchored(new[] { at }, response.ModesFor(2e-4));
                var member = new PartAssembly.Member { Mass = body.Mass, Centre = body.Position, Inertia = body.Inertia, Own = anchored.Own };
                member.Taken[0] = anchored.Places[0].Taken;
                var give = new double[6, 6];
                for (int i = 0; i < 6; i++)
                    for (int j = 0; j < 6; j++) give[i, j] = anchored.Places[0].Give(anchored.Places[0], i, j, anchored.Own);
                member.Give[(0, 0)] = give;
                members.Add(member);
            }

            var all = new PartAssembly(members, ties, 2 * Math.PI * 15000);
            var steel = StructuralMaterial.For("ÇELİK");
            double Beam(double z, double deep) => z * z / (2 * Math.PI * L * L) * Math.Sqrt(steel.E * deep * deep / 12 / steel.Density);
            var found = all.Own.Select(w => w / (2 * Math.PI)).ToArray();
            _out.WriteLine($"{string.Join(" ", found.Take(6).Select(f => f.ToString("0")))} Hz; a bar's flat bending {Beam(4.730040745, T):0} {Beam(10.99560784, T):0} {Beam(17.27875966, T):0}, edgewise {Beam(4.730040745, B):0}");
            foreach (double f in new[] { Beam(4.730040745, T), Beam(10.99560784, T), Beam(17.27875966, T) }) Assert.InRange(found.Min(x => Math.Abs(x - f)) / f, 0, 0.04);

            var struck = all.Strike(new PartAssembly.Struck { Member = 0, At = new Vec3(-L / 4, 0, 0), Push = Vec3.UnitZ, Taken = new double[members[0].Own.Length] });
            Assert.InRange(struck.Mass * (1 / whole.Mass + L * L / 16 / whole.Inertia.Y), 0.999, 1.001);
        }

        /// <summary>
        /// [render-bellek] A joint gives a few micrometres under each blow. Its loads are solved once for the place, not once a blow: a newton a
        /// few micrometres off strains the part as one there with its moment does, to 0.3 % at the very node it is on.
        /// </summary>
        [Fact]
        public void AJointsPlaceIsSolvedOnceHoweverItGives()
        {
            StressJob.BlowResponse Response()
            {
                var part = Part("A", L);
                var mesh = TetMesh.FromSolid(part.Solid, 0.004, 2);
                ElasticModel On(TetMesh its)
                {
                    var m = new ElasticModel(its, StructuralMaterial.For(part.MaterialName).Clone());
                    m.Assemble();
                    return m;
                }

                return new StressJob.BlowResponse(part.Solid, mesh, On(mesh), true, On, StructuralMaterial.For(part.MaterialName).Yield, new AnalysisSettings(), default);
            }

            var there = new Vec3(L / 2, 0, 0);
            var response = Response();
            var first = response.Anchored(new[] { there }, null).Places[0];
            for (int k = 1; k <= 6; k++) Assert.Same(first, response.Anchored(new[] { there + new Vec3(0, 0, k * 1.5e-6) }, null).Places[0]);
            Assert.NotSame(first, response.Anchored(new[] { there + new Vec3(0, 0, 1e-3) }, null).Places[0]);

            var by = new Vec3(3e-6, 5e-6, 7e-6);
            var off = Response().Anchored(new[] { there + by }, null).Places[0];
            for (int c = 0; c < 6; c++)
            {
                var n = c < 3 ? by.Cross(c == 0 ? Vec3.UnitX : c == 1 ? Vec3.UnitY : Vec3.UnitZ) : Vec3.Zero;
                double most = first.Stress[c].Max(Math.Abs), apart = 0;
                for (int i = 0; i < off.Stress[c].Length; i++)
                    apart = Math.Max(apart, Math.Abs(off.Stress[c][i] - first.Stress[c][i] - n.X * first.Stress[3][i] - n.Y * first.Stress[4][i] - n.Z * first.Stress[5][i]));
                _out.WriteLine(FormattableString.Invariant($"load {c}: {apart / most:E1} of the greatest stress"));
                Assert.True(apart < 3e-3 * most);
            }
        }

        /// <summary>
        /// A hard ball under the end of a thin plate, dropped: the plate gives way to the ball's landing, so the ball is pressed less than a
        /// rigid pair's weight would press it; and the stress on both is the same at every step.
        /// </summary>
        [Fact]
        public void AThinPlateSoftensItsFootsLanding()
        {
            var stress = new List<(double Ball, double Plate)>();
            foreach (var accuracy in new[] { AccuracyPreset.Standard, AccuracyPreset.Reference })
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.2, 0.04, 0.003, new WorldPose { Z = 0.12 }, "ALÜMİNYUM");
                var foot = w.AddBody("sphere", 0.016, 0.016, 0.016, new WorldPose { X = 0.08, Z = 0.104 }, "ÇELİK");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = foot.Id, ObjectB = plate.Id, AnchorX = 0.08, AnchorZ = 0.12 });
                var r = AnalysisRun.Run(w, new AnalysisSettings
                {
                    Preset = AnalysisPreset.Custom, Duration = 0.16, OutputRate = 200, Accuracy = accuracy, Firmware = false, Stress = true, StressObjects = w.Objects.Select(o => o.Id).ToList(),
                    StressInstants = 10, StressTargetCells = 400, StressMethod = "tet"
                });
                var b = r.Stress.First(x => x.ObjectId == foot.Id);
                var p = r.Stress.First(x => x.ObjectId == plate.Id);
                stress.Add((b.Critical!.MaxVonMises, p.Critical!.MaxVonMises));
                _out.WriteLine($"{accuracy}: ball {stress[^1].Ball / 1e6:0.0} MPa, plate {stress[^1].Plate / 1e6:0.0}; {p.Notes.FirstOrDefault(n => n.StartsWith("Darbe"))}");
                Assert.Contains("esnemese", p.Notes.First(n => n.StartsWith("Darbe")));

                // [render-bellek] the loads are kept with the result: what was worked out from their blows is not
                var blows = r.Loads.Values.SelectMany(l => l).SelectMany(l => l.Joined).Select(j => j.Blow).ToArray();
                Assert.NotEmpty(blows);
                Assert.All(blows, b => Assert.Null(b.Solved));
            }

            Assert.InRange(stress[0].Ball / stress[1].Ball, 0.93, 1.07);
            Assert.InRange(stress[0].Plate / stress[1].Plate, 0.9, 1.1);
        }
    }
}
