using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [tolerans-zinciri] The chains of dimensions between two faces of an assembly (CoreSim ToleranceLoop): one is begun from the
    /// ruler's card (two parallel faces measured), kept with the assembly, listed in the tree under its mates, and worked on
    /// in a window beside the view, where the dimension pointed at is drawn on the parts.
    /// </summary>
    public partial class WorldPage
    {
        private ToleranceWindow? _tolerances;
        private bool _chainWanted;   // the next two parallel faces measured are a chain's

        /// <summary>The checks' Tolerans zinciri: the window on the chains there are, or the ruler for the first one's two faces.</summary>
        public void OpenTolerances()
        {
            if (World is not { } world) return;
            if (world.ToleranceChains is { Count: > 0 } chains) ShowChain(chains[0].Id);
            else PickChain();
        }

        /// <summary>The ruler in hand: the next two faces measured are a chain's ends.</summary>
        internal void PickChain()
        {
            _chainWanted = true;
            if (Scene.Tool != WorldTool.Measure) SetTool(WorldTool.Measure);
            ClearMeasure();
            W.Status = "Zincirin iki yüzünü seçin";
        }

        /// <summary>The ruler's card's button: a chain between the two faces measured. A chain was asked for: it is made at once.</summary>
        private (string Label, Action Do)? ChainAct(MeasureResult r, (MateFeature From, MateFeature To)? ends)
        {
            bool wanted = _chainWanted;
            _chainWanted = false;
            if (ends is not { } e || World is not { } world) return null;
            if (r.GapKind != "faces" || world.Mates is not { Count: > 0 } && e.From.Object != e.To.Object)
            {
                if (wanted) Dispatcher.BeginInvoke(new Action(() => W.Status = Lang.T(r.GapKind != "faces" ? "İki yüz paralel değil" : "Bu iki yüzün arasını bağlar tutmuyor")));
                return null;
            }

            void Make() => AddChain(e.From, e.To);
            if (wanted) Dispatcher.BeginInvoke(new Action(Make));
            return (Lang.T("Tolerans zinciri"), Make);
        }

        internal void AddChain(MateFeature from, MateFeature to)
        {
            if (World is not { } world) return;
            var (loop, why) = LoopOf(world, from, to);
            if (loop == null)
            {
                W.Status = Lang.Event(why!.Value.Text, why.Value.English);
                return;
            }

            string id = ToleranceChain.NewId(world);
            string name = (world.Find(from.Object)?.Name ?? from.Object) + (from.Object == to.Object ? string.Empty : " ↔ " + (world.Find(to.Object)?.Name ?? to.Object));
            Edit("Tolerans zinciri eklendi", () => (world.ToleranceChains ??= new List<ToleranceChain>()).Add(new ToleranceChain { Id = id, Name = name, From = from.Clone(), To = to.Clone() }));
            ShowChain(id);
        }

        internal void RemoveChain(ToleranceChain chain)
        {
            if (World is not { } world) return;
            Edit("Tolerans zinciri silindi", () =>
            {
                world.ToleranceChains!.RemoveAll(c => c.Id == chain.Id);
                if (world.ToleranceChains.Count == 0) world.ToleranceChains = null;
            });
        }

        /// <summary>A change to a chain, as one step to undo.</summary>
        internal void EditChain(string id, Action<ToleranceChain> change)
        {
            if (World?.ToleranceChains?.FirstOrDefault(c => c.Id == id) is { } chain) Edit("Tolerans zinciri değişti", () => change(chain));
        }

        internal void ShowChain(string id)
        {
            if (_tolerances == null)
            {
                _tolerances = new ToleranceWindow(this) { Owner = Window.GetWindow(this) };
                _tolerances.Closed += (_, _) =>
                {
                    _tolerances = null;
                    ClearMeasure();
                };
                _tolerances.Pick(id);
                if (Unattended.Active) _tolerances.ShowActivated = false;
                _tolerances.Show();
                return;
            }

            _tolerances.Pick(id);
            _tolerances.Activate();
        }

        /// <summary>The chain between two faces as the parts stand now; a shaft's play once its part's surface is read (that is done beside the window).</summary>
        internal (ToleranceLoop? Loop, (string Text, string English)? Why) LoopOf(WorldDocument world, MateFeature from, MateFeature to) => ToleranceLoop.Between(world, from, to, f =>
        {
            if (f.Kind != MateFeatureKind.Axis) return null;
            var map = Scene.SurfaceMapOf(f.Object);
            if (map is { IsCompletedSuccessfully: true, Result: { } read }) return read.RadiusAbout(f.Origin, f.Direction);
            if (map is { IsCompleted: false }) map.ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
            {
                _tolerances?.Refresh();
                BuildTree();
            })), System.Threading.Tasks.TaskScheduler.Default);
            return null;
        });

        /// <summary>A dimension's line on the parts, straight along the gap at its far end; null: the whole gap's.</summary>
        internal void ShowDimension(ToleranceLoop loop, ToleranceLink? link)
        {
            var (from, to) = link != null ? (link.From, link.To) : (loop.Links[0].From, loop.Links[loop.Links.Count - 1].To);
            double along = (to - from).Dot(loop.Way);
            var start = to - loop.Way * along;
            Scene.ShowSpan(new Point3D(start.X, start.Y, start.Z), new Point3D(to.X, to.Y, to.Z), MeasureMm(link?.Length ?? loop.Gap));
        }

        internal WorldDocument? ChainWorld => World;

        internal IReadOnlyList<ToleranceChain> Chains => World?.ToleranceChains ?? (IReadOnlyList<ToleranceChain>)Array.Empty<ToleranceChain>();

        internal ToleranceChain? ChainOf(string id) => Chains.FirstOrDefault(c => c.Id == id);

        internal (ToleranceLoop? Loop, (string Text, string English)? Why) LoopOf(ToleranceChain chain) => LoopOf(World!, chain.From, chain.To);

        // ------------------------------------------------------------------ the tree

        /// <summary>What the Toleranslar rows show, for the tree's signature.</summary>
        private int ChainKey(WorldDocument world)
        {
            var h = new HashCode();
            foreach (var c in world.ToleranceChains ?? Enumerable.Empty<ToleranceChain>()) h.Add((c.Id, c.Name, ChainNote(world, c)));
            return h.ToHashCode();
        }

        /// <summary>A chain in short: its gap with its worst case, and whether it keeps its limits (worst case: yes; within ±3σ: nearly; else not).</summary>
        private (string Note, (string Text, string Kind)? Chip) ChainNote(WorldDocument world, ToleranceChain c)
        {
            var (loop, why) = LoopOf(world, c.From, c.To);
            if (loop == null) return (string.Empty, (Lang.Event(why!.Value.Text, why.Value.English), "stop"));
            try
            {
                var stack = loop.Stack(world, c);
                var worst = stack.WorstCase;
                string note = (stack.Mean * 1000).ToString("0.###", CultureInfo.CurrentCulture) + " ±" + ((worst.Max - worst.Min) * 500).ToString("0.###", CultureInfo.CurrentCulture) + " mm";
                if (c.Least == null && c.Most == null) return (note, null);
                if (!(worst.Min < c.Least - 1e-9) && !(worst.Max > c.Most + 1e-9)) return (note, (Lang.T("Her zaman sınırların içinde"), "run"));
                double outside = stack.ShareOutside(c.Least, c.Most);
                return (note, (Lang.T("Sınır dışı") + ": " + ToleranceReport.Percent(outside, CultureInfo.CurrentCulture), outside < 0.0027 ? "stop" : "fault"));
            }
            catch (ArgumentException)
            {
                return (string.Empty, (Lang.T("Bir ölçünün toleransı yok"), "stop"));
            }
        }

        private void ChainRows(WorldDocument world)
        {
            if (world.ToleranceChains is not { Count: > 0 } chains || !Section("§tolerance", "Tolerans zincirleri", chains.Count)) return;
            foreach (var c in chains.Take(200))
            {
                string id = c.Id;
                var (note, chip) = ChainNote(world, c);
                var row = TreeRow(0, Kind.Tolerance, c.Name, note, false, false, null, chip, () =>
                {
                    ShowChain(id);
                    PickTreeLink("chain", id);
                }, null, IsTreeLink("chain", id));
                var menu = new ContextMenu();
                var open = new MenuItem { Header = Lang.T("Aç") };
                open.Click += (_, _) => ShowChain(id);
                menu.Items.Add(open);
                var gone = new MenuItem { Header = Lang.T("Sil") };
                gone.Click += (_, _) =>
                {
                    if (World?.ToleranceChains?.FirstOrDefault(x => x.Id == id) is { } chain) RemoveChain(chain);
                };
                menu.Items.Add(gone);
                row.ContextMenu = menu;
                TreePanel.Children.Add(row);
            }
        }

        // ------------------------------------------------------------------ the snapshot check

        /// <summary>
        /// --snapshot --page world --fault tolerance: a chain made as a user makes one — the checks' command, two faces clicked in
        /// the view — its figures, a tolerance typed for one dimension, one that cannot be read refused, a limit, and undo.
        /// </summary>
        private void ToleranceSnapshot()
        {
            var w = new WorldDocument { Title = "Kapak boşluğu", IsAssembly = true };
            var plate = w.AddBody("box", 0.2, 0.14, 0.01, new WorldPose());
            plate.Name = "Taban";
            plate.IsStatic = true;
            var block = w.AddBody("box", 0.05, 0.05, 0.03, new WorldPose { X = -0.05, Z = 0.01 });
            block.Name = "Blok";
            var lid = w.AddBody("box", 0.05, 0.05, 0.005, new WorldPose { X = -0.05, Z = 0.042 });
            lid.Name = "Kapak";
            var post = w.AddBody("box", 0.03, 0.03, 0.06, new WorldPose { X = 0.05, Z = 0.01 });
            post.Name = "Direk";
            MateFeature Face(WorldObject o, double z, bool up) => MateFeature.In(o.Id, MateFeatureKind.Plane, new Vec3(0, 0, z), up ? Vec3.UnitZ : -Vec3.UnitZ);
            w.Mates = new List<WorldMate>
            {
                new WorldMate { Id = "MT1", A = Face(plate, 0.01, true), B = Face(block, 0, false) },
                new WorldMate { Id = "MT2", A = Face(block, 0.03, true), B = Face(lid, 0, false), Value = 0.002 },
                new WorldMate { Id = "MT3", A = Face(plate, 0.01, true), B = Face(post, 0, false) }
            };
            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.UpdateLayout();
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " — " + detail);
            }

            bool Pick(string name, Vec3 local)
            {
                var o = World!.Objects.First(x => x.Name == name);
                var at = o.Pose.ToWorld(local);
                if (Scene.ScreenOf(new Point3D(at.X, at.Y, at.Z)) is not { } screen || Scene.SpotAt(screen) is not { } hit || hit.Id != o.Id) return false;
                OnMeasureSpot(hit);
                return true;
            }

            OpenTolerances();
            Check("zincir yokken cetvel ele gelir", Scene.Tool == WorldTool.Measure && _tolerances == null, Scene.Tool.ToString());
            bool picked = Pick("Kapak", new Vec3(0, 0, 0.005)) && Pick("Direk", new Vec3(0, 0, 0.06));
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var chain = World!.ToleranceChains?.FirstOrDefault();
            Check("iki yüz tıklanınca zincir ve penceresi", picked && chain != null && _tolerances != null, chain?.Name ?? "yok");
            if (chain != null && _tolerances is { } window)
            {
                window.UpdateLayout();
                Check("dört ölçü bulundu", window.Dimensions == 4, window.Dimensions + " satır: " + window.Said);
                Check("aralık 23 ± 0,7 mm (5 ± 0,1, 2 ± 0,1, 30 ± 0,2, 60 ± 0,3)", window.Said.Contains("23") && window.Worst is var (lo, hi) && Math.Abs(lo - 0.0223) < 1e-9 && Math.Abs(hi - 0.0237) < 1e-9, window.Said);
                window.Type("MT2", "±0,05");
                Check("bir ölçünün toleransı yazılır", World.ToleranceChains![0].Own.TryGetValue("MT2", out string? own) && own == "±0,05" && Math.Abs(window.Worst.Max - 0.02365) < 1e-9, window.Said);
                window.Type("MT2", "gevşek");
                Check("okunamayan alınmaz", World.ToleranceChains![0].Own["MT2"] == "±0,05", World.ToleranceChains![0].Own["MT2"]);
                window.Limits("22,5", "23,5");
                Check("sınırlar", World.ToleranceChains![0].Least == 0.0225 && World.ToleranceChains![0].Most == 0.0235, window.Said);
                W.Undo();
                W.Undo();
                Check("geri al", World!.ToleranceChains![0].Least == null && window.Dimensions == 4, window.Said);
                window.Limits("22,5", "23,5");
                window.Point(2);
                window.UpdateLayout();
                App.SnapshotTarget = App.SnapshotPath?.Contains("view") == true ? null : window.Content as FrameworkElement;
            }

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
        }
    }
}
