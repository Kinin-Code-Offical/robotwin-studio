using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] An assembly's tree as a CAD assembly's: each part's freedom before its subtitle (fully defined,
    /// how many ways it can still move, over-defined) and a Bağlar folder with the mates and the joints, each mate's state
    /// a dot (holds, does not hold, contradicts another). The mates are solved on a copy of the assembly, so drawing the
    /// tree moves nothing; again only when the assembly changed.
    /// </summary>
    public partial class WorldPage
    {
        private WorldDocument? _mateStateWorld;
        private int _mateStateKey;
        private MateSolveResult? _mateState;

        /// <summary>The assembly's mates and freedoms as they stand; null in a world or when they cannot be solved.</summary>
        private MateSolveResult? SolvedMates(WorldDocument world)
        {
            if (!world.IsAssembly) return null;
            // keyed on what a solve reads (the mates, the parts' places, what is fixed and joined), not on an edit count:
            // the tree is built in the same change event that would count the edit, sometimes before it
            int key = MateKey(world);
            if (ReferenceEquals(_mateStateWorld, world) && _mateStateKey == key) return _mateState;
            _mateStateWorld = world;
            _mateStateKey = key;
            try
            {
                _mateState = MateSolver.Solve(world.Clone());
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is ArithmeticException)
            {
                _mateState = null;
            }

            return _mateState;
        }

        /// <summary>[bag-secim] What the mates leave each part, for the view's badges.</summary>
        private void ShowMateFreedoms()
        {
            var left = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (World is { IsAssembly: true, Mates.Count: > 0 } world && SolvedMates(world) is { } state)
                foreach (var o in world.Objects)
                    if (Mated(world, o.Id) && state.Objects.TryGetValue(o.Id, out var f)) left[o.Id] = f.Fixed ? 0 : f.Freedom;
            Scene.MateFreedoms = left;
        }

        /// <summary>A hash of everything a mate solve reads.</summary>
        private static int MateKey(WorldDocument world)
        {
            var h = new HashCode();
            foreach (var m in world.Mates ?? Enumerable.Empty<WorldMate>())
            {
                h.Add(m.Id);
                h.Add(m.Kind);
                h.Add(m.Value);
                h.Add(m.Value2);
                h.Add(m.PressFit);
                foreach (var f in m.Features)
                {
                    h.Add(f.Object);
                    h.Add(f.Kind);
                    h.Add(f.X);
                    h.Add(f.Y);
                    h.Add(f.Z);
                    h.Add(f.DX);
                    h.Add(f.DY);
                    h.Add(f.DZ);
                }
            }

            foreach (var o in world.Objects)
            {
                h.Add(o.Id);
                h.Add(o.IsStatic);
                h.Add(o.Pose.X);
                h.Add(o.Pose.Y);
                h.Add(o.Pose.Z);
                h.Add(o.Pose.Roll);
                h.Add(o.Pose.Pitch);
                h.Add(o.Pose.Yaw);
            }

            foreach (var j in world.Joints)
            {
                h.Add(j.ObjectA);
                h.Add(j.ObjectB);
                h.Add(j.Kind);
            }

            return h.ToHashCode();
        }

        private static bool Mated(WorldDocument world, string id) =>
            world.Mates?.Any(m => m.A.Object == id || m.B.Object == id || m.C?.Object == id || m.D?.Object == id) == true;

        /// <summary>
        /// A part's freedom in an assembly: over-defined (a mate of it contradicts another), fixed, the solver's count when
        /// it has mates, its joint's when it is joined (fixed 0, a hinge or a slider 1), else free (6).
        /// </summary>
        private (string Text, string Kind)? FreedomChip(WorldDocument world, WorldObject o)
        {
            if (!world.IsAssembly) return null;
            var state = SolvedMates(world);
            if (state != null && world.Mates != null && world.Mates.Any(m => (m.A.Object == o.Id || m.B.Object == o.Id)
                    && state.Mates.Any(s => s.MateId == m.Id && s.State == MateSolveState.OverDefined)))
                return (Lang.T("Fazla tanımlı"), "fault");
            if (o.IsStatic) return (Lang.T("Sabit"), "run");
            int free;
            if (state != null && Mated(world, o.Id) && state.Objects.TryGetValue(o.Id, out var f)) free = f.Fixed ? 0 : f.Freedom;
            else if (world.Joints.FirstOrDefault(j => j.ObjectA == o.Id && !string.IsNullOrEmpty(j.ObjectB)) is { } joint)
                free = joint.Kind switch { WorldJointKind.Fixed => 0, WorldJointKind.Hinge => 1, WorldJointKind.Slider => 1, _ => 3 };
            else free = 6;
            return free == 0 ? (Lang.T("Tam tanımlı"), "run") : (Lang.T($"{free} serbestlik"), "free");
        }

        /// <summary>A mate's kind in words.</summary>
        private static string MateLabel(MateKind kind) => kind switch
        {
            MateKind.Mate => "Yüz yüze",
            MateKind.Flush => "Aynı hiza",
            MateKind.Concentric => "Eş eksenli",
            MateKind.Coincident => "Çakışık",
            MateKind.Parallel => "Paralel",
            MateKind.Perpendicular => "Dik",
            MateKind.Distance => "Mesafe",
            MateKind.Angle => "Açı",
            MateKind.LimitDistance => "Sınırlı mesafe",
            MateKind.LimitAngle => "Sınırlı açı",
            MateKind.Symmetric => "Simetrik",
            MateKind.Width => "Genişlik",
            MateKind.Gear => "Dişli",
            _ => kind.ToString()
        };

        /// <summary>The Bağlar folder's mate rows: kind and number, the two parts, the state's dot (its reason in the tooltip).</summary>
        private void MateRows(WorldDocument world)
        {
            if (world.Mates == null) return;
            var state = SolvedMates(world);
            var numbers = new Dictionary<MateKind, int>();
            foreach (var m in world.Mates.Take(200))
            {
                numbers[m.Kind] = numbers.TryGetValue(m.Kind, out int n) ? n + 1 : 1;
                string a = world.Find(m.A.Object) is { } oa ? Lang.Name(oa.Name) : "?", b = world.Find(m.B.Object) is { } ob ? Lang.Name(ob.Name) : "?";   // the user's names as written
                var status = state?.Mates.FirstOrDefault(s => s.MateId == m.Id);
                (string Text, string Kind)? chip = status?.State switch
                {
                    MateSolveState.Satisfied => (Lang.T("Tutuyor"), "run"),
                    MateSolveState.OverDefined => (Lang.T(status.Reason ?? "Fazla tanımlı"), "fault"),
                    MateSolveState.Unsolved => (Lang.T(status.Reason ?? "Tutmuyor"), "stop"),
                    _ => null
                };
                string first = m.A.Object, mateId = m.Id;
                var row = TreeRow(0, Kind.Mate, Lang.T(MateLabel(m.Kind)) + " " + numbers[m.Kind], a + " ↔ " + b, false, false, null, chip, () =>
                {
                    Scene.Select(first);
                    PickTreeLink("mate", mateId);   // Delete takes the mate, not the part
                }, null, IsTreeLink("mate", mateId));
                row.ContextMenu = TreeLinkMenu("mate", mateId);
                var mate = m;
                row.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount != 2) return;
                    EditMate(mate);   // [bag-duzenle]
                    e.Handled = true;
                };
                TreePanel.Children.Add(row);
            }
        }

        /// <summary>
        /// The mate or joint row picked in the tree: its first part is selected (the inspector shows its links), and Delete
        /// or the row's menu removes the link, not the part (Delete took the part with it). Picking anything else lets go.
        /// </summary>
        private (string Kind, string Id)? _treeLink;

        private void PickTreeLink(string kind, string id)
        {
            _treeLink = (kind, id);
            BuildPalette();
        }

        private bool IsTreeLink(string kind, string id) => _treeLink is { } l && l.Kind == kind && l.Id == id;

        /// <summary>Removes the mate or joint picked in the tree; false when none is.</summary>
        private bool DeleteTreeLink()
        {
            if (_treeLink is not { } link || World is not { } world) return false;
            _treeLink = null;
            if (link.Kind == "mate" && world.Mates?.FirstOrDefault(m => m.Id == link.Id) is { } mate)
            {
                Edit(Lang.T(MateLabel(mate.Kind)) + " " + Lang.T("silindi"), () => world.Mates!.Remove(mate));
                return true;
            }

            if (link.Kind == "chain" && world.ToleranceChains?.FirstOrDefault(c => c.Id == link.Id) is { } chain)   // [tolerans-zinciri]
            {
                RemoveChain(chain);
                return true;
            }

            if (link.Kind == "joint" && world.Joints.FirstOrDefault(j => j.Id == link.Id) is { } joint)
            {
                Edit("Bağlantı çözüldü", () => world.Joints.Remove(joint));
                return true;
            }

            return false;
        }

        private ContextMenu TreeLinkMenu(string kind, string id)
        {
            var menu = new ContextMenu();
            var world = World;
            // the parts it joins (picked, the inspector shows its links and values)
            var ids = new List<string>();
            WorldMate? mate = null;
            if (world != null && kind == "mate" && world.Mates?.FirstOrDefault(m => m.Id == id) is { } m)
            {
                mate = m;
                ids.AddRange(new[] { m.A.Object, m.B.Object, m.C?.Object, m.D?.Object }.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct());
            }
            else if (world != null && world.Joints.FirstOrDefault(j => j.Id == id) is { } joint)
                ids.AddRange(new[] { joint.ObjectA, joint.ObjectB }.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct());
            foreach (var partId in ids)
                if (world?.Find(partId) is { } part)
                {
                    var pick = new MenuItem { Header = Lang.Name(part.Name) + " · " + Lang.T("seç") };
                    Lang.SetKeep(pick, true);
                    pick.Click += (_, _) => Scene.Select(part.Id);
                    menu.Items.Add(pick);
                }

            if (mate != null && ids.Count > 0)
            {
                var value = new MenuItem { Header = Lang.T("Bağı düzenle") };
                var changed = mate;
                value.Click += (_, _) => EditMate(changed);   // [bag-duzenle] Pages/WorldPage.MatePanel.cs
                menu.Items.Add(value);
                if (mate.Kind == MateKind.Concentric)
                {
                    var press = new MenuItem { Header = Lang.T("Baskı geçme"), IsCheckable = true, IsChecked = mate.PressFit };
                    var picked = mate;
                    press.Click += (_, _) => Edit(Lang.T("Baskı geçme"), () => picked.PressFit = !picked.PressFit);
                    menu.Items.Add(press);
                }
            }

            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var remove = new MenuItem { Header = kind == "mate" ? "Bağı sil" : "Bağlantıyı çöz", InputGestureText = "Del" };
            remove.Click += (_, _) =>
            {
                _treeLink = (kind, id);
                DeleteTreeLink();
            };
            menu.Items.Add(remove);
            return menu;
        }
    }
}
