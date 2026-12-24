using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [panel-pencere] --selftest: the panel's alarm list looks once at a run a second long and has the alarm that lasted one scan of
    /// the PLC; a press on its row tells the run that the operator has seen it.
    /// </summary>
    internal static class PanelAlarmsSelfTest
    {
        public static string Check()
        {
            var world = WorldCatalog.Build("empty", PartLibrary.Default)!;
            var plc = world.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose { Z = 0.02 });
            plc.Parameters["program"] = "VAR\n N : INT;\n Blip : BOOL;\nEND_VAR\nN := N + 1;\nBlip := N = 50;\n";
            plc.Parameters["cycle"] = "10";
            world.HmiAlarms = new List<HmiAlarm>
            {
                new HmiAlarm { Variable = "Blip", Condition = "=", Text = "Blip" },
                new HmiAlarm { Variable = "N", Threshold = 20, Level = HmiAlarm.HighHigh, Text = "N" },
            };
            using var run = new WorldRunner(world, new RunnerOptions());
            IEngine engine = new RunnerEngine(run);
            var refresh = new List<Action>();
            var context = new HmiContext { Live = true, Alarms = () => engine.Plcs.Alarms, Acknowledge = engine.Plcs.AcknowledgeAlarms };
            var list = HmiElements.Build(new HmiWidget { Kind = HmiWidget.Alarms, Width = 208, Height = 200 }, context, refresh);
            string Rows()
            {
                foreach (var r in refresh) r();
                return string.Join(", ", Pieces(list).Select(d => d.Children.OfType<System.Windows.Controls.TextBlock>().Last().Text));
            }

            string before = Rows();
            run.Step(1.0);
            string after = Rows();
            Pieces(list).FirstOrDefault(d => d.Children.OfType<System.Windows.Controls.TextBlock>().Last().Text == "Blip")?.Activate?.Invoke();
            string seen = Rows();
            return before == "" && after == "N, Blip" && seen == "N" ? "" : $"rows [{before}], after a second [{after}], once one was seen [{seen}]";
        }

        private static List<ActivatableDock> Pieces(DependencyObject from)
        {
            var found = new List<ActivatableDock>();
            void Look(DependencyObject at)
            {
                if (at is ActivatableDock row) found.Add(row);
                foreach (var child in LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>()) Look(child);
            }

            Look(from);
            return found;
        }
    }
}
