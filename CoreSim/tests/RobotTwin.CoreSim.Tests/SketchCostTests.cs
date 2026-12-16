using System.Linq;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d8-2-2] The fast mode's estimate knows a float from an integer, and a double, which the chip has no unit for.</summary>
    public class SketchCostTests
    {
        private static int Of(string line, string declared = "") =>
            SketchCost.Of(line.ToCharArray(), 0, line.Length, SketchCost.Floats((declared + "\n" + line).ToCharArray()));

        [Fact]
        public void TheSketchsFloatsAreFoundWhereTheyAreDeclared()
        {
            var floats = SketchCost.Floats((
                "static float re[256], im[256];\nfloat gain(int n, float x, const double& d, int k) { return (float)n; }\n"
                + "void f() { float ang = -2.0f / len, wr = cosf(ang, 1), wi = sinf(ang); double sum = 0; std::vector<float> v; int i; }").ToCharArray());
            Assert.Equal(new[] { "ang", "d", "gain", "im", "re", "sum", "wi", "wr", "x" }, floats.Keys.OrderBy(x => x, System.StringComparer.Ordinal));
            Assert.Equal(new[] { "d", "sum" }, floats.Where(x => x.Value).Select(x => x.Key).OrderBy(x => x, System.StringComparer.Ordinal));
        }

        [Fact]
        public void AFloatCostsItsWaitAndADoubleItsRoutine()
        {
            int ints = Of("c = a * b;"), floats = Of("c = a * b;", "float a, b, c;"), doubles = Of("c = a * b;", "double a, b, c;");
            Assert.Equal(ints + 3, floats);
            Assert.Equal(ints + 75, doubles);
            Assert.InRange(Of("c = a[i + 1] * b;", "float a[9], c; double b;") - doubles, 0, 3);   // one double makes the product one; its index stays an integer's
            Assert.True(Of("c = a / b;", "float a, b, c;") > 40);
            Assert.Equal(Of("i++;"), Of("x++;", "float y;"));
            Assert.True(Of("y = x * 0.5;", "float x, y;") > Of("y = x * 0.5f;", "float x, y;") + 50);   // 0.5 is a double, so the product is
        }

        [Fact]
        public void ASortCostsByHowManyThingsItSorts()
        {
            int ten = Of("qsort(v, 10, sizeof(v[0]), cmp);"), many = Of("qsort(v, 2000, sizeof(v[0]), cmp);"), unknown = Of("qsort(v, n, sizeof(v[0]), cmp);");
            Assert.InRange(ten, 1000, 2500);
            Assert.InRange(many, 850_000, 1_000_000);   // the chip's build: 957 000 cycles for 2000, the filling and the hash with it
            Assert.InRange(unknown, 25_000, 32_000);
        }
    }
}
