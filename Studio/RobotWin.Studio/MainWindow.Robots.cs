using System;
using System.IO;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    /// <summary>
    /// [l6] The robot a document of its own: a Montaj saved as a file of the project (a world that is a Montaj). It can take
    /// boards and parts from several projects, each staying linked to its own; it is placed in a world as a robot, linked to
    /// its file as a robot is to its project (noticed when it changed, brought up to date where it stands).
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>A robot document (or a project's Montaj) placed in the open world, opened first when none is.</summary>
        public void PlaceRobotInWorld(string path)
        {
            if (W.ActiveWorld == null || W.ActiveWorld.IsAssembly)
            {
                Navigate("world");
                if (W.ActiveWorld == null || W.ActiveWorld.IsAssembly) NewWorld(new WorldDocument { Title = Lang.T("Dünya") });
            }

            Navigate("world");
            _world.PlaceRobot(path);
        }

        /// <summary>
        /// A project's Montaj saved as a robot document beside it ("<title> robotu"); the project keeps its own. Its boards
        /// stay linked to their projects. The new file's path, or null when the project has no Montaj.
        /// </summary>
        public string? SaveMontajAsRobot(string projectPath)
        {
            try
            {
                var package = ProjectPackage.Load(projectPath);
                var source = WorldRobots.SourceOf(package, W.Library, projectPath);
                if (source.Montaj.Objects.Count == 0)
                {
                    W.Status = Lang.T("Projenin Montajında parça yok: montaj belgesi yapılmadı.");
                    return null;
                }

                var robot = source.Montaj;
                robot.IsAssembly = true;
                string title = string.IsNullOrWhiteSpace(package.Schematic.Title) ? Path.GetFileNameWithoutExtension(projectPath) : package.Schematic.Title;
                string path = ProjectActions.Unique(Path.GetDirectoryName(projectPath)!, title + " " + Lang.T("montajı"), WorldDocument.Extension);
                robot.Title = Path.GetFileNameWithoutExtension(path);
                robot.Save(path);
                W.Status = Lang.T($"Montaj belgesi kaydedildi: {Path.GetFileName(path)}");
                return path;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                W.Fail(Lang.T("Montaj belgesi kaydedilemedi") + ": " + ex.Message);
                if (Unattended.Active) throw;
                return null;
            }
        }
    }
}
