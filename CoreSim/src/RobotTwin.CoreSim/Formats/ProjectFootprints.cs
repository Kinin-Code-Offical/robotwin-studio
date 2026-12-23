using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [b57-ayak-izi-projede] The footprints a project was drawn with travel in it. The program makes its own ones from their names; one
    /// drawn in the footprint editor or imported lived only in the user's folder, and on another computer its part left
    /// the board without a word: its pads and holes were missing from the drill file while every check passed.
    /// </summary>
    internal static class ProjectFootprints
    {
        /// <summary>
        /// The footprints the project uses that the program does not make itself, as they are now; one this computer does not know is
        /// kept from the copies the project came with.
        /// </summary>
        public static List<CustomFootprint> Used(ProjectPackage project)
        {
            var ids = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            Collect(project.Schematic, ids);
            foreach (var part in project.Parts)
            {
                if (part.Parameters.TryGetValue("footprint", out var f) && !string.IsNullOrWhiteSpace(f)) ids.Add(f);
                if (part.Module != null) Collect(part.Module.Inner(), ids);
            }

            var used = new List<CustomFootprint>();
            foreach (var id in ids)
            {
                if (ModuleBuilder.SpecForFootprint(id) != null) continue;   // a module's board comes with its part
                if (FootprintLibrary.UserIds.Contains(id) && FootprintLibrary.Get(id) is { } fp) used.Add(CustomFootprint.From(fp));
                else if (project.Footprints.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) is { } brought) used.Add(brought);
            }

            return used;
        }

        private static IEnumerable<BoardDocument> Boards(Schematic s) =>
            new[] { s.Board }.Concat(s.ExtraBoards.Select(b => b.Document)).Where(b => b != null).Select(b => b!);

        private static void Collect(Schematic s, ISet<string> ids)
        {
            foreach (var p in s.Parts)
                if (p.Parameters.TryGetValue("footprint", out var f) && !string.IsNullOrWhiteSpace(f)) ids.Add(f);
            foreach (var c in Boards(s).SelectMany(b => b.Components))
                if (!string.IsNullOrWhiteSpace(c.FootprintId)) ids.Add(c.FootprintId);
        }

        /// <summary>
        /// Makes the project's footprints known. The project keeps the ones it was drawn with: where this computer has another
        /// footprint by the same name, the project's copy goes by a name of its own and its parts point at that.
        /// </summary>
        public static void Bring(ProjectPackage project)
        {
            foreach (var f in project.Footprints)
            {
                if (string.IsNullOrWhiteSpace(f.Id)) continue;
                string id = f.Id, own = Bring(f.ToFootprint());
                if (own == id) continue;
                f.Id = own;
                foreach (var board in Boards(project.Schematic))
                {
                    foreach (var c in board.Components.Where(c => string.Equals(c.FootprintId, id, StringComparison.OrdinalIgnoreCase)))
                    {
                        c.FootprintId = own;
                        var part = project.Schematic.Parts.FirstOrDefault(p => !string.IsNullOrEmpty(c.PartUid) ? p.Uid == c.PartUid : string.Equals(p.RefDes, c.RefDes, StringComparison.OrdinalIgnoreCase));
                        if (part != null) part.Parameters["footprint"] = own;   // also where the name came from the part's library entry
                    }
                }

                foreach (var p in project.Schematic.Parts)
                    if (p.Parameters.TryGetValue("footprint", out var was) && string.Equals(was, id, StringComparison.OrdinalIgnoreCase)) p.Parameters["footprint"] = own;
            }
        }

        /// <summary>A footprint a document brings: known by its name, or by one of its own when that name is another footprint's here.</summary>
        public static string Bring(Footprint fp)
        {
            var known = FootprintLibrary.Get(fp.Id);
            string mark = Mark(fp);
            if (known == null)
            {
                FootprintLibrary.Register(fp);
                return fp.Id;
            }

            if (Mark(known) == mark) return fp.Id;
            string own = fp.Id + "@" + mark.Substring(0, 6).ToLowerInvariant();
            if (FootprintLibrary.Get(own) is not { } there || Mark(there) != mark) FootprintLibrary.Register(fp.Clone(own));
            return own;
        }

        /// <summary>A footprint's shape in one word: pads, outline, prints and height, whatever its name and its description.</summary>
        private static string Mark(Footprint fp)
        {
            var c = CustomFootprint.From(fp);
            c.Id = c.Description = string.Empty;
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c, RobotWinFormats.Json)))).Replace("-", string.Empty);
        }
    }
}
