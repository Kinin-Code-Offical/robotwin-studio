using System.Linq;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sifir-ucu] A circuit drawn without a ground sign is measured from its supply's minus, whatever else in it has a minus of its own.</summary>
    public class ZeroVoltTests
    {
        [Theory]
        [InlineData("bat-9v", "+", "-")]
        [InlineData("bat-aa", "+", "-")]
        public void WithoutAGroundTheSuppliesMinusIsZero(string supply, string plus, string minus)
        {
            // battery, resistor, electrolytic capacitor, resistor in a ring: the capacitor's minus is not the battery's
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var cap = sch.AddPart(lib, "ecap-10u", new GridPoint(0, 0));
            var bat = sch.AddPart(lib, supply, new GridPoint(40, 0));
            var r1 = sch.AddPart(lib, "resistor", new GridPoint(80, 0));
            var r2 = sch.AddPart(lib, "resistor", new GridPoint(120, 0));
            void Join(string name, params (SchematicPart Part, string Pin)[] pins)
            {
                foreach (var (part, pin) in pins)
                {
                    var p = lib.Get(part.PartId).FindPin(pin)!;
                    sch.Labels.Add(new NetLabel { Name = name, Position = part.Transform(p.X, p.Y) });
                }
            }

            Join("ust", (bat, plus), (r1, "A"));
            Join("arti", (r1, "B"), (cap, "+"));
            Join("ara", (cap, "-"), (r2, "A"));
            Join("yan", (r2, "B"), (bat, minus));
            var compiled = CircuitCompiler.Compile(sch, lib);
            Assert.Equal(0, compiled.NodeByNet["yan"]);
            Assert.NotEqual(0, compiled.NodeByNet["ara"]);
            Assert.Contains(compiled.Warnings, w => w.Contains("'yan'"));
        }
    }
}
