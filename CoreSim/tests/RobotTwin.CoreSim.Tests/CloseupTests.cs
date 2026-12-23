using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [video-olay] A film that goes in to what happened: it finds the blow or the break in the recording, is slowest and nearest then,
    /// with the moment in the middle of the picture and nothing in front of it; and the same run by several cameras at once.
    /// </summary>
    public class CloseupTests
    {
        private readonly ITestOutputHelper _out;

        public CloseupTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args) => Answer(s, method, args)["result"] ?? throw new InvalidOperationException(method + ": " + Answer(s, method, args)["error"]!.ToJsonString());

        private static JsonObject Answer(ApiSession s, string method, string args) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();

        /// <summary>A 50 mm steel ball let go 0.5 m up over a fixed steel block; a wall may stand in the main view's way.</summary>
        private static ApiSession Drop(bool wall, bool fall = true)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string ops = "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.3,0.3,0.04],\"position\":[0,0,0],\"fixed\":true,\"material\":\"steel\",\"name\":\"Anvil\"}," +
                         "{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.05,0.05,0.05],\"position\":[0,0," + (fall ? "0.54" : "0.04") + "],\"material\":\"steel\",\"name\":\"Ball\"}";
            if (wall) ops += ",{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.8,0.9],\"position\":[-0.25,-0.2,0],\"fixed\":true,\"material\":\"steel\",\"name\":\"Wall\"}";
            Ok(s, "world.edit", "{\"ops\":[" + ops + "]}");
            Ok(s, "analysis.run", "{\"seconds\":0.8,\"accuracy\":\"fast\",\"rate\":500}");
            return s;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheFilmIsSlowestAndNearestAtTheBlow(bool wall)
        {
            using var s = Drop(wall);
            var first = Ok(s, "analysis.moments", "{}")![0]!;
            double hit = Math.Sqrt(2 * 0.5 / 9.81), at = (double)first["time"]!;
            var point = J.Vec(first.AsObject(), "point", 100)!.Value;
            _out.WriteLine($"{first.ToJsonString()}; by hand at {hit:F4} s");
            Assert.Equal("impact", (string)first["kind"]!);
            Assert.InRange(at, hit - 0.004, hit + 0.004);
            Assert.InRange((double)first["speed_m_s"]!, 3.0, 3.2);
            Assert.InRange((point - new Vec3(0, 0, 0.04)).Length, 0, 0.003);

            var plan = s.FilmPlan(new JsonObject { ["closeups"] = new JsonObject { ["most"] = 1 }, ["fps"] = 24 });
            var slowest = plan.Where(f => f.Rate <= 1.001 * plan.Min(x => x.Rate)).ToList();
            double near = (plan.OrderBy(f => Math.Abs(f.Time - at)).First().Eye - point).Length, far = (plan[0].Eye - plan[0].Target).Length;
            _out.WriteLine($"{plan.Count} pictures of {plan[^1].Time:F3} s, {slowest.Count} of them at x{slowest[0].Rate:F4} from {slowest[0].Time:F4} to {slowest[^1].Time:F4} s; {far:F2} m away, {near:F2} at the blow");
            Assert.InRange(at, slowest[0].Time, slowest[^1].Time);
            Assert.InRange(slowest.Count / 24.0, 0.9, 1.5);   // a second or so of film
            Assert.True(near < 0.5 * far, "it did not go near");
            Assert.Equal(0, plan[0].Time, 9);
            Assert.Equal(0.8, plan[^1].Time, 2);
            for (int k = 1; k < plan.Count; k++)
            {
                Assert.True(plan[k].Time > plan[k - 1].Time, "time goes on");
                double was = (plan[k - 1].Eye - plan[k - 1].Target).Length, now = (plan[k].Eye - plan[k].Target).Length;
                Assert.InRange(now / was, 0.7, 1.4);   // no cut: it goes there
            }

            foreach (var (_, _, eye, target) in slowest)
            {
                double off = Math.Acos(Math.Min(1, (point - eye).Normalized().Dot((target - eye).Normalized()))) * 180 / Math.PI;
                Assert.InRange(off, 0, 3);   // in the middle
                if (wall) Assert.False(Between(eye, point), "the wall is in the way");
            }
        }

        /// <summary>Whether the wall (x −0.26 … −0.24, y −0.6 … 0.2, z 0 … 0.9) is between two points.</summary>
        private static bool Between(Vec3 a, Vec3 b)
        {
            for (int i = 0; i <= 400; i++)
            {
                var p = a + (b - a) * (i / 400.0);
                if (p.X > -0.26 && p.X < -0.24 && p.Y > -0.6 && p.Y < 0.2 && p.Z > 0 && p.Z < 0.9) return true;
            }

            return false;
        }

        [Fact]
        public void AFilmInWhichNothingHappensIsTheOneWithoutCloseups()
        {
            using var s = Drop(false, fall: false);
            string dir = Directory.CreateTempSubdirectory("rw-film-").FullName.Replace('\\', '/');
            try
            {
                Assert.Empty(Ok(s, "analysis.moments", "{}").AsArray());
                Ok(s, "analysis.video", "{\"path\":\"" + dir + "/a.mp4\",\"width\":64,\"height\":48}");
                var asked = Ok(s, "analysis.video", "{\"path\":\"" + dir + "/b.mp4\",\"width\":64,\"height\":48,\"closeups\":true}");
                Assert.Null(asked["moments"]);
                Assert.Equal(File.ReadAllBytes(dir + "/a.mp4"), File.ReadAllBytes(dir + "/b.mp4"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void SeveralCamerasFilmTheSameRunAtTheSameTimes()
        {
            using var s = Drop(false);
            string dir = Directory.CreateTempSubdirectory("rw-film-").FullName.Replace('\\', '/');
            try
            {
                var made = Ok(s, "analysis.video", "{\"path\":\"" + dir + "/run.mp4\",\"width\":64,\"height\":48,\"fps\":24,\"closeups\":{\"most\":1},\"cameras\":[" +
                                                   "{\"view\":\"front\"},{\"name\":\"above\",\"view\":\"top\"},{\"name\":\"ball\",\"object\":\"Ball\"},{\"name\":\"mine\",\"eye\":[1,1,1],\"target\":[0,0,0.2]}]}");
                var films = made["films"]!.AsArray();
                _out.WriteLine(made.ToJsonString());
                Assert.Equal(new[] { "run-front.mp4", "run-above.mp4", "run-ball.mp4", "run-mine.mp4" }, films.Select(f => Path.GetFileName((string)f!["path"]!)));
                Assert.All(films, f => Assert.True(new FileInfo((string)f!["path"]!).Length == (long)f["bytes"]! && (long)f["bytes"]! > 1000));
                Assert.Single(films.Select(f => (int)f!["frames"]!).Distinct());
                Assert.Single(made["moments"]!.AsArray());
                Assert.True((double)made["moments"]![0]!["rate"]! < 0.1);
                foreach (string bad in new[] { "{\"name\":\"../x\"}", "{\"name\":\"a\"},{\"name\":\"A\"}", "{\"view\":\"behind\"}" })
                    Assert.NotNull(Answer(s, "analysis.video", "{\"path\":\"" + dir + "/no.mp4\",\"cameras\":[" + bad + "]}")["error"]);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void ABreakComesBeforeTheBlows()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"fracture\":true}}");
            Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", new[] { -0.11, 0.11 }.Select(x => "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.02,0.06,0.2],\"position\":[" + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",0,0],\"fixed\":true,\"material\":\"steel\"}")) +
                                ",{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.24,0.04,0.004],\"position\":[0,0,0.2],\"material\":\"glass\",\"name\":\"Strip\"}" +
                                ",{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.03,0.03,0.03],\"position\":[0,0,0.7],\"material\":\"steel\",\"name\":\"Ball\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.7,\"accuracy\":\"fast\",\"rate\":500}");
            var moments = Ok(s, "analysis.moments", "{\"most\":5}").AsArray();
            foreach (var m in moments) _out.WriteLine(m!.ToJsonString());
            Assert.Equal("break", (string)moments[0]!["kind"]!);
            Assert.InRange(J.Vec(moments[0]!.AsObject(), "point", 100)!.Value.Z, 0.18, 0.21);

            // the strip's middle became one piece's as it broke: no way it went
            var motion = Ok(s, "analysis.report", "{\"kinds\":[\"motion\"]}")["motion"]!.AsArray().Single(x => (string)x!["name"]! == "Strip")!;
            _out.WriteLine(motion.ToJsonString());
            // it falls between the supports or comes to rest on one, by the last bit; either way it went no faster than the ball drove it,
            // nor less far than it lies from where it was
            Assert.InRange((double)motion["path_m"]!, 0.9 * (double)motion["displacement_m"]!, 0.5 * 9.81 * 0.385 * 0.385 * 1.3);
            Assert.InRange((double)motion["max_speed_m_s"]!, 0.05, 2 * Math.Sqrt(2 * 9.81 * 0.5));
            Assert.All(moments.Skip(1).Where(m => (string)m!["kind"]! == "impact").Zip(moments.Skip(2).Where(m => (string)m!["kind"]! == "impact")), p => Assert.True((double)p.First!["energy_j"]! >= (double)p.Second!["energy_j"]!));
        }

        /// <summary>
        /// A broken part's pieces in the replay lie as they lay: their turns were read in another order than they were kept, and a piece
        /// that had not turned was drawn half a turn round. Between two samples they are on their way from one to the other.
        /// </summary>
        [Fact]
        public void ThePiecesOfAReplayLieAsTheyLay()
        {
            var w = new Sandbox.WorldDocument();
            w.Environment.Fracture = true;
            var bar = w.AddBody("box", 0.2, 0.03, 0.01, new Sandbox.WorldPose { Z = 0.5, Yaw = 25 }, "CAM");
            var p = Sandbox.WorldPhysics.Build(w, new ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            Assert.True(p.BreakApart(p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, bar)), Vec3.Zero, Vec3.UnitX));
            foreach (var x in p.PiecesOf(bar.Id)!) x.Body.AngularVelocity = new Vec3(3, -5, 7);
            var track = new RobotTwin.CoreSim.Analysis.BreakTrack();
            var kept = new List<(double Time, List<(Vec3 Position, Quat Orientation)> Pieces)>();
            for (int i = 0; i < 120; i++)
            {
                p.Advance(1e-3, null);
                if (i % 10 != 0) kept.Add((p.Scene.Time, p.PiecesOf(bar.Id)!.Select(x => (x.Body.Position, x.Body.Orientation)).ToList()));
                else track.Add(p.Scene.Time, p);
            }

            double furthest = 0, turned = 0;
            foreach (var (time, pieces) in kept.Where(k => k.Time < 0.11))
            {
                var at = track.At(bar.Id, time)!;
                for (int k = 0; k < pieces.Count; k++)
                {
                    furthest = Math.Max(furthest, (at[k].Position - pieces[k].Position).Length);
                    turned = Math.Max(turned, 2 * Math.Acos(Math.Min(1, Math.Abs((at[k].Orientation.Conjugate * pieces[k].Orientation).W))) * 180 / Math.PI);
                }
            }

            _out.WriteLine($"{kept.Count} moments between samples 10 ms apart: {furthest * 1000:F3} mm and {turned:F2}° off at most");
            Assert.InRange(furthest, 0, 0.0005);
            Assert.InRange(turned, 0, 0.5);
        }
    }
}
