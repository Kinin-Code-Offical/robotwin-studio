using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Libraries
{
    /// <summary>[parca-al-api] One part a file has to give.</summary>
    public sealed class PartImportItem
    {
        internal PartImportItem(string name, string kind, string file, object source, Func<ImportLog, CustomPart?> build)
        {
            Name = name;
            Kind = kind;
            File = file;
            Source = source;
            Build = build;
        }

        public string Name { get; }

        /// <summary>kicad, spice, fritzing, robotwin or fmu.</summary>
        public string Kind { get; }
        public string File { get; }

        /// <summary>False for one that cannot become a part as it is (a model kind the program has no device for, a symbol without pins).</summary>
        public bool Selected { get; set; } = true;

        /// <summary>The reader's own item: a <see cref="KiCadImportItem"/>, <see cref="SpiceImportItem"/>, <see cref="FritzingPart"/> or <see cref="CustomPart"/>.</summary>
        public object Source { get; }

        internal Func<ImportLog, CustomPart?> Build { get; }

        /// <summary>Whether the item is called that: its whole name, a KiCad symbol's without its library, a Fritzing part's module or file.</summary>
        public bool Is(string name)
        {
            bool Same(string? s) => string.Equals(s, name, StringComparison.OrdinalIgnoreCase);
            return Same(Name) || Source switch
            {
                KiCadImportItem k => Same(k.Symbol.Name),
                FritzingPart f => Same(f.ModuleId) || Same(Path.GetFileName(f.File)) || Same(Path.GetFileNameWithoutExtension(f.File)),
                CustomPart p => Same(p.Id),
                _ => false
            };
        }
    }

    /// <summary>What became of a part brought to a catalogue.</summary>
    public enum PartImportState
    {
        Added,

        /// <summary>The catalogue had it already, exactly so.</summary>
        Same,

        /// <summary>An earlier import of the same name gave way to it.</summary>
        Replaced,

        /// <summary>The program's own catalogue has another part under that name; it stays.</summary>
        Refused
    }

    /// <summary>
    /// [parca-al-api] Part files of every kind the program reads, found in files and folders and told as one list: KiCad symbols and
    /// footprints, SPICE models and subcircuits, Fritzing parts, RobotWin's own parts, libraries and footprints, FMUs.
    /// </summary>
    public sealed class PartImport
    {
        private static readonly string[] SpiceExtensions = { ".lib", ".mod", ".sub", ".cir", ".sp", ".spi", ".inc", ".spice", ".model", ".ckt" };

        /// <summary>The extensions of the files read; a .pretty folder is one library of footprints.</summary>
        public static readonly IReadOnlyList<string> Extensions =
            new[] { ".kicad_sym", ".kicad_mod" }.Concat(SpiceExtensions).Concat(new[] { ".fzpz", ".fzp", RobotWinFormats.PartExtension, RobotWinFormats.LibraryExtension, CustomFootprint.Extension, ".fmu" }).ToArray();

        public List<PartImportItem> Items { get; } = new List<PartImportItem>();

        /// <summary>Footprints that came by themselves (a .pretty folder, a .rwfp) and are made known with the parts.</summary>
        public List<Footprint> Footprints { get; } = new List<Footprint>();

        public ImportLog Log { get; } = new ImportLog();

        /// <summary>How many files (and .pretty folders) were read.</summary>
        public int Files { get; private set; }

        private KiCadImportSession? _kicad;

        /// <summary>
        /// Reads the files, and every part file below the folders. Parts are named against <paramref name="library"/>'s own catalogue,
        /// not against earlier imports: the same file gives the same names.
        /// </summary>
        /// <param name="mayRead">Whether a file named inside another one (.include, a picture, a 3D model) may be read; null: any.</param>
        /// <param name="models">Whether KiCad footprints bring their 3D models.</param>
        public static PartImport Open(IEnumerable<string> paths, PartLibrary library, Func<string, bool>? mayRead = null, bool models = true)
        {
            var import = new PartImport();
            List<string> kicad = new List<string>(), spice = new List<string>(), rest = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Take(string file)
            {
                if (!seen.Add(Path.GetFullPath(file))) return;
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".kicad_sym" || ext == ".kicad_mod") kicad.Add(file);
                else if (SpiceExtensions.Contains(ext)) spice.Add(file);
                else if (Extensions.Contains(ext)) rest.Add(file);
                else import.Log.Error("desteklenen bir parça dosyası değil.", file);
            }

            foreach (string path in paths)
            {
                if (!Directory.Exists(path))
                {
                    Take(path);
                    continue;
                }

                if (IsPretty(path))
                {
                    if (seen.Add(Path.GetFullPath(path))) kicad.Add(path);
                    continue;
                }

                foreach (string dir in Directory.EnumerateDirectories(path, "*.pretty", SearchOption.AllDirectories).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    if (seen.Add(Path.GetFullPath(dir))) kicad.Add(dir);
                // an FMU is a model to be run: taken when it is named, not when it lies in a folder
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                             .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()) && !f.EndsWith(".fmu", StringComparison.OrdinalIgnoreCase)
                                         && !(f.EndsWith(".kicad_mod", StringComparison.OrdinalIgnoreCase) && IsPretty(Path.GetDirectoryName(f)!)))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) Take(file);
            }

            var catalogue = library.Catalogue();
            spice.RemoveAll(f =>
            {
                if (!OldKiCad(f)) return false;
                import.Log.Warn("KiCad 5 eski sembol kütüphanesi; atlandı (KiCad 6+ ile .kicad_sym olarak kaydedin).", f);
                import.Files++;
                return true;
            });
            import.Files += kicad.Count + spice.Count + rest.Count;
            if (kicad.Count > 0) import.AddKiCad(kicad, catalogue, mayRead, models);
            if (spice.Count > 0) import.AddSpice(spice, catalogue, mayRead);
            foreach (string file in rest) import.AddOther(file, mayRead);
            return import;
        }

        private static bool IsPretty(string dir) => dir.TrimEnd('/', '\\').EndsWith(".pretty", StringComparison.OrdinalIgnoreCase);

        /// <summary>KiCad 5 kept its symbols in .lib files too.</summary>
        private static bool OldKiCad(string file)
        {
            if (!file.EndsWith(".lib", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using var r = new StreamReader(file);
                var head = new char[16];
                return r.ReadBlock(head, 0, 16) == 16 && new string(head) == "EESchema-LIBRARY";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;   // its reader says why
            }
        }

        private void AddKiCad(List<string> paths, PartLibrary catalogue, Func<string, bool>? mayRead, bool models)
        {
            var s = _kicad = KiCadImportSession.Open(paths, catalogue);
            s.MayRead = mayRead;
            s.Load3DModels = models;
            Log.AddRange(s.Log.Issues);
            Footprints.AddRange(s.Footprints);
            foreach (var item in s.Items)
                Items.Add(new PartImportItem(item.Name, "kicad", paths.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == item.Symbol.Library) ?? string.Empty, item, log => s.BuildPart(item, catalogue, log))
                {
                    Selected = item.Selected
                });
        }

        private void AddSpice(List<string> paths, PartLibrary catalogue, Func<string, bool>? mayRead)
        {
            var s = SpiceImportSession.Open(paths, mayRead);
            Log.AddRange(s.Log.Issues);
            foreach (var item in s.Items)
                Items.Add(new PartImportItem(item.Name, "spice", item.File, item, log =>
                {
                    log.AddRange(item.Log.Issues);
                    return s.BuildPart(item, catalogue, log);
                }) { Selected = item.Selected });
        }

        private void AddOther(string file, Func<string, bool>? mayRead)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            try
            {
                if (ext == ".fzpz" || ext == ".fzp")
                {
                    var fz = FritzingImporter.Read(file, mayRead);
                    Items.Add(new PartImportItem(fz.Title.Length > 0 ? fz.Title : Path.GetFileNameWithoutExtension(file), "fritzing", file, fz, log => FritzingImporter.ToCustomPart(fz, log))
                    {
                        Selected = fz.Connectors.Count > 0
                    });
                }
                else if (ext == CustomFootprint.Extension) Footprints.Add(CustomFootprint.Load(file).ToFootprint());
                else
                {
                    var parts = ext == RobotWinFormats.LibraryExtension ? PartLibraryFile.Load(file).Parts
                        : new List<CustomPart> { ext == ".fmu" ? Fmi.FmuImport.ToCustomPart(File.ReadAllBytes(file)) : CustomPart.Load(file) };
                    if (parts.Count == 0) Log.Warn("Dosyada parça yok.", file);
                    foreach (var part in parts) Items.Add(new PartImportItem(part.Name, ext == ".fmu" ? "fmu" : "robotwin", file, part, _ => part));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException || ex is FormatException)
            {
                Log.Error("okunamadı: " + Told.Of(ex).Turkish, file);
            }
        }

        /// <summary>
        /// Makes the items picked into parts, each under an id of its own; what is wrong with one goes to <paramref name="log"/>, and one
        /// that cannot be a part to <paramref name="left"/> with its own findings.
        /// </summary>
        public List<(PartImportItem Item, CustomPart Part)> Build(ImportLog log, Action<PartImportItem, ImportLog>? left = null)
        {
            var parts = new List<(PartImportItem, CustomPart)>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Items.Where(i => i.Selected))
            {
                var own = new ImportLog();
                var part = item.Build(own);
                log.AddRange(own.Issues);
                if (part == null)
                {
                    left?.Invoke(item, own);
                    continue;
                }

                string id = part.Id;
                for (int k = 2; !ids.Add(id); k++) id = part.Id + "-" + k.ToString(CultureInfo.InvariantCulture);
                if (id != part.Id)
                {
                    if (part.Definition != null) part.BasePartId = "udef-" + id;
                    part.Id = id;
                }

                parts.Add((item, part));
            }

            return parts;
        }

        /// <summary>What <see cref="Bring"/> would do with a part.</summary>
        public static PartImportState StateOf(CustomPart part, PartLibrary library)
        {
            if (library.FindPreset(part.Id) == null) return PartImportState.Added;
            if (library.OwnPart(part.Id) is not { } known) return PartImportState.Refused;
            return JsonSerializer.Serialize(known, RobotWinFormats.Json) == JsonSerializer.Serialize(part, RobotWinFormats.Json) ? PartImportState.Same : PartImportState.Replaced;
        }

        /// <summary>
        /// Puts a part in a library, in place of an earlier import of the same name. A footprint the part carries under a name that is
        /// another footprint's (the program's own, another library's) goes by a name of its own: that one stays as it was.
        /// </summary>
        /// <exception cref="InvalidDataException">The part rests on a model this library does not know.</exception>
        public static PartImportState Bring(CustomPart part, PartLibrary library)
        {
            var state = StateOf(part, library);
            if (state == PartImportState.Refused || state == PartImportState.Same) return state;
            var old = state == PartImportState.Replaced ? library.OwnPart(part.Id) : null;
            if (old != null)
            {
                library.RemovePreset(part.Id);
                if (old.Definition != null || old.Module != null) library.Remove(old.BasePartId);
            }

            try
            {
                part.Register(library, brought: true);
            }
            catch when (old != null)
            {
                old.Register(library, brought: true);   // the new one cannot stand here: the earlier stays
                throw;
            }

            return state;
        }
    }
}
