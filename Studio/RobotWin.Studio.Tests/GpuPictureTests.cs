using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Compute;
using RobotWin.Studio.Render;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [bas-gpu] The realistic headless picture with its sky's rays on the card (Automation/SkyRaysGpu.cs) is the CPU's picture: part models, bodies of
    /// every shape, glass, printed labels, a cloth and flexible bodies, lamps, steam. A channel differs by less than half of 255 on average, and fewer than 2 points
    /// in 1000 by more than 8 (in single precision a ray along an edge may take the other side). The same card draws the same picture again, bit for bit.
    /// </summary>
    [Collection("Gpu")]   // the core's GPU provider is one for the whole process: the tests that set it run one after another
    public class GpuPictureTests
    {
        private static JsonObject Ok(ApiSession s, string method, JsonObject p)
        {
            var r = JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!.AsObject();
        }

        [Theory]
        [InlineData("factory-cell")]
        [InlineData("displays")]
        [InlineData("lights")]
        [InlineData("su-bardagi")]
        [InlineData("buhar-kapak")]
        [InlineData("esnek-govdeler")]
        [InlineData("kagit-dusurme")]
        public void TheCardsPictureIsTheCpusPicture(string example)
        {
            if (!OperatingSystem.IsWindows()) return;
            using (var probe = GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true))
            {
                if (probe == null) return;   // no Direct3D 11 here: nothing to compare
            }

            var before = (GpuCompute.Provider, GpuCompute.Preference);
            GpuCompute.Provider = () => GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true);
            GpuCompute.Preference = ComputeDevice.Auto;
            try
            {
                using var s = new ApiSession();
                Ok(s, "world.load", new JsonObject { ["example"] = example, ["world"] = true });
                Ok(s, "sim.step", new JsonObject { ["dt"] = 0.1 });
                foreach (var view in new[] { "iso", "front" })
                {
                    (byte[] Data, string Device) Draw(string device)
                    {
                        var r = Ok(s, "render.frame", new JsonObject { ["view"] = view, ["width"] = 256, ["height"] = 144, ["device"] = device });
                        return (Convert.FromBase64String((string)r["data"]!), (string)r["device"]!);
                    }

                    var cpu = Draw("cpu");
                    var card = Draw("gpu");
                    Assert.Equal("cpu", cpu.Device);
                    Assert.NotEqual("cpu", card.Device);
                    double apart = 0;
                    int far = 0;
                    for (int i = 0; i < cpu.Data.Length; i += 3)
                    {
                        int most = 0;
                        for (int c = 0; c < 3; c++)
                        {
                            int d = Math.Abs(cpu.Data[i + c] - card.Data[i + c]);
                            apart += d;
                            most = Math.Max(most, d);
                        }

                        if (most > 8) far++;
                    }

                    Assert.True(apart / cpu.Data.Length < 0.5 && far < cpu.Data.Length / 3 / 500, $"{example}, {view}: {apart / cpu.Data.Length:F3} of 255 apart on average, {far} of {cpu.Data.Length / 3} points by more than 8");
                    Assert.Equal(card.Data, Draw("gpu").Data);
                }
            }
            finally
            {
                (GpuCompute.Provider, GpuCompute.Preference) = before;
            }
        }
    }
}
