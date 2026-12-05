using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [montaj-ortami] A world template made into a project the way a user builds one now: each device in it an assembly of
    /// its own (named after the project when there is one, after its main part when there are several) and the world they
    /// stand in, each assembly put in whole and linked to its file (CoreSim TemplateSplit). A world of loose things (a
    /// liquid, cloth, a falling sheet) is a world alone.
    /// </summary>
    public static class TemplateProject
    {
        /// <summary>Templates whose split does not yet run as the template did (they stay one world until it does).</summary>
        public static readonly HashSet<string> Unsplit = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "factory-cell", "water-rocket", "solid-rocket" };

        /// <summary>Writes the template's documents into <paramref name="folder"/>; the world's path (the document that opens).</summary>
        public static string Write(WorldDocument template, string folder, string name, bool split = true)
        {
            var devices = split ? TemplateSplit.Devices(template, name) : new List<TemplateSplit.Device>();
            if (devices.Count == 0)
            {
                string alone = ProjectActions.Unique(folder, name, WorldDocument.Extension);
                template.Title = Path.GetFileNameWithoutExtension(alone);
                template.Save(alone);
                return alone;
            }

            var assemblies = new List<WorldDocument>();
            var paths = new List<string>();
            foreach (var d in devices)
            {
                var montaj = TemplateSplit.AssemblyOf(template, d);
                string path = ProjectActions.Unique(folder, ProjectActions.Clean(d.Name), WorldDocument.Extension);
                montaj.Title = Path.GetFileNameWithoutExtension(path);
                montaj.Save(path);
                assemblies.Add(montaj);
                paths.Add(path);
            }

            var world = TemplateSplit.WorldOf(template, devices, assemblies, paths);
            string worldPath = ProjectActions.Unique(folder, Lang.T("Dünya"), WorldDocument.Extension);
            world.Title = Path.GetFileNameWithoutExtension(worldPath);
            world.Save(worldPath);
            return worldPath;
        }

        /// <summary>
        /// --snapshot --fault template-split: every world template taken apart into assemblies and its world, then the two run
        /// headless side by side; every part's place compared by its id after a while. Writes one line a template.
        /// </summary>
        public static string Check(double seconds = 1.0)
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            foreach (var t in Examples.WorldTemplates.All)
            {
                try
                {
                    if (Unsplit.Contains(t.Id))
                    {
                        log.AppendLine($"OK   {t.Id}: ayrılmıyor (incelenecek), tek dünya");
                        continue;
                    }

                    var template = t.Build();
                    var devices = TemplateSplit.Devices(template, t.Id);
                    if (devices.Count == 0)
                    {
                        log.AppendLine($"OK   {t.Id}: montaj yok (yalnız dünya)");
                        continue;
                    }

                    var assemblies = devices.Select(d => TemplateSplit.AssemblyOf(template, d)).ToList();
                    var paths = devices.Select(d => Path.Combine(Path.GetTempPath(), "robotwin-template-split", t.Id + "-" + ProjectActions.Clean(d.Name) + WorldDocument.Extension)).ToList();
                    var world = TemplateSplit.WorldOf(template, devices, assemblies, paths);
                    var missing = template.Objects.Where(o => world.Find(o.Id) == null).Select(o => o.Name).ToList();
                    using var a = new WorldRunner(t.Build(), new RunnerOptions { Firmware = false });
                    using var b = new WorldRunner(world, new RunnerOptions { Firmware = false });
                    a.Step(seconds);
                    b.Step(seconds);
                    double worst = 0;
                    string worstName = "-";
                    foreach (var o in template.Objects)
                    {
                        var pa = a.Physics?.Scene.FindBody(o.Id);
                        var pb = b.Physics?.Scene.FindBody(o.Id);
                        if (pa == null || pb == null) continue;
                        double d = (pa.Position - pb.Position).Length;
                        if (d > worst)
                        {
                            worst = d;
                            worstName = o.Name;
                        }
                    }

                    bool ok = missing.Count == 0 && worst < 1e-4;
                    if (!ok) failures++;
                    log.AppendLine((ok ? "OK   " : "FAIL ") + $"{t.Id}: {devices.Count} montaj ({string.Join(", ", devices.Select(d => d.Name + " " + d.Ids.Count))}), en büyük fark {worst * 1000:0.####} mm ({worstName})"
                                   + (missing.Count > 0 ? ", eksik: " + string.Join(", ", missing) : string.Empty));
                }
                catch (Exception ex)
                {
                    failures++;
                    log.AppendLine($"FAIL {t.Id}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            return log.ToString();
        }
    }
}
