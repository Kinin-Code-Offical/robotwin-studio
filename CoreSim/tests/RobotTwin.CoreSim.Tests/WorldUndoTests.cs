using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [undo] K1 of the 0.8.0 review: an undo step brings the whole world back. A hand-kept list restored the title,
    /// environment, objects, cables, joints and parts only; the room light, layers, settings and the rest stayed as they
    /// were, and a board deleted and brought back came without its circuit and its code.
    /// </summary>
    public class WorldUndoTests
    {
        [Fact]
        public void AnUndoStepBringsTheWholeWorldBackWithItsBoardsCircuitAndCode()
        {
            var w = WorldExamples.GamepadCar(PartLibrary.Default);
            w.RoomLight = 0.4;
            w.LayerNames = new List<string> { "Gövde", "Kart" };
            w.Settings = "{\"note\":1}";
            var board = w.Objects.Single(o => o.DesignId != null);
            var design = w.FindDesign(board.DesignId)!;
            var package = design.Package;
            int parts = package.Schematic.Parts.Count;
            Assert.True(parts > 0);

            var step = new WorldDocument.Snapshot(w);
            w.RoomLight = 1.0;
            w.LayerNames = null;
            w.Settings = null;
            w.Remove(board);   // the last object of its design: the design goes too
            Assert.Null(w.FindDesign(board.DesignId));

            step.RestoreInto(w);
            Assert.Equal(0.4, w.RoomLight);
            Assert.Equal(new[] { "Gövde", "Kart" }, w.LayerNames);
            Assert.Equal("{\"note\":1}", w.Settings);
            Assert.NotNull(w.Find(board.Id));
            var back = w.FindDesign(board.DesignId);
            Assert.NotNull(back);
            Assert.Same(package, back!.Package);   // its circuit and code, not an empty board
            Assert.Equal(parts, back.Package.Schematic.Parts.Count);
        }
    }
}
