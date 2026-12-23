using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d11-8] A lens's distortion (Brown–Conrady) and the picture warped through it.</summary>
    public class LensDistortionTests
    {
        [Fact]
        public void UndistortingUndoesTheLensAcrossTheFrame()
        {
            var lens = new LensDistortion(-0.28, 0.07, 0.001, -0.0005);
            for (double x = -0.9; x <= 0.9; x += 0.15)
                for (double y = -0.7; y <= 0.7; y += 0.14)
                {
                    var (dx, dy) = lens.Distort(x, y);
                    var (ux, uy) = lens.Undistort(dx, dy);
                    Assert.Equal(x, ux, 9);
                    Assert.Equal(y, uy, 9);
                }
        }

        [Fact]
        public void ABarrelLensBowsAStraightLineAndSeesFurtherAtTheCorners()
        {
            // a vertical white line 3/8 of the way across a black 64 x 48 picture, f = 40 px
            const int w = 64, h = 48;
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int o = (y * w + 16) * 4;
                px[o] = px[o + 1] = px[o + 2] = px[o + 3] = 255;
            }

            CameraPipeline.Warp(px, w, h, 40, new LensDistortion(-0.3));
            int Brightest(int y)
            {
                int best = 0, at = 0;
                for (int x = 0; x < w; x++)
                    if (px[(y * w + x) * 4] > best)
                    {
                        best = px[(y * w + x) * 4];
                        at = x;
                    }

                return at;
            }

            // barrel: the line bows outwards in the middle, so it stands nearer the edge at mid height than at the top
            Assert.True(Brightest(h / 2) < Brightest(1), $"middle {Brightest(h / 2)}, top {Brightest(1)}");
            // a pinhole point at the edge comes in: the lens's frame sees past the pinhole's
            var (ex, _) = new LensDistortion(-0.3).Undistort(0.8, 0);
            Assert.True(ex > 0.8);
        }

        /// <summary>[mercek-coz] Whatever the numbers of a lens that takes the whole picture, up to 120° wide: a pixel's way out through it comes back to the pixel.</summary>
        [Fact]
        public void EveryLensThatTakesThePictureIsUndone()
        {
            var r = new Random(11);
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            int looked = 0;
            for (int i = 0; i < 40000; i++)
            {
                double half = Math.Tan(U(30, 120) * Math.PI / 360), corner = half * 1.25, k1 = U(-0.4, 0.3), k2 = U(-0.05, 0.2);
                // it rises all the way to the corner of a 4:3 picture
                double q = 0, taken = 0;
                bool rises = true;
                for (; taken < corner && rises; q += 0.01)
                {
                    taken = q * (1 + k1 * q * q + k2 * q * q * q * q);
                    rises = 1 + 3 * k1 * q * q + 5 * k2 * q * q * q * q > 0.05;
                }

                if (!rises) continue;
                var lens = new LensDistortion(k1, k2, U(-0.005, 0.005), U(-0.005, 0.005));
                double x = half * U(-1, 1), y = 0.75 * half * U(-1, 1);
                Assert.True(lens.TryUndistort(x, y, out double ux, out double uy), k1 + ", " + k2 + " at " + x + ", " + y);
                var (bx, by) = lens.Distort(ux, uy);
                Assert.True(Math.Abs(bx - x) < 1e-9 && Math.Abs(by - y) < 1e-9, k1 + ", " + k2 + " at " + x + ", " + y + " comes back to " + bx + ", " + by);
                looked++;
            }

            Assert.True(looked > 20000, looked + " lenses");
        }

        /// <summary>[mercek-coz] A strong barrel bends the world into a circle (r = 0.703 for k1 = −0.3): a picture reaching past it is dark there.</summary>
        [Fact]
        public void PastTheLenssCircleThereIsNoLight()
        {
            var runner = new WorldRunner(new WorldDocument(), new RunnerOptions());
            var lens = new LensDistortion(-0.3);
            JsonObject Look(CameraOutput output) =>
                RayCamera.Render(runner, new Vec3(0, 0, 2), Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2), 80, 60, 100, 50, output, null, "c", lens: lens);   // straight down on the floor
            var depth = Convert.FromBase64String((string)Look(CameraOutput.Depth)["data"]!);
            var colour = Convert.FromBase64String((string)Look(CameraOutput.Rgb)["data"]!);
            double f = 40 / Math.Tan(50 * Math.PI / 180);
            int dark = 0;
            for (int v = 0; v < 60; v++)
                for (int u = 0; u < 80; u++)
                {
                    double x = (u + 0.5 - 40) / f, y = (v + 0.5 - 30) / f;
                    bool lit = Math.Sqrt(x * x + y * y) < 2.0 / 3 / Math.Sqrt(0.9);
                    float d = BitConverter.ToSingle(depth, 4 * (v * 80 + u));
                    Assert.True(lit ? Math.Abs(d - 2) < 1e-5 : float.IsPositiveInfinity(d), "pixel " + u + ", " + v + ": " + d);
                    Assert.Equal(lit, colour[3 * (v * 80 + u)] > 0);
                    if (!lit) dark++;
                }

            Assert.InRange(dark, 2000, 3500);
        }

        [Fact]
        public void AHeadlessCameraMovingDuringItsExposureBlursAndOneStillDoesNot()
        {
            var w = new WorldDocument();
            var carrier = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.3 });
            var post = w.AddBody("box", 0.04, 0.04, 0.6, new WorldPose { X = 0.5 });
            post.IsStatic = true;
            post.Color = "#FFFFFF";
            var r = new WorldRunner(w, new RunnerOptions());
            JsonObject Cam(string name, double ms) => new JsonObject { ["width"] = 48, ["height"] = 32, ["fov_deg"] = 60, ["exposure_ms"] = ms };
            r.Sensors.Add(new SensorSpec { Name = "sharp", Type = "camera", Object = carrier.Id, Offset = new Vec3(0.03, 0, 0), Params = Cam("sharp", 0) });
            r.Sensors.Add(new SensorSpec { Name = "blur", Type = "camera", Object = carrier.Id, Offset = new Vec3(0.03, 0, 0), Params = Cam("blur", 40) });
            byte[] Px(string name) => Convert.FromBase64String((string)r.Sensors.Read(name)["data"]!);
            // standing still, the open shutter changes nothing
            Assert.Equal(Px("sharp"), Px("blur"));
            // sweeping sideways at 3 m/s, 40 ms smear the post over 12 cm: the edges soften
            r.SetVelocity(carrier.Id, new Vec3(0, 3, 0), null);
            var sharp = Px("sharp");
            var blur = Px("blur");
            Assert.NotEqual(sharp, blur);
            int Levels(byte[] px) => px.Distinct().Count();
            Assert.True(Levels(blur) > Levels(sharp), $"levels {Levels(sharp)} -> {Levels(blur)}");
        }
    }
}
