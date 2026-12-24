using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>--selftest: a display's glass in the world shows what the run's sketch drew on it, and is dark again once the run is over.</summary>
    internal static class ScreensSelfTest
    {
        public static string Check()
        {
            var library = PartLibrary.Default;
            var world = Examples.WorldTemplates.All.First(t => t.Id == "displays").Build();
            using var run = new WorldRunner(world, new RunnerOptions { Library = library, FirmwareFile = Simulation.SimulationSession.ResolveFirmwarePath });
            run.Step(1.0);
            var engine = new RunnerEngine(run);
            var wrong = new List<string>();
            int screens = 0;
            foreach (var o in world.Objects)
            {
                if (o.PartId == null || library.Find(o.PartId) is not { } part) continue;
                var preset = o.PresetId != null ? library.FindPreset(o.PresetId) : null;
                if (Models3D.ComponentModels.Create(part, library.ResolveParameters(part, preset, o.Parameters), true) is not { Screen: { } glass } model) continue;
                screens++;
                var dark = glass.Brush;
                var screen = new LiveScreen(string.Empty, model);
                screen.Show(engine, o.Id);
                if ((glass.Brush as ImageBrush)?.ImageSource is not BitmapSource shown || Colours(shown) < 2) wrong.Add($"{o.Name}: nothing drawn on its glass");
                screen.Dark();
                if (glass.Brush != dark) wrong.Add($"{o.Name}: lit after the run");
            }

            if (screens != 2) wrong.Add($"{screens} displays seen");
            return string.Join("; ", wrong);
        }

        private static int Colours(BitmapSource picture)
        {
            var pixels = new int[picture.PixelWidth * picture.PixelHeight];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return pixels.Distinct().Count();
        }
    }
}
