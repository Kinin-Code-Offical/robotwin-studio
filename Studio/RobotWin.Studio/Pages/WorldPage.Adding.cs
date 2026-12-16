using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    public partial class WorldPage
    {
        // ================================================================ adding things

        private WorldPose NewPose()
        {
            var p = Scene.DropPoint();
            if (Scene.AddAt is { } at)
            {
                // [men-yer] the Add menu opened there: on the grid, whatever is beside it
                Scene.AddAt = null;
                var (gx, gy) = Scene.SnapXY(at.X, at.Y);
                return new WorldPose { X = gx, Y = gy, Z = Scene.GroundZAt(gx, gy) };
            }

            // Keep new objects from landing exactly on top of each other.
            double x = p.X, y = p.Y;
            var world = World!;
            for (int i = 0; i < 20 && world.Objects.Any(o => Math.Abs(o.Pose.X - x) < 0.03 && Math.Abs(o.Pose.Y - y) < 0.03 && o.Pose.Z < 0.01); i++) x += 0.06;
            return new WorldPose { X = x, Y = y, Z = Scene.GroundZAt(x, y) }; // [terrain] on the terrain
        }

        private void EnsureWorld()
        {
            if (World == null) _main.NewWorld();
        }

        public void AddComponent(string presetId)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Eklendi", () =>
            {
                added = World!.AddComponent(Lib, presetId, NewPose());
                added.Name = Shell.Lang.T(added.Name);   // [lang] the world's own name, in the language in use
            });
            if (added != null)
            {
                Scene.Select(added.Id);
                W.Status = $"{added.Name} dünyaya eklendi";
            }
        }

        private void AddBody(string shape, double sx, double sy, double sz, Action<WorldObject>? tweak = null)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Eklendi", () =>
            {
                added = World!.AddBody(shape, sx, sy, sz, NewPose());
                tweak?.Invoke(added);
                string name = Shell.Lang.T(added.Name);   // [lang]
                added.Name = string.Empty;
                added.Name = World.UniqueName(name);   // (it was new in Turkish: a second "Kutu" beside a "Box")
            });
            if (added != null) Scene.Select(added.Id);
        }

        private void PlaceDesign(WorldDesign design)
        {
            WorldObject? added = null;
            Edit("Kart yerleştirildi", () => added = World!.AddBoard(design, NewPose()));
            if (added != null) Scene.Select(added.Id);
        }

        private void AddDesignFrom(ProjectPackage package, string? path)
        {
            EnsureWorld();
            WorldObject? added = null;
            Edit("Kart eklendi", () =>
            {
                var d = World!.AddDesign(package, path);
                added = World.AddBoard(d, NewPose());
            });
            if (added != null)
            {
                Scene.Select(added.Id);
                W.Status = $"'{added.Name}' kartı dünyaya kopyalandı";
            }
        }

        private void AddDesignFromFile()
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin projesi (*.rwproj)|*.rwproj"), Title = RobotWin.Studio.Shell.Lang.T("Dünyaya kart ekle"), Multiselect = true };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            foreach (var f in dlg.FileNames)
            {
                try
                {
                    AddDesignFrom(ProjectPackage.Load(f), f);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
                {
                    Dialog.Show(Window.GetWindow(this), "Kart eklenemedi", ex.Message, "Tamam");
                }
            }
        }

        private void NewEmptyBoard()
        {
            EnsureWorld();
            var pkg = new ProjectPackage { Schematic = new Schematic { Title = World!.UniqueName("Yeni kart") } };
            var s = pkg.Schematic;
            s.AddPart(Lib, "hdr-1x4", new GridPoint(0, 0));
            WorldObject? added = null;
            Edit("Yeni kart", () =>
            {
                var d = World.AddDesign(pkg);
                added = World.AddBoard(d, NewPose());
            });
            if (added != null) EditBoard(added);
        }

        private void ImportModel()
        {
            var dlg = new OpenFileDialog
            {
                Filter = RobotWin.Studio.Shell.Lang.Filter("3D model, CAD ve robot (*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs;*.urdf;*.xacro)|*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs;*.urdf;*.xacro|Robot tanımı (*.urdf;*.xacro)|*.urdf;*.xacro"),
                Title = RobotWin.Studio.Shell.Lang.T("3D model içe aktar")
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            if (IsRobotDescription(dlg.FileName))
            {
                ImportRobot(dlg.FileName);
                return;
            }

            try
            {
                // [occt] STEP / IGES through the Open CASCADE bridge, every body at its placement and in its colours
                // [d10-2] STL, OBJ and PLY carry no unit: asked, with the size it gives and a warning when it is unusual
                var mesh = Shell.MeshImportUnits.Load(Window.GetWindow(this), dlg.FileName);
                if (mesh == null) return;
                EnsureWorld();
                WorldObject? added = null;
                Edit("Model eklendi", () => added = World!.AddModel(mesh, Path.GetFileName(dlg.FileName), NewPose()));
                if (added != null)
                {
                    Scene.Select(added.Id);
                    var b = mesh.Bounds;
                    W.Status = $"{Path.GetFileName(dlg.FileName)}: {mesh.TriangleCount} üçgen, {(b.Max.X - b.Min.X) * 1000:F0} × {(b.Max.Y - b.Min.Y) * 1000:F0} × {(b.Max.Z - b.Min.Z) * 1000:F0} mm";
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException || ex is NotSupportedException)
            {
                Dialog.Show(Window.GetWindow(this), "Model okunamadı", ex.Message, "Tamam");
            }
        }

        private static bool IsRobotDescription(string path) =>
            path.EndsWith(".urdf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xacro", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [urdf] A robot description (ROS URDF or xacro) into the world: its links as parts, its joints as hinges and sliders
        /// with their limits and motors (Formats/UrdfImport.cs). What could not be read is listed afterwards.
        /// </summary>
        /// <summary>[urdf] --snapshot with a robot file: the kinematics options (--arm, --arm-target, --arm-preview …) on it too.</summary>
        public void RobotSnapshot() => KinematicsSnapshot();

        public void ImportRobot(string path, bool quiet = false)
        {
            EnsureWorld();
            RobotTwin.CoreSim.Formats.UrdfImportResult? result = null;
            try
            {
                Edit("Robot eklendi", () => result = RobotTwin.CoreSim.Formats.UrdfImport.Import(path, World!, new RobotTwin.CoreSim.Formats.UrdfImportOptions { Placement = NewPose() }));
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.Xml.XmlException || ex is FormatException || ex is NotSupportedException)
            {
                Dialog.Show(Window.GetWindow(this), "Robot tanımı okunamadı", ex.Message, "Tamam");
                return;
            }

            if (result == null) return;
            if (result.Objects.Count > 0) Scene.Select(result.Objects[0].Id);
            Scene.FrameAll();
            W.Status = Lang.T(result.Summary);
            if (result.Notes.Count > 0 && !quiet)
            {
                // Translated line by line: the report is made of the import's own sentences.
                var shown = result.Notes.Take(12).Select(Lang.T).ToList();
                if (result.Notes.Count > 12) shown.Add(Lang.T($"… ve {result.Notes.Count - 12} not daha"));
                Dialog.Show(Window.GetWindow(this), "Robot içe aktarıldı", Lang.T(result.Summary) + ".\n\n" + string.Join("\n", shown), "Tamam");
            }
        }
    }
}
