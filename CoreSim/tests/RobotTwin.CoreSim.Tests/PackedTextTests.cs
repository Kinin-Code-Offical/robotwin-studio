using System;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[gecmis-bellek] An undo step's text is packed beside the caller and comes back letter for letter.</summary>
    public class PackedTextTests
    {
        private readonly ITestOutputHelper _out;

        public PackedTextTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ATextComesBackAsItWasBeforeAndAfterItIsPacked()
        {
            var r = new Random(1);
            foreach (int n in new[] { 0, 1, 2000, 2048, 70_000, 900_000 })
            {
                var s = new StringBuilder();
                while (s.Length < n) s.Append("{\"ad\":\"Şase ğüı 🔧\",\"x\":").Append(r.NextDouble().ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("}\r\n");
                string text = s.ToString();
                var packed = new PackedText(text);
                Assert.Equal(text, packed.Text);   // asked for at once, whether it is packed yet or not
                packed.Packing.Wait();
                Assert.Equal(text, packed.Text);
                Assert.Equal(text, packed.Text);   // more than once
                if (n > 2048) Assert.True(packed.Bytes * 3 < 2L * text.Length, $"{packed.Bytes} bytes for {text.Length} letters");
            }
        }

        [Fact]
        public void AWorldsStepIsSmallAndPutsItBack()
        {
            var w = new WorldDocument();
            for (int i = 0; i < 300; i++) w.AddBody("box", 0.1, 0.1, 0.1 + 0.001 * i, new WorldPose { X = 0.2 * i });
            string before = w.ToJson();
            var step = new WorldDocument.Snapshot(w);
            w.Objects.RemoveRange(10, 200);
            w.Objects[0].Name = "changed";
            Assert.True(System.Threading.SpinWait.SpinUntil(() => step.Bytes * 5 < 2L * before.Length, 120_000), $"{step.Bytes} bytes for {before.Length} letters");
            _out.WriteLine($"{2L * before.Length / 1024} KB → {step.Bytes / 1024} KB");
            step.RestoreInto(w);
            Assert.Equal(before, w.ToJson());
        }
    }
}
