using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kayit-eksik] An analysis's result as a file (.rwanalysis), the study the app keeps in a project: written whole from
    /// here, and one written here or by the app read back, so every analysis.* method answers from it with nothing run again.
    /// </summary>
    public sealed partial class ApiSession
    {
        private string? _worldFile;   // the .rwworld that holds the loaded world as it is (null once it is edited)

        private void AddAnalysisFileMethods()
        {
            Add("analysis.save", "{path} → {path, bytes, world_path} — the last analysis's whole result as a .rwanalysis: the app opens it as a study of its world (world_path: the .rwworld the world was loaded from or saved to, null when it is in none), analysis.open reads it back", SaveAnalysis);
            Add("analysis.open", "{path} → analysis.run's answer, world: {title, path, same} and partial — a .rwanalysis written by analysis.save or by the app, for every analysis.* method, with nothing run again; the world it was run on must be the loaded one (error: wrong_world when objects it recorded are not there; same: false when it has been changed since, null when the file does not say); partial: true for the checkpoint of a render cut short, which analysis.resume carries on", OpenAnalysis);
        }

        private JsonNode SaveAnalysis(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string path = J.ReqStr(p, "path");
            if (!path.EndsWith(AnalysisResult.Extension, StringComparison.OrdinalIgnoreCase)) path += AnalysisResult.Extension;
            path = SafePath(path, AnalysisResult.Extension);
            if (r.WorldPath.Length == 0 && _worldFile != null && R is WorldRunner w && SameWorld(r, w.World) == true) r.WorldPath = _worldFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            r.Save(path);
            return new JsonObject { ["path"] = path, ["bytes"] = new FileInfo(path).Length, ["world_path"] = r.WorldPath.Length > 0 ? r.WorldPath : null };
        }

        private JsonNode OpenAnalysis(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "analysis.open needs the world the analysis was run on", "unsupported", null);
            string path = SafePath(J.ReqStr(p, "path"), AnalysisResult.Extension);
            if (!File.Exists(path)) throw ApiException.Missing("file", path);
            AnalysisResult r;
            try
            {
                r = AnalysisResult.Load(path);
            }
            catch (Exception ex) when (ex is EndOfStreamException || ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException)
            {
                throw new ApiException(ApiException.InvalidParams, "'path': not a whole .rwanalysis file (" + Told.Of(ex).English + ")", "invalid_data", "path");
            }

            var lost = r.Channels.Channels.Where(c => c.Name.StartsWith("pose/", StringComparison.Ordinal)).Select(c => c.Name.Split('/')[1]).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(id => w.World.Find(id) == null).ToList();
            if (lost.Count > 0)
                throw new ApiException(ApiException.InvalidParams, "'path': the analysis is of another world, " + (r.WorldPath.Length > 0 ? r.WorldPath : "\"" + r.WorldTitle + "\"") + ": " + lost.Count
                    + " of the objects it recorded are not in the loaded one (" + string.Join(", ", lost.Take(3)) + "); load its world first", "wrong_world", "path");

            _analysisWorld = w.World.Clone();
            foreach (var field in r.HeatFields)   // a file from before the fields kept it: the part's material says it
                if (!(field.Conductivity > 0) && _analysisWorld.Find(field.ObjectId) is { } part) field.Conductivity = Analysis.Fem.StructuralMaterial.For(part.Material).Conductivity;
            bool? same = SameWorld(r, _analysisWorld);
            var made = r.Provenance;
            if (made == null)
            {
                // the app's version that made it is not known, only when and with what it was made
                made = Provenance.Make("analysis", _analysisWorld, r.Settings.Seed, r.Settings.ToJson());
                foreach (var unknown in new[] { "version", "commit", "platform", "runtime", "processors" }) made[unknown] = null;
                made["made_at"] = r.Created.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
            }

            _analysis = r;
            var answer = AnswerOf(r, made);
            answer["world"] = new JsonObject { ["title"] = r.WorldTitle, ["path"] = r.WorldPath.Length > 0 ? r.WorldPath : null, ["same"] = same };
            answer["partial"] = r.Checkpoint != null;
            return answer;
        }

        /// <summary>Whether an analysis was run on this very world, as its record of the run says; null when it has none.</summary>
        private static bool? SameWorld(AnalysisResult r, WorldDocument world) =>
            (string?)r.Provenance?["world"]?["sha256"] is { } hash ? hash == Provenance.WorldHash(world) : (bool?)null;
    }
}
