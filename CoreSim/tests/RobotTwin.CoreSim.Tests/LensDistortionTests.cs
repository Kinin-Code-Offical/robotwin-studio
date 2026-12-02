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
