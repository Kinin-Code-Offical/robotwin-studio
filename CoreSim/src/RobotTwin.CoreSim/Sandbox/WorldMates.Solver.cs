using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[montaj-ortami] How one mate stands after a solve.</summary>
    public enum MateSolveState
    {
        /// <summary>It holds (within the solver's tolerance).</summary>
        Satisfied,

        /// <summary>It cannot hold together with the others: the mates contradict, nothing was moved.</summary>
        Unsolved,

        /// <summary>It holds, but only repeats what other mates already hold (over-defined).</summary>
        OverDefined
    }

    /// <summary>[montaj-ortami] One mate after a solve: its state, its error left (m, or the sine of an angle) and why.</summary>
    public sealed class MateStatus
    {
        public string MateId { get; init; } = "";
        public MateSolveState State { get; init; }
        public double Residual { get; init; }

        /// <summary>Why it is not satisfied (Turkish, for the inspector); null when it is.</summary>
        public string? Reason { get; init; }

        /// <summary>The same in English (for the API).</summary>
        public string? ReasonEnglish { get; init; }
    }

    /// <summary>
    /// [montaj-ortami] An object's freedom left by its mates: how many ways it can still move (0 to 6), and which (world
    /// axes it can slide along and turn about; a screw motion counts as one of each).
    /// </summary>
    public sealed class ObjectFreedom
    {
        public string ObjectId { get; init; } = "";
        public int Freedom { get; init; }
        public List<Vec3> Slides { get; } = new List<Vec3>();
        public List<Vec3> Turns { get; } = new List<Vec3>();

        /// <summary>A point on each turn's axis (world), in the order of <see cref="Turns"/>.</summary>
        public List<Vec3> TurnPoints { get; } = new List<Vec3>();

        /// <summary>It stays put: fixed (anchored, static) or held fully by its mates.</summary>
        public bool Fixed { get; init; }
    }

    /// <summary>[montaj-ortami] The result of solving an assembly's mates.</summary>
    public sealed class MateSolveResult
    {
        /// <summary>Every mate holds (none Unsolved).</summary>
        public bool Solved { get; init; }

        /// <summary>Each mate, in the assembly's order.</summary>
        public List<MateStatus> Mates { get; } = new List<MateStatus>();

        /// <summary>Each mated object's freedom, by object id (unmated objects are not listed).</summary>
        public Dictionary<string, ObjectFreedom> Objects { get; } = new Dictionary<string, ObjectFreedom>(StringComparer.Ordinal);

        /// <summary>The objects the solve moved.</summary>
        public List<string> Moved { get; } = new List<string>();
    }

    /// <summary>
    /// [montaj-ortami] The assembly environment's mate solver (the contract in docs/gelistirici/tasarim/montaj-ortami.md):
    /// rigid parts and their mates' equations, solved by Newton's method in least squares (<see cref="WorldMates"/>),
    /// each mate's state and each part's freedom left; dragging a part moves it only along what its mates leave free.
    /// </summary>
    public static class MateSolver
    {
        /// <summary>
        /// Solves the mates, moving the parts in place. <paramref name="fixedIds"/> stay put as well as the static parts
        /// (anchored). On a contradiction nothing is moved and the mates that cannot all hold are Unsolved.
        /// </summary>
        public static MateSolveResult Solve(WorldDocument w, ISet<string>? fixedIds = null)
        {
            var held = Hold(w, fixedIds);
            try
            {
                var raw = WorldMates.Solve(w);
                return Report(w, raw);
            }
            finally
            {
                Release(held);
            }
        }

        /// <summary>
        /// Moves <paramref name="objectId"/> towards <paramref name="targetPoint"/> (where its origin should go, world) only
        /// as its mates allow, the parts mated to it following; returns the solve.
        /// </summary>
        public static MateSolveResult Drag(WorldDocument w, string objectId, Vec3 targetPoint)
        {
            WorldMates.Drag(w, objectId, targetPoint);
            return Report(w, WorldMates.Solve(w, explain: false));
        }

        private static List<WorldObject> Hold(WorldDocument w, ISet<string>? fixedIds)
        {
            var held = new List<WorldObject>();
            if (fixedIds == null) return held;
            foreach (var id in fixedIds)
                if (w.Find(id) is { IsStatic: false } o)
                {
                    o.IsStatic = true;
                    held.Add(o);
                }

            return held;
        }

        private static void Release(List<WorldObject> held)
        {
            foreach (var o in held) o.IsStatic = false;
        }

        private static MateSolveResult Report(WorldDocument w, MateResult raw)
        {
            var result = new MateSolveResult { Solved = raw.Solved };
            result.Moved.AddRange(raw.Moved);
            var culprits = new HashSet<string>(raw.Culprits, StringComparer.Ordinal);
            foreach (var m in w.Mates ?? new List<WorldMate>())
            {
                var state = raw.State == MateState.Conflicting
                    ? (culprits.Count == 0 || culprits.Contains(m.Id) ? MateSolveState.Unsolved : MateSolveState.Satisfied)
                    : raw.State == MateState.Redundant && culprits.Contains(m.Id) ? MateSolveState.OverDefined : MateSolveState.Satisfied;
                result.Mates.Add(new MateStatus
                {
                    MateId = m.Id,
                    State = state,
                    Residual = state == MateSolveState.Unsolved ? raw.Residual : 0,
                    Reason = state switch
                    {
                        MateSolveState.Unsolved => "öteki bağlarla birlikte sağlanamıyor",
                        MateSolveState.OverDefined => "başka bağların zaten tuttuğunu tekrarlıyor",
                        _ => null
                    },
                    ReasonEnglish = state switch
                    {
                        MateSolveState.Unsolved => "cannot hold together with the other mates",
                        MateSolveState.OverDefined => "repeats what other mates already hold",
                        _ => null
                    }
                });
            }

            // each part's own motions where the parts now stand (not on a contradiction: nothing was placed)
            var motions = raw.State == MateState.Conflicting ? new Dictionary<string, WorldMates.Motions>() : WorldMates.FreeMotions(w);
            foreach (var o in w.Objects)
            {
                if (!motions.TryGetValue(o.Id, out var m))
                {
                    if (raw.FreedomOf(o.Id) is { } f) result.Objects[o.Id] = new ObjectFreedom { ObjectId = o.Id, Freedom = o.IsStatic ? 0 : f, Fixed = o.IsStatic || f == 0 };
                    continue;
                }

                var of = new ObjectFreedom { ObjectId = o.Id, Freedom = m.Grounded ? 0 : m.Freedom, Fixed = m.Grounded || m.Freedom == 0 };
                of.Slides.AddRange(m.Slides);
                of.Turns.AddRange(m.Turns);
                of.TurnPoints.AddRange(m.TurnPoints);
                result.Objects[o.Id] = of;
            }

            return result;
        }
    }
}
