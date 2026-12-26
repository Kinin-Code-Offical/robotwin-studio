using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [ornek-dil] --selftest: every ready world and circuit opened in English is the same machine. Its PLC and robot programs build (a PLC's
    /// was once read as a robot's and stopped), and no name, program or sketch in it stays Turkish.
    /// </summary>
    internal static class EnglishExamplesSelfTest
    {
        private const string TurkishLetters = "çğıöşüâîûÇĞİÖŞÜ";

        public static string Check()
        {
            string was = Lang.Current;
            var wrong = new List<string>();
            int programs = 0;
            try
            {
                Lang.Load("en");
                foreach (var template in Examples.WorldTemplates.All)
                {
                    var world = template.Build();
                    foreach (string name in world.Objects.Select(o => o.Name).Concat(world.Designs.Select(d => d.Name)).Append(world.Title).Distinct())
                        if (Turkish(name)) wrong.Add($"{template.Id}: \"{name}\"");
                    foreach (var o in world.Objects)
                    {
                        if (o.Firmware?.Source is { } sketch && TurkishLine(sketch) is { } line) wrong.Add($"{template.Id}/{o.Name}: {line}");
                        o.Parameters.TryGetValue("program", out var program);
                        if (string.IsNullOrWhiteSpace(program)) continue;
                        programs++;
                        if (TurkishLine(program) is { } left) wrong.Add($"{template.Id}/{o.Name}: {left}");
                        if (o.PartId == CellParts.PlcId && StProgram.Compile(program, out var errors) == null) wrong.Add($"{template.Id}/{o.Name}: {errors[0].InEnglish()}");
                        if (o.PartId == CellParts.ArmId)
                        {
                            o.Parameters.TryGetValue("points", out var points);
                            wrong.AddRange(ArmProgram.Parse(program, points, CellGeometry.ModelOf(o)).Errors.Select(e => $"{template.Id}/{o.Name}: {e}"));
                        }
                    }
                }

                foreach (var example in Examples.ExampleProjects.All)
                {
                    var circuit = example.Build();
                    foreach (string name in circuit.Labels.Select(l => l.Name).Concat(circuit.Parts.Select(p => p.BoardName ?? string.Empty)).Append(circuit.Title).Distinct())
                        if (Turkish(name)) wrong.Add($"{example.Id}: \"{name}\"");
                }
            }
            finally
            {
                Lang.Load(was);
            }

            if (programs < 4) wrong.Add($"{programs} machine programs seen");
            return string.Join("; ", wrong.Take(12)) + (wrong.Count > 12 ? $"; … {wrong.Count} in all" : string.Empty);
        }

        private static bool Turkish(string text) => text.IndexOfAny(TurkishLetters.ToCharArray()) >= 0;
        private static string? TurkishLine(string text) => text.Split('\n').FirstOrDefault(Turkish)?.Trim();
    }
}
