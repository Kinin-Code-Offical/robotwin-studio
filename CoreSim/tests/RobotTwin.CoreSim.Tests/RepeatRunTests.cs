using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] The same simulation run a hundred times (YOL_HARITASI d20-11): every pass the solver hands to the cores at
    /// once runs here (towers of boxes toppling as islands, their contacts found side by side, six cables stepped side by
    /// side, water poured into a glass on the work team), and a race between the threads that showed once in a while
    /// would leave one run apart. Each run's whole state, every body's pose and speed, every cable point and every water
    /// particle, is hashed bit for bit.
    /// </summary>
    public class RepeatRunTests
    {
        private readonly ITestOutputHelper _out;

        public RepeatRunTests(ITestOutputHelper output) => _out = output;

        /// <summary>Six leaning towers of four boxes, six blocks tied in a ring of cables, and 14 g of water let fall into a glass.</summary>
        private static WorldDocument Yard()
        {
            var w = new WorldDocument { Title = "Tekrar" };
            for (int t = 0; t < 6; t++)
                for (int k = 0; k < 4; k++)
                {
                    // each box 11 mm further out than the one below: the towers topple, each its own way
                    var b = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.3 * t + 0.011 * k, Y = 0.002 * t * k, Z = 0.05 * k + 0.0005 * k }, "AHŞAP");
                    b.MassKg = 0.1;
                }

            var blocks = Enumerable.Range(0, 6).Select(i =>
            {
                var b = w.AddBody("box", 0.02, 0.02, 0.01, new WorldPose { X = -0.5 + 0.04 * (i % 3), Y = 0.05 * (i / 3) }, "PLA");
                b.MassKg = 0.01;
                return b;
            }).ToList();
            for (int i = 0; i < 6; i++) w.Connect(new CableEnd { ObjectId = blocks[i].Id, Pin = "1" }, new CableEnd { ObjectId = blocks[(i + 2) % 6].Id, Pin = "1" }, 26);

            var glass = w.AddBody("cylinder", 0.04, 0.04, 0.05, new WorldPose { Y = -0.4 }, "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.004";
            var water = w.AddBody("cylinder", 0.03, 0.03, 0.02, new WorldPose { Y = -0.4, Z = 0.02 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["liquid.spacing"] = "0.0035";
            return w;
        }

        private static double BuildSeconds;

        private static (ulong Hash, int Particles, int CablePoints, bool SideBySide) Run(WorldDocument w)
        {
            var watch = Stopwatch.StartNew();
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            BuildSeconds += watch.Elapsed.TotalSeconds;
            p.Scene.ForceIslandsSideBySide = true;
            p.Scene.ForceNarrowSideBySide = true;
            p.AttachCables(w, c => new CablePins(new Vec3(0, 0, w.Find(c.A.ObjectId)!.SizeZ), new Vec3(0, 0, w.Find(c.B.ObjectId)!.SizeZ)), 50);
            bool sideBySide = false;
            for (int i = 0; i < 80; i++)
            {
                p.Advance(2e-3, null);
                sideBySide |= p.Scene.IslandsSideBySide && p.Scene.NarrowSideBySide;
            }

            ulong h = 14695981039346656037;
            void Add(double v)
            {
                h ^= (ulong)BitConverter.DoubleToInt64Bits(v);
                h *= 1099511628211;
            }

            void AddV(Vec3 v)
            {
                Add(v.X);
                Add(v.Y);
                Add(v.Z);
            }

            foreach (var o in w.Objects)
            {
                if (p.PoseOf(o.Id) is not { } pose) continue;
                AddV(pose.Position);
                Add(pose.Orientation.W);
                Add(pose.Orientation.X);
                Add(pose.Orientation.Y);
                Add(pose.Orientation.Z);
                AddV(p.VelocityOf(o.Id));
            }

            int points = 0;
            foreach (var c in w.Cables)
                foreach (var x in p.CablePoints(c.Id) ?? (IReadOnlyList<Vec3>)Array.Empty<Vec3>())
                {
                    AddV(x);
                    points++;
                }

            var l = p.Liquids.Single().Body;
            for (int i = 0; i < l.Count; i++)
            {
                AddV(l.Position(i));
                AddV(l.Velocity(i));
            }

            return (h, l.Count, points, sideBySide);
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void AHundredRunsOfTheSameSceneEndBitForBitAlike()
        {
            var w = Yard();
            var watch = Stopwatch.StartNew();
            var first = Run(w);
            var odd = new List<int>();
            for (int k = 1; k < 100; k++)
                if (Run(w).Hash != first.Hash) odd.Add(k);
            _out.WriteLine($"100 runs of 0.16 s ({w.Objects.Count} objects, {first.Particles} water particles, {first.CablePoints} cable points) in {watch.Elapsed.TotalSeconds:F1} s ({BuildSeconds:F1} s building them, the water settled) on {Environment.ProcessorCount} cores; state {first.Hash:x16}; runs apart: {(odd.Count == 0 ? "none" : string.Join(", ", odd))}");
            Assert.True(first.SideBySide || WorkTeam.Shared.Workers == 0, "the islands and the contact tests ran side by side");
            Assert.True(first.Particles > 200 && first.CablePoints > 6 * 4);
            ValidationRecord.Cells("mech.repeat", ValidationRecord.Cell.Of("hepsi aynı", "all alike"),   // [d21-1b]
                odd.Count == 0 ? ValidationRecord.Cell.Of("100'ü bit bit aynı", "all 100 alike, bit for bit") : ValidationRecord.Text("{0} koşu farklı", "{0} runs apart", (odd.Count.ToString(), odd.Count.ToString())),
                ValidationRecord.Cell.Of(odd.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ValidationRecord.Cell.Of("—"));
            Assert.Empty(odd);
        }
    }
}
