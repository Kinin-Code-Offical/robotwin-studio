using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [ilk-acilis-kontrol] What this computer has for RobotWin Studio, each as a chip: the .NET runtime, the graphics card
    /// our renderer draws on (or WPF's drawing), the Arduino compiler, the ESP32 toolchain, STEP / IGES support and whether
    /// the projects folder can be written. A missing installer component's chip opens the setup with it ticked.
    /// Shown once on Home at the first start, always in Settings → Updates.
    /// </summary>
    internal static class SystemCheck
    {
        /// <summary>One line of the check: its name, its value, whether it is ready, and the setup component that adds it.</summary>
        internal sealed record Item(string Name, string Value, bool Ready, string? Component = null);

        /// <summary>The check (off the UI thread: starting the renderer compiles its shaders).</summary>
        internal static List<Item> Gather()
        {
            var items = new List<Item>();
            var install = Updates.UpdateManager.Current.Install;
            items.Add(new Item(".NET", Environment.Version.ToString(3) + (install.SelfContained ? " · kendi" : string.Empty), true));
            string? card = null;
            try
            {
                card = Render.GpuSnapshot.Card;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }

            items.Add(card != null ? new Item("GPU", card, true) : new Item("GPU", "WPF", false));
            items.Add(Firmware.ArduinoCompiler.FindCli() != null ? new Item("Arduino", "hazır", true) : new Item("Arduino", "yok", false, "arduino"));
            items.Add(new Item("ESP32", Firmware.ArduinoCompiler.Esp32ToolchainInstalled ? "hazır" : "ilk derlemede iner", true));
            items.Add(RobotTwin.CoreSim.Formats.OcctBridge.Available ? new Item("CAD", "hazır", true) : new Item("CAD", "yok", false, "occt"));
            items.Add(new Item("Klasörler", Writable(ProjectActions.Root) ? "yazılabilir" : "yazılamıyor", Writable(ProjectActions.Root)));
            return items;
        }

        private static bool Writable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = System.IO.Path.Combine(dir, ".rw-yazma-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>The chips, filled when the check is done (it runs in the background).</summary>
        internal static WrapPanel Chips()
        {
            var panel = new WrapPanel();
            _ = Fill(panel);
            return panel;
        }

        private static async Task Fill(WrapPanel panel)
        {
            var items = await Task.Run(Gather);
            var install = Updates.UpdateManager.Current.Install;
            foreach (var item in items)
            {
                var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                dot.SetResourceReference(Shape.FillProperty, item.Ready ? "B.Success" : "B.Warning");
                var text = new TextBlock { Text = item.Name + " · " + item.Value, VerticalAlignment = VerticalAlignment.Center };
                text.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                var chip = new ActivatableBorder
                {
                    Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6),
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } }
                };
                chip.SetResourceReference(Border.BackgroundProperty, "B.Raised");
                chip.Focusable = !item.Ready && item.Component != null && Updates.InstallEnvironment.CanModify(install);
                chip.SetResourceReference(Border.CornerRadiusProperty, "R.Small");
                if (!item.Ready && item.Component != null && Updates.InstallEnvironment.CanModify(install))
                {
                    // a missing component: the setup's wizard with it ticked beside what the copy has
                    string component = item.Component;
                    chip.Cursor = Cursors.Hand;
                    chip.ToolTip = "Kur";
                    chip.Activate = () =>
                    {
                        try
                        {
                            Updates.InstallEnvironment.StartModify(install, component);
                        }
                        catch (Updates.UpdateException ex)
                        {
                            Dialog.Show(Window.GetWindow(panel), "Kurulum programı açılamadı", ex.Message, "Tamam");
                        }
                    };
                }

                panel.Children.Add(chip);
            }
        }
    }
}
