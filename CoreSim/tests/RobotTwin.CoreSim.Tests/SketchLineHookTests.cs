using System.Linq;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-7] The fast mode's sketches tell the runtime which line they are on (RW_LINE before a statement that starts a line),
    /// so a breakpoint can stop them there; a hook never changes what the code means.
    /// </summary>
    public class SketchLineHookTests
    {
        private readonly Xunit.Abstractions.ITestOutputHelper _out;

        public SketchLineHookTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [kosullu-ayrac] A block opened in both branches of an #ifdef is one block: nothing is put outside the functions after it, the
        /// prototypes are found, and the lines of the block are still hooked.
        /// </summary>
        [Fact]
        public void ABlockOpenedInBothBranchesIsOneBlock()
        {
            const string sketch = "int cs = -1;\nvoid setup() {\n#ifdef OWN_PINS\n  if (!begin(cs)) {\n#else\n  if (!begin(5)) {\n#endif\n    fail();\n    return;\n  }\n  while (!ready()) {\n    wait();\n  }\n}\n"
                + "#if 0\n  if (old) {\n#else\nint after(int v) {\n#endif\n  return v;\n}\nvoid loop() { }\n";
            var result = ArduinoSketchPreprocessor.Process(new[] { new SketchSourceFile("a.ino", sketch) });
            _out.WriteLine(result.Code);
            Assert.Equal(new[] { "setup", "after", "loop" }, result.Functions.Select(f => f.Name).ToArray());
            var lines = result.Code.Split('\n').ToList();
            Assert.Contains(lines, l => l.StartsWith("    RW_LINE_C(", System.StringComparison.Ordinal) && l.EndsWith("fail();", System.StringComparison.Ordinal));
            Assert.Contains(lines, l => l.StartsWith("  RW_LINE_C(", System.StringComparison.Ordinal) && l.EndsWith("return v;", System.StringComparison.Ordinal));
            Assert.Equal("void loop() { }", lines.Last(l => l.Length > 0));
        }

        private const string Sketch =
@"struct Point {
  int x;
  int y;
};
int table[] = {
  1,
  2
};
namespace util {
int twice(int v) {
  return v * 2;
}
}
void setup() {
  Serial.begin(115200);
  for (int i = 0;
       i < 3; i++)
    Serial.println(i);
  if (table[0] > 0)
    table[0]--;
  else
    table[1]++;
  int sum = util::twice(table[0])
            + table[1];
  switch (sum) {
    case 1:
      sum++;
      break;
    default:
      break;
  }
  auto f = [](int v) {
    return v + 1;
  };
  do {
    sum = f(sum);
  } while (sum < 10);
}
void loop() {
  delay(10);
}
";

        private static string[] Lines(string code) => code.Split('\n');

        /// <summary>The sketch's line <paramref name="n"/> (1-based) as the preprocessor wrote it.</summary>
        private static string Line(string code, int n)
        {
            var lines = Lines(code);
            // the generated text keeps each sketch line after its #line directive: find it by its own text
            string original = Sketch.Replace("\r\n", "\n").Split('\n')[n - 1].Trim();
            return lines.First(l => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(l, @"\{ RW_COST\(\d+\); (.*) \}$", "$1"), @" ?RW_COST\(\d+\);", string.Empty).EndsWith(original) && !l.StartsWith("#line"));   // [h-esp32-hesap-zamani] a loop's charge aside
        }

        [Fact]
        public void StatementsGetAHookAndNothingElseDoes()
        {
            string code = ArduinoSketchPreprocessor.Process(new[] { new SketchSourceFile("sketch.ino", Sketch) }).Code;
            _out.WriteLine(string.Join("\n", Lines(code).Where(l => !l.StartsWith("#line"))));
            bool Hooked(int n) => Line(code, n).Contains("RW_LINE_C(" + n + ", ");
            foreach (int n in new[] { 11, 15, 16, 19, 23, 25, 27, 28, 32, 33, 35, 36, 40 })
                Assert.True(Hooked(n), "line " + n + ": a statement");   // in a function, a for's and an if's start, under a case, a lambda, a do
            foreach (int n in new[] { 2, 6, 17, 18, 20, 21, 22, 24, 26, 29, 37 })
                Assert.False(Hooked(n), "line " + n);   // a struct's member, an initializer's element, a for's header, what an if or a for governs without braces, else, an expression's second line, case, default, } while
            Assert.Equal(14, Lines(code).Count(l => l.Contains("RW_LINE_C(")));
        }

        /// <summary>A catch and a do's while are the rest of a statement: a hook before one, on a line of its own, was a sketch that did not compile.</summary>
        [Fact]
        public void TheRestOfATryAndOfADoTakesNoHook()
        {
            const string code = "void loop() {\n  try {\n    work();\n  }\n  catch (int e) {\n    tell(e);\n  }\n  catch (...) {\n  }\n"
                                + "  do {\n    work();\n  }\n  while (busy());\n  do work();\n  while (busy());\n  while (busy());\n  done();\n}\n";
            var written = ArduinoSketchPreprocessor.Process(new[] { new SketchSourceFile("sketch.ino", code) }).Code;
            _out.WriteLine(written);
            var hooked = System.Text.RegularExpressions.Regex.Matches(written, @"RW_LINE_C\((\d+), ").Select(m => int.Parse(m.Groups[1].Value)).ToArray();
            Assert.Equal(new[] { 2, 3, 6, 10, 11, 14, 16, 17 }, hooked);
        }

        [Fact]
        public void ASecondTabsLinesAreItsOwn()
        {
            var code = ArduinoSketchPreprocessor.Process(new[]
            {
                new SketchSourceFile("main.ino", "void setup() {\n  helper();\n}\nvoid loop() {}\n"),
                new SketchSourceFile("helper.ino", "void helper() {\n  delay(1);\n}\n"),
            }).Code;
            Assert.Matches(@"RW_LINE_C\(2, \d+\); helper\(\);", code);
            Assert.Matches(@"RW_LINE_C\(100002, \d+\); delay\(1\);", code);   // file 1, line 2
        }
    }
}
