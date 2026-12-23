using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ornek-dil] A ready PLC program put into English (Industrial/StEnglish.cs) is the same program.</summary>
    public class EnglishProgramTests
    {
        public static IEnumerable<object[]> Programs => new[]
        {
            new object[] { nameof(CellParts.PlcExample), CellParts.PlcExample },
            new object[] { nameof(FactoryCell.LineProgram), FactoryCell.LineProgram },
            new object[] { nameof(WorldExamples.HydraulicPressProgram), WorldExamples.HydraulicPressProgram }
        };

        [Theory]
        [MemberData(nameof(Programs))]
        public void ItRunsAsTheTurkishOne(string name, string source)
        {
            string english = StEnglish.Of(source, c => "x " + c.Length);
            var a = StProgram.Compile(source, out var told);
            Assert.True(a != null, name + ": " + string.Join("; ", told));
            var b = StProgram.Compile(english, out told);
            Assert.True(b != null, name + ": " + string.Join("; ", told) + Environment.NewLine + english);

            var random = new Random(7);
            for (int scan = 0; scan < 4000; scan++)
            {
                if (scan % 25 == 0)
                    for (int i = 0; i < 4; i++) a!.Inputs[i] = b!.Inputs[i] = random.Next(2) == 1;
                Assert.Equal(a!.Scan(10), b!.Scan(10));
                Assert.Equal(a.Outputs, b.Outputs);
                Assert.Equal(a.Memory, b.Memory);
            }

            Assert.True(a!.Outputs.Any(q => q) || a.Memory.Any(m => m != 0), "the inputs made it do something");
        }

        [Theory]
        [MemberData(nameof(Programs))]
        public void NoNameStaysTurkish(string name, string source)
        {
            string code = Regex.Replace(source, @"\(\*.*?\*\)", string.Empty, RegexOptions.Singleline);
            string english = Regex.Replace(StEnglish.Of(source, c => c), @"\(\*.*?\*\)", string.Empty, RegexOptions.Singleline);
            string declared = code.Substring(code.IndexOf("VAR", StringComparison.Ordinal), code.IndexOf("END_VAR", StringComparison.Ordinal) - code.IndexOf("VAR", StringComparison.Ordinal));
            var names = Regex.Matches(declared, @"^\s+(\w+)[ :]", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Where(n => n != "T1").ToList();
            Assert.True(names.Count >= 7, $"{name}: {names.Count} variables found");
            Assert.All(names, n => Assert.DoesNotMatch(@"\b" + n + @"\b", english));
            Assert.Equal(names.Count, names.Select(n => StEnglish.Of(n, c => c)).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }
}
