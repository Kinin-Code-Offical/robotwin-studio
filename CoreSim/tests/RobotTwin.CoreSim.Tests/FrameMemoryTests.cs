using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[per-surec] The frames a run hands to who draws it: whole, in order, and without a byte allocated.</summary>
    [Collection("Alone")]   // it measures time or memory: other tests beside it in one process are its noise
    public class FrameMemoryTests
    {
        private readonly ITestOutputHelper _out;

        public FrameMemoryTests(ITestOutputHelper output) => _out = output;

        private static FrameLayout Layout(int objects, params int[] rooms) =>
            new FrameLayout(Enumerable.Range(0, objects).Select(i => "o" + i).ToArray(), rooms.Select((_, i) => "w" + i).ToArray(), rooms);

        /// <summary>One thread writes and one reads, both as fast as they can: every frame read is of one moment, and none is older than the one before.</summary>
        [Fact]
        public void NoFrameIsReadHalfWritten()
        {
            var memory = new FrameMemory(Layout(200, 40, 12));
            // it goes on until enough were read: which of the two gets the processor is the machine's to say
            const int least = 60000, enough = 1000, most = 20_000_000;
            int frames = 0, read = 0;
            bool ended = false;
            using var start = new Barrier(2);
            var writer = Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                for (int n = 1; n <= least || Volatile.Read(ref read) <= enough && n <= most; n++)
                {
                    memory.Write().Fill(n);
                    memory.Publish(n);
                    if (n >= least) Volatile.Write(ref frames, n);
                }

                Volatile.Write(ref ended, true);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            start.SignalAndWait();
            double last = 0;
            int torn = 0, back = 0;
            while (true)
            {
                bool over = Volatile.Read(ref ended);
                if (!memory.Take(out var frame))
                {
                    if (over || writer.IsFaulted) break;
                    continue;
                }

                Volatile.Write(ref read, read + 1);
                double first = frame[0];
                foreach (double v in frame)
                    if (v != first)
                    {
                        torn++;
                        break;
                    }

                if (first <= last) back++;
                last = first;
            }

            writer.GetAwaiter().GetResult();
            _out.WriteLine($"{frames} frames written, {read} read: {torn} torn, {back} out of order");
            Assert.True(read > enough, $"{read} frames read while they were written");
            Assert.Equal((0, 0), (torn, back));
            Assert.Equal((double)frames, last);
            Assert.False(memory.Take(out _));   // the last one is taken once
        }

        /// <summary>A world with wires, published and drawn between two frames: once it runs, neither side allocates.</summary>
        [Fact]
        public void PublishingAndDrawingAllocateNothing()
        {
            var w = WorldCatalog.Build("line-follower", PartLibraryForTests)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, PartLibraryForTests) { Pins = true });
            var p = r.Physics!;
            r.Step(0.02);
            p.Finish();
            var clock = new FrameClock();
            Func<WorldFrame, bool> take = p.TakeFrame;
            int between = 0;
            void Turn(int i)
            {
                p.PublishRender(i * 0.016);
                for (int k = 0; k < 3; k++)
                    if (clock.Next(take, i * 0.016 + k * 0.005, 1) is { } drawn && drawn.Time != clock.Newest!.Time) between++;
            }

            for (int i = 1; i <= 40; i++) Turn(i);
            foreach (var c in w.Cables) _ = clock.Next(take, 1, 1)!.WireOf(c.Id);
            between = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 41; i <= 240; i++) Turn(i);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            _out.WriteLine($"{w.Objects.Count} objects, {w.Cables.Count} wires: 200 frames published, {between} of 600 drawn between two: {bytes} bytes");
            Assert.True(between > 300, $"{between} drawn between two");
            Assert.Equal(0, bytes);
        }

        private static Design.PartLibrary PartLibraryForTests => Design.PartLibrary.Default;

        private static void Put(FrameMemory memory, double time, params (double X, double Turn)[] objects)
        {
            var v = memory.Write();
            v.Clear();
            for (int i = 0; i < objects.Length; i++)
                WorldFrame.Write(v, FrameLayout.ObjectAt(i), new Vec3(objects[i].X, 0, 0), Quat.FromAxisAngle(Vec3.UnitZ, objects[i].Turn));
            for (int i = 0; i < memory.Layout.Wires.Count; i++)
            {
                int at = memory.Layout.WireAt(i);
                v[at] = memory.Layout.Rooms[i];
                for (int k = 0; k < 3 * memory.Layout.Rooms[i]; k++) v[at + 1 + k] = time;
            }

            memory.Publish(time);
        }

        /// <summary>
        /// A part at 2 m/s published at uneven moments and drawn at even ones: each frame shows it where it was at the frame's own
        /// time, that time never goes back, and it goes on at the run's pace.
        /// </summary>
        [Fact]
        public void AFrameShowsOneMomentHoweverUnevenlyTheRunPublishes()
        {
            var memory = new FrameMemory(Layout(1, 3));
            Func<WorldFrame, bool> take = f => f.TakeFrom(memory);
            var clock = new FrameClock();
            var random = new Random(5);
            Assert.Null(clock.Next(take, 0, 1));
            double due = 0, last = double.NaN, worst = 0;
            int stood = 0, drawn = 0;
            for (int i = 0; i < 600; i++)
            {
                double now = i / 165.0;
                if (now >= due)
                {
                    Put(memory, now, (2 * now, 0.5 * now));
                    due = now + 0.004 + 0.02 * random.NextDouble();
                }

                if (clock.Next(take, now, 1) is not { } frame) continue;
                var pose = frame.PoseOf("O0")!.Value;   // (ids are not told apart by their case)
                worst = Math.Max(worst, Math.Abs(pose.Position.X - 2 * frame.Time));
                worst = Math.Max(worst, Math.Abs(2 * Math.Atan2(pose.Orientation.Z, pose.Orientation.W) - 0.5 * frame.Time));
                foreach (var point in frame.WireOf("w0")!) worst = Math.Max(worst, (point - new Vec3(frame.Time, frame.Time, frame.Time)).Length);
                if (i < 100) { last = frame.Time; continue; }
                Assert.True(frame.Time >= last, $"frame {i}: {frame.Time} after {last}");
                if (frame.Time - last < 0.2 / 165) stood++;
                drawn++;
                Assert.InRange(now - frame.Time, 0, 0.06);
                last = frame.Time;
            }

            _out.WriteLine($"{drawn} frames: {stood} stood still, the part within {worst:E1} of where it was at the frame's time");
            Assert.InRange(worst, 0, 1e-6);
            Assert.InRange(stood, 0, drawn / 20);
        }

        /// <summary>A part that comes in and a wire laid anew: what both frames have is drawn between them, by its name, the rest as the later has it.</summary>
        [Fact]
        public void AWorldThatChangedIsDrawnBetweenByName()
        {
            var one = new FrameMemory(new FrameLayout(new[] { "a", "b" }, new[] { "w", "x" }, new[] { 3, 2 }));
            var two = new FrameMemory(new FrameLayout(new[] { "new", "b", "a" }, new[] { "x", "w" }, new[] { 2, 5 }));
            Put(one, 1, (1, 0), (2, 0));
            Put(two, 2, (7, 0), (4, 0), (2, 0));
            WorldFrame a = new WorldFrame(), b = new WorldFrame(), mid = new WorldFrame();
            Assert.True(a.TakeFrom(one) && b.TakeFrom(two));
            mid.Between(a, b, 0.5, 1.5);
            Assert.Equal((7.0, 3.0, 1.5), (mid.PoseOf("new")!.Value.Position.X, mid.PoseOf("b")!.Value.Position.X, mid.PoseOf("a")!.Value.Position.X));
            Assert.Equal((2, 1.5), (mid.WireOf("x")!.Count, mid.WireOf("x")![1].Y));
            Assert.Equal((5, 2.0), (mid.WireOf("w")!.Count, mid.WireOf("w")![4].Z));
            Assert.Equal(1.5, mid.Time);
        }

        /// <summary>A run held and let go: what it had published before is not shown again, and a run begun anew starts its clock anew.</summary>
        [Fact]
        public void AFramePublishedBeforeAHoldIsNotDrawnAfterIt()
        {
            var memory = new FrameMemory(Layout(1));
            Func<WorldFrame, bool> take = f => f.TakeFrom(memory);
            var clock = new FrameClock();
            Put(memory, 1, (1, 0));
            Assert.NotNull(clock.Next(take, 0, 1));
            Put(memory, 1.02, (1.02, 0));
            clock.Stop(take);
            Assert.Null(clock.Next(take, 5, 1));
            Put(memory, 1.04, (1.04, 0));
            Assert.Equal(1.04, clock.Next(take, 5.01, 1)!.Time);
            Put(memory, 0.01, (0, 0));
            Assert.Equal(0.01, clock.Next(take, 5.02, 1)!.Time);
        }
    }
}
