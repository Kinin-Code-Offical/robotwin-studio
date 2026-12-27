using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>--selftest: small things of the interface that only showed when the app was used by hand, one after the other.</summary>
    internal static class UsedAppSelfTest
    {
        /// <summary>[eskiz-tik] Every line, dot and label on the sketch's sheet lets a click through to the sheet.</summary>
        public static string Sketch()
        {
            var sketch = new Modeling.SketchEditorWindow(null!, ConstrainedSketch.Bracket(), _ => { });
            var (drawn, taking) = sketch.DrawnForCheck();
            return drawn < 10 ? $"{drawn} things drawn" : taking > 0 ? $"{taking} of {drawn} drawn things take the click" : string.Empty;
        }

        /// <summary>[secim-kayma] What is told of each template fits beside the list: the window is one size whatever is chosen.</summary>
        public static string NewProject()
        {
            var window = new NewProjectWindow(null!);
            var wrong = new List<string>();
            foreach (string name in window.EachTemplate())
            {
                window.Side.Measure(new Size(364, double.PositiveInfinity));
                if (window.Side.DesiredSize.Height > window.Pick.Height) wrong.Add($"{name}: {window.Side.DesiredSize.Height:0}");
            }

            return string.Join("; ", wrong);
        }

        /// <summary>[kivrik-sekme] The folded bottom opened on its picked tab tells of it: the page fills what is shown.</summary>
        public static string FoldedTab()
        {
            var page = new Grid { Width = 900, Height = 900 };
            foreach (double w in new[] { 268, 1, 330, 1, 300.0 }) page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            var dock = new DockManager("selftest", page, new Grid(), page, 0, 4, new StackPanel(), new Grid(), new Grid(), new RowDefinition(), new RowDefinition());
            foreach (string key in new[] { "events", "log" }) dock.Add(new DockItem(key, key, new Grid(), DockPlace.Bottom) { Chip = new RadioButton { GroupName = "selftest-dock" } });
            dock.Start();
            dock.Reveal("log");
            dock.BottomHidden = true;
            var told = new List<string>();
            dock.Shown += told.Add;
            dock.Reveal("log");
            if (!told.Contains("log")) return "the picked tab opened from folded was not told";
            dock.BottomHidden = true;
            told.Clear();
            dock.FoldBottom();
            return told.Contains("log") ? string.Empty : "the arrow opened the picked tab without telling it";
        }

        /// <summary>[menu-simge] The picture a menu's row is given is drawn in it; a ticked row shows its tick in its place.</summary>
        public static string MenuIcons()
        {
            var icon = new Theme.Icon { Data = (System.Windows.Media.Geometry)Application.Current.FindResource("I.Cube"), Size = 14 };
            var row = new MenuItem { Header = "Kutu", Icon = icon, Style = (Style)Application.Current.FindResource(typeof(MenuItem)) };
            void Lay()
            {
                row.Measure(new Size(300, 60));
                row.Arrange(new Rect(0, 0, 300, 30));
                row.UpdateLayout();
            }

            Lay();
            if (!(icon.ActualWidth > 0 && icon.IsDescendantOf(row))) return "a menu row's picture is not drawn";
            row.IsChecked = true;
            Lay();
            return System.Windows.Media.VisualTreeHelper.GetParent(icon) is UIElement { Visibility: Visibility.Collapsed } ? string.Empty : "a ticked row shows its picture under the tick";
        }

        /// <summary>[takip-kalir] A following camera keeps its part when the part is let go of; at first it takes the mechanism, not a loose thing.</summary>
        public static string Follow()
        {
            var world = new WorldDocument();
            var loose = world.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 1 });
            var car = world.AddBody("box", 0.2, 0.1, 0.05, new WorldPose());
            var wheel = world.AddBody("cylinder", 0.05, 0.05, 0.02, new WorldPose { Y = 0.1 });
            world.Joints.Add(new WorldJoint { Id = "J1", ObjectA = wheel.Id, ObjectB = car.Id, Kind = WorldJointKind.Hinge });
            var scene = new World.WorldScene { Library = PartLibrary.Default };
            scene.Load(world);
            scene.Follow = true;
            if (scene.FollowedId != car.Id && scene.FollowedId != wheel.Id) return "it follows a loose thing beside the mechanism";
            scene.Select(loose.Id);
            scene.FollowHome(false);
            scene.Select(null);
            return scene.FollowedId == loose.Id ? string.Empty : "the part it was on was lost when let go of";
        }
    }
}
