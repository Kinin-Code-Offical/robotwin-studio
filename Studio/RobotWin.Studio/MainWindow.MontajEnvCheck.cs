using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        /// <summary>
        /// [montaj-ortami] --snapshot --fault montaj-ortam: an assembly built the way a user builds one today, through the
        /// real workspace and pages. A project folder of its own; + → Montaj makes an empty assembly; a circuit and two
        /// parts go in as the explorer's "Montaja ekle" puts them (each part a body of its own identity); the assembly is
        /// saved, closed and opened again with the same bodies; then it goes into a world as a linked assembly. Results
        /// go to a log beside the snapshot. Steps for the assembly environment's own interface are added as it comes.
        /// </summary>
        internal void RunMontajEnvironmentCheck(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + (detail.Length > 0 ? " — " + detail : string.Empty));
            }

            string folder = Path.Combine(Path.GetTempPath(), "robotwin-montaj-ortam", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(folder);
                OpenProject(folder, null);
                Check("proje klasörü açık", string.Equals(ProjectFolder?.TrimEnd(Path.DirectorySeparatorChar), folder, StringComparison.OrdinalIgnoreCase), ProjectFolder ?? "yok");

                // the documents an assembly is made of: a circuit with a board, two parts
                string circuit = ProjectActions.Create(folder, "project", "Kontrol");
                var pkg = ProjectPackage.Load(circuit);
                pkg.Schematic.AddPart(W.Library, "arduino-uno", new GridPoint(0, 0));
                pkg.Save(circuit);
                string partA = ProjectActions.Create(folder, "model", "Taban");
                string partB = ProjectActions.Create(folder, "model", "Kol");
                foreach (var part in new[] { partA, partB })
                {
                    // a part with a body in it, as a user models one before putting it in an assembly
                    var doc = ModelDocument.Load(part);
                    ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    doc.Save(part);
                }

                Check("iki parçanın kimliği ayrı", ModelDocument.Load(partA).Uid != ModelDocument.Load(partB).Uid);

                // + → Montaj: an empty assembly of the project's own
                AddToProject("robot");
                var tab = W.ActiveDocument;
                Check("boş montaj açık", tab.World is { IsAssembly: true } && tab.World.Objects.Count == 0, tab.TabTitle);
                Check("montaj sayfası", _current == "world", _current);
                string? montajPath = tab.FilePath;
                Check("montaj projede kayıtlı", montajPath != null && File.Exists(montajPath) && WorldRobots.IsRobotFile(montajPath), montajPath ?? "yok");

                // Montaja ekle: the circuit and the two parts
                Check("devre montaja girdi", AddFileTo(tab, circuit, null), W.Status);
                int afterCircuit = tab.World!.Objects.Count;
                Check("devrenin kartı montajda", tab.World.Objects.Any(o => o.Kind == WorldObjectKind.Component || o.Kind == WorldObjectKind.Board), afterCircuit + " nesne");
                Check("aynı devre ikinci kez girmez", !AddFileTo(tab, circuit, null) && tab.World.Objects.Count == afterCircuit, W.Status);
                Check("Taban montaja girdi", AddFileTo(tab, partA, null), W.Status);
                Check("Kol montaja girdi", AddFileTo(tab, partB, null), W.Status);
                // a part's body is known by its file (ModelPath); a board by its part identity (PartUid)
                string[] Bodies(WorldDocument w) => w.Objects.Where(o => o.ModelPath != null).Select(o => Path.GetFileName(o.ModelPath!)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
                var bodies = Bodies(tab.World);
                Check("iki parça ayrı gövde, her biri kendi dosyasının", bodies.SequenceEqual(new[] { "Kol" + ModelDocument.Extension, "Taban" + ModelDocument.Extension }, StringComparer.OrdinalIgnoreCase), string.Join(", ", bodies));
                int boards = tab.World.Objects.Count(o => o.PartUid != null);
                Check("kart bir kez", boards == 1, string.Join("; ", tab.World.Objects.Where(o => o.PartUid != null).Select(o => o.Name)));

                // saved, closed and opened again
                int count = tab.World.Objects.Count;
                W.SaveWorld(tab, montajPath!);
                W.Close(tab);
                Check("montaj kapandı", W.FindOpen(montajPath!) == null);
                OpenFile(montajPath!);
                var again = W.FindOpen(montajPath!);
                Check("montaj yeniden açıldı", again?.World is { IsAssembly: true }, again?.TabTitle ?? "yok");
                Check("aynı nesneler", again?.World?.Objects.Count == count, $"{again?.World?.Objects.Count} / {count}");
                var bodiesAgain = again?.World != null ? Bodies(again.World) : Array.Empty<string>();
                Check("parçalar dosyalarıyla korundu", bodiesAgain.SequenceEqual(bodies, StringComparer.OrdinalIgnoreCase), string.Join(", ", bodiesAgain));

                // into a world: the assembly linked to its file
                AddToWorld(montajPath!);
                var world = W.ActiveDocument;
                Check("dünya açık", world.World is { IsAssembly: false }, world.TabTitle);
                var placed = world.World == null ? null : world.World.Robots?.FirstOrDefault();
                Check("montaj dünyada, dosyasına bağlı", placed != null && string.Equals(Path.GetFullPath(placed.SourcePath ?? "?"), Path.GetFullPath(montajPath!), StringComparison.OrdinalIgnoreCase),
                    placed == null ? "yok" : placed.Name + " · " + placed.SourcePath);
                Check("montaj dünyada güncel", placed != null && WorldRobots.StateOf(placed, W.Library, out _) == RobotLinkState.UpToDate, placed == null ? "yok" : WorldRobots.StateOf(placed, W.Library, out _).ToString());
            }
            catch (Exception ex)
            {
                Check("beklenmeyen hata", false, ex.ToString());
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            File.WriteAllText(logPath, log.ToString());
            W.Status = failures == 0 ? "Montaj ortamı uçtan uca: tümü geçti" : $"Montaj ortamı uçtan uca: {failures} hata";
        }
    }
}
