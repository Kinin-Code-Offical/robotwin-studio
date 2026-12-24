using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [fmi] An FMU made into a part of the library: a pin for each input (left) and output (right), a REF pin the
    /// voltages are measured from and driven against, a parameter for each of the FMU's parameters (its start value) and
    /// the communication step. The FMU's file travels inside the part, so a project using it opens anywhere.
    /// </summary>
    public static class FmuImport
    {
        public const string ReferencePin = "REF";
        public const string StepParameter = "fmu.step";

        /// <summary>The pins an FMU's part has: its numeric inputs and outputs, then REF.</summary>
        public static IReadOnlyList<string> Ports(FmuDescription d) => Pins(d, out string reference).Select(p => p.Name).Append(reference).ToList();

        /// <summary>
        /// [fmu-pin] Each signal's pin. Pins are told apart whatever their case, an FMU's variables by it: an input called "ref" was the
        /// reference pin itself, and read 0 V. The reference pin makes way for a signal.
        /// </summary>
        private static List<(FmuVariable Var, string Name)> Pins(FmuDescription d, out string reference)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pins = d.Inputs.Concat(d.Outputs).Where(Numeric).Select(v => (v, Free(v.Name, taken))).ToList();
            reference = Free(ReferencePin, taken);
            return pins;
        }

        /// <summary>[fmu-pin] Each numeric parameter's key in the part, told apart the same way ("k" and "K" were one).</summary>
        private static List<(FmuVariable Var, string Name)> Keys(FmuDescription d)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StepParameter };
            return d.Parameters.Where(Numeric).Select(v => (v, Free(v.Name, taken))).ToList();
        }

        /// <summary>The name, or with a number where it is taken.</summary>
        private static string Free(string name, HashSet<string> taken)
        {
            string free = name;
            for (int k = 2; !taken.Add(free); k++) free = name + "_" + k.ToString(CultureInfo.InvariantCulture);
            return free;
        }

        private static bool Numeric(FmuVariable v) => v.Type != FmuType.String;

        /// <summary>A library part from an FMU file's bytes; refuses an FMU this computer cannot run as co-simulation.</summary>
        public static CustomPart ToCustomPart(byte[] fmuBytes)
        {
            var fmu = FmuArchive.Open(fmuBytes);
            var d = fmu.Description;
            if (d.BinaryId.Length == 0)
                throw new NotSupportedException($"{d.ModelName}: FMU'nun ne ortak benzetim ne model değişimi arabirimi var.");
            if (fmu.BinaryPath == null && fmu.BinaryFor(System.Runtime.InteropServices.Architecture.X64) == null)   // [kurulum-arm64] x64 runs in the x64 host on ARM64
                throw new NotSupportedException($"{d.ModelName}: FMU'da {FmuLibrary.X64Platform(d.IsFmi3)} ikilisi yok (binaries/{FmuLibrary.X64Platform(d.IsFmi3)}/{d.BinaryId}{FmuLibrary.Extension}).");
            if (!d.Inputs.Concat(d.Outputs).Any(Numeric))
                throw new NotSupportedException($"{d.ModelName}: FMU'nun sayısal girişi ya da çıkışı yok; devreye bağlanacak bir şey yok.");

            var model = new UserModel { Kind = UserModelKind.Fmu, FmuData = Convert.ToBase64String(fmuBytes) };
            var spec = new UserPartSpec { RefPrefix = "U", Symbol = UserSymbolStyle.Box, BodyLabel = d.ModelName, Model = model, Source = $"FMI {d.FmiVersion} FMU" + (d.UsesModelExchange ? " (model exchange)" : "") };
            int pad = 1;
            void Pin(string name, PinElectricalType type, PinSide side, string description)
            {
                spec.Pins.Add(new UserPin { Name = name, Pad = (pad++).ToString(CultureInfo.InvariantCulture), Type = type, Side = side, Description = description });
                model.PinMap[name] = name;
            }

            string Info(FmuVariable v) => string.Join(", ", new[] { v.Description, v.Unit.Length > 0 ? "birim " + v.Unit : string.Empty, v.Type.ToString() }.Where(x => x.Length > 0));
            var signals = Pins(d, out string reference);
            foreach (var (v, name) in signals)
                Pin(name, v.Causality == FmuCausality.Input ? PinElectricalType.Input : PinElectricalType.Output, v.Causality == FmuCausality.Input ? PinSide.Left : PinSide.Right, Info(v));
            Pin(reference, PinElectricalType.PowerIn, PinSide.Left, "Gerilimlerin ölçüldüğü ve sürüldüğü referans (çoğunlukla GND)");

            foreach (var (v, key) in Keys(d))
            {
                spec.Parameters.Add(new UserParameter
                {
                    Key = key,
                    Label = v.Name,
                    Value = v.Start?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,   // none, or no number ("INF"): the FMU's own stays
                    Unit = v.Unit,
                    Description = v.Description
                });
            }

            spec.Parameters.Add(new UserParameter
            {
                Key = StepParameter,
                Label = "İletişim adımı",
                Value = (d.DefaultStep is double step && step > 0 ? step : 1e-3).ToString("R", CultureInfo.InvariantCulture),
                Unit = "s",
                Description = "Devre ile FMU'nun buluştuğu aralık: girişler verilir, FMU kendi çözücüsüyle bu kadar ilerler, çıkışlar bir sonrakine kadar tutulur."
            });

            string id = "fmu-" + Slug(d.ModelName) + "-" + Hash(fmuBytes);
            int inputs = d.Inputs.Count(Numeric), outputs = d.Outputs.Count(Numeric);
            return new CustomPart
            {
                Id = id,
                BasePartId = id,
                Name = d.ModelName + " (FMU)",
                Category = "FMU",
                Description = (d.Description.Length > 0 ? d.Description + " · " : string.Empty) + $"FMI {d.FmiVersion} {(d.UsesModelExchange ? "model değişimi" : "ortak benzetim")}, {inputs} giriş, {outputs} çıkış" + (d.GenerationTool.Length > 0 ? ", " + d.GenerationTool : string.Empty),
                Author = d.Author,
                Definition = spec
            };
        }

        /// <summary>The part's electrical model: the FMU instance for this placement, its pins, its parameters.</summary>
        public static void Build(PartBuildContext ctx, FmuArchive fmu, Func<string, int> pin)
        {
            var d = fmu.Description;
            var parameters = new Dictionary<string, double>();
            foreach (var (v, key) in Keys(d))
                if (ctx.Text(key).Length > 0) parameters[v.Name] = ctx.Num(key, v.Start ?? 0);
            double step = ctx.Num(StepParameter, 0);
            if (step > 0) FmuBlock.Checked(ctx.RefDes, step);   // before its process is started
            var pins = Pins(d, out string reference);
            var block = new FmuBlock(ctx.RefDes, FmuInstance.OpenForCircuit(fmu, ctx.RefDes), pin(reference),
                pins.Where(p => p.Var.Causality == FmuCausality.Input).Select(p => (p.Var, pin(p.Name))),
                pins.Where(p => p.Var.Causality == FmuCausality.Output).Select(p => (p.Var, pin(p.Name))),
                parameters);
            if (step > 0) block.CommunicationStep = step;
            ctx.Add(block);
        }

        private static string Slug(string name)
        {
            var chars = name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) && ch < 128 ? ch : '-').ToArray();
            string s = new string(chars).Trim('-');
            while (s.Contains("--")) s = s.Replace("--", "-");
            return s.Length == 0 ? "model" : s.Length > 32 ? s.Substring(0, 32) : s;
        }

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(bytes).Take(4).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }
    }
}
