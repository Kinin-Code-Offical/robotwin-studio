using System;
using System.Collections.Generic;
using System.Linq;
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
        private int _mateStateEdits = -1;
        private MateSolveResult? _mateState;

        /// <summary>The assembly's mates and freedoms as they stand; null in a world or when they cannot be solved.</summary>
        private MateSolveResult? SolvedMates(WorldDocument world)
        {
            if (!world.IsAssembly) return null;
            if (ReferenceEquals(_mateStateWorld, world) && _mateStateEdits == _worldEdits) return _mateState;
            _mateStateWorld = world;
            _mateStateEdits = _worldEdits;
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
                string a = world.Find(m.A.Object)?.Name ?? "?", b = world.Find(m.B.Object)?.Name ?? "?";
                var status = state?.Mates.FirstOrDefault(s => s.MateId == m.Id);
                (string Text, string Kind)? chip = status?.State switch
                {
                    MateSolveState.Satisfied => (Lang.T("Tutuyor"), "run"),
                    MateSolveState.OverDefined => (Lang.T(status.Reason ?? "Fazla tanımlı"), "fault"),
                    MateSolveState.Unsolved => (Lang.T(status.Reason ?? "Tutmuyor"), "stop"),
                    _ => null
                };
                string first = m.A.Object;
                Palette.Children.Add(TreeRow(0, Kind.Mate, Lang.T(MateLabel(m.Kind)) + " " + numbers[m.Kind], a + " ↔ " + b, false, false, null, chip,
                    () => Scene.Select(first), null));
            }
        }
    }
}
