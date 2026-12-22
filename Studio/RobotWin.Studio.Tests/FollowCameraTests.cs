using System;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.World;
using Xunit;
using Xunit.Abstractions;

namespace RobotWin.Studio.Tests
{
    /// <summary>[kamera-takip] The following camera: no lag at a steady speed, the same at any frame rate, behind a car as it turns.</summary>
    public class FollowCameraTests
    {
        private readonly ITestOutputHelper _out;

        public FollowCameraTests(ITestOutputHelper output) => _out = output;

        /// <summary>Drives the camera along a path for a time at a frame rate; the camera at the end.</summary>
        private static FollowCamera Drive(Func<double, Vec3> at, Func<double, double> yaw, double seconds, double fps, double reach = 10, Action<double, FollowCamera>? each = null)
        {
            var cam = new FollowCamera();
            cam.Begin(at(0), Quat.FromYaw(yaw(0)), yaw(0));
            int n = (int)Math.Round(seconds * fps);
            for (int i = 1; i <= n; i++)
            {
                double t = i / fps;
                cam.Step(at(t), Quat.FromYaw(yaw(t)), 1 / fps, 1 / fps, reach);
                each?.Invoke(t, cam);
            }

            return cam;
        }

        [Theory]
        [InlineData(30)]
        [InlineData(144)]
        public void AtASteadySpeedThePartStaysPut(double fps)
        {
            // 2 m/s, seen from 1 m: 1300 pixels a metre at 1600 wide. After the start it slides less than a pixel.
            double worst = 0;
            Drive(t => new Vec3(2 * t, 0, 0), _ => 0, 4, fps, each: (t, c) =>
            {
                if (t > 2) worst = Math.Max(worst, Math.Abs(2 * t - c.Place.X));
            });
            _out.WriteLine($"{fps} fps: {worst * 1300:F4} px");
            Assert.True(worst * 1300 < 1, $"{worst * 1300} px");
        }

        [Fact]
        public void TheFrameRateDoesNotChangeTheMotion()
        {
            // a start, a bend and a stop, at 30 and at 240 frames a second
            static Vec3 At(double t) => new Vec3(t < 1 ? t * t : t < 2 ? 2 * t - 1 : 3, 0.3 * Math.Sin(2 * t), 0);
            static double Yaw(double t) => 0.8 * Math.Sin(1.5 * t);
            var slow = Drive(At, Yaw, 1.5, 30);
            var fast = Drive(At, Yaw, 1.5, 240);
            _out.WriteLine($"{(slow.Place - fast.Place).Length * 1000:F2} mm, {(slow.Yaw - fast.Yaw) * 57.3:F2}°");
            Assert.True((slow.Place - fast.Place).Length < 0.01);
            Assert.True(Math.Abs(slow.Yaw - fast.Yaw) < 0.02);
        }

        [Fact]
        public void AKnockIsTakenInAndARocketIsNotLost()
        {
            // 5 mm of rattle at 25 Hz: under a third of it reaches the camera
            double seen = 0;
            Drive(t => new Vec3(0, 0, 0.005 * Math.Sin(2 * Math.PI * 25 * t)), _ => 0, 2, 200, each: (_, c) => seen = Math.Max(seen, Math.Abs(c.Place.Z)));
            _out.WriteLine($"rattle {seen * 1000:F2} mm of 5");
            Assert.True(seen < 0.0017);

            // 200 m/s²: never further from the middle than asked
            double off = 0;
            Drive(t => new Vec3(0, 0, 100 * t * t), _ => 0, 2, 60, 0.3, (t, c) => off = Math.Max(off, 100 * t * t - c.Place.Z));
            Assert.InRange(off, 0, 0.3001);
        }

        [Fact]
        public void BehindACarAsItTurnsAndBacksUp()
        {
            // a car facing +Y whose own front is called −X: the way it first goes is forward
            var cam = new FollowCamera();
            var at = Vec3.Zero;
            double way = Math.PI / 2, body = way + Math.PI;
            cam.Begin(at, Quat.FromYaw(body), FollowCamera.HeadingOf(Quat.FromYaw(body)));
            void Go(double speed, double turn, double seconds)
            {
                for (int i = 0; i < seconds * 60; i++)
                {
                    way += turn / 60;
                    body += turn / 60;
                    at += new Vec3(Math.Cos(way), Math.Sin(way), 0) * (speed / 60);
                    cam.Step(at, Quat.FromYaw(body), 1 / 60.0, 1 / 60.0, 1);
                }
            }

            Go(1, 0, 6);
            Assert.True(Math.Abs(FollowCamera.Wrap(cam.Yaw - way)) < 0.05, $"start {FollowCamera.Wrap(cam.Yaw - way)}");
            Go(1, 1, 5);
            _out.WriteLine($"in the bend {FollowCamera.Wrap(cam.Yaw - way) * 57.3:F1}°");
            Assert.True(Math.Abs(FollowCamera.Wrap(cam.Yaw - way)) < 0.05);
            Go(-1, 0, 3);
            Assert.True(Math.Abs(FollowCamera.Wrap(cam.Yaw - way)) < 0.05, $"backing {FollowCamera.Wrap(cam.Yaw - way)}");
        }

        [Fact]
        public void ARollingWheelDoesNotSpinTheCamera()
        {
            var cam = new FollowCamera();
            var spin = Quat.Identity;
            cam.Begin(Vec3.Zero, spin, 0);
            double x = 0;
            for (int i = 0; i < 300; i++)
            {
                x += 3.0 / 60;
                spin = Quat.FromAxisAngle(Vec3.UnitY, x / 0.03);   // a 6 cm wheel at 3 m/s: 1.7 rad a frame
                cam.Step(new Vec3(x, 0, 0), spin, 1 / 60.0, 1 / 60.0, 1);
            }

            Assert.True(Math.Abs(FollowCamera.Wrap(cam.Yaw)) < 0.01, $"{cam.Yaw}");
        }

        [Fact]
        public void AnotherPartIsReachedByTheClockAndAStoppedWorldHoldsStill()
        {
            var cam = new FollowCamera();
            cam.Begin(new Vec3(1, 0, 0), Quat.Identity, 0, from: Vec3.Zero, fromYaw: 1);
            Assert.True((cam.Place - Vec3.Zero).Length < 1e-12);
            Assert.Equal(1, cam.Yaw, 9);
            for (int i = 0; i < 60; i++) cam.Step(new Vec3(1, 0, 0), Quat.Identity, 0, 1 / 60.0, 1);   // paused: a second of the clock
            Assert.True((cam.Place - new Vec3(1, 0, 0)).Length < 1e-3);
            Assert.True(Math.Abs(cam.Yaw) < 1e-3);
            cam.Step(new Vec3(5, 2, 0), Quat.Identity, -3, 1 / 60.0, 1);   // the run started again elsewhere
            Assert.True((cam.Place - new Vec3(5, 2, 0)).Length < 1e-3);
        }
    }
}
