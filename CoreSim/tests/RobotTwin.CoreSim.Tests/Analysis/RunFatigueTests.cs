using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[yorulma-cevrim] A part's fatigue counts the cycles the run has, each for what it is.</summary>
    public sealed class RunFatigueTests
    {
        private readonly ITestOutputHelper _out;

        public RunFatigueTests(ITestOutputHelper output) => _out = output;

        private static double[] History(int count, Func<int, double[]> at) => Enumerable.Range(0, count).SelectMany(at).ToArray();

        /// <summary>A bar pulled at 120 MPa with ±30 on it: each swing is σa 30 about σm 120, by Goodman 30 / (1 − 120/σu), not a fully reversed 150.</summary>
        [Fact]
        public void ATrembleOnAConstantPullIsWornAsATremble()
        {
            var m = StructuralMaterial.For("ALÜMİNYUM");
            var w = StressCycles.Of(m, History(400, k => new[] { 120e6 + 30e6 * Math.Sin(2 * Math.PI * k / 20), 0, 0, 0, 0, 0 }), 400);
            double reversed = 30e6 / (1 - 120e6 / m.Ultimate), theory = 20 / Fatigue.CyclesToFailure(m, reversed);
            _out.WriteLine($"{w.Cycles} cycles of {w.Amplitude / 1e6:0.0} MPa ({reversed / 1e6:0.0}), damage {w.Damage:e3} ({theory:e3})");
            Assert.Equal(20, w.Cycles, 6);
            Assert.InRange(w.Damage / theory, 0.999, 1.001);

            // and what only stands wears nothing
            Assert.Equal(0, StressCycles.Of(m, History(50, _ => new[] { 120e6, 0, 0, 0, 0, 0 }), 50).Damage);
        }

        /// <summary>
        /// [gevrek-yorulma] Glass wears by what pulls it. A stress that comes and goes, or turns, wears it as its life map in a study says; a tremble on a pull is Goodman's; pressed ten times as hard as
        /// it is pulled, the pull is all that counts; and a shear is worth the pull across it, not √3 times it.
        /// </summary>
        [Theory]
        [InlineData("pulled", 20e6, 0)]
        [InlineData("pressed", -100e6, 0)]
        [InlineData("turned", 20e6, -20e6)]
        [InlineData("trembling", 22e6, 18e6)]
        [InlineData("squeezed", 10e6, -100e6)]
        [InlineData("sheared", 20e6, -20e6)]
        [InlineData("skew", 20e6, 0)]
        public void GlassWearsByWhatPullsIt(string how, double high, double low)
        {
            var m = StructuralMaterial.For("CAM");
            var way = how switch { "sheared" => new[] { 0.0, 0, 0, 1, 0, 0 }, "skew" => new[] { 1.0, 0.4, -0.3, 0.5, 0.2, -0.1 }, _ => new[] { 1.0, 0, 0, 0, 0, 0 } };
            double[] At(double s) => way.Select(c => c * s).ToArray();
            var w = StressCycles.Of(m, History(200, k => At((high + low) / 2 + (high - low) / 2 * Math.Cos(2 * Math.PI * k / 20))), 200);
            double life = how switch
            {
                "trembling" => Fatigue.CyclesToFailure(m, 2e6 / (1 - 20e6 / m.Ultimate)),
                "squeezed" => Fatigue.CyclesToFailure(m, 10e6),
                "sheared" => Fatigue.CyclesToFailure(m, 20e6),
                _ => Fatigue.LifeMap(m, At(Math.Abs(low) > high ? low : high), low == 0)[0],
            };
            if (how == "pressed") life = Fatigue.LifeMap(m, At(high), true)[0];
            _out.WriteLine($"{how}: {w.Cycles} cycles of {w.Amplitude / 1e6:0.00} MPa, {1 / (w.Damage / 10):e3} of them ({life:e3})");
            Assert.Equal(10, w.Cycles, 6);
            Assert.True(double.IsFinite(life) && w.Damage > 0);
            Assert.InRange(w.Damage / 10 * life, 0.999, 1.001);
        }

        /// <summary>A twist to and fro is von Mises's √3·τ each way, one cycle a swing: the stress has a sign though its trace has none.</summary>
        [Fact]
        public void ATwistToAndFroIsOneCycleASwing()
        {
            var m = StructuralMaterial.For("ALÜMİNYUM");
            var w = StressCycles.Of(m, History(200, k => new[] { 0, 0, 0, 60e6 * Math.Cos(2 * Math.PI * k / 20), 0, 0 }), 200);
            Assert.Equal(10, w.Cycles, 6);
            Assert.InRange(w.Amplitude / (Math.Sqrt(3) * 60e6), 0.999, 1.001);
        }

        /// <summary>
        /// A 10 mm steel shaft on two bearings, loaded on its middle and turning fifty times a second, its loads read 200 times a second:
        /// each turn is a cycle of ±32·M/(π·d³), and its life is the S-N line's at that.
        /// </summary>
        [Theory]
        [InlineData("beam")]
        [InlineData("tet")]
        public void AShaftWearsOnceATurn(string method)
        {
            const double L = 0.2, d = 0.01, turns = 50, F = 560;
            var loads = new List<LoadSample>();
            for (int i = 0; i <= 200; i++)
            {
                double t = i / 200.0, a = -2 * Math.PI * turns * t;
                var down = new Vec3(0, Math.Sin(a), -Math.Cos(a));   // the world's down as the turning shaft sees it
                var ls = new LoadSample { Time = t, Mass = 0.123, Omega = Vec3.UnitX * (2 * Math.PI * turns) };
                void Add(double x, Vec3 f)
                {
                    ls.Loads.Add((new Vec3(x, 0, 0), f, LoadSample.KindJoint));
                    ls.TouchOf.Add(0);
                }

                if (i > 0)
                {
                    Add(0, down * F);
                    Add(-L / 2, down * (-F / 2));
                    Add(L / 2, down * (-F / 2));
                }

                loads.Add(ls);
            }

            // (a cylinder's axis is its z: the shaft lies along x, so it is drawn turned)
            var solid = Solid.Cylinder(d / 2, L).Transformed(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2));
            var part = new PartGeometry { ObjectId = "O1", Name = "mil", Solid = solid, MaterialName = "ÇELİK", Shape = "cylinder", Size = new Vec3(L / 2, d / 2, d / 2), Mass = 0.123 };
            var r = StressJob.Run(part, new AnalysisSettings { StressMethod = method, StressElementSize = 0.0025, StressInstants = 30 }, loads, default);
            var steel = StructuralMaterial.For("ÇELİK");
            double bending = 32 * F * L / 4 / (Math.PI * d * d * d), theory = turns * (200 - 1) / 200 / Fatigue.CyclesToFailure(steel, bending);
            var f = r.Fatigue!;
            _out.WriteLine($"{method}: {f.Cycles:0.0} cycles, ±{f.PeakAmplitude / 1e6:0.0} MPa ({bending / 1e6:0.0}), damage {f.Damage:e2} ({theory:e2}), {f.LifeSeconds / 3600:0.00} h");
            _out.WriteLine(string.Join(Environment.NewLine, r.Notes.Where(n => n.StartsWith("Yorulma"))));
            Assert.Equal("O1", r.ObjectId);
            Assert.Equal(method, r.Method);
            Assert.InRange(f.Cycles, 49, 51);
            Assert.InRange(f.PeakAmplitude / bending, method == "beam" ? 0.97 : 0.9, 1.05);
            if (method == "beam")
            {
                ValidationRecord.Row("fem.shaft-life", 1 / theory, 1 / f.Damage, "", 0);
                Assert.InRange(f.Damage / theory, 0.7, 1.3);
            }

            Assert.Equal(r.NodeCount, r.Damage.Length);
        }
    }
}
