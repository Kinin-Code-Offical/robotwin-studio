using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [katman-dayanimi] A print comes apart between its layers and a wood along its fibres at what those planes bear, worked out by hand:
    /// a pulled bar at Z·A, one across at the angle's own share, a clamped one at b·h²·Z/6, a stubby wooden one at 2/3·S·A along its grain.
    /// </summary>
    public class GrainStrengthTests
    {
        private readonly ITestOutputHelper _out;

        public GrainStrengthTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Space()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>A bar clamped at its left end in a fixed block, and a load at its right one that rises to twice what is expected in 4 s.</summary>
        private (WorldPhysics Run, double Force) Load(string material, Vec3 size, string? grain, Vec3 way, double expected, double infill = 1, double turned = 0)
        {
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", size.X, size.Y, size.Z, new WorldPose { X = size.X / 2, Z = 1 - size.Z / 2 }, material);   // (a box stands on its own origin)
            var middle = new Vec3(0, 0, size.Z / 2);
            if (turned != 0)
            {
                // the same bar, drawn askew in its own frame and laid back: its layers stand at that angle to its length
                var mesh = MeshModel.CreateBox(size);
                var turn = Quat.FromAxisAngle(Vec3.UnitY, turned);
                for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] = turn.Rotate(mesh.Vertices[i]);
                bar.Kind = WorldObjectKind.Model;   // (a body's mesh is only drawn: the engine would take the box round it)
                bar.Mesh = mesh.ToEmbedded();
                bar.Pose.Pitch = -turned * 180 / Math.PI;
                middle = new Vec3(0, 0, mesh.Vertices.Max(v => v.Z));
                var at = new Vec3(size.X / 2, 0, 1) - bar.Pose.Orientation.Rotate(middle);
                (bar.Pose.X, bar.Pose.Y, bar.Pose.Z) = (at.X, at.Y, at.Z);
            }

            bar.Infill = infill;
            if (grain != null) bar.Parameters[WorldPhysics.GrainKey] = grain;
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            var tip = middle + Quat.FromAxisAngle(Vec3.UnitY, turned).Rotate(new Vec3(size.X / 2, 0, 0));
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, X = way.X * 2 * expected, Z = way.Z * 2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { tip.X, tip.Y, tip.Z } }
            };
            var p = Build(w);
            double force = 0;
            while (p.Breaks.Count == 0 && !p.Bends.Any() && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? now.Force.Length : 0;
                p.Advance(p.Step, null);
            }

            string what = p.Breaks.Count > 0 ? $"parted, {p.Breaks[0].Along}, across ({p.Breaks[0].Normal.X:0.00}, {p.Breaks[0].Normal.Y:0.00}, {p.Breaks[0].Normal.Z:0.00}), {p.Breaks[0].Energy:0.000} J" : p.Bends.Any() ? "bent" : "held";
            _out.WriteLine($"{material} {grain ?? "auto"} {infill:0.##} {turned * 180 / Math.PI:0}°: {what} at {force:0.0} N, by hand {expected:0.0}");
            return (p, force);
        }

        [Theory]
        [InlineData("PLA", "x", 1.0)]
        [InlineData("PLA", "x", 0.2)]
        [InlineData("PETG", "x", 1.0)]
        [InlineData("AHŞAP", "z", 1.0)]
        [InlineData("AHŞAP", "x", 1.0)]
        [InlineData("AHŞAP", null, 1.0)]
        public void APulledBarPartsAtWhatItsPlanesHold(string material, string? grain, double infill)
        {
            var size = new Vec3(0.1, 0.01, 0.012);
            var m = StructuralMaterial.For(material);
            bool across = m.Grain == MaterialGrain.Layers ? grain == "x" : grain is "y" or "z";
            double holds = m.Ultimate * (across ? m.OpensShare : 1) * (infill < 1 ? 0.35 + 0.65 * infill : 1), expected = holds * size.Y * size.Z;
            var (p, force) = Load(material, size, grain, Vec3.UnitX, expected, infill);
            Assert.InRange(force, 0.985 * expected, 1.015 * expected);
            if (across && material != "PETG") ValidationRecord.Row(infill < 1 ? "fracture.layers-infill" : material == "PLA" ? "fracture.layers-pulled" : "fracture.grain-pulled", expected, force, "N", 0, 2);
            Assert.True(Math.Abs(p.Breaks[0].Normal.X) > 0.999);
            Assert.Equal(across ? m.Grain : MaterialGrain.None, p.Breaks[0].Along);
        }

        [Theory]
        [InlineData(30)]
        [InlineData(45)]
        [InlineData(55)]
        public void ABarWhoseLayersStandAskewPartsAlongThem(double degrees)
        {
            var size = new Vec3(0.1, 0.01, 0.012);
            var m = StructuralMaterial.For("PLA");
            // the layers' normal is the mesh's own x: the bar's length is that far from it
            double t = degrees * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t), z = m.Ultimate * m.OpensShare, slides = m.Ultimate * m.SlidesShare;
            double expected = size.Y * size.Z / (c * Math.Sqrt(c * c / (z * z) + s * s / (slides * slides)));
            var (p, force) = Load("PLA", size, "x", Vec3.UnitX, expected, turned: t);
            if (degrees == 45) ValidationRecord.Row("fracture.layers-askew", expected, force, "N", 0, 2);
            Assert.InRange(force, 0.985 * expected, 1.015 * expected);
            Assert.Equal(MaterialGrain.Layers, p.Breaks[0].Along);
            Assert.InRange(Math.Abs(p.Breaks[0].Normal.X), c - 0.01, c + 0.01);
        }

        [Fact]
        public void AClampedBarPrintedUprightSnapsWhereOneThatLayBends()
        {
            var size = new Vec3(0.12, 0.01, 0.012);
            var m = StructuralMaterial.For("PLA");
            double expected = size.Y * size.Z * size.Z * m.Ultimate * m.OpensShare / 6 / (0.95 * size.X);   // (the first section stands half the bar's thinner side in)
            var (p, force) = Load("PLA", size, "x", -Vec3.UnitZ, expected);
            ValidationRecord.Row("fracture.layers-upright", expected, force, "N", 1, 1);
            Assert.InRange(force, 0.96 * expected, 1.04 * expected);
            Assert.Equal(MaterialGrain.Layers, p.Breaks[0].Along);
            var (lay, most) = Load("PLA", size, null, -Vec3.UnitZ, 2 * expected);
            Assert.True(lay.Bends.Any() && lay.Breaks.Count == 0);
            Assert.True(most > 1.8 * force);
        }

        [Theory]
        [InlineData(1.6, true)]
        [InlineData(8, false)]
        public void AStubbyWoodenBarSplitsAlongItsGrainAndALongOneSnapsAcross(double slender, bool splits)
        {
            const double b = 0.01, h = 0.02;
            var m = StructuralMaterial.For("AHŞAP");
            double l = slender * h, slides = m.Ultimate * m.SlidesShare * b * h / 1.5, snaps = m.Ultimate * b * h * h / 6 / (l - Math.Max(b / 2, 0.04 * l));
            Assert.Equal(splits, slides < snaps);
            var (p, force) = Load("AHŞAP", new Vec3(l, b, h), "x", -Vec3.UnitZ, Math.Min(slides, snaps));
            if (splits) ValidationRecord.Row("fracture.grain-split", slides, force, "N", 0, 2);
            Assert.InRange(force, 0.96 * Math.Min(slides, snaps), 1.04 * Math.Min(slides, snaps));
            Assert.Equal(splits ? MaterialGrain.Fibres : MaterialGrain.None, p.Breaks[0].Along);
            Assert.True(splits ? Math.Abs(p.Breaks[0].Normal.Z) > 0.999 : Math.Abs(p.Breaks[0].Normal.X) > 0.999);
        }

        /// <summary>Between its layers it wears as a bar that lay does under that much more of a load: the same S-N line, by the strength there.</summary>
        [Fact]
        public void ABarPrintedUprightWearsAsOneThatLayUnderTwiceTheLoad()
        {
            var m = StructuralMaterial.For("PLA");
            double Cycles(string grain, double stress)
            {
                const double b = 0.01, h = 0.012, l = 0.1, hertz = 50;
                var w = Space();
                var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
                block.IsStatic = true;
                var bar = w.AddBody("box", l, b, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, "PLA");
                bar.Parameters[WorldPhysics.GrainKey] = grain;
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
                w.Loads = new List<TimedLoad>
                {
                    // (pulled and let go, never pressed: pressed, its layers lie shut and a push there wears nothing extra)
                    new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, X = stress / 2 * b * h, Start = 0, Duration = 60, At = new[] { l / 2, 0, h / 2 } },
                    new TimedLoad { Id = "L2", Target = bar.Id, Kind = TimedLoadKind.Force, X = stress / 2 * b * h, Start = 0, Duration = 60, Shape = TimedLoadShape.Sine, Frequency = hertz, At = new[] { l / 2, 0, h / 2 } }
                };
                var p = Build(w);
                while (p.Breaks.Count == 0 && p.Scene.Time < 59) p.Advance(p.Step, null);
                _out.WriteLine($"PLA {grain}, 0 to {stress / 1e6:0.0} MPa: {(p.Breaks.Count > 0 ? $"{p.Breaks[0].Cycles:0} cycles, {p.Breaks[0].Along}" : "held")}");
                Assert.NotEmpty(p.Breaks);
                Assert.Equal(grain == "x" ? MaterialGrain.Layers : MaterialGrain.None, p.Breaks[0].Along);
                return p.Breaks[0].Cycles;
            }

            double lay = Cycles("z", 0.92 * m.Ultimate), upright = Cycles("x", 0.92 * m.Ultimate * m.OpensShare);
            Assert.InRange(upright / lay, 0.98, 1.02);
        }

        /// <summary>A bar thrown flat at a post: printed upright it comes apart at a speed that one that lay outlives.</summary>
        [Fact]
        public void ABlowPartsABarBetweenItsLayersThatHoldsAlongThem()
        {
            (int Breaks, MaterialGrain Along, int Bends) Thrown(string grain, double speed)
            {
                var w = Space();
                var post = w.AddBody("box", 0.02, 0.2, 0.2, new WorldPose { X = 0, Z = 0 }, "ÇELİK");
                post.IsStatic = true;
                var bar = w.AddBody("box", 0.15, 0.012, 0.01, new WorldPose { X = 0, Z = 0.2005 }, "PLA");
                bar.Parameters[WorldPhysics.GrainKey] = grain;
                var p = Build(w);
                p.Scene.Bodies.Single(b => ReferenceEquals(b.Tag, bar)).Velocity = new Vec3(0, 0, -speed);
                while (p.Scene.Time < 0.05) p.Advance(p.Step, null);
                var first = p.Breaks.FirstOrDefault();
                _out.WriteLine($"PLA {grain} at {speed:0.0} m/s: {p.Breaks.Count} breaks {first?.Along} {p.Bends.Count} bends");
                return (p.Breaks.Count, first?.Along ?? MaterialGrain.None, p.Bends.Count);
            }

            double Least(string grain)
            {
                double speed = 0.5;
                while (speed < 60 && Thrown(grain, speed) is { Breaks: 0, Bends: 0 }) speed *= 1.25;
                return speed;
            }

            double upright = Least("x"), lay = Least("z");
            Assert.True(upright < 0.75 * lay, $"{upright} against {lay} m/s");
            Assert.Equal(MaterialGrain.Layers, Thrown("x", upright).Along);
        }

        /// <summary>A cylinder that lies turns its own z along the object's x or y: the axis given is still the object's.</summary>
        [Theory]
        [InlineData("wheel", "y", true)]
        [InlineData("wheel", "x", false)]
        [InlineData("cylinder", "z", true)]
        public void TheAxisGivenIsTheObjectsWhateverWayItsShapeLies(string shape, string grain, bool along)
        {
            // pulled along its axle: layers stacked along that part at Z·A, others do not come into it
            var m = StructuralMaterial.For("PLA");
            const double d = 0.012, l = 0.06;
            bool wheel = shape == "wheel";
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, wheel ? new WorldPose { Y = -0.025 - l / 2, Z = 1 } : new WorldPose { Z = 1 - 0.05 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody(shape, d, d, l, new WorldPose { Z = wheel ? 1.025 - d / 2 : 1 }, "PLA");
            bar.Material = "PLA";   // (a wheel is made of rubber)
            bar.Parameters[WorldPhysics.GrainKey] = grain;
            var g = new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf(bar);
            var sides = g.Max - g.Min;
            _out.WriteLine($"{shape}: {g.Shape} {g.Min} {g.Max}");
            var way = wheel ? Vec3.UnitY : Vec3.UnitZ;
            var middle = (g.Min + g.Max) / 2;
            var from = bar.Pose.Position + middle - way * (l / 2);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = from.X, AnchorY = from.Y, AnchorZ = from.Z });
            double area = Math.PI / 4 * d * d, expected = m.Ultimate * area * (along ? m.OpensShare : 1);
            var tip = middle + way * (l / 2);
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Y = way.Y * 2 * expected, Z = way.Z * 2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { tip.X, tip.Y, tip.Z } }
            };
            Assert.InRange(sides.Dot(way), l - 1e-9, l + 1e-9);
            var p = Build(w);
            double force = 0;
            while (p.Breaks.Count == 0 && !p.Bends.Any() && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? now.Force.Length : 0;
                p.Advance(p.Step, null);
            }

            _out.WriteLine($"{shape} {grain}: {(p.Breaks.Count > 0 ? p.Breaks[0].Along.ToString() : "no break")} at {force:0.0} N, by hand {expected:0.0}");
            if (along)
            {
                Assert.Equal(MaterialGrain.Layers, p.Breaks[0].Along);
                Assert.InRange(force, 0.97 * expected, 1.03 * expected);   // (its outline is a polygon)
            }
            else Assert.DoesNotContain(p.Breaks, b => b.Along == MaterialGrain.Layers);
        }

        [Fact]
        public void WhatIsNotSaidGoesByTheShape()
        {
            Assert.Equal(Vec3.UnitZ, WorldPhysics.GrainFor(MaterialGrain.Layers, new Vec3(0.02, 0.02, 0.02)));
            Assert.Equal(Vec3.UnitY, WorldPhysics.GrainFor(MaterialGrain.Layers, new Vec3(0.1, 0.01, 0.012)));
            Assert.Equal(Vec3.UnitX, WorldPhysics.GrainFor(MaterialGrain.Layers, new Vec3(0.005, 0.01, 0.012)));
            Assert.Equal(Vec3.UnitX, WorldPhysics.GrainFor(MaterialGrain.Fibres, new Vec3(0.02, 0.02, 0.02)));
            Assert.Equal(Vec3.UnitZ, WorldPhysics.GrainFor(MaterialGrain.Fibres, new Vec3(0.02, 0.02, 0.5)));
        }
    }
}
