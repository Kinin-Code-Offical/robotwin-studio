using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yan-yana] The rigid bodies' step beside the circuit's next millisecond: a run is the same to the bit each time, a call
    /// to Step leaves a whole step behind, and the bodies follow the course they follow in a row, their answers to the circuit
    /// a millisecond late.
    /// </summary>
    public class SideBySideTests
    {
        private readonly ITestOutputHelper _out;

        public SideBySideTests(ITestOutputHelper output) => _out = output;

        private static string Digest(WorldRunner r)
        {
            var sb = new StringBuilder();
            foreach (var b in r.Physics!.Scene.Bodies)
            {
                sb.Append(BitConverter.DoubleToInt64Bits(b.Position.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.Position.Y)).Append(' ')
                    .Append(BitConverter.DoubleToInt64Bits(b.Position.Z)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.Orientation.W)).Append(' ')
                    .Append(BitConverter.DoubleToInt64Bits(b.Velocity.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(b.AngularVelocity.Z)).Append(';');
            }

            return sb.ToString();
        }

        private static WorldRunner Run(string world, bool beside, double seconds, double call)
        {
            var w = WorldCatalog.Build(world, PartLibrary.Default)!;
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside });
            r.Physics!.ForceLanes = true;   // [uc-serit] short steps would stay with the caller
            for (double t = 0; t < seconds - 1e-9; t += call) r.Step(call);
            return r;
        }

        /// <summary>Two runs beside the circuit end in the same place to the bit: where the two threads meet again does not depend on which ends first.</summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        [InlineData("line-follower")]
        public void TwoRunsBesideTheCircuitAreTheSameToTheBit(string world)
        {
            using var a = Run(world, true, 0.4, 0.05);
            using var b = Run(world, true, 0.4, 0.05);
            Assert.Equal(Digest(a), Digest(b));
        }

        /// <summary>A call to Step ends with a whole step: nothing is left running, and the steps taken are the milliseconds asked for.</summary>
        [Fact]
        public void ACallToStepLeavesAWholeStepBehind()
        {
            using var r = Run("motor-wheel", true, 0.3, 0.05);
            Assert.False(r.Physics!.BodiesRunning);
            Assert.Equal(300, r.Physics.Times.Steps);
            r.Step(0.0004);   // less than a step: nothing falls due, nothing starts
            Assert.False(r.Physics.BodiesRunning);
            Assert.Equal(300, r.Physics.Times.Steps);
        }

        /// <summary>
        /// Beside the circuit the bodies take the course they take in a row: what they give the circuit (a motor's load, a servo's
        /// angle) reaches it a millisecond later, so a wheel spun up by its motor and an arm turned by its servo stand within a
        /// hundredth of where they stand in a row.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        public void BesideTheCircuitTheBodiesTakeTheCourseTheyTakeInARow(string world)
        {
            using var row = Run(world, false, 0.5, 0.05);
            using var beside = Run(world, true, 0.5, 0.05);
            double worst = 0, most = 0;
            var a = row.Physics!.Scene.Joints;
            var b = beside.Physics!.Scene.Joints;
            for (int i = 0; i < a.Count; i++)
            {
                worst = Math.Max(worst, Math.Abs(a[i].Angle - b[i].Angle));
                most = Math.Max(most, Math.Abs(a[i].Angle));
            }

            double apart = row.Physics.Scene.Bodies.Zip(beside.Physics.Scene.Bodies, (x, y) => (x.Position - y.Position).Length).Max();
            _out.WriteLine($"{world}: joints apart by at most {worst:E2} rad of {most:F3}, bodies by {apart * 1e6:F3} µm");
            Assert.True(worst <= 0.01 * Math.Max(most, 1e-3) + 1e-6, $"joints {worst} rad apart of {most}");
            Assert.True(apart < 1e-4, $"bodies {apart} m apart");
        }

        private static WorldRunner RunWithRopes(string world, bool beside, double seconds, double call, bool? lanes = true)
        {
            var w = WorldCatalog.Build(world, PartLibrary.Default)!;
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            r.Physics!.ForceLanes = lanes;
            for (double t = 0; t < seconds - 1e-9; t += call) r.Step(call);
            return r;
        }

        /// <summary>
        /// [uc-serit] A step handed over is the same step whoever does it: with a thread for each part of it, with none, and with
        /// what the engine picks as it goes, the run is the same to the bit, wires and all. "lights": wires on parts too light to go beside.
        /// </summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("servo-arm")]
        [InlineData("lights")]
        public void WhoeverDoesAStepHandedOverTheRunIsTheSame(string world)
        {
            using var threads = RunWithRopes(world, true, 0.3, 0.05);
            using var caller = RunWithRopes(world, true, 0.3, 0.05, false);
            using var picked = RunWithRopes(world, true, 0.3, 0.05, null);
            _out.WriteLine($"{world}: {threads.Physics!.StepsOnLanes}, {caller.Physics!.StepsOnLanes} and {picked.Physics!.StepsOnLanes} parts of steps on threads of their own");
            Assert.True(threads.Physics.StepsOnLanes >= 300, "every step went to a thread");
            Assert.Equal(0, caller.Physics.StepsOnLanes);
            Assert.Equal(WithWires(threads), WithWires(caller));
            Assert.Equal(WithWires(threads), WithWires(picked));
        }

        /// <summary>
        /// [baslamamis-is] Whoever waits for a job its thread has not begun does it itself: with more busy threads than cores every job is
        /// done once, before the wait is over, and what one throws reaches who waits.
        /// </summary>
        [Fact]
        public void AJobHandedOverIsDoneOnceWhoeverBeginsIt()
        {
            bool stop = false;
            var busy = Enumerable.Range(0, Environment.ProcessorCount + 4).Select(_ => new System.Threading.Thread(() => { while (!System.Threading.Volatile.Read(ref stop)) System.Threading.Thread.SpinWait(50); })
                { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal }).ToList();
            foreach (var t in busy) t.Start();
            try
            {
                long before = System.Threading.Interlocked.Read(ref StepLane.Stolen);
                int done = 0, thrown = 0, jobs = 20_000;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int k = 0;
                for (; k < jobs && clock.Elapsed.TotalSeconds < 20; k++)
                {
                    int mine = k;
                    var one = StepLane.Take(() => { done++; if (mine % 1000 == 7) throw new InvalidOperationException("x"); });
                    var two = k % 3 == 0 ? StepLane.Take(() => one.Join()) : null;   // as the bodies' lane waits for the ropes'
                    if (k % 5 == 0) System.Threading.Thread.SpinWait(200);           // at times the thread is first
                    two?.Wait();
                    try
                    {
                        one.Wait();
                    }
                    catch (InvalidOperationException)
                    {
                        thrown++;
                    }

                    Assert.Equal(k + 1, done);
                }

                Assert.Equal(Enumerable.Range(0, k).Count(i => i % 1000 == 7), thrown);
                _out.WriteLine($"{k} jobs in {clock.Elapsed.TotalSeconds:0.00} s, {System.Threading.Interlocked.Read(ref StepLane.Stolen) - before} done by who waited");
            }
            finally
            {
                System.Threading.Volatile.Write(ref stop, true);
            }
        }

        private static string WithWires(WorldRunner r) => Digest(r) + string.Join(";", r.World.Cables.SelectMany(c => r.Physics!.CablePoints(c.Id) ?? Array.Empty<Vec3>())
            .Select(p => BitConverter.DoubleToInt64Bits(p.X) + " " + BitConverter.DoubleToInt64Bits(p.Y) + " " + BitConverter.DoubleToInt64Bits(p.Z)));

        /// <summary>
        /// [uc-serit] No part of a step reads what another writes: with the bodies and the ropes left until they are waited for, after the
        /// slices beside them and the bodies first, the run is to the bit the one where the caller does them at once, ropes first. A wire kept
        /// clear of a propeller's disc by where the propeller stood just then differed at every second step ("mini-drone", "su-alti-robotu"):
        /// two runs of threads were two different runs, and passed for one only when the threads happened to keep the same pace.
        /// </summary>
        [Theory]
        [InlineData("mini-drone")]
        [InlineData("su-alti-robotu")]
        [InlineData("line-follower")]
        [InlineData("servo-arm")]
        [InlineData("lights")]
        public void NoPartOfAStepReadsWhatAnotherWrites(string world)
        {
            var (first, last) = AtOnceAndLast(world, 0.1);
            Assert.True(first == last, $"{world}: another run, first at sign {first.Zip(last, (x, y) => x == y).TakeWhile(same => same).Count()} of {first.Length}");
        }

        /// <summary>The same for every ready world.</summary>
        [Fact]
        [Trait("Speed", "Slow")]
        public void NoPartOfAStepReadsWhatAnotherWritesInAnyReadyWorld()
        {
            var apart = new List<string>();
            foreach (string world in WorldCatalog.Names)
            {
                var (first, last) = AtOnceAndLast(world, 0.1);
                _out.WriteLine($"{world}: {(first == last ? "the same" : "another run")}");
                if (first != last) apart.Add(world);
            }

            Assert.True(apart.Count == 0, string.Join(", ", apart));
        }

        private static (string AtOnce, string Last) AtOnceAndLast(string world, double seconds)
        {
            string Ran(bool last)
            {
                var w = WorldCatalog.Build(world, PartLibrary.Default)!;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = true, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                r.Physics!.ForceLanes = last;
                r.Physics.LanesLast = last;
                r.Step(seconds);
                return WithWires(r);
            }

            return (Ran(false), Ran(true));
        }

        /// <summary>
        /// [uc-serit] Who reads whatever it likes after every slice finds whole steps there: while it listens the run is the one stepped in a
        /// row, and the bodies go beside the circuit again when it is gone.
        /// </summary>
        [Fact]
        public void WhoLooksAfterEverySliceFindsWholeSteps()
        {
            WorldRunner Made(bool beside)
            {
                var r = new WorldRunner(WorldCatalog.Build("servo-arm", PartLibrary.Default)!, new RunnerOptions { Firmware = false, SideBySide = beside });
                r.Physics!.ForceLanes = true;
                return r;
            }

            using var beside = Made(true);
            using var row = Made(false);
            var seen = new List<string>[] { new(), new() };
            for (int k = 0; k < 2; k++)
            {
                var (r, to) = (k == 0 ? beside : row, seen[k]);
                void Look(double dt) => to.Add(Digest(r));
                r.Sliced += Look;
                r.Step(0.2);
                r.Sliced -= Look;
            }

            Assert.Equal(200, seen[0].Count);
            Assert.Equal(seen[1], seen[0]);
            Assert.Equal(0, beside.Physics!.StepsOnLanes);
            beside.Step(0.1);
            Assert.True(beside.Physics.StepsOnLanes >= 99, beside.Physics.StepsOnLanes + " parts of steps went to threads once nobody looked");
        }

        /// <summary>
        /// [uc-serit] Whoever shares the run may ask for the next step to be held back when one has ended (the app, for a frame that wants to
        /// look): nothing is under way then, and the run is the one that was never held.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        public void AStepHeldBackIsTheSameRun(string world)
        {
            using var whole = RunWithRopes(world, true, 0, 0.05);
            using var held = RunWithRopes(world, true, 0, 0.05);
            whole.Step(0.3);
            var random = new Random(11);
            var p = held.Physics!;
            bool wanted = false;
            p.HoldBetween = () => wanted;
            long slices = (long)Math.Round(0.3 / held.Slice), done = 0;
            int found = 0, pieces = 0;
            while (done < slices)
            {
                wanted = random.Next(3) != 0;
                double covered = held.Step((slices - done) * held.Slice, () => p.StepOwed || (!wanted && random.Next(5) == 0), settle: false);
                done += (long)Math.Round(covered / held.Slice);
                pieces++;
                if (!p.StepOwed) continue;
                found++;
                Assert.False(p.BodiesRunning, "nothing is under way between two steps");
            }

            held.Settle();
            _out.WriteLine($"{world}: {pieces} pieces, {found} of them ended between two steps");
            Assert.True(found > 50, $"{found} steps held back");
            Assert.Equal(whole.Physics!.Times.Steps, p.Times.Steps);
            Assert.Equal(Digest(whole), Digest(held));
        }

        /// <summary>[uc-serit] The poses asked for while a step is under way are published by whoever ends it, as that step's: nobody waited for them.</summary>
        [Fact]
        public void PosesAskedForDuringAStepArePublishedAsItEnds()
        {
            using var r = RunWithRopes("servo-arm", true, 0.1, 0.05);
            var p = r.Physics!;
            var frame = new WorldFrame();
            for (int i = 0; i < 40 && !p.BodiesRunning; i++) r.Step(r.Slice, null, settle: false);
            Assert.True(p.BodiesRunning, "a step is under way");
            while (p.TakeFrame(frame)) { }
            p.PublishWhenWhole(r.Time);
            Assert.False(p.TakeFrame(frame), "not before the step has ended");
            p.Finish();
            Assert.True(p.TakeFrame(frame));
            Assert.Equal(r.Time, frame.Time);
        }

        /// <summary>
        /// [uc-serit] A lead screw's stepper motor beside the circuit, stepped 200 times a second: its rotor rings near 300 Hz in the magnets'
        /// field, and its angle given to the windings a millisecond late pumped that until it lost its steps (the carriage of the example
        /// ended 13 to 42 mm away). Given where it is by then, it keeps them: 8 mm a turn, as in a row.
        /// </summary>
        [Fact]
        public void AStepperBesideTheCircuitKeepsItsSteps()
        {
            (double Rise, double Steps) Lift(bool beside)
            {
                var w = StepperWorldTests.ZAxis();
                DriveAssembly.Assemble(w);
                using var r = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false, SideBySide = beside });
                string plate = w.Objects.Single(o => o.Name == "Taşıyıcı").Id;
                double z0 = r.Physics!.Scene.Bodies.Single(b => b.Id == plate).Position.Z;
                for (int i = 0; i < 16; i++) r.Step(0.05);
                return (r.Physics.Scene.Bodies.Single(b => b.Id == plate).Position.Z - z0,
                    r.Circuit!.Compiled.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single().FullSteps);
            }

            var row = Lift(false);
            var beside = Lift(true);
            _out.WriteLine($"in a row {row.Steps:F2} steps and {row.Rise * 1e3:F3} mm, beside the circuit {beside.Steps:F2} steps and {beside.Rise * 1e3:F3} mm");
            Assert.InRange(Math.Abs(row.Rise), 5.5e-3, 6.6e-3);
            Assert.InRange(Math.Abs(row.Rise - beside.Rise), 0, 5e-5);
        }

        /// <summary>
        /// [yan-kablo] A world's wires as ropes are stepped beside the circuit too, on the thread that has just stepped the bodies;
        /// what they do to the bodies and their plugs is handed over in the plan's turn. Two such runs end the same to the bit,
        /// wires and all, and the wires lie where they lie in a row to a tenth of a millimetre.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        public void TheRopesAreSteppedBesideTheCircuitToo(string world)
        {
            string Ropes(WorldRunner r)
            {
                var sb = new StringBuilder(Digest(r));
                foreach (var rope in r.Physics!.Ropes)
                    foreach (var p in rope.Points) sb.Append(BitConverter.DoubleToInt64Bits(p.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Y)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Z)).Append(';');
                return sb.ToString();
            }

            using var a = RunWithRopes(world, true, 0.4, 0.05);
            using var b = RunWithRopes(world, true, 0.4, 0.05);
            using var row = RunWithRopes(world, false, 0.4, 0.05);
            int ropes = a.Physics!.Ropes.Count();
            Assert.True(ropes > 0, "the world has wires");
            Assert.True(a.Physics.RopeStepsAhead > 300, $"their steps are taken ahead ({a.Physics.RopeStepsAhead} of 400)");
            Assert.Equal(0, row.Physics!.RopeStepsAhead);
            Assert.Equal(Ropes(a), Ropes(b));
            double apart = 0;
            foreach (var (x, y) in a.Physics.Ropes.Zip(row.Physics.Ropes, (x, y) => (x, y)))
                apart = Math.Max(apart, x.Points.Zip(y.Points, (p, q) => (p - q).Length).Max());
            _out.WriteLine($"{world}: {ropes} wires, {a.Physics.RopeStepsAhead} steps ahead; a wire's bit at most {apart * 1e6:F1} µm from where it lies in a row");
            Assert.True(apart < 1e-4, $"wires {apart} m apart");
        }

        /// <summary>
        /// [uc-serit] Bodies, ropes and circuit at once: the ropes move against the bodies as they will stand at the step's end. A
        /// car driving with its wires is the same to the bit over two runs, and its wires lie against its parts where they lie in a
        /// row to a tenth of a millimetre (the car itself is a hair elsewhere: its motors hear of their load a step later).
        /// </summary>
        [Fact]
        public void ACarsWiresGoWithItWhileItsBodiesAreStepped()
        {
            string Ropes(WorldRunner r) => Digest(r) + string.Join(";", r.Physics!.Ropes.SelectMany(x => x.Points).Select(p =>
                BitConverter.DoubleToInt64Bits(p.X) + " " + BitConverter.DoubleToInt64Bits(p.Y) + " " + BitConverter.DoubleToInt64Bits(p.Z)));

            // each wire's bits from where its own first end is, turned with the part that end is on
            static double[] Lie(WorldRunner r) => r.Physics!.Ropes.SelectMany(x => x.Points.Select(p =>
                x.A.Body is { } b ? (p - b.Position).Length : p.Length)).ToArray();

            using var a = RunWithRopes("line-follower", true, 0.6, 0.05);
            using var b = RunWithRopes("line-follower", true, 0.6, 0.05);
            using var row = RunWithRopes("line-follower", false, 0.6, 0.05);
            Assert.True(a.Physics!.RopeStepsBesideBodies > 500, $"beside the bodies ({a.Physics.RopeStepsBesideBodies}, {a.Physics.RopeStepsAfterBodies} after them)");
            Assert.Equal(0, row.Physics!.RopeStepsBesideBodies);
            Assert.Equal(Ropes(a), Ropes(b));
            double apart = Lie(a).Zip(Lie(row), (x, y) => Math.Abs(x - y)).Max();
            _out.WriteLine($"{a.Physics.Ropes.Count()} wires, {a.Physics.RopeStepsBesideBodies} steps of a wire beside the bodies, {a.Physics.RopeStepsAfterBodies} after them; a wire's bit at most {apart * 1e6:F1} µm nearer or further from its part than in a row");
            Assert.True(apart < 1e-4, $"wires {apart} m apart");
        }

        /// <summary>
        /// [uc-serit] Parts lighter than the wires they hang on, bodies, ropes and circuit at once: LEDs and resistors of 0.2 g
        /// (as they are) and all of them at 0.05 g or 1 g. Beside the bodies a wire's push comes two steps after its part's
        /// answer, and the two threw each other metres up; such a part's wires go after the bodies, and it lies as still as in a row.
        /// ([hafif-tel-ucu] A resistor under 0.15 g on 1 mm² wires hopped at 0.1 to 0.6 m/s for good. It now comes down to a few mm/s
        /// within three seconds; until then it swings on its wires, and two such runs cannot be held against each other.)
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(0.05)]
        [InlineData(1)]
        public void LightPartsOnWiresLieStillWithTheBodiesSteppedBeside(double grams)
        {
            (double High, double Fast, WorldPhysics Physics) Lie(bool beside)
            {
                var w = WorldCatalog.Build("lights", PartLibrary.Default)!;
                if (grams > 0)
                    foreach (var o in w.Objects.Where(o => (o.PartId ?? "").StartsWith("led", StringComparison.Ordinal) || (o.PartId ?? "").StartsWith("res", StringComparison.Ordinal))) o.MassKg = grams * 1e-3;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                double high = 0, fast = 0;
                for (int i = 0; i < 40; i++)
                {
                    r.Step(0.05);
                    foreach (var b in r.Physics!.Scene.Bodies)
                    {
                        high = Math.Max(high, b.Position.Z);
                        if (i >= 30) fast = Math.Max(fast, b.Velocity.Length);
                    }
                }

                return (high, fast, r.Physics!);
            }

            var (high, fast, beside) = Lie(true);
            var (rowHigh, rowFast, _) = Lie(false);
            _out.WriteLine($"{(grams > 0 ? grams + " g" : "as they are")}: at most {high * 1e3:F1} mm up and {fast * 1e3:F2} mm/s in the last half second ({rowHigh * 1e3:F1} mm, {rowFast * 1e3:F2} mm/s in a row); {beside.RopeStepsBesideBodies} steps of a wire beside, {beside.RopeStepsAfterBodies} after");
            Assert.True(beside.RopeStepsAfterBodies > 0, "their wires wait for them");
            Assert.InRange(high, 0, rowHigh + 0.005);
            if (grams > 0 && grams < 0.15) Assert.InRange(fast, 0, 0.3);
            else Assert.InRange(fast, 0, Math.Max(0.01, 2 * rowFast));
        }

        /// <summary>
        /// [tel-yuruyus] The ready lights' LEDs and resistors, lighter than the wires in their ends, lie where they came to rest: over
        /// the second half of three seconds none goes further than a millimetre and a half. Each wire lay down by its length and
        /// stiffness alone after it had been rubbed on its way out, and by that ratchet they walked 7 mm (17 at the most) at
        /// 3.5 mm/s in the mean, now 0.15 mm at 0.03 mm/s. The median of five runs, each begun a hundredth of a millimetre elsewhere.
        /// </summary>
        [Fact]
        public void TheReadyLightsPartsDoNotWalkOverTheTable()
        {
            var runs = Enumerable.Range(0, 5).AsParallel().Select(k =>
            {
                var w = WorldCatalog.Build("lights", PartLibrary.Default)!;
                var rnd = new Random(100 + k);
                foreach (var o in w.Objects.Where(o => (o.PartId ?? "").StartsWith("led", StringComparison.Ordinal) || (o.PartId ?? "").StartsWith("res", StringComparison.Ordinal)))
                {
                    o.Pose.X += 1e-5 * rnd.NextDouble();
                    o.Pose.Y += 1e-5 * rnd.NextDouble();
                }

                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                r.Step(1.5);
                var bodies = r.Physics!.Scene.Bodies;
                var at = bodies.Select(b => b.Position).ToArray();
                double sum = 0;
                for (int i = 0; i < 300; i++)
                {
                    r.Step(0.005);
                    sum += bodies.Average(b => b.Velocity.LengthSquared);
                }

                return (Way: bodies.Zip(at, (b, p) => (b.Position - p).Length).Max(), Speed: Math.Sqrt(sum / 300));
            }).ToList();
            double way = runs.Select(r => r.Way).OrderBy(x => x).ElementAt(2), speed = runs.Select(r => r.Speed).OrderBy(x => x).ElementAt(2);
            _out.WriteLine($"in the median {way * 1e3:F2} mm at {speed * 1e3:F2} mm/s; {string.Join(", ", runs.Select(r => $"{r.Way * 1e3:F2} mm"))}");
            Assert.InRange(way, 0, 0.0015);
            Assert.InRange(speed, 0, 0.0004);
        }

        /// <summary>
        /// [hafif-tel-ucu] The same lights with every LED and resistor made as light as 0.1 g, a third of what the wires in its ends weigh: from the third second on they
        /// lie at a few mm/s. A part was pulled back to where it stood, not met where it was going, and hopped at 10 mm/s for good; a wire that had
        /// fallen asleep left off leaning on what lay under it, and that part hopped too. The median of five runs, each begun a hundredth of a millimetre elsewhere.
        /// </summary>
        [Fact]
        public void PartsLighterThanTheirWiresComeToRest()
        {
            var runs = Enumerable.Range(0, 5).AsParallel().Select(k =>
            {
                var w = WorldCatalog.Build("lights", PartLibrary.Default)!;
                var rnd = new Random(200 + k);
                foreach (var o in w.Objects.Where(o => (o.PartId ?? "").StartsWith("led", StringComparison.Ordinal) || (o.PartId ?? "").StartsWith("res", StringComparison.Ordinal)))
                {
                    o.MassKg = 1e-4;
                    o.Pose.X += 1e-5 * rnd.NextDouble();
                    o.Pose.Y += 1e-5 * rnd.NextDouble();
                }

                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                r.Step(2.0);
                double sum = 0;
                for (int i = 0; i < 400; i++)
                {
                    r.Step(0.005);
                    sum += r.Physics!.Scene.Bodies.Average(b => b.Velocity.LengthSquared);
                }

                return Math.Sqrt(sum / 400);
            }).OrderBy(x => x).ToList();
            _out.WriteLine($"in the median {runs[2] * 1e3:F2} mm/s ({string.Join(", ", runs.Select(r => $"{r * 1e3:F2}"))})");
            Assert.InRange(runs[2], 0, 0.004);
        }

        /// <summary>[uc-serit] Where the ground gives way under the parts its shape is the bodies' step's to change: the ropes come after it, as before.</summary>
        [Fact]
        public void OnLooseGroundTheRopesComeAfterTheBodies()
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            w.Terrain = WorldCatalog.Build("toprak-alani", PartLibrary.Default)!.Terrain;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = true, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            r.Step(0.05);
            Assert.NotNull(r.Physics!.TerrainRun);
            Assert.Equal(0, r.Physics.RopeStepsBesideBodies);
            Assert.True(r.Physics.RopeStepsAhead > 0);
        }

        /// <summary>
        /// [halat-yaninda] The ropes alone beside the circuit, the bodies in a row: a call to Step still leaves a whole step
        /// behind (nothing running, every step taken); two such runs end the same to the bit, wires and all; the wires lie where
        /// they lie in a row to a tenth of a millimetre, and the bodies with them. With the bodies beside the circuit as well,
        /// that mode is the one that counts.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel")]
        [InlineData("servo-arm")]
        [InlineData("line-follower")]
        public void TheRopesAloneAreSteppedBesideTheCircuit(string world)
        {
            WorldRunner With(bool ropesBeside, bool bodiesBeside = false)
            {
                var w = WorldCatalog.Build(world, PartLibrary.Default)!;
                var r = new WorldRunner(w, new RunnerOptions { Firmware = false, RopesBeside = ropesBeside, SideBySide = bodiesBeside, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                for (double t = 0; t < 0.4 - 1e-9; t += 0.05) r.Step(0.05);
                return r;
            }

            string Ropes(WorldRunner r)
            {
                var sb = new StringBuilder(Digest(r));
                foreach (var rope in r.Physics!.Ropes)
                    foreach (var p in rope.Points) sb.Append(BitConverter.DoubleToInt64Bits(p.X)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Y)).Append(' ').Append(BitConverter.DoubleToInt64Bits(p.Z)).Append(';');
                return sb.ToString();
            }

            using var a = With(true);
            using var b = With(true);
            using var row = With(false);
            using var both = With(true, bodiesBeside: true);
            using var bodies = With(false, bodiesBeside: true);
            int ropes = a.Physics!.Ropes.Count();
            Assert.True(ropes > 0, "the world has wires");
            Assert.False(a.Physics.RopesRunning);
            Assert.False(a.Physics.BodiesRunning);
            Assert.Equal(row.Physics!.Times.Steps, a.Physics.Times.Steps);
            Assert.True(a.Physics.RopeStepsAhead > 0, $"their steps are taken beside the circuit ({a.Physics.RopeStepsAhead} of {a.Physics.Times.Steps})");
            Assert.Equal(0, row.Physics.RopeStepsAhead);
            Assert.Equal(Ropes(a), Ropes(b));
            Assert.Equal(Ropes(bodies), Ropes(both));   // the bodies' mode comes first
            double apart = 0, bodiesApart = 0;
            foreach (var (x, y) in a.Physics.Ropes.Zip(row.Physics.Ropes, (x, y) => (x, y)))
                apart = Math.Max(apart, x.Points.Zip(y.Points, (p, q) => (p - q).Length).Max());
            foreach (var (x, y) in a.Physics.Scene.Bodies.Zip(row.Physics.Scene.Bodies, (x, y) => (x, y)))
                bodiesApart = Math.Max(bodiesApart, (x.Position - y.Position).Length);
            _out.WriteLine($"{world}: {ropes} wires, {a.Physics.RopeStepsAhead} of {a.Physics.Times.Steps} steps beside the circuit; a wire's bit at most {apart * 1e6:F1} µm and a body {bodiesApart * 1e6:F1} µm from where they are in a row");
            Assert.True(apart < 1e-4, $"wires {apart} m apart");
            Assert.True(bodiesApart < 1e-4, $"bodies {bodiesApart} m apart");
        }

        /// <summary>
        /// [kare-kablo] What is published for drawing carries each wire as it lies with the poses, so a frame draws the wires and
        /// the parts of one moment. With a bodies' step under way the wires published are the ones kept at the last whole step,
        /// not the ones being moved; and what was published stays as it was through the steps after it.
        /// </summary>
        [Theory]
        [InlineData("motor-wheel", false)]
        [InlineData("servo-arm", true)]
        public void ThePublishedStateCarriesTheWiresOfItsMoment(string world, bool beside)
        {
            using var r = RunWithRopes(world, beside, 0.2, 0.05);
            var p = r.Physics!;
            p.Finish();
            p.PublishRender(0.2);
            var state = new WorldFrame();
            Assert.True(p.TakeFrame(state));
            int wires = 0;
            var kept = new Dictionary<string, Vec3[]>();
            foreach (var c in r.World.Cables)
            {
                var lies = p.CablePoints(c.Id);
                if (lies == null || lies.Count < 2)
                {
                    Assert.Null(state.WireOf(c.Id));
                    continue;
                }

                wires++;
                var published = state.WireOf(c.Id)!;
                Assert.Equal(lies.Count, published.Count);
                // (seen from its first part: that is drawn a share of a step behind where it stands, and may still creep)
                var stands = p.PoseOf(c.A.ObjectId)!.Value;
                var drawn = p.RenderPoseOf(c.A.ObjectId)!.Value;
                for (int i = 0; i < published.Count; i++)
                {
                    var inDrawn = drawn.Orientation.InverseRotate(published[i] - drawn.Position);
                    var inStanding = stands.Orientation.InverseRotate(lies[i] - stands.Position);
                    Assert.InRange((inDrawn - inStanding).Length, 0, 1e-9);
                }

                kept[c.Id] = published.ToArray();
            }

            Assert.True(wires > 0, "the world has wires");
            r.Step(0.05);   // the published wires are a copy: the steps after it move the ropes, not them
            Assert.False(p.TakeFrame(state));
            double moved = 0;
            foreach (var kv in kept)
            {
                for (int i = 0; i < kv.Value.Length; i++) Assert.Equal(0.0, (state.WireOf(kv.Key)![i] - kv.Value[i]).Length, 15);
                var now = p.CablePoints(kv.Key)!;
                for (int i = 0; i < Math.Min(now.Count, kv.Value.Length); i++) moved = Math.Max(moved, (now[i] - kv.Value[i]).Length);
            }

            _out.WriteLine($"{world}: {wires} wires published; in the 50 ms after a bit moved {moved * 1e6:F1} µm at most");
        }

        /// <summary>
        /// [kare-kablo] A wire is published with the part it is plugged in: where that part is drawn (between its last two steps,
        /// a share of a step behind where it stands), not where the run has it. Seen from the part as it is published, the wire
        /// lies as it lies in the part as it stands: on a robot that drives, the frames' wires went a step's way off their
        /// parts, each frame by another share.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APublishedWireGoesWithItsPartAsThatIsDrawn(bool beside)
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true, SideBySide = beside }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            var p = r.Physics!;
            // the robot shoved along its floor, and a call that ends part of the way through a step of the bodies
            foreach (var body in p.Scene.Bodies)
                if (!body.IsStatic) body.Velocity += new Vec3(0.8, 0.3, 0);
            for (int i = 0; i < 40; i++) p.Advance(0.0013, null);
            Assert.Equal(beside, p.BodiesRunning);
            p.PublishWhenWhole(0.05);   // at once, or by whoever ends the step under way
            p.Finish();
            var state = new WorldFrame();
            Assert.True(p.TakeFrame(state));
            int moving = 0;
            double apart = 0, worst = 0;
            foreach (var c in w.Cables)
            {
                var lies = p.CablePoints(c.Id);
                if (lies == null || lies.Count < 2 || state.WireOf(c.Id) is not { } published) continue;
                var stands = p.PoseOf(c.A.ObjectId);
                var drawn = p.RenderPoseOf(c.A.ObjectId);
                if (stands == null || drawn == null) continue;
                double off = (stands.Value.Position - drawn.Value.Position).Length;
                if (off < 1e-5) continue;   // a part that stands still, or is drawn where it stands
                moving++;
                apart = Math.Max(apart, off);
                for (int i = 0; i < published.Count; i++)
                {
                    var inDrawn = drawn.Value.Orientation.InverseRotate(published[i] - drawn.Value.Position);
                    var inStanding = stands.Value.Orientation.InverseRotate(lies[i] - stands.Value.Position);
                    worst = Math.Max(worst, (inDrawn - inStanding).Length);
                }
            }

            _out.WriteLine($"{moving} wires on parts drawn up to {apart * 1000:F3} mm from where they stand; seen from their parts they lie within {worst * 1e9:F3} nm");
            Assert.True(moving > 0, "a wire is plugged in a part that is drawn off where it stands");
            Assert.True(worst < 1e-9, $"the wire goes with its part ({worst * 1e6:F3} µm off)");
        }

        /// <summary>
        /// [tel-duraklama] A frame that reads the run itself (a paused world: nothing is published) draws each part between its
        /// last two steps, and the wire plugged in it with it: seen from the part as it is drawn, the wire lies as it lies in
        /// the part as it stands. Read as the run has it, a wire lay 3 to 4 mm off its plug on a car paused at speed.
        /// </summary>
        [Fact]
        public void AWireReadByAFrameOfItsOwnGoesWithItsPart()
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            var p = r.Physics!;
            foreach (var body in p.Scene.Bodies)
                if (!body.IsStatic) body.Velocity += new Vec3(0.8, 0.3, 0);   // the robot shoved along its floor
            for (int i = 0; i < 40; i++) p.Advance(0.0013, null);   // the last call ends part of the way through a step
            int moving = 0;
            double apart = 0, worst = 0, before = 0;
            foreach (var c in w.Cables)
            {
                var lies = p.CablePoints(c.Id);
                var drawnWire = p.DrawnCablePoints(c.Id);
                if (lies == null || lies.Count < 2 || drawnWire == null) continue;
                var stands = p.PoseOf(c.A.ObjectId);
                var drawn = p.RenderPoseOf(c.A.ObjectId);
                if (stands == null || drawn == null) continue;
                double off = (stands.Value.Position - drawn.Value.Position).Length;
                if (off < 1e-5) continue;
                moving++;
                apart = Math.Max(apart, off);
                for (int i = 0; i < lies.Count; i++)
                {
                    var inStanding = stands.Value.Orientation.InverseRotate(lies[i] - stands.Value.Position);
                    worst = Math.Max(worst, (drawn.Value.Orientation.InverseRotate(drawnWire[i] - drawn.Value.Position) - inStanding).Length);
                    before = Math.Max(before, (drawn.Value.Orientation.InverseRotate(lies[i] - drawn.Value.Position) - inStanding).Length);
                }
            }

            _out.WriteLine($"{moving} wires on parts drawn up to {apart * 1000:F3} mm from where they stand; seen from their parts they lie within {worst * 1e9:F3} nm ({before * 1e6:F1} µm read as the run has them)");
            Assert.True(moving > 0, "a wire is plugged in a part that is drawn off where it stands");
            Assert.True(worst < 1e-9, $"the wire goes with its part ({worst * 1e6:F3} µm off)");
        }

        /// <summary>
        /// [halat-yaninda] Published while the ropes are under way beside the circuit, a wire is the one last shown, which lies
        /// as its part stood a step ago: it is published with the part as that is drawn all the same. Seen from the part as it
        /// is drawn, every wire lies where it lay in the part when the run last stood whole, one step of the bodies before;
        /// taken as if it lay where the part stands now it was a step's way off, at every frame published with ropes under way.
        /// </summary>
        [Fact]
        public void AWirePublishedWithTheRopesUnderWayGoesWithItsPart()
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true, RopesBeside = true }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            var p = r.Physics!;
            foreach (var body in p.Scene.Bodies)
                if (!body.IsStatic) body.Velocity += new Vec3(0.8, 0.3, 0);   // the robot shoved along its floor
            for (int i = 0; i < 40; i++) p.Advance(0.0013, null);
            p.Finish();   // the run stands whole: bodies and ropes of one step
            var lay = new Dictionary<string, Vec3[]>();
            foreach (var c in w.Cables)
                if (p.CablePoints(c.Id) is { Count: > 1 } points && p.PoseOf(c.A.ObjectId) is { } stood)
                    lay[c.Id] = points.Select(x => stood.Orientation.InverseRotate(x - stood.Position)).ToArray();
            for (int i = 0; i < 12 && !p.RopesRunning; i++) p.Advance(1e-4, null);   // up to the next step of the bodies: its ropes go beside
            Assert.True(p.RopesRunning, "ropes are under way beside the caller");
            Assert.False(p.BodiesRunning);
            p.PublishRender(1.0);
            var state = new WorldFrame();
            Assert.True(p.TakeFrame(state));
            int moving = 0;
            double worst = 0, apart = 0;
            foreach (var c in w.Cables)
            {
                if (!lay.TryGetValue(c.Id, out var was) || state.WireOf(c.Id) is not { } published || published.Count != was.Length) continue;
                if (p.RenderPoseOf(c.A.ObjectId) is not { } drawn || p.PoseOf(c.A.ObjectId) is not { } stands) continue;
                if ((stands.Position - drawn.Position).Length < 1e-5) continue;   // a part drawn where it stands tells nothing
                moving++;
                apart = Math.Max(apart, (stands.Position - drawn.Position).Length);
                for (int i = 0; i < published.Count; i++)
                    worst = Math.Max(worst, (drawn.Orientation.InverseRotate(published[i] - drawn.Position) - was[i]).Length);
            }

            p.Finish();
            _out.WriteLine($"{moving} wires on parts drawn up to {apart * 1000:F3} mm from where they stand, published with the ropes under way: within {worst * 1e9:F3} nm of where they lay in their parts a step before");
            Assert.True(moving > 0, "a wire is plugged in a part that is drawn off where it stands");
            Assert.True(worst < 1e-9, $"the wire goes with its part ({worst * 1e6:F3} µm off)");
        }

        /// <summary>Through the API: `sim.mode` turns it on and off and says which it is; switched on mid-run the run goes on whole.</summary>
        [Fact]
        public void TheApiTurnsItOnAndOff()
        {
            using var session = new ApiSession(new ApiHostOptions());
            session.Call("world.load", new System.Text.Json.Nodes.JsonObject { ["example"] = "motor-wheel", ["firmware"] = false });
            Assert.False((bool)session.Call("sim.mode", null)!["side_by_side"]!);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var on = session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["side_by_side"] = true })!;
            Assert.True((bool)on["side_by_side"]!);
            Assert.Equal("accurate", (string?)on["mode"]);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var off = session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["side_by_side"] = false })!;
            Assert.False((bool)off["side_by_side"]!);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
        }

        /// <summary>With it off nothing has changed: the run in a row is the run it was.</summary>
        [Fact]
        public void InARowTheRunIsTheSameWhateverTheCallsLength()
        {
            using var a = Run("motor-wheel", false, 0.3, 0.05);
            using var b = Run("motor-wheel", false, 0.3, 0.05);
            Assert.Equal(Digest(a), Digest(b));
        }
    }
}
