using System;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [ornek-dili] A ready-made world, vehicle or circuit put into another language: its title, the names of its parts, its
    /// boards and its nets, the comments and messages of its sketches, a robot arm's and a PLC's program each by its own rules.
    /// They are written in Turkish; from then on the texts are the document's own data and are saved with it. The keys of the
    /// engine (a material, a parameter's choice) stay as they are.
    /// </summary>
    public static class ExampleText
    {
        private static readonly Regex Numbered = new Regex(@"^(.*\S) ([0-9]+)$", RegexOptions.CultureInvariant);
        private static readonly Regex Aside = new Regex(@"^(.*\S)( \([^()]+\))$", RegexOptions.CultureInvariant);

        /// <summary>A world put into English out of the core's own pack.</summary>
        internal static WorldDocument InEnglish(WorldDocument world)
        {
            Translate(world, CatalogueEnglish.Of, SketchInEnglish);
            return world;
        }

        /// <summary>A circuit or a vehicle put into English out of the core's own pack.</summary>
        internal static Schematic InEnglish(Schematic circuit)
        {
            Translate(circuit, CatalogueEnglish.Of, SketchInEnglish);
            return circuit;
        }

        /// <summary>Puts a ready-made world into a language: <paramref name="text"/> gives a text in it, <paramref name="sketch"/> a sketch's source.</summary>
        public static void Translate(WorldDocument world, Func<string, string> text, Func<string, string> sketch)
        {
            world.Title = Say(world.Title, text);
            world.Description = Say(world.Description, text);
            foreach (var o in world.Objects)
            {
                o.Name = Say(o.Name, text);
                if (o.MeshName != null) o.MeshName = Say(o.MeshName, text);
                if (o.Firmware is { } fw) fw.Source = sketch(fw.Source);
                Program(o, text);
            }

            foreach (var d in world.Designs)
            {
                d.Name = Say(d.Name, text);
                d.Package.Info.Title = Say(d.Package.Info.Title, text);
                foreach (var key in d.Package.Info.Summary.Keys.ToArray()) d.Package.Info.Summary[key] = Say(d.Package.Info.Summary[key], text);
                Translate(d.Package.Schematic, text, sketch);
            }

            if (world.Environment is { } place)
            {
                place.Name = Say(place.Name, text);
                if (place.Sensing?.Tapes is { } tapes) foreach (var tape in tapes) tape.Name = Say(tape.Name, text);
            }

            if (world.Sdk is { } sdk)
            {
                foreach (var field in sdk.Fields) field.Name = Say(field.Name, text);
                foreach (var b in sdk.Behaviors)
                {
                    b.Name = Say(b.Name, text);
                    string whole = Say(b.Expression, text);
                    b.Expression = whole == b.Expression ? sketch(b.Expression) : whole;
                }
            }
        }

        /// <summary>Puts a ready-made circuit or vehicle into a language, its net labels with it (each name to one name, so what was one net stays one).</summary>
        public static void Translate(Schematic circuit, Func<string, string> text, Func<string, string> sketch)
        {
            circuit.Title = Say(circuit.Title, text);
            if (!string.IsNullOrEmpty(circuit.MainBoardName)) circuit.MainBoardName = Say(circuit.MainBoardName!, text);
            foreach (var p in circuit.Parts.Where(p => !string.IsNullOrEmpty(p.BoardName))) p.BoardName = Say(p.BoardName!, text);
            foreach (var label in circuit.Labels) label.Name = Say(label.Name, text);
            if (circuit.Board is { } board) foreach (var c in board.Components) c.Value = Say(c.Value, text);
        }

        /// <summary>
        /// [ornek-dil] A ready machine's program in the language: a robot's keywords and point names, a PLC's variables, the
        /// comments of both. (A PLC placed without a program runs the one it comes with; that is given to it here.)
        /// </summary>
        public static void Program(WorldObject o, Func<string, string> text)
        {
            o.Parameters.TryGetValue("program", out var program);
            if (o.PartId == CellParts.ArmId && program != null)
            {
                o.Parameters.TryGetValue("points", out var points);
                var (english, englishPoints) = ArmProgram.ToEnglish(program, points ?? string.Empty, text);
                o.Parameters["program"] = english;
                if (points != null) o.Parameters["points"] = englishPoints;
            }
            else if (o.PartId == CellParts.PlcId && !o.Parameters.ContainsKey("language"))
            {
                o.Parameters["program"] = StEnglish.Of(string.IsNullOrWhiteSpace(program) ? CellParts.PlcExample : program!, text);
                if (!o.Parameters.ContainsKey("step_var")) o.Parameters["step_var"] = StEnglish.StepVariable;
            }
        }

        /// <summary>
        /// A text in the language; one with a number put after it ("Duvar 2") is the text's with the number, one with an aside
        /// ("Kanatçık 1 (3 mm kontrplak)") each of the two by itself.
        /// </summary>
        private static string Say(string value, Func<string, string> text)
        {
            if (string.IsNullOrEmpty(value)) return value;
            string said = text(value);
            if (said != value) return said;
            if (Numbered.Match(value) is { Success: true } n) return Say(n.Groups[1].Value, text) + " " + n.Groups[2].Value;
            return Aside.Match(value) is { Success: true } a ? Say(a.Groups[1].Value, text) + text(a.Groups[2].Value) : value;
        }

        /// <summary>A sketch in English: each whole line the pack has (a comment, a printed message) is replaced, nothing else, so code is never touched.</summary>
        private static string SketchInEnglish(string source)
        {
            if (string.IsNullOrEmpty(source)) return source;
            var lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                bool cr = lines[i].EndsWith("\r", StringComparison.Ordinal);
                if (CatalogueEnglish.Line(cr ? lines[i].Substring(0, lines[i].Length - 1) : lines[i]) is { } english) lines[i] = cr ? english + "\r" : english;
            }

            return string.Join("\n", lines);
        }
    }
}
