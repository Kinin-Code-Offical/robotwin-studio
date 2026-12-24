using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ornek-serit] Who follows the bodies (a recording, a virtual IMU, a ROS link) is told when a step of theirs is whole, with the
    /// bodies' step in a row or beside the circuit: nobody waits for it, and the run is the one that nobody looked at.
    /// </summary>
    public class SampledStepTests
    {
        private readonly ITestOutputHelper _out;

        public SampledStepTests(ITestOutputHelper output) => _out = output;

        private enum Lanes
        {
            Row,     // one after another
            Caller,  // beside the circuit, done by the caller at once
            Last     // beside the circuit, on threads, done only when waited for
        }

        private static WorldRunner Made(string world, Lanes lanes)
        {
            var w = WorldCatalog.Build(world, PartLibrary.Default)!;
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = lanes != Lanes.Row, CableRopes = true },
                new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
            r.Physics!.ForceLanes = r.Physics.LanesLast = lanes == Lanes.Last;
            return r;
        }

        private static string Bits(Vec3 v) => BitConverter.DoubleToInt64Bits(v.X) + " " + BitConverter.DoubleToInt64Bits(v.Y) + " " + BitConverter.DoubleToInt64Bits(v.Z);

        private static string Digest(WorldRunner r) => string.Join(";", r.Physics!.Scene.Bodies.Select(b => Bits(b.Position) + " " + Bits(b.Velocity) + " " + Bits(b.AngularVelocity)))
            + string.Join(";", r.World.Cables.SelectMany(c => r.Physics.CablePoints(c.Id) ?? Array.Empty<Vec3>()).Select(Bits));

        private static string FirstPart(WorldRunner r) => r.World.Objects.First(o => r.Physics!.MotionOf(o.Id) != null).Id;

        private static SortedDictionary<string, double[]> ChannelsOf(AnalysisResult kept)
        {
            var all = new SortedDictionary<string, double[]>(StringComparer.Ordinal) { ["(time)"] = kept.Channels.TimeArray() };
            foreach (var c in kept.Channels.Channels) all[c.Name] = c.ToArray();
            return all;
        }

        /// <summary>
        /// A run that is recorded, followed by a virtual IMU and by somebody who asks after every slice is to the bit the run of nobody's:
        /// recording had the bodies stepped in a row, which was another run (and a third slower).
        /// </summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("servo-arm")]
        [InlineData("motor-wheel")]
        public void ARunIsTheSameWhoeverFollowsIt(string world)
        {
            string Ran(bool followed)
            {
                using var r = Made(world, Lanes.Last);
                var recorder = followed ? new LiveRecorder(r, 400) : null;
                int looks = 0, steps = 0;
                if (followed)
                {
                    r.Sensors.Add(new SensorSpec { Name = "imu", Type = "imu", Object = FirstPart(r) });
                    r.AfterSlice += _ => r.WhenWhole(() => looks++);
                    r.Stepped += (_, _) => steps++;
                }

                for (int i = 0; i < 6; i++) r.Step(0.05);
                Assert.True(r.Physics!.StepsOnLanes >= 300, r.Physics.StepsOnLanes + " parts of steps on threads");
                if (followed)
                {
                    Assert.Equal((300, 300), (looks, steps));
                    Assert.InRange(recorder!.Finish().Channels.Count, 100, 125);
                }

                return Digest(r);
            }

            Assert.Equal(Ran(false), Ran(true));
        }

        /// <summary>
        /// A sample is one moment's: its circuit is the circuit's at its time and its bodies are the bodies' whole step that ends then, though
        /// that step ends a millisecond later than the circuit gets there. The recording is the same to the bit whoever steps the bodies and
        /// whenever they are done.
        /// </summary>
        [Theory]
        [InlineData("line-follower", 200)]
        [InlineData("servo-arm", 1000)]
        [InlineData("servo-arm", 330)]
        public void ASampleIsOneMoments(string world, double rate)
        {
            SortedDictionary<string, double[]> Recorded(Lanes lanes)
            {
                using var r = Made(world, lanes);
                var body = r.Physics!.Scene.Bodies.Last(b => !b.IsStatic && r.World.Find(b.Id) != null);
                string of = body.Id;
                var stood = new List<(double At, Vec3 Place)> { (0, body.Position) };
                r.Stepped += (at, step) => stood.Add((at, body.Position));
                var recorder = new LiveRecorder(r, rate);
                r.Step(0.3);
                var kept = ChannelsOf(recorder.Finish());
                var time = kept["(time)"];
                Assert.Equal(300, stood.Count - 1);
                Assert.InRange(time.Length, 0.3 / (Math.Ceiling(1000 / rate - 1e-9) * 1e-3), 302);   // a sample at the first whole step after its interval
                for (int i = 1; i < stood.Count; i++) Assert.Equal(i * 1e-3, stood[i].At, 9);
                for (int i = 0; i < time.Length; i++)
                {
                    var last = stood.Last(s => s.At <= time[i] + 1e-9);
                    Assert.Equal(last.Place, new Vec3(kept["body/" + of + "/px"][i], kept["body/" + of + "/py"][i], kept["body/" + of + "/pz"][i]));
                }

                return kept;
            }

            var caller = Recorded(Lanes.Caller);
            var threads = Recorded(Lanes.Last);
            Assert.Equal(caller.Keys, threads.Keys);
            foreach (var (name, values) in caller) Assert.True(values.AsSpan().SequenceEqual(threads[name]), name);
            var row = Recorded(Lanes.Row);
            Assert.Equal(row.Keys, caller.Keys);
            Assert.Equal(row["(time)"], caller["(time)"]);
        }

        /// <summary>
        /// [algi-serit] The world's own sensors (a line module, an IMU, a GPS, a light or a magnet's sensor) read the step that ends at their
        /// moment, whoever steps the bodies: the same readings to the bit, and those of a run in a row but for what the bodies themselves
        /// have come apart. They had the caller wait for the bodies at every slice, and those that read light, heat or fields read them on
        /// their way.
        /// </summary>
        [Fact]
        public void TheWorldsSensorsReadWholeSteps()
        {
            int worlds = 0;
            foreach (string world in WorldCatalog.Names)
            {
                SortedDictionary<string, double[]>? Read(Lanes lanes)
                {
                    using var r = Made(world, lanes);
                    if (r.Sensing == null) return null;
                    var recorder = new LiveRecorder(r, 250);
                    r.Step(0.1);
                    if (r.Sensing.Sensors.All.Count == 0) return null;
                    Assert.True(lanes == Lanes.Row || r.Physics!.StepsOnLanes >= (lanes == Lanes.Last ? 100 : 0));
                    var kept = ChannelsOf(recorder.Finish());
                    return new SortedDictionary<string, double[]>(kept.Where(c => c.Key.StartsWith("sense/", StringComparison.Ordinal)).ToDictionary(c => c.Key, c => c.Value), StringComparer.Ordinal);
                }

                if (Read(Lanes.Last) is not { Count: > 0 } threads) continue;
                worlds++;
                var caller = Read(Lanes.Caller)!;
                Assert.Equal(caller.Keys, threads.Keys);
                foreach (var (name, values) in caller) Assert.True(values.AsSpan().SequenceEqual(threads[name]), world + " " + name);
                _out.WriteLine($"{world}: {threads.Count} readings");
            }

            Assert.True(worlds > 3, worlds + " worlds with sensors");
        }

        /// <summary>
        /// What somebody asks of the bodies when a step is whole takes hold in the step that comes, in a row and beside the circuit alike
        /// (a joint command from ROS): the bodies answer at the same moment.
        /// </summary>
        [Fact]
        public void WhatIsAskedAsAStepEndsIsTheNextSteps()
        {
            (string Course, double Began) Ran(Lanes lanes)
            {
                using var r = Made("servo-arm", lanes);
                var body = r.Physics!.Scene.Bodies.Last(b => !b.IsStatic && r.World.Find(b.Id) != null);
                double before = 0, began = double.NaN;
                bool asked = false;
                r.Stepped += (at, step) =>
                {
                    if (asked && double.IsNaN(began) && Math.Abs(body.Velocity.Y - before) > 0.02) began = at;
                    before = body.Velocity.Y;
                    if (asked || at < 0.1 - 1e-9) return;
                    asked = true;
                    body.Velocity += new Vec3(0, 0.05, 0);
                    before = 0;   // the push is seen from the step that comes on
                };
                r.Step(0.2);
                return (Digest(r), began);
            }

            var row = Ran(Lanes.Row);
            var caller = Ran(Lanes.Caller);
            var threads = Ran(Lanes.Last);
            _out.WriteLine($"it answers at {row.Began:F4} s in a row, at {caller.Began:F4} and {threads.Began:F4} s beside the circuit");
            Assert.Equal(caller, threads);
            Assert.Equal(row.Began, caller.Began, 9);
        }

        /// <summary>A virtual IMU on a part reads the same on the bodies beside the circuit, whoever steps them, and what it reads in a row: at rest, the ground's push.</summary>
        [Fact]
        public void AVirtualImuFollowsWholeSteps()
        {
            double[] Read(Lanes lanes)
            {
                using var r = Made("line-follower", lanes);
                r.Sensors.Add(new SensorSpec { Name = "imu", Type = "imu", Object = FirstPart(r) });
                r.Step(0.4);
                var said = r.Sensors.Read("imu");
                return new[] { "linear_acceleration", "angular_velocity" }.SelectMany(k => said[k]!.AsArray().Select(x => (double)x!)).ToArray();
            }

            var row = Read(Lanes.Row);
            var caller = Read(Lanes.Caller);
            _out.WriteLine(string.Join(" ", row.Select(x => x.ToString("F4"))) + " | " + string.Join(" ", caller.Select(x => x.ToString("F4"))));
            Assert.Equal(caller, Read(Lanes.Last));
            Assert.InRange(new Vec3(row[0], row[1], row[2]).Length, 9, 10.6);
            for (int i = 0; i < 6; i++) Assert.InRange(Math.Abs(row[i] - caller[i]), 0, i < 3 ? 0.1 : 0.01);
        }

        /// <summary>
        /// [kayit-ortalama] With two of the bodies' steps in a slice, both are in a sample's means: a slice's last step alone was, so half of
        /// what a contact passed was taken for all of it. A box at rest is borne by its weight whatever the steps are.
        /// </summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(0.5e-3)]
        [InlineData(0.25e-3)]
        public void EveryStepOfASliceIsRecorded(double step)
        {
            var w = new WorldDocument { Title = "Kutu" };
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.0252 }, "PLA").MassKg = 0.2;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Physics!.Step = step;
            int steps = 0;
            var ends = new List<double>();
            r.Stepped += (at, h) =>
            {
                steps++;
                ends.Add(at);
                Assert.Equal(step, h);
            };
            var recorder = new LiveRecorder(r, 100);
            r.Step(0.5);
            var kept = recorder.Finish().Channels;
            Assert.Equal((int)Math.Round(0.5 / step), steps);
            for (int i = 0; i < ends.Count; i++) Assert.Equal((i + 1) * step, ends[i], 9);
            var pressed = kept.Channels.Single(c => c.Name.StartsWith("body/") && c.Name.EndsWith("/fc")).ToArray();
            double weight = r.Physics.Scene.Bodies.Single(b => !b.IsStatic).Mass * 9.80665;
            _out.WriteLine($"{step * 1e3} ms: {pressed[^2]:F4} N on {weight:F4} N");
            Assert.InRange(pressed[^2], 0.98 * weight, 1.02 * weight);
        }
    }
}
