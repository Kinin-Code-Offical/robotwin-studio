using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [parca-yolculugu] --selftest: what the app saves carries one's own parts. A project whose alternative alone uses one, and a world
    /// with it on a board and standing by itself, are saved from their tabs and read back: the part is in the file.
    /// </summary>
    internal static class OwnPartsSelfTest
    {
        public static string Check()
        {
            var library = PartLibrary.Default;
            var wrong = new List<string>();
            string id = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8), dir = Path.Combine(Path.GetTempPath(), "robotwin-" + id);
            Directory.CreateDirectory(dir);
            try
            {
                new CustomPart { Id = id, Name = "Own 47k", BasePartId = "resistor", Parameters = { ["resistance"] = "47k" } }.Register(library);
                var sch = new Schematic { Title = "own" };
                var drawn = sch.AddPart(library, "resistor", new GridPoint(0, 0));
                var variant = new DesignVariant { Name = "mine" };
                variant.Edit(drawn).PresetId = id;
                sch.Variants.Add(variant);
                bool Has(IEnumerable<CustomPart> parts) => parts.Any(p => p.Id == id && p.Parameters["resistance"] == "47k");

                var workspace = new Workspace();
                string project = Path.Combine(dir, "own" + RobotWinFormats.ProjectExtension), file = Path.Combine(dir, "own" + WorldDocument.Extension);
                workspace.Load(sch, null);
                workspace.Save(project);
                if (!Has(ProjectPackage.Load(project).Parts)) wrong.Add("a project left its alternative's part behind");

                var world = new WorldDocument();
                world.AddBoard(world.AddDesign(new ProjectPackage { Schematic = Schematic.FromJson(sch.ToJson()) }), new WorldPose { Z = 0.5 });
                world.Objects.Add(new WorldObject { Id = "r1", Name = "r1", Kind = WorldObjectKind.Component, PartId = "resistor", PresetId = id });
                workspace.SaveWorld(workspace.NewWorld(world), file);
                var read = WorldDocument.Load(file);
                if (!Has(read.Parts)) wrong.Add("a world left a part standing in it behind");
                if (!Has(read.Designs[0].Package.Parts)) wrong.Add("a world left its board's part behind");
            }
            finally
            {
                library.RemovePreset(id);
                Directory.Delete(dir, true);
            }

            return string.Join("; ", wrong);
        }
    }
}
