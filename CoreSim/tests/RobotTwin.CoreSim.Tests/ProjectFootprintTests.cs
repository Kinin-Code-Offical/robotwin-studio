using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[b57-ayak-izi-projede] A project carries the footprints it was drawn with.</summary>
    public class ProjectFootprintTests
    {
        /// <summary>A two-pad footprint of its own; the names differ per test, as the library is shared by all of them.</summary>
        private static Footprint Drawn(string id, double pitch = 9.3, double drill = 1.1) => new Footprint
        {
            Id = id, Description = "elle çizilmiş", Height = 4.2, CourtyardMinX = -2, CourtyardMinY = -2, CourtyardMaxX = pitch + 2, CourtyardMaxY = 2,
            Pads = { new Pad { Name = "1", X = 0, Y = 0, Width = 2, Height = 2, Drill = drill }, new Pad { Name = "2", X = pitch, Y = 0, Width = 2, Height = 2, Drill = drill } }
        };

        private static ProjectPackage Board(string footprint, bool onPart = true)
        {
            var p = new ProjectPackage();
            var s = p.Schematic;
            s.Title = "ayak";
            for (int i = 0; i < 3; i++) s.AddPart(PartLibrary.Default, "resistor", new GridPoint(10 + i * 12, 10));
            for (int i = 1; i < 3; i++) s.AddWire(s.Parts[i - 1].Transform(3, 0), s.Parts[i].Transform(-3, 0));
            if (onPart) s.FindPart("R1")!.Parameters["footprint"] = footprint;
            s.EnsurePartUids();
            s.Board = BoardDocument.Synchronize(s, PartLibrary.Default);
            double x = 10;
            foreach (var c in s.Board.Components)
            {
                c.X = x;
                c.Y = 15;
                x += 15;
            }

            return p;
        }

        private static string Files(ProjectPackage p) =>
            string.Join("\n", GerberExporter.Generate(p.Schematic.Board!, "ayak").OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "\n" + f.Value));

        [Fact]
        public void AnEmptyComputerMakesTheSameFabricationFiles()
        {
            const string id = "OZEL-BIR";
            FootprintLibrary.Register(Drawn(id));
            var p = Board(id);
            string here = Files(p);
            var bytes = p.ToBytes();
            FootprintLibrary.Forget(id);
            Assert.Null(FootprintLibrary.Get(id));

            var there = ProjectPackage.FromBytes(bytes);
            Assert.Equal(here, Files(there));
            Assert.Empty(there.Schematic.Board!.WithoutFootprint());
            // and saved there again it still carries them
            Assert.Contains(ProjectPackage.FromBytes(there.ToBytes()).Footprints, f => f.Id == id);
        }

        [Fact]
        public void AFootprintOfTheSameNameButAnotherShapeDoesNotTakeItsPlace()
        {
            const string id = "OZEL-IKI";
            FootprintLibrary.Register(Drawn(id, 9.3));
            var p = Board(id);
            string here = Files(p);
            var bytes = p.ToBytes();
            FootprintLibrary.Register(Drawn(id, 12.7));   // the other computer's own

            var there = ProjectPackage.FromBytes(bytes);
            string own = there.Schematic.Board!.Find("R1")!.FootprintId;
            Assert.NotEqual(id, own);
            Assert.Equal(9.3, FootprintLibrary.Get(own)!.FindPad("2")!.X, 6);
            Assert.Equal(12.7, FootprintLibrary.Get(id)!.FindPad("2")!.X, 6);   // which stays as it is
            Assert.Equal(own, there.Schematic.FindPart("R1")!.Parameters["footprint"]);
            Assert.Equal(here, Files(there).Replace(own, id));   // the same but for its name in the parts list

            // the board keeps it when it is brought in step with the schematic, and the name does not grow with each opening
            BoardDocument.Synchronize(there.Schematic, PartLibrary.Default, there.Schematic.Board);
            Assert.Equal(here, Files(there).Replace(own, id));
            Assert.Equal(own, ProjectPackage.FromBytes(there.ToBytes()).Schematic.Board!.Find("R1")!.FootprintId);
        }

        [Fact]
        public void AFootprintChangedSinceIsSavedAsItIsNow()
        {
            const string id = "OZEL-UC";
            FootprintLibrary.Register(Drawn(id, 9.3));
            var p = ProjectPackage.FromBytes(Board(id).ToBytes());
            FootprintLibrary.Register(Drawn(id, 10.4));
            var again = ProjectPackage.FromBytes(p.ToBytes());
            Assert.Equal(10.4, Assert.Single(again.Footprints).Pads[1].X, 6);
        }

        [Fact]
        public void AProjectWithTheProgramsOwnFootprintsCarriesNone()
        {
            var p = ProjectPackage.FromBytes(Board("AXIAL-400").ToBytes());
            Assert.Empty(p.Footprints);
        }

        [Fact]
        public void APartWhoseFootprintIsGoneStaysOnTheBoardAndIsToldOf()
        {
            const string id = "OZEL-DORT";
            FootprintLibrary.Register(Drawn(id));
            var p = Board(id);
            var net = p.Schematic.Board!.Find("R1")!.PadNets.ToDictionary(k => k.Key, k => k.Value);
            Assert.NotEmpty(net);
            FootprintLibrary.Forget(id);

            var board = BoardDocument.Synchronize(p.Schematic, PartLibrary.Default, p.Schematic.Board);
            var r1 = board.Find("R1")!;
            Assert.Equal(id, r1.FootprintId);
            Assert.Equal(net, r1.PadNets);
            Assert.Same(r1, Assert.Single(board.WithoutFootprint()));
            Assert.True(r1.Extent().MaxX > r1.X && r1.Extent().MinX < r1.X);

            var issue = Assert.Single(ProjectCheck.Check(ProjectCheck.Snapshot(p), new ProjectEnvironment { ArduinoCompiler = true }));
            Assert.Equal((IssueLevel.Error, "R1", id, IssueFix.Footprint), (issue.Level, issue.Subject, issue.Argument, issue.Fix));

            // brought back, all is as it was
            FootprintLibrary.Register(Drawn(id));
            BoardDocument.Synchronize(p.Schematic, PartLibrary.Default, board);
            Assert.Empty(board.WithoutFootprint());
        }

        [Theory]
        [InlineData("HDR-1x6-BENIM")]
        [InlineData("TO220-BENIM")]
        [InlineData("LED-3MM-BENIM")]
        [InlineData("DIP-14-BENIM")]
        [InlineData("DIP-BENIM")]
        [InlineData("AXIAL")]
        public void ANameThatOnlyBeginsLikeOneOfTheProgramsOwnIsNotKnown(string id) => Assert.Null(FootprintLibrary.Get(id));

        [Fact]
        public void EveryFootprintOfTheProgramsOwnAndOfItsPartsIsKnown()
        {
            Assert.All(FootprintLibrary.KnownIds, id => Assert.NotNull(FootprintLibrary.Get(id)));
            var bare = new List<string>();
            foreach (var preset in PartLibrary.Default.Presets)
            {
                var def = PartLibrary.Default.Find(preset.PartId);
                string id = def?.ResolveFootprint(preset.Parameters) ?? string.Empty;
                if (id.Length > 0 && FootprintLibrary.Get(id) == null) bare.Add(preset.Id + ": " + id);
            }

            Assert.Empty(bare);
        }

        [Fact]
        public void AnImportedPartsOwnFootprintDoesNotChangeTheOneKnownHere()
        {
            const string id = "OZEL-BES";
            FootprintLibrary.Register(Drawn(id, 12.7));
            var part = new CustomPart { Id = "ayak-parca-bes", Name = "Ayaklı", BasePartId = "resistor", Footprint = CustomFootprint.From(Drawn(id, 9.3)) };
            var library = new PartLibrary();
            library.Add(PartLibrary.Default.Find("resistor")!);
            Assert.True(part.Register(library, brought: true));
            Assert.Equal(12.7, FootprintLibrary.Get(id)!.FindPad("2")!.X, 6);
            string own = library.FindPreset(part.Id)!.Parameters["footprint"];
            Assert.Equal(9.3, FootprintLibrary.Get(own)!.FindPad("2")!.X, 6);
        }
    }
}
