using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b56-arayuz-kucukler] --selftest: a render window opened and closed leaves nothing in memory (its 3D scene listened to the
    /// app's settings and stayed), and two versions of a circuit are compared as drawings: a part taken out, one added, one changed, a wire moved.
    /// </summary>
    internal static class ClosedWindowSelfTest
    {
        public static string Render(Action<int> pump)
        {
            var left = new List<(string Name, WeakReference What)>();
            for (int i = 0; i < 2; i++) OpenAndClose(left, pump);
            for (int i = 0; i < 20 && left.Any(x => x.What.IsAlive); i++)
            {
                pump(50);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            return string.Join(", ", left.Where(x => x.What.IsAlive).Select(x => x.Name + " still in memory"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OpenAndClose(List<(string, WeakReference)> left, Action<int> pump)
        {
            var world = new WorldDocument { Title = "closed" };
            world.Objects.Add(new WorldObject { Id = "a", Name = "a", Shape = "box", SizeX = 0.05, SizeY = 0.05, SizeZ = 0.05 });
            var window = new Analysis.RenderWindow(world, new RobotTwin.CoreSim.Automation.ApproximateGeometry(world, PartLibrary.Default), 0.1, PartLibrary.Default, null)
            {
                Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
            };
            window.Show();
            pump(200);
            left.Add(("the window", new WeakReference(window)));
            left.Add(("its scene", new WeakReference(window.SceneForTest)));
            window.Close();
            pump(100);
        }

        public static string Compare(Action<int> pump)
        {
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-selftest-compare-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string a = Path.Combine(dir, "a" + RobotWinFormats.ProjectExtension), b = Path.Combine(dir, "b" + RobotWinFormats.ProjectExtension);
                var package = new ProjectPackage { Schematic = Examples.ExampleProjects.All.First(x => x.Id == "rc-filter").Build() };
                package.Save(a);
                var sch = package.Schematic;
                sch.Parts.RemoveAt(sch.Parts.Count - 1);                                          // one out
                var copy = new SchematicPart { RefDes = "R99", PartId = sch.Parts[0].PartId, PresetId = sch.Parts[0].PresetId, Position = new GridPoint(sch.Parts[0].Position.X, sch.Parts[0].Position.Y - 12) };
                sch.Parts.Add(copy);                                                              // one in
                sch.Parts[0].Position = new GridPoint(sch.Parts[0].Position.X - 1, sch.Parts[0].Position.Y);   // one changed
                sch.Wires.RemoveAt(0);                                                            // and a wire out
                package.Save(b);
                var window = new VersionCompareWindow(null, a, b, "old", "new") { Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                window.Show();
                try
                {
                    pump(100);
                    if (window.Drawing == null) return "no drawing";
                    if (window.Drawing.Marked != (3, 2)) return "marked " + window.Drawing.Marked + ", not (3, 2)";
                    if (window.Tabs!.Items.Count != 2) return window.Tabs.Items.Count + " tabs";
                    return string.Empty;
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
