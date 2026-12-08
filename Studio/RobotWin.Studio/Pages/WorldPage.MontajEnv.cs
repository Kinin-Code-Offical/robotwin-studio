using System.Windows;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] An assembly is a design document, not a run: it opens in its own environment
    /// (docs/gelistirici/tasarim/montaj-ortami.md). Its tools are the assembly's: mates first in the connect group,
    /// the checks (interference, clearance, hole alignment, exploded view) and Sabitle; Run, step, record and speed give
    /// way to Dünyada dene, and the palette has no environment, scripts or terrain. A world keeps the run and has no mates.
    /// </summary>
    public partial class WorldPage
    {
        private bool? _montajEnv;

        /// <summary>The connect group in an assembly: mates first, then joints and cables.</summary>
        private static readonly Theme.ToolChoice[] MontajConnect =
        {
            new Theme.ToolChoice("Mate", "Bağ kur", "I.Assembly", "H"), new Theme.ToolChoice("Joint", "Eklem", "I.Joint", "B"),
            new Theme.ToolChoice("Cable", "Kablo çek", "I.Cable", "K")
        };

        /// <summary>The connect group in a world: cables and joints (mates belong to assemblies).</summary>
        private static readonly Theme.ToolChoice[] WorldConnect =
        {
            new Theme.ToolChoice("Cable", "Kablo çek", "I.Cable", "K"), new Theme.ToolChoice("Joint", "Eklem", "I.Joint", "B")
        };

        /// <summary>Shows the assembly's environment or the world's, as the document in hand is one or the other.</summary>
        private void ApplyEnvironment(bool montaj)
        {
            if (_montajEnv == montaj) return;
            _montajEnv = montaj;
            var run = montaj ? Visibility.Collapsed : Visibility.Visible;
            RunButton.Visibility = RunMore.Visibility = StepButton.Visibility = StopButton.Visibility = run;
            RecordButton.Visibility = SpeedBox.Visibility = run;
            MontajBar.Visibility = montaj ? Visibility.Visible : Visibility.Collapsed;   // the assembly's tools in groups, Dünyada dene among them
            TabEnv.Visibility = TabSdk.Visibility = run;
            if (montaj) SetTerrainMode(false);   // [dunya-duzenleme] an assembly has no terrain
            UpdateModeRail();
            // a world takes assemblies: its Kartlar tab is Montajlar and it has no Parçalar (circuits and parts are put
            // together in an assembly)
            TabBoards.ToolTip = Lang.T(montaj ? "Kartlar" : "Montajlar");
            TabBoardsIcon.Data = (System.Windows.Media.Geometry)FindResource(montaj ? "I.Pcb" : "I.Assembly");
            TabParts.Visibility = montaj ? Visibility.Visible : Visibility.Collapsed;
            if ((!montaj && TabParts.IsChecked == true) || (montaj && (TabEnv.IsChecked == true || TabSdk.IsChecked == true)))
            {
                TabBoards.IsChecked = true;   // a tab this document has not: its first palette
                OnPaletteTab(TabBoards, new RoutedEventArgs());
            }
            else if (TabBoards.IsChecked == true)
            {
                BuildLibrary();   // Kartlar and Montajlar are one tab: what it lists follows the document
            }

            // the checks are an assembly's and stand in its bar each as an icon; the bar has the connect tools and the ruler too
            EvaluateButton.Visibility = Visibility.Collapsed;
            ToolCable.Visibility = montaj ? Visibility.Collapsed : Visibility.Visible;
            ToolMeasure.Visibility = montaj ? Visibility.Collapsed : Visibility.Visible;
            if (!montaj && MassToggle.IsChecked == true) ClearMeasure();
            Theme.ToolFlyout.SetChoices(ToolCable, montaj ? MontajConnect : WorldConnect);
            if (!montaj && Scene.Tool == WorldTool.Mate) SetTool(WorldTool.Select);
        }

        /// <summary>Run, F5 and the menu's run: an assembly is tried in a world instead.</summary>
        private void RunOrTry()
        {
            if (World?.IsAssembly == true) TryInWorld();
            else Run();
        }

        private void OnTryInWorld(object sender, RoutedEventArgs e) => TryInWorld();

        private void TryInWorld()
        {
            if (Window.GetWindow(this) is MainWindow mw) mw.TryInWorld();
        }

        /// <summary>Sabitle: the selected part held where it is (or let go), as its inspector's switch does.</summary>
        private void OnAnchorSelected(object sender, RoutedEventArgs e)
        {
            if (World is not { } world || Scene.Selected is not { } id || world.Find(id) is not { } o)
            {
                W.Status = "Seçim yok";
                return;
            }

            bool fix = !o.IsStatic;
            Edit(fix ? Lang.T("Sabitlendi") + ": " + Lang.Name(o.Name) : Lang.T("Serbest bırakıldı") + ": " + Lang.Name(o.Name), () => o.IsStatic = fix);
        }
    }
}
