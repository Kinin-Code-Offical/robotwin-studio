using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [fem-yukler] A part's loads taken from a simulation into its strength study: what its contacts and joints put on it, its
    /// weight and its mass times its acceleration sum to nothing, so the study holds it with nothing but its inertia and reads
    /// the stress beam theory gives.
    /// </summary>
    public class StudyWorldLoadTests
    {
        private readonly ITestOutputHelper _out;

        public StudyWorldLoadTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Record(WorldDocument w, string part, double seconds, AccuracyPreset accuracy = AccuracyPreset.Standard) => AnalysisRun.Run(w, new AnalysisSettings
        {
            Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 200, Accuracy = accuracy, Firmware = false, Stress = true, StressObjects = { part }, StressInstants = 1, StressTargetCells = 100, DenseWindow = 0
        });

        /// <summary>A box of the world as the Part page models it, and where its origin lies in the object's frame.</summary>
        private static (PolyMesh Part, Vec3 Origin) Box(WorldDocument w, WorldObject o)
        {
            var part = PrimitiveBuilder.Box(o.SizeX * 1000, o.SizeY * 1000, o.SizeZ * 1000);
            return (part, StudyWorldLoad.Origin(new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf(o), part)!.Value);
        }

        private static (WorldDocument World, WorldObject Bar) Cantilever(double tip)
        {
            var w = new WorldDocument();
            var wall = w.AddBody("box", 0.05, 0.05, 0.1, new WorldPose(), "steel");
            wall.IsStatic = true;
            var bar = w.AddBody("box", 0.2, 0.02, 0.005, new WorldPose { X = 0.125, Z = 0.08 }, "steel");
            var end = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.235, Z = 0.0725 }, "steel");
            end.MassKg = tip;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = wall.Id, AnchorX = 0.025, AnchorZ = 0.0825 });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = end.Id, ObjectB = bar.Id, AnchorX = 0.225, AnchorZ = 0.0825 });
            return (w, bar);
        }

        [Fact]
        public void AWeldedBarsLoadsHoldItWithoutAFixture()
        {
            const double L = 0.2, b = 0.02, h = 0.005, tip = 0.5, g = 9.81;
            var (w, bar) = Cantilever(tip);
            var run = Record(w, bar.Id, 0.2);
            var (part, origin) = Box(w, bar);
            var mid = part.Bounds;
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Loads.Add(StudyWorldLoad.Of(run, bar.Id, origin, time: 0.2)!);
            Assert.True(study.Free);
            Assert.True(PartStudyRunner.Check(part, study).Ready);
            var r = PartStudyRunner.Run(part, study);
            double barMass = 7850 * L * b * h, M = barMass * g * L / 2 + tip * g * (L + 0.01), sigma = M * (h / 2) / (b * h * h * h / 12);
            // mid-span: away from where the welds' loads enter
            double middle = barMass * g * L / 8 + tip * g * (L / 2 + 0.01), there = middle * (h / 2) / (b * h * h * h / 12);
            double read = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].X - (mid.Min.X + mid.Max.X) * 0.0005) < 0.002 && r.Nodes[i].Z > mid.Max.Z * 0.001 - 1e-6).Average(i => r.VonMises[i]);
            var a = r.Applied.Single();
            _out.WriteLine($"unbalanced {a.Unbalanced:E2}, force {a.Force.Length:E2} N; mid-span {read / 1e6:F2} MPa, beam theory {there / 1e6:F2}; root {r.MaxVonMises / 1e6:F2}, beam theory {sigma / 1e6:F2}");
            foreach (var n in r.Notes) _out.WriteLine("  " + n);
            Assert.True(a.Unbalanced < 1e-3);
            Assert.InRange(read / there, 0.97, 1.03);
            // the wall's weld holds it at the end of its length, in its middle height
            var weld = study.Loads[0].FromWorld!.Moments[0].Forces.OrderByDescending(f => f.Force[2]).First();
            Assert.Equal(-100, weld.At[0], 3);
            Assert.Equal(0, weld.At[2], 3);

            // the same part lying along Y in its model, its own axes turned from the world's: the same loads, the same stress
            var doc = new ModelDocument();
            var o = new ModelObject { Name = "bar" };
            o.SetMesh(PrimitiveBuilder.Box(20, 200, 5));
            doc.Add(o);
            (o.Transform.RZ, o.Transform.X) = (90, 30);
            var turnedMesh = doc.WorldMesh(o);
            var load = StudyWorldLoad.Of(run, bar.Id, StudyWorldLoad.Origin(new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf(bar), turnedMesh)!.Value, time: 0.2)!;
            load.FromWorld = load.FromWorld!.InOwnAxes(doc, o);
            var turned = new PartStudy { Material = "ÇELİK", ElementSize = 2.5, Loads = { load } };
            var again = PartStudyRunner.Run(o.LocalMesh(), turned);
            Assert.Equal(r.MaxVonMises, again.MaxVonMises, r.MaxVonMises * 1e-4);
            Assert.True(again.Applied[0].Unbalanced < 1e-3);

            // a part of another size is not the one the world had
            Assert.Null(StudyWorldLoad.Origin(new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf(bar), PrimitiveBuilder.Box(210, 20, 5)));
        }

        [Theory]
        [InlineData("resting")]
        [InlineData("swinging")]
        [InlineData("dropped")]
        public void WhatAPartCarriesItsWeightAndItsInertiaSumToNothing(string scene)
        {
            var w = new WorldDocument();
            WorldObject part;
            double x = 0.1, y = 0.02, z = 0.02;
            if (scene == "swinging")
            {
                var post = w.AddBody("box", 0.02, 0.02, 0.4, new WorldPose(), "steel");
                post.IsStatic = true;
                part = w.AddBody("box", x, y, z, new WorldPose { X = 0.06, Y = 0.04, Z = 0.3 }, "steel");
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = part.Id, ObjectB = post.Id, AnchorX = 0.015, AnchorY = 0.04, AnchorZ = 0.31, AxisX = 0, AxisY = 1, AxisZ = 0 });
            }
            else
            {
                var pose = new WorldPose { Z = scene == "dropped" ? 0.05 : 0 };
                part = w.AddBody("box", x, y, z, pose, "steel");
                var top = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.03, Z = pose.Z + z }, "steel");
                Assert.NotNull(top);
            }

            var run = Record(w, part.Id, 0.4);
            var (mesh, origin) = Box(w, part);
            var load = StudyWorldLoad.Of(run, part.Id, origin, moments: 400)!;
            Vec3 V(double[] a) => new Vec3(a[0], a[1], a[2]);
            double weight = 9.81 * load.FromWorld!.Mass, worst = load.FromWorld.Moments.Max(m =>
                (m.Forces.Aggregate(Vec3.Zero, (f, k) => f + V(k.Force)) + (V(m.Gravity) - V(m.Acceleration)) * load.FromWorld.Mass).Length / (m.Total + weight));
            _out.WriteLine($"{scene}: {load.FromWorld.Moments.Count} moments, worst off by {worst:P2}; weight {weight:F2} N, hardest {load.Magnitude:F1} N");
            Assert.Equal(7850 * x * y * z, load.FromWorld.Mass, 3);
            if (scene == "dropped") Assert.True(load.Magnitude > 20 * weight);   // a knock shorter than the time between samples is among them
            else Assert.True(worst < 0.01);

            // written and read back, the loads are the same ones
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                run.Save(file);
                var read = AnalysisResult.Load(file).Loads[part.Id].Last();
                var last = run.Loads[part.Id].Last();
                Assert.Equal((last.Mass, last.Fixed, last.AngularAcceleration, last.Loads.Count), (read.Mass, read.Fixed, read.AngularAcceleration, read.Loads.Count));
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }
    }
}
