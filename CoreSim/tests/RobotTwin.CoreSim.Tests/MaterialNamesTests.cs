using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [malzeme-adi] A material is one by any of its spellings, in every table it is looked up in: its strength and heat, its weight, its
    /// surface, how it conducts. A name one table took and another did not made a part of copper PLA in that other's eyes.
    /// </summary>
    public class MaterialNamesTests
    {
        private readonly ITestOutputHelper _out;

        public MaterialNamesTests(ITestOutputHelper output) => _out = output;

        private static readonly Dictionary<string, string[]> English = new Dictionary<string, string[]>
        {
            ["ALÜMİNYUM"] = new[] { "aluminium", "aluminum" }, ["ÇELİK"] = new[] { "steel" }, ["AHŞAP"] = new[] { "wood" }, ["KAUÇUK"] = new[] { "rubber" }, ["BAKIR"] = new[] { "copper" },
            ["POM"] = new[] { "acetal", "delrin" }, ["PİRİNÇ"] = new[] { "brass" }, ["ÇİNKO"] = new[] { "zinc", "zamak" }, ["KARBON"] = new[] { "carbon", "carbon fibre" }, ["KURŞUN"] = new[] { "lead" },
            ["AKRİLİK"] = new[] { "acrylic", "pmma" }, ["CAM"] = new[] { "glass" }, ["KARTON"] = new[] { "paper", "cardboard", "kağıt" }, ["KONTRPLAK"] = new[] { "plywood" }, ["PP"] = new[] { "polypropylene" },
            ["NAYLON"] = new[] { "nylon" }, ["PTFE"] = new[] { "teflon" }, ["KÖPÜK"] = new[] { "foam" }, ["BETON"] = new[] { "concrete" }, ["SERAMİK"] = new[] { "ceramic", "tile" },
        };

        /// <summary>As people write it: small, capitalised, without Turkish letters, in English.</summary>
        private static IEnumerable<string> Ways(string name)
        {
            string Small(string s) => string.Concat(s.Select(c => c == 'İ' ? 'i' : c == 'I' ? 'ı' : char.ToLowerInvariant(c)));
            string Capital(string s) => (s[0] == 'i' ? "İ" : char.ToUpperInvariant(s[0]).ToString()) + s.Substring(1);
            string Plain(string s) => string.Concat(s.Select(c => c switch { 'İ' => 'I', 'Ş' => 'S', 'Ç' => 'C', 'Ü' => 'U', 'Ö' => 'O', _ => c }));
            var ways = new List<string> { Small(name), Capital(Small(name)), name.ToLowerInvariant(), Plain(name), Plain(name).ToLowerInvariant(), " " + name + " " };
            if (English.TryGetValue(name, out var more))
                foreach (var e in more) ways.AddRange(new[] { e, e.ToUpperInvariant(), Capital(e) });
            return ways.Distinct();
        }

        [Fact]
        public void EverySpellingIsTheSameMaterialInEveryTable()
        {
            int tried = 0;
            var wrong = new List<string>();
            foreach (var name in StructuralMaterial.Names)
                foreach (var way in Ways(name))
                {
                    tried++;
                    void Same<T>(string what, Func<string, T> of)
                    {
                        if (!Equals(of(way), of(name))) wrong.Add($"\"{way}\" for {name}: {what} {of(way)}, not {of(name)}");
                    }

                    Same("strength of", m => StructuralMaterial.For(m).Name);
                    Same("known", StructuralMaterial.IsKnown);
                    Same("weighs", MechatronicSystem.DensityOf);
                    Same("printed", MechatronicSystem.IsPrinted);
                    Same("conducts", WorldPhysics.ElectricalConductivity);
                    Same("touches as", Materials.Canonical);
                    Same("surface", ObjectMaterial.SurfaceOf);
                    Same("breaks", CrackSurface.KindOf);
                    Same("loss", StructuralMaterial.LossFactorOf);
                }

            _out.WriteLine($"{tried} spellings of {StructuralMaterial.Names.Count()} materials; {wrong.Count} taken for something else");
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        }

        /// <summary>The structure's table and the weights' are one material's: within 2 %.</summary>
        [Fact]
        public void AMaterialsWeightIsItsStructuresDensity()
        {
            foreach (var name in StructuralMaterial.Names) Assert.InRange(MechatronicSystem.DensityOf(name) / StructuralMaterial.For(name).Density, 0.98, 1.02);
        }

        /// <summary>What an API's user names is what the part weighs: a 10 mm cube of it, also of what only the surfaces' table knows.</summary>
        [Theory]
        [InlineData("Bakır", 8960)]
        [InlineData("pmma", 1180)]
        [InlineData("Alüminyum", 2700)]
        [InlineData("concrete", 2400)]
        [InlineData("buz", 917)]
        [InlineData("teflon", 2200)]
        public void APartWeighsWhatItsMaterialDoes(string material, double density)
        {
            var w = new WorldDocument();
            var cube = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { Z = 1 }, material);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            Assert.InRange(p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, cube)).Mass / (density * 1e-6), 0.99, 1.01);
        }
    }
}
