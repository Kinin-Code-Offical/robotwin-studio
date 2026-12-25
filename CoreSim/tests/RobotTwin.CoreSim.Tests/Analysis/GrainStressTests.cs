using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [katman-dayanimi] A render's safety factor knows the layers of a print and the grain of a wood: a bar bent on its two ends against
    /// F·L/4 over its section, the same bar as the live breaking has it, its wear, and the file it is kept in.
    /// </summary>
    public class GrainStressTests
    {
        private const double L = 0.12, B = 0.01, F = 40;
        private readonly ITestOutputHelper _out;

        public GrainStressTests(ITestOutputHelper output) => _out = output;

        private static WeakPlanes Planes(string material, Vec3 axis)
        {
            var m = StructuralMaterial.For(material);
            return new WeakPlanes(m.Grain == MaterialGrain.Layers, axis, m.OpensShare, m.SlidesShare, m.SplitEnergy);
        }

        /// <summary>A pull at any angle to the layers or the fibres opens their plane by its cos² and slides it by sin·cos; what the plane feels is as much of the strength.</summary>
        [Theory]
        [InlineData("PLA")]
        [InlineData("AHŞAP")]
        public void APullAskewIsSharedAsTheHandCalculationHasIt(string material)
        {
            var m = StructuralMaterial.For(material);
            var random = new Random(5);
            Vec3 Any() => new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized();
            double worst = 0, felt = 0;
            for (int i = 0; i < 400; i++)
            {
                Vec3 axis = Any(), way = Any();
                var weak = Planes(material, axis);
                double pull = 1e6 * (1 + 20 * random.NextDouble()) * (i % 4 == 0 ? -1 : 1);
                var s = new[] { pull * way.X * way.X, pull * way.Y * way.Y, pull * way.Z * way.Z, pull * way.X * way.Y, pull * way.Y * way.Z, pull * way.Z * way.X };
                double along = way.Dot(axis), open = weak.Layers ? along * along : 1 - along * along, slide = Math.Sqrt(open * (1 - open));
                double hand = Math.Sqrt(Math.Pow(Math.Max(0, pull) * open / m.OpensShare, 2) + Math.Pow(pull * slide / m.SlidesShare, 2)) / m.Ultimate;
                double share = weak.At(s, 0, m.Ultimate, out var plane);
                if (pull > 0 || weak.Layers) worst = Math.Max(worst, Math.Abs(share / hand - 1));   // (a pressed wood slides on a plane between)
                else Assert.True(share > hand * 0.995);
                var as1 = new double[6];
                weak.Felt(s, 0, plane, as1, 0);
                double mises = Math.Sqrt(0.5 * (Math.Pow(as1[0] - as1[1], 2) + Math.Pow(as1[1] - as1[2], 2) + Math.Pow(as1[2] - as1[0], 2)) + 3 * (as1[3] * as1[3] + as1[4] * as1[4] + as1[5] * as1[5]));
                felt = Math.Max(felt, Math.Abs(mises / m.Ultimate / share - 1));
            }

            _out.WriteLine($"{material}: at most {worst:P3} from the hand calculation, what the plane feels {felt:E1}");
            Assert.True(worst < 0.005, $"{worst:P2}");
            Assert.True(felt < 1e-9);
        }

        private static StressResult Bent(string material, Vec3? axis, string method, double solid = 1, int moments = 1, double force = F)
        {
            var loads = new List<LoadSample>();
            for (int i = 0; i < moments; i++)
            {
                double now = moments == 1 ? force : force * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / 20));
                var ls = new LoadSample { Time = i * 0.001, Mass = 0.015 };
                foreach (var (x, f) in new[] { (0.0, -now), (-L / 2, now / 2), (L / 2, now / 2) })
                {
                    ls.Loads.Add((new Vec3(x, 0, 0), Vec3.UnitZ * f, LoadSample.KindJoint));
                    ls.TouchOf.Add(0);
                }

                loads.Add(ls);
            }

            var half = new Vec3(L / 2, B / 2, B / 2);
            var part = new PartGeometry
            {
                ObjectId = "O1", Name = "çubuk", Solid = Solid.Box(half * -1, half), MaterialName = material, Shape = "box", Size = half, Mass = 0.015, Solidity = solid,
                Weak = axis is { } a ? Planes(material, a) : null
            };
            return StressJob.Run(part, new AnalysisSettings { StressMethod = method, StressElementSize = 0.003, StressInstants = moments == 1 ? 1 : 12 }, loads, default);
        }

        /// <summary>A bar on its two ends, pressed on its middle: σ = F·L/4 / (b·h²/6) pulls its underside, open between upright layers, along the ones that lie.</summary>
        [Theory]
        [InlineData("beam")]
        [InlineData("tet")]
        public void ABentBarsFactorIsThatOfItsLayers(string method)
        {
            var m = StructuralMaterial.For("PLA");
            double bending = F * L / 4 / (B * B * B / 6);
            var upright = Bent("PLA", Vec3.UnitX, method);
            var lay = Bent("PLA", Vec3.UnitZ, method);
            var any = Bent("PLA", null, method);
            double hand = bending / (m.OpensShare * m.Ultimate);
            StressFrame a = upright.Critical!, b = lay.Critical!, c = any.Critical!;
            _out.WriteLine($"{method}: {bending / 1e6:F1} MPa; upright {a.Split:F3} of its layers (hand {hand:F3}), factor {a.MinSafetyFactor:F3}; lying {b.Split:F3}, factor {b.MinSafetyFactor:F3}; as strong every way {c.MinSafetyFactor:F3}");
            Assert.Equal(method, upright.Method);
            Assert.InRange(a.Split / hand, 0.93, 1.05);
            Assert.True(a.SplitsFirst && upright.Layered);
            Assert.Equal(1 / a.Split, a.MinSafetyFactor, 9);
            Assert.False(b.SplitsFirst);   // its layers slide: 1.5·V/A, a twentieth
            Assert.True(b.Split < 0.35 * a.Split);
            Assert.Equal(c.MinSafetyFactor, b.MinSafetyFactor, 6);
            Assert.Equal(c.MaxVonMises, a.MaxVonMises, c.MaxVonMises * 1e-6);   // the same stress: only what it is held against differs
            Assert.Equal(upright.NodeCount, a.Used.Length);
            Assert.Equal(a.Split, a.Used.Max(), 5);
            Assert.True(c.Split == 0 && c.Used.Length == 0 && !c.SplitsFirst);
        }

        /// <summary>A fifth filled, its walls and its infill bear their share, and it is as much softer.</summary>
        [Fact]
        public void APrintThatIsNotSolidBearsItsShare()
        {
            double share = WorldPhysics.SolidShare(new WorldObject { Infill = 0.2 }, "PLA");
            StressResult full = Bent("PLA", Vec3.UnitX, "beam"), some = Bent("PLA", Vec3.UnitX, "beam", share);
            _out.WriteLine($"{share:F2} solid: factor {some.Critical!.MinSafetyFactor:F3} of {full.Critical!.MinSafetyFactor:F3}, gives {some.Critical.MaxDisplacement * 1000:F3} mm for {full.Critical.MaxDisplacement * 1000:F3}");
            Assert.InRange(share, 0.3, 0.7);
            Assert.InRange(some.Critical.MinSafetyFactor / full.Critical.MinSafetyFactor / share, 0.99, 1.01);
            Assert.InRange(full.Critical.MaxDisplacement / some.Critical.MaxDisplacement / share, 0.99, 1.01);
        }

        /// <summary>[sonuc-malzemesi] A bent bar's outer fibre is pulled one way: its principal stress is its von Mises stress and its strain that over its own modulus, of steel and of a print a fifth filled.</summary>
        [Theory]
        [InlineData("ÇELİK", 1)]
        [InlineData("ALÜMİNYUM", 1)]
        [InlineData("AHŞAP", 1)]
        [InlineData("PLA", 0.48)]
        public void ItsStrainAndPrincipalStressAreItsOwnMaterials(string material, double solid)
        {
            var part = Bent(material, null, "tet", solid);
            var f = part.Critical!;
            var fields = NodalFields.Of(part, f);
            // half way between the load and an end, on the side that is pulled
            var pulled = Enumerable.Range(0, part.NodeCount).Where(n => Math.Abs(Math.Abs(part.Node(n).X) - L / 4) < L / 16 && Math.Abs(part.Node(n).Z) > 0.49 * B && fields.Principal1[n] > -fields.Principal3[n]).ToList();
            Assert.True(pulled.Count > 10);
            double stress = pulled.Average(n => fields.Principal1[n] / f.VonMises[n]), strain = pulled.Average(n => fields.EquivalentStrain[n] * StructuralMaterial.For(material).E * solid / f.VonMises[n]);
            _out.WriteLine($"{part.Material}: principal stress {stress:F3} of von Mises, strain times its modulus {strain:F3}");
            Assert.InRange(stress, 0.9, 1.1);
            Assert.InRange(strain, 0.7, 1);   // (von Mises' strain of a pull is 2(1 + ν)/3 of it, and a corner takes the mean of its elements, a third of the bar thick)
        }

        [Fact]
        public void EveryMaterialIsFoundByTheNameItIsShownWith()
        {
            foreach (string name in StructuralMaterial.Names) Assert.Equal(StructuralMaterial.For(name).E, StructuralMaterial.For(StructuralMaterial.For(name).Name).E);
        }

        /// <summary>A bar of upright layers wears as one that lies under twice the load (its layers bear half).</summary>
        [Theory]
        [InlineData("beam")]
        [InlineData("tet")]
        public void ItsLayersWearAsTwiceTheLoad(string method)
        {
            FatigueResult upright = Bent("PLA", Vec3.UnitX, method, moments: 201).Fatigue!, lay = Bent("PLA", Vec3.UnitZ, method, moments: 201, force: 2 * F).Fatigue!;
            _out.WriteLine($"{method}: upright {upright.Damage:E2} ({upright.Cycles:F1} cycles of {upright.PeakAmplitude / 1e6:F1} MPa), lying under twice the load {lay.Damage:E2} ({lay.Cycles:F1} of {lay.PeakAmplitude / 1e6:F1})");
            Assert.True(lay.Damage > 0);
            Assert.InRange(upright.PeakAmplitude / lay.PeakAmplitude, 0.98, 1.02);
            Assert.InRange(upright.Damage / lay.Damage, 0.8, 1.25);
        }

        /// <summary>
        /// The bar of <c>GrainStrengthTests</c>, clamped at one end and pushed at the other with 1.3 times what snaps it there: the render says 1.3, tells the
        /// layers first, and says the same from its file.
        /// </summary>
        [Fact]
        public void ARenderSaysOfAClampedPrintWhatBreakingItSays()
        {
            const double l = 0.12, h = 0.012;
            var m = StructuralMaterial.For("PLA");
            double snaps = m.OpensShare * m.Ultimate * B * h * h / 6 / l, push = 1.3 * snaps;
            var w = new WorldDocument { Title = "clamped" };
            w.Environment.Gravity = 0;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", l, B, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, "PLA");
            bar.Parameters[WorldPhysics.GrainKey] = "x";
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -push, Start = 0, Duration = 10, Rise = 0.05, At = new[] { l / 2, 0, h / 2 } } };
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false, Stress = true, StressInstants = 4, StressMethod = "beam" };
            s.StressObjects.Add(bar.Id);
            var r = AnalysisRun.Run(w, s);
            var stress = Assert.Single(r.Stress);
            var last = stress.Frames[^1];
            _out.WriteLine($"{push:F1} N of the {snaps:F1} that snap it: {last.Split:F3} of its layers, factor {last.MinSafetyFactor:F3}");
            Assert.InRange(last.Split / (push / snaps), 0.95, 1.05);

            var told = RunSummary.Of(r).Findings.Single(f => f.Code == "stress_split");
            _out.WriteLine(told.Text + " / " + RunSummary.Of(r, true).Findings.Single(f => f.Code == "stress_split").Text);
            Assert.Equal(SummarySeverity.Failure, told.Severity);
            Assert.Contains("between its layers", told.Text);

            string file = Path.Combine(Path.GetTempPath(), "katman-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(file);
                var back = AnalysisResult.Load(file).Stress.Single();
                Assert.True(back.Layered);
                Assert.Equal(stress.Frames.Select(f => (f.Split, f.SplitNode, f.MinSafetyFactor)), back.Frames.Select(f => (f.Split, f.SplitNode, f.MinSafetyFactor)));
                Assert.Equal(last.Used, back.Frames[^1].Used);
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
