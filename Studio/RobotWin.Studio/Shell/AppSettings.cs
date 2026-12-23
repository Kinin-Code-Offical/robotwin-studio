using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RobotWin.Studio.Shell
{
    /// <summary>User preferences persisted to %APPDATA%\RobotWinStudio\settings.json.</summary>
    public sealed class AppSettings
    {
        private static readonly string StorePath =
            Path.Combine(RobotWin.Studio.Shell.UserDirs.Roaming, "RobotWinStudio", "settings.json");

        /// <summary>
        /// [ux] How the settings are written and read: a window never placed yet keeps its place as NaN
        /// (<see cref="WindowLeft"/>, <see cref="WindowTop"/>), which plain JSON refuses: a first start (no settings file)
        /// stopped on its splash when a page saved a setting before the window had been placed.
        /// It stands before <see cref="Current"/>: static fields are set in the order written, and <see cref="Load"/>
        /// run with these still unset read every such file as broken (each start reset the settings and showed the welcome again).
        /// </summary>
        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public static AppSettings Current { get; } = Load();

        /// <summary>Raised after <see cref="Save"/>; pages re-read what they use.</summary>
        public static event EventHandler? Changed;

        // ---------------------------------------------------------------- physics & solver

        /// <summary>Parts burn, blow and break down when driven outside their ratings.</summary>
        public bool EnableDamage { get; set; } = true;

        public double AmbientTempC { get; set; } = 25.0;

        /// <summary>Largest internal time step in seconds (smaller = more accurate, slower).</summary>
        public double MaxStep { get; set; } = 2e-4;

        /// <summary>Relative tolerance of the Newton iteration.</summary>
        public double RelTol { get; set; } = 1e-3;

        /// <summary>
        /// [rest-start] A run starts with the circuit discharged and at rest, its supplies switching on at t = 0 (a capacitor
        /// charges from 0 V); off: from its DC operating point, as before.
        /// </summary>
        public bool StartAtRest { get; set; }

        public bool ShowCurrentFlow { get; set; } = true;

        /// <summary>[layers] The circuit's simulation layers: wires coloured by voltage, parts by how hard they work, faults marked.</summary>
        public bool SimLayerVoltage { get; set; } = true;

        public bool SimLayerStress { get; set; } = true;

        public bool SimLayerFaults { get; set; } = true;

        /// <summary>[layers] The logic level (1, 0, undefined) on the nets of MCU pins and logic gates.</summary>
        public bool SimLayerDigital { get; set; } = true;

        /// <summary>Simulation speed at start (1 = real time).</summary>
        public double DefaultSpeed { get; set; } = 1.0;

        /// <summary>Stop the simulation automatically when a part fails.</summary>
        public bool PauseOnFailure { get; set; }

        /// <summary>[perf] Live simulations advance on their own thread (Simulation/SimThread.cs); off: inside the UI's frames.</summary>
        public bool SimulationThread { get; set; } = true;

        /// <summary>[e-ayri-surec] Every world's C# scripts in a process of their own; off: only those of a file from elsewhere.</summary>
        public bool ScriptsIsolated { get; set; }

        /// <summary>Gravity of new worlds (m/s²).</summary>
        public double WorldGravity { get; set; } = 9.81;

        // ---------------------------------------------------------------- appearance

        /// <summary>[theme] A theme id of <see cref="Themes.All"/> ("koyu", "pembe", "gece" …; "ozel" = the custom one).</summary>
        public string Theme { get; set; } = "koyu";

        /// <summary>[theme] Accent colour: an id of <see cref="Themes.Accents"/> ("mavi", "pembe" …; "tema" = the theme's own hue).</summary>
        public string Accent { get; set; } = "mavi";

        /// <summary>[theme] The custom theme: hue (°), tint (the neutrals' saturation, 0–80 %) and light or dark.</summary>
        public double ThemeHue { get; set; } = 330;

        public double ThemeTint { get; set; } = 30;

        public bool ThemeLight { get; set; }

        /// <summary>[lang] The interface language: "tr" (its own) or a language pack's id ("en", or a user's pack).</summary>
        public string Language { get; set; } = "en";   // [lang] English is the main language; "tr" is the interface's own

        /// <summary>Whole-interface zoom (0.75 – 1.75).</summary>
        public double UiScale { get; set; } = 1.0;

        /// <summary>
        /// [uiscale] The interface follows the window: at 1920 × 1080 it is 100 %, on a smaller screen (or a large display
        /// scale) everything shrinks by the same ratio, icons and panels alike, instead of scrolling or wrapping; on a larger
        /// one it grows. Off: <see cref="UiScale"/> as chosen.
        /// </summary>
        public bool UiScaleAuto { get; set; } = true;

        /// <summary>[ui-ikon-yazi] Words beside the toolbars' icons (Shell/ToolbarLabels.cs); the Yeni başlayan workspace turns it on.</summary>
        public bool ToolbarLabels { get; set; }

        /// <summary>[fir-ortak] The brushes as they were left: the terrain brush's radius (m), strength and hardness (0–1), the track
        /// brush's tape width (m) and the selection brush's radius (px). Kept when the app closes.</summary>
        public double BrushRadius { get; set; } = 0.3;

        public double BrushStrength { get; set; } = 0.5;

        public double BrushHardness { get; set; } = 0.35;

        public double TapeWidth { get; set; } = 0.019;

        public double SelectBrushPx { get; set; } = 40;

        /// <summary>[men-ozel] Right-click menu items pinned to the top of every menu they are in, in this order (their Turkish words).</summary>
        public List<string> MenuPinned { get; set; } = new List<string>();

        /// <summary>[men-ozel] Right-click menu items hidden under "Gizlenenler" in every menu they are in (their Turkish words).</summary>
        public List<string> MenuHidden { get; set; } = new List<string>();

        /// <summary>Particle effects (smoke, sparks, fire) in 2D and 3D.</summary>
        public bool Effects { get; set; } = true;

        /// <summary>FPS / frame-time overlay (Ctrl+Alt+P).</summary>
        public bool ShowPerf { get; set; }

        /// <summary>[l11] The project explorer at the left is shown (Ctrl+B).</summary>
        public bool ExplorerShown { get; set; } = true;

        /// <summary>[proje] The project open last (its folder), shown in the explorer at the next start; empty: none.</summary>
        public string LastProject { get; set; } = string.Empty;

        /// <summary>[proje] Where new projects go (the folder above them); empty: Documents\RobotWin Projects.</summary>
        public string ProjectsFolder { get; set; } = string.Empty;

        /// <summary>[guide] The first-robot guide was offered on a first start (it is offered once).</summary>
        public bool FirstRunGuideOffered { get; set; }

        /// <summary>[ilk-acilis-kontrol] Home's system check was closed (it is shown until then; Settings → Updates keeps it).</summary>
        public bool SystemCheckDismissed { get; set; }

        /// <summary>
        /// [kurulum-yan-yana] Settings this version does not know (a newer one's, installed side by side, shares the file):
        /// written back as they were, so an older copy's save does not take a newer one's settings away.
        /// </summary>
        [System.Text.Json.Serialization.JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }

        /// <summary>[quicksetup] The guide was asked for at the first start, and the app opened again in its new language: start it now.</summary>
        public bool StartGuideOnNextStart { get; set; }

        /// <summary>Simulation sounds (motors, servos, buzzers, relays, failures).</summary>
        public bool Sound { get; set; } = true;

        /// <summary>Master volume of the simulation sounds, 0..1.</summary>
        public double Volume { get; set; } = 0.6;

        /// <summary>3D quality: "low", "medium", "high".</summary>
        public string Quality3D { get; set; } = "high";

        /// <summary>[render] Who draws the 3D views: "gpu" (our own renderer on Direct3D 11) or "wpf" (WPF's own 3D).</summary>
        public string Renderer3D { get; set; } = "gpu";

        /// <summary>[per-gpu] Where an analysis's airflow runs: "auto" (the GPU when there is one), "cpu" or "gpu".</summary>
        public string ComputeDevice { get; set; } = "auto";

        /// <summary>Length unit in editors: "mm" or "mil".</summary>
        public string Units { get; set; } = "mm";

        /// <summary>Snap grid of the world editor in millimetres.</summary>
        public double WorldGridMm { get; set; } = 5.0;

        /// <summary>[grid] Unity's Grid Snapping: moves, turns and sizes snap (Alt frees one drag).</summary>
        public bool WorldSnap { get; set; } = true;

        /// <summary>[grid] Rotation snap of the world editor's handles and Ctrl+E, in degrees.</summary>
        public double WorldRotateStep { get; set; } = 15.0;

        /// <summary>[grid] Size snap of the scale handle in millimetres (0 = the move step).</summary>
        public double WorldSizeStepMm { get; set; }

        /// <summary>[grid] Unity's linked move step: one step for X, Y and Z; off, Y and Z take their own (mm).</summary>
        public bool WorldGridLinked { get; set; } = true;

        public double WorldGridYMm { get; set; } = 5.0;
        public double WorldGridZMm { get; set; } = 5.0;

        /// <summary>[grid] Where the grid's lines start (its position, mm), Unity's Grid Position.</summary>
        public double WorldGridOriginXMm { get; set; }

        public double WorldGridOriginYMm { get; set; }

        /// <summary>[grid] The grid's turn about the vertical through its position (°), Unity's grid rotation: lines and snapping follow it.</summary>
        public double WorldGridAngleDeg { get; set; }

        /// <summary>[grid] The plane the grid is shown on: "xy" (the floor), "xz" or "yz" (upright, through the grid's position).</summary>
        public string WorldGridPlane { get; set; } = "xy";

        /// <summary>[opacity] How opaque the PCB editor draws tracks, vias, pads and pours (0–1).</summary>
        public double PcbTrackOpacity { get; set; } = 1;
        public double PcbViaOpacity { get; set; } = 1;
        public double PcbPadOpacity { get; set; } = 1;
        public double PcbZoneOpacity { get; set; } = 1;

        /// <summary>[layer-pair] The PCB editor's layer pair for V (copper layer names, e.g. "Top", "Bottom", "In1").</summary>
        public string PcbLayerPairA { get; set; } = "Top";
        public string PcbLayerPairB { get; set; } = "Bottom";

        /// <summary>[plot] The PCB Plot window's last choices: layers (KiCad names), format (pdf, svg, svg1), the options.</summary>
        public string PcbPlotLayers { get; set; } = string.Empty;
        public string PcbPlotFormat { get; set; } = "pdf";
        public bool PcbPlotColor { get; set; } = true;
        public bool PcbPlotMirror { get; set; }
        public bool PcbPlotHoles { get; set; } = true;
        public bool PcbPlotEdge { get; set; } = true;
        public bool PcbPlotLabel { get; set; } = true;

        /// <summary>[magnet] KiCad's Magnetic items: pads and tracks (Never, Creating, Always), drawings and the edge.</summary>
        public string PcbMagnetPads { get; set; } = "Always";
        public string PcbMagnetTracks { get; set; } = "Creating";
        public bool PcbMagnetGraphics { get; set; } = true;

        /// <summary>[overlays] The World scene's overlays (Unity's Overlay menu).</summary>
        public bool WorldShowHint { get; set; } = true;

        /// <summary>[iliskili-vurgu] The objects tied to the picked one outlined in the world view.</summary>
        public bool WorldShowRelated { get; set; } = true;
        public bool WorldShowGizmo { get; set; } = true;
        public bool WorldShowSensorOverlays { get; set; } = true;

        /// <summary>[selfilter] What a click in the World view may pick (mekanik, elektronik, sensör, kablo); empty: everything.</summary>
        public List<string> WorldPickOnly { get; set; } = new List<string>();

        /// <summary>[crossprobe] A part selected on the circuit is selected on the PCB too, and the other way round.</summary>
        public bool CrossSelect { get; set; } = true;

        /// <summary>[technical] The selected object's cables, joints and centre of mass drawn on it, its values beside it.</summary>
        public bool WorldShowTechnical { get; set; } = true;

        /// <summary>[vapour] The World view shows the liquids' clear vapour as well as their mist, coloured by liquid.</summary>
        public bool WorldShowVapourDensity { get; set; }

        /// <summary>[viewcube] The view cube in the World view's top right corner.</summary>
        public bool WorldShowViewCube { get; set; } = true;

        /// <summary>[overlays] Where the World view's overlay panels stand (Shell/SceneOverlays.cs: OverlayHost.SaveLayout).</summary>
        public string WorldOverlayLayout { get; set; } = string.Empty;

        /// <summary>[overlays] Unity's overlay presets: saved arrangements of the World view's overlays, by name.</summary>
        public Dictionary<string, string> WorldOverlayPresets { get; set; } = new Dictionary<string, string>();

        /// <summary>[overlays] Every other page's overlay layout (its tool strips), keyed by the page ("schematic", "pcb", "model").</summary>
        public Dictionary<string, string> OverlayLayouts { get; set; } = new Dictionary<string, string>();

        /// <summary>[fold] The inspector sections folded ("page:heading"; the World's cards as "world:title"), kept between sessions.</summary>
        public List<string> FoldedSections { get; set; } = new List<string>();

        /// <summary>[crosshair] The PCB view's full-window crosshair; [polar] the cursor read as distance and angle from the origin.</summary>
        public bool PcbFullCrosshair { get; set; }

        /// <summary>[units] The schematic's coordinate unit: "grid", "mm", "mil" or "in".</summary>
        public string SchematicUnits { get; set; } = "grid";

        /// <summary>[proportional] Blender's proportional editing in the modeller, and its radius (mm).</summary>
        public bool ModelProportional { get; set; }

        public double ModelProportionalRadius { get; set; } = 20;

        /// <summary>[locks] KiCad's Override locks: locked parts move like the rest.</summary>
        public bool PcbOverrideLocks { get; set; }
        public bool PcbPolarCursor { get; set; }

        /// <summary>[rats-curve] The PCB ratsnest drawn as curves.</summary>
        public bool PcbCurvedRatsnest { get; set; }

        /// <summary>[angle45] KiCad's H / V / 45° constraint for drawn lines, zones and the edge.</summary>
        public bool PcbConstrain45 { get; set; }

        /// <summary>[zone-look] Whether the PCB editor draws pours by their outline only.</summary>
        public bool PcbZoneOutlines { get; set; }

        /// <summary>[grid] Whether the PCB editor draws its grid.</summary>
        public bool PcbGridShown { get; set; } = true;

        /// <summary>[grid] Whether the floor shows the grid's lines.</summary>
        public bool WorldGridShown { get; set; } = true;

        /// <summary>[grid] How strongly the grid's lines show, 0–1.</summary>
        public double WorldGridOpacity { get; set; } = 1.0;

        /// <summary>Show the start page on launch (otherwise reopen the last file).</summary>
        public bool ShowHomeOnStart { get; set; } = true;

        // ---------------------------------------------------------------- files

        public int RecentFileCount { get; set; } = 10;

        /// <summary>Autosave interval in minutes (0 = off): unsaved tabs are copied into the backup folder.</summary>
        public int AutosaveMinutes { get; set; } = 5;

        /// <summary>[backup] Folder of autosaves and previous versions ("" = the project folder's Yedekler).</summary>
        public string BackupFolder { get; set; } = string.Empty;

        /// <summary>[backup] Copies kept per document (autosaves and previous versions each).</summary>
        public int BackupKeepPerFile { get; set; } = 10;

        /// <summary>[backup] The backup folder's size limit (MB); the oldest copies go first.</summary>
        public int BackupMaxMb { get; set; } = 500;

        /// <summary>[backup] Keep the previous version of a file each time it is saved over.</summary>
        public bool BackupOnSave { get; set; } = true;

        /// <summary>[backup] After a crash, the start page points at the latest autosaves.</summary>
        public bool CrashRecovery { get; set; } = true;

        /// <summary>The app's own folder in the documents: the backups and the code folders made outside a project (projects: <see cref="ProjectsFolder"/>).</summary>
        public string ProjectFolder { get; set; } =
            Path.Combine(RobotWin.Studio.Shell.UserDirs.Documents, "RobotWin");

        /// <summary>[b61-kod-dosyasi] A code file on disk is written a moment after typing stops, not only on Ctrl+S.</summary>
        public bool SaveCodeWhileTyping { get; set; }

        /// <summary>[code] Folders opened on the code page from elsewhere on disk ("Klasör aç…").</summary>
        public List<string> CodeFolders { get; set; } = new List<string>();

        // ---------------------------------------------------------------- toolchains

        /// <summary>arduino-cli.exe override (empty = search the usual places).</summary>
        public string ArduinoCliPath { get; set; } = string.Empty;

        /// <summary>vcvars64.bat override for ESP32 builds (empty = find Visual Studio automatically).</summary>
        public string VcVarsPath { get; set; } = string.Empty;

        // ---------------------------------------------------------------- updates

        /// <summary>Ask GitHub for a new version at start-up (at most once a day).</summary>
        public bool AutoCheckUpdates { get; set; } = true;

        /// <summary>Offer pre-releases (beta, rc) too.</summary>
        public bool IncludePrereleases { get; set; }

        /// <summary>[kurulum-yonetici] The update's downloads at most this many KB/s (the app's and the setup's); 0: no limit.</summary>
        public int UpdateDownloadLimitKBps { get; set; }

        /// <summary>"Bu sürümü bir daha sorma": this version is not offered (a newer one is).</summary>
        public string SkippedUpdateVersion { get; set; } = string.Empty;

        /// <summary>The version whose news the user has seen ("Bu sürümde yenilikler" on the start page after an update).</summary>
        public string LastRunVersion { get; set; } = string.Empty;

        // ---------------------------------------------------------------- window

        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }
        public double WindowLeft { get; set; } = double.NaN;

        /// <summary>[pencere-boyutu] Where the other windows were left (WindowPlace): window id → place and size.</summary>
        public Dictionary<string, WindowPlaceSetting> WindowPlaces { get; set; } = new Dictionary<string, WindowPlaceSetting>();

        /// <summary>[keys] Shortcuts the user changed: command id → keys ("" = none). Others keep their defaults.</summary>
        public Dictionary<string, string> KeyBindings { get; set; } = new Dictionary<string, string>();

        /// <summary>[tabs] Files whose tabs are pinned (they open pinned).</summary>
        public List<string> PinnedFiles { get; set; } = new List<string>();

        /// <summary>[proje-yonetimi] Recent entries pinned to the start page's front (their files).</summary>
        public List<string> PinnedProjects { get; set; } = new List<string>();

        /// <summary>[favorites] Commands the user starred in the palette (group and title), first in it when nothing is typed.</summary>
        public List<string> FavoriteCommands { get; set; } = new List<string>();

        /// <summary>[favorites] The commands run lately from the palette, newest first.</summary>
        public List<string> RecentCommands { get; set; } = new List<string>();
        public double WindowTop { get; set; } = double.NaN;

        /// <summary>[atomic] Why the settings file did not read at this start (it was kept aside), or null.</summary>
        public static string? LoadProblem { get; private set; }

        private static AppSettings Load()
        {
            if (Unattended.Active) return new AppSettings();   // snapshots, bench, self-test: the defaults, never the user's
            try
            {
                if (File.Exists(StorePath))
                {
                    var kept = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(StorePath), Json) ?? new AppSettings();
                    if (kept.WorldGridMm <= 0)
                    {
                        // a step of 0 was the settings page's "off": the grid's own switch now
                        kept.WorldSnap = false;
                        kept.WorldGridMm = 5;
                    }

                    return kept;
                }

                // [setup] A user's first start: the language chosen in the installer (install.json beside the exe).
                var first = new AppSettings();
                string? chosen = Updates.InstallProfile.Current?.Language;
                if (!string.IsNullOrWhiteSpace(chosen)) first.Language = chosen;
                return first;
            }
            catch (IOException)
            {
            }
            catch (JsonException ex)
            {
                // [atomic] a broken file is kept aside before the defaults' first save writes over it, and the app says so
                string? kept = SafeFile.SetAside(StorePath);
                LoadProblem = "Ayarlar okunamadı" + (ex.LineNumber is { } line ? " (satır " + (line + 1) + ")" : string.Empty) + "; varsayılanlarla açıldı" + (kept != null ? ", bozuk dosya saklandı: " + kept : ".");
            }
            catch (UnauthorizedAccessException)
            {
            }

            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                if (!Unattended.Active)   // after a snapshot, bench or self-test the user's settings are as they were
                {
                    SafeFile.WriteAllText(StorePath, JsonSerializer.Serialize(this, Json));   // [atomic]
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>[settings] Takes every preference of <paramref name="other"/> (an imported file), keeping this machine's window placement.</summary>
        public void CopyFrom(AppSettings other)
        {
            foreach (var p in typeof(AppSettings).GetProperties())
            {
                if (!p.CanWrite || p.Name.StartsWith("Window", StringComparison.Ordinal)) continue;
                p.SetValue(this, p.GetValue(other));
            }
        }

        /// <summary>Restores every preference to its default (window size is kept).</summary>
        public void ResetToDefaults()
        {
            var d = new AppSettings();
            foreach (var p in typeof(AppSettings).GetProperties())
            {
                if (!p.CanWrite || p.Name.StartsWith("Window", StringComparison.Ordinal)) continue;
                p.SetValue(this, p.GetValue(d));
            }
        }
    }
}
