using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [defter-anahtar] [gecerlilik-hizli] [cizge-sayi] What a world keeps beside its physics at every step (the energy ledger's
    /// sites, the models' range checks, the interaction graph's edges) says what it said, and no longer makes texts to do it:
    /// a body of many parts fixed together made 40 MB of them for half a second simulated.
    /// </summary>
    public class StepBookkeepingTests
    {
        private readonly ITestOutputHelper _out;

        public StepBookkeepingTests(ITestOutputHelper output) => _out = output;

        /// <summary>A plate with a row of blocks fixed on it and a wheel on a hinge: many joints, a few contacts, heat in every part.</summary>
        private static WorldDocument ManyParts(int blocks)
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.02 * blocks, 0.06, 0.01, new WorldPose { Z = 0.005 }, "ALÜMİNYUM");
            for (int i = 0; i < blocks; i++)
            {
                var b = w.AddBody("box", 0.015, 0.015, 0.015, new WorldPose { X = -0.01 * blocks + 0.02 * (i + 0.5), Z = 0.0175 }, "PLA");
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = b.Id, ObjectB = plate.Id, Kind = WorldJointKind.Fixed });
            }

            var wheel = w.AddBody("cylinder", 0.03, 0.03, 0.01, new WorldPose { Y = 0.2, Z = 0.1 }, "PLA");
            var post = w.AddBody("box", 0.02, 0.02, 0.2, new WorldPose { Y = 0.25, Z = 0.1 }, "ÇELİK");
            post.IsStatic = true;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wheel.Id, ObjectB = post.Id, Kind = WorldJointKind.Hinge, AnchorY = 0.2, AnchorZ = 0.1, AxisY = 1 });
            return w;
        }

        [Fact]
        public void AWorldOfManyPartsKeepsItsBooksWithoutMakingTextsAtEveryStep()
        {
            var w = ManyParts(120);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var p = r.Physics!;
            for (int i = 0; i < 100; i++) r.Step(1e-3);   // the first steps make what lasts (the sites, the ends' numbers)
            long validity0 = p.CostOf(PhysicsOperator.Validity).Bytes, books0 = p.CostOf(PhysicsOperator.PushBooks).Bytes, graph0 = p.CostOf(PhysicsOperator.Interactions).Bytes;
            const int steps = 400;
            for (int i = 0; i < steps; i++) r.Step(1e-3);
            double validity = (p.CostOf(PhysicsOperator.Validity).Bytes - validity0) / (double)steps;
            double books = (p.CostOf(PhysicsOperator.PushBooks).Bytes - books0) / (double)steps;
            double graph = (p.CostOf(PhysicsOperator.Interactions).Bytes - graph0) / (double)steps;
            _out.WriteLine($"{w.Objects.Count} parts, {w.Joints.Count} joints, bytes a step: range checks {validity:F0}, push books {books:F0}, graph {graph:F0}");
            // (the range checks, made every tenth step, made 20 kB a step in this world: a key and four texts for every part)
            Assert.True(validity < 1500, $"the range checks make {validity:F0} bytes a step");
            Assert.True(books < 400, $"the push books make {books:F0} bytes a step");
            Assert.True(graph < 600, $"the graph's edges make {graph:F0} bytes a step");
            Assert.Empty(p.OutsideRanges);
        }

        [Fact]
        public void TheSameEndUnderAnotherInstanceOfItsTextIsOneEnd()
        {
            var w = ManyParts(4);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var p = r.Physics!;
            string a = w.Objects[0].Id, b = w.Objects[1].Id;
            bool on = true;
            // a layer that gives its edge with texts made anew at every step (as one read from a message would be), under an
            // operator of its own that is not in the step's catalogue (the sensors')
            p.AddInteractions(() => on
                ? new[] { new Interaction(new string(a.ToCharArray()), new string(b.ToCharArray()), InteractionKind.Magnet, PhysicsOperator.Sensing, 1) }
                : Array.Empty<Interaction>());
            for (int i = 0; i < 350; i++) r.Step(1e-3);
            var first = Assert.Single(p.InteractionChangesSince(-1), c => c.Kind == InteractionKind.Magnet);   // the same edge every step: made once, never gone
            Assert.True(first.Made);
            double t = p.Scene.Time;
            on = false;
            r.Step(1e-3);
            var gone = p.InteractionChangesSince(t).ToList();
            _out.WriteLine(string.Join("; ", gone.Select(c => $"{(c.Made ? "made" : "gone")} {c.A}–{c.B} {c.Kind}")));
            var change = Assert.Single(gone, c => c.Kind == InteractionKind.Magnet);
            Assert.False(change.Made);
            // its ends in their texts' order, as they were kept
            Assert.Equal(string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a), (change.A, change.B));
            on = true;
            r.Step(1e-3);
            Assert.Contains(p.InteractionChangesSince(p.Scene.Time - 0.5e-3), c => c.Made && c.Kind == InteractionKind.Magnet);
        }

        [Fact]
        public void ASitesBookingsAreSummedUnderItsNameAndItsAccounts()
        {
            var ledger = new EnergyLedger();
            ledger.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, 2, "direnç");
            ledger.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, 3, "direnç");
            ledger.Book(EnergyAccount.Thermal, EnergyAccount.Electrical, 1.5, "direnç");   // the other way: a booking of its own
            ledger.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, -4, "direnç");   // a negative amount is the other way too
            ledger.Book(EnergyAccount.Mechanical, EnergyAccount.Room, 7, "temas|ön");   // a name is given to its first bar
            ledger.Book(EnergyAccount.Mechanical, EnergyAccount.Room, 6, "temas|arka");
            ledger.Book(EnergyAccount.Mechanical, EnergyAccount.Room, 0, "hiç");
            ledger.Book(EnergyAccount.Mechanical, EnergyAccount.Mechanical, 9, "kendine");
            var sites = ledger.Sites;
            foreach (var s in sites) _out.WriteLine($"{s.Site}: {s.From} → {s.To} {s.Joules} J");
            Assert.Equal(new[]
            {
                ("temas", EnergyAccount.Mechanical, EnergyAccount.Room, 7.0),
                ("temas", EnergyAccount.Mechanical, EnergyAccount.Room, 6.0),
                ("direnç", EnergyAccount.Thermal, EnergyAccount.Electrical, 5.5),
                ("direnç", EnergyAccount.Electrical, EnergyAccount.Thermal, 5.0),
            }, sites.ToArray());
            Assert.Equal(5.0, ledger.Flow(EnergyAccount.Electrical, EnergyAccount.Thermal));
            Assert.Equal(13.0, ledger.Flow(EnergyAccount.Mechanical, EnergyAccount.Room));

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) ledger.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, 1e-3, "direnç");
            long made = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(made < 4096, $"2000 bookings on a site that is there made {made} bytes");
        }

        [Fact]
        public void ARangePastAgainAfterItCameBackIsSaidAgain()
        {
            // nothing past, then past, then back, then past: the quick answer for "nothing is past" must not swallow the second
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 300 }, "ÇELİK");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var body = r.Physics!.Scene.Bodies.First(b => b.Id == box.Id);
            var events = new List<RunnerEvent>();
            void Run(double seconds)
            {
                for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
                {
                    r.Step(1e-3);
                    events.AddRange(r.DrainEvents());
                }
            }

            Run(0.05);
            Assert.DoesNotContain(events, e => e.Code == EventCodes.ModelLimit);
            body.Velocity = new Vec3(150, 0, 0);
            Run(0.05);
            Assert.Single(r.Physics.OutsideRanges);
            body.Velocity = new Vec3(20, 0, 0);
            Run(0.05);
            Assert.Empty(r.Physics.OutsideRanges);
            body.Velocity = new Vec3(150, 0, 0);
            Run(0.05);
            Assert.Equal(2, events.Count(e => e.Code == EventCodes.ModelLimit));
            Assert.Equal(1, events.Count(e => e.Code == EventCodes.ModelLimitBack));
            Assert.Single(r.Physics.OutsideRanges);
        }
    }
}
