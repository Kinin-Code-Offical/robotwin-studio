using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d15-9] A camera's lens blurs what is out of focus, by the thin-lens law, from the depth it sees.</summary>
    public class CameraDepthOfFieldTests
    {
        private static CameraPipeline Ov2640() => new CameraPipeline(CameraModels.Find("OV2640"));

        [Fact]
        public void APointInFocusIsSharpAndTheHyperfocalDistanceKeepsTwoPixels()
        {
            var p = Ov2640();
            double fov = p.Spec.HorizontalFovDeg;
            int native = p.Spec.NativeWidth;
            double h = p.Hyperfocal(fov);
            // a module of 3.5 mm sensor at f/2 focused for "everything": sharp from about 0.4 m
            Assert.InRange(h, 0.5, 1.5);
            Assert.Equal(0, p.BlurPixels(h, native, fov), 9);
            // by its definition: two of the sensor's pixels at half of it, and towards the far distance
            Assert.Equal(2.0, p.BlurPixels(h / 2, native, fov), 6);
            Assert.Equal(2.0, p.BlurPixels(double.PositiveInfinity, native, fov), 6);
            Assert.True(p.BlurPixels(h * 0.75, native, fov) < 2);
            // a floor 10 cm under it is well out of focus: tens of the sensor's pixels across
            Assert.InRange(p.BlurPixels(0.10, native, fov), 10, 30);
            // a smaller frame of the same sensor: the same blur over fewer pixels
            Assert.Equal(p.BlurPixels(0.10, native, fov) * 320 / native, p.BlurPixels(0.10, 320, fov), 9);
        }

        [Fact]
        public void FocusedNearTheFarIsBlurredAndAWiderApertureBlursMore()
        {
            var p = Ov2640();
            double fov = p.Spec.HorizontalFovDeg;
            p.FocusDistance = 0.10;
            Assert.Equal(0, p.BlurPixels(0.10, 640, fov), 9);
            double far = p.BlurPixels(2.0, 640, fov);
            Assert.True(far > 2, $"far {far}");
            p.Aperture = 1.0;
            Assert.Equal(far * 2, p.BlurPixels(2.0, 640, fov), 6);   // half the f-number, twice the blur circle
        }

        [Fact]
        public void TheNearHalfOfAFrameBlursAndTheFarHalfStaysSharp()
        {
            var p = Ov2640();
            int w = 160, h = 120;
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte v = (byte)(((x / 4 + y / 4) & 1) == 0 ? 30 : 220);   // a 4-pixel checkerboard
                    int i = (y * w + x) * 4;
                    px[i] = px[i + 1] = px[i + 2] = v;
                    px[i + 3] = 255;
                }

            // the left half 6 cm away (far out of focus), the right half 5 m away (in the hyperfocal range)
            var metres = new float[32 * 24];
            for (int j = 0; j < 24; j++)
                for (int i = 0; i < 32; i++) metres[j * 32 + i] = i < 16 ? 0.06f : 5f;
            double before = Spread(px, w, h, 10, 50), beforeFar = Spread(px, w, h, 110, 150);
            p.DepthOfField(px, w, h, new DepthGrid(32, 24, metres), p.Spec.HorizontalFovDeg);
            double after = Spread(px, w, h, 10, 50), afterFar = Spread(px, w, h, 110, 150);
            Assert.True(after < before * 0.4, $"near {before:F1} -> {after:F1}");
            Assert.Equal(beforeFar, afterFar, 6);   // under a pixel's blur: untouched
        }

        // how much the grey levels vary over columns [x0, x1) of the middle rows
        private static double Spread(byte[] px, int w, int h, int x0, int x1)
        {
            var values = Enumerable.Range(h / 4, h / 2).SelectMany(y => Enumerable.Range(x0, x1 - x0).Select(x => (double)px[(y * w + x) * 4 + 1])).ToList();
            double mean = values.Average();
            return Math.Sqrt(values.Average(v => (v - mean) * (v - mean)));
        }

        [Fact]
        public void ACameraLookingDownSeesTheFloorAtItsHeight()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var cam = w.AddComponent(lib, "cam-ov2640", new WorldPose { Z = 0.10, Pitch = 90 });   // pitched to look straight down
            var wc = WorldCompiler.Compile(w, lib);
            var sensing = WorldSensing.Build(w, wc, null);
            var unit = sensing.Cameras.Single();
            var depth = sensing.CameraDepth(unit, 320, 240);
            Assert.Equal(32 * 24, depth.Metres.Length);
            double lensHeight = sensing.CameraFrame(unit).Position.Z;
            // every ray meets the floor; along the optical axis each is the lens's height, wherever it points in the frame
            Assert.All(depth.Metres, m => Assert.Equal(lensHeight, m, 4));
        }
    }
}
