using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[mate] What a mate takes hold of on a part.</summary>
    public enum MateFeatureKind
    {
        /// <summary>A flat face: a point on it and its outward normal.</summary>
        Plane,

        /// <summary>A shaft's or a hole's axis: a point on it and its direction.</summary>
        Axis,

        /// <summary>A point.</summary>
        Point
    }

    /// <summary>[mate] A face, axis or point of an object, in the object's own frame (metres).</summary>
    public sealed class MateFeature
    {
        public string Object { get; set; } = "";
        public MateFeatureKind Kind { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double DX { get; set; }
        public double DY { get; set; }
        public double DZ { get; set; } = 1;

        [JsonIgnore]
        public Vec3 Origin => new Vec3(X, Y, Z);

        [JsonIgnore]
        public Vec3 Direction => new Vec3(DX, DY, DZ);

        public MateFeature Clone() => (MateFeature)MemberwiseClone();

        /// <summary>A feature from where it is in the world now (a picked point and its normal or axis).</summary>
        public static MateFeature At(WorldObject o, MateFeatureKind kind, Vec3 worldPoint, Vec3 worldDirection)
        {
            var q = o.Pose.Orientation;
            var local = q.InverseRotate(worldPoint - o.Pose.Position);
            var dir = q.InverseRotate(worldDirection).Normalized();
            return new MateFeature { Object = o.Id, Kind = kind, X = local.X, Y = local.Y, Z = local.Z, DX = dir.X, DY = dir.Y, DZ = dir.Z };
        }
    }

    /// <summary>[mate] The assembly relations, as CAD programs name them.</summary>
    public enum MateKind
    {
        /// <summary>Two faces against each other (normals opposite), <see cref="WorldMate.Value"/> apart.</summary>
        Mate,

        /// <summary>Two faces level with each other (normals the same way), <see cref="WorldMate.Value"/> apart.</summary>
        Flush,

        /// <summary>Two axes on one line: a shaft in its hole.</summary>
        Concentric,

        /// <summary>Two faces or axes parallel.</summary>
        Parallel,

        /// <summary>Two faces or axes at a right angle.</summary>
        Perpendicular,

        /// <summary>A point or face <see cref="WorldMate.Value"/> from a face, along its normal.</summary>
        Distance,

        /// <summary>The angle between two faces' normals or two axes (<see cref="WorldMate.Value"/> degrees).</summary>
        Angle,

        /// <summary>[mate-limit] SolidWorks' limit distance: a point or face between <see cref="WorldMate.Value"/> and <see cref="WorldMate.Value2"/> from a face (m).</summary>
        LimitDistance,

        /// <summary>[mate-limit] SolidWorks' limit angle: two faces or axes between <see cref="WorldMate.Value"/> and <see cref="WorldMate.Value2"/> degrees apart.</summary>
        LimitAngle,

        /// <summary>
        /// [mate-adv] SolidWorks' symmetric: A and B (two faces, two axes or two points) mirror images of each other in the
        /// plane <see cref="WorldMate.C"/>, a face of any part.
        /// </summary>
        Symmetric,

        /// <summary>
        /// [mate-adv] SolidWorks' width (centred): a tab between its faces B and D held in the middle of a groove between the
        /// faces A and C, its middle plane on the groove's (the groove's faces on one part or two, as two walls make one;
        /// <see cref="WorldMate.Value"/> moves the tab off the middle, m).
        /// </summary>
        Width,

        /// <summary>
        /// [montaj-ortami] A gear pair between two parts' axes: <see cref="WorldMate.Value"/> teeth on A's gear,
        /// <see cref="WorldMate.Value2"/> on B's. It places nothing (each gear sits by its own mates); in a world it becomes
        /// a gear coupling between the two parts' turning joints.
        /// </summary>
        Gear
    }

    public sealed class WorldMate
    {
        public string Id { get; set; } = "";

        /// <summary>[l1-l2] The robot that brought it (<see cref="WorldRobot.Id"/>); null for the world's own.</summary>
        public string? Robot { get; set; }

        public MateKind Kind { get; set; }
        public MateFeature A { get; set; } = new MateFeature();
        public MateFeature B { get; set; } = new MateFeature();

        /// <summary>Offset (metres) for Mate, Flush and Distance; degrees for Angle.</summary>
        public double Value { get; set; }

        /// <summary>[mate-limit] A limit's other end (m or degrees); <see cref="Value"/> is the first.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public double Value2 { get; set; }

        /// <summary>[mate-adv] Symmetric: the symmetry plane. Width: the groove's other face.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public MateFeature? C { get; set; }

        /// <summary>[mate-adv] Width: the tab's other face.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public MateFeature? D { get; set; }

        /// <summary>[montaj-ortami] A shaft pressed into its hole on purpose: the interference check leaves this pair alone.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool PressFit { get; set; }

        /// <summary>Every feature the mate names: A, B and, where it has them, C and D.</summary>
        [JsonIgnore]
        public IEnumerable<MateFeature> Features
        {
            get
            {
                yield return A;
                yield return B;
                if (C != null) yield return C;
                if (D != null) yield return D;
            }
        }

        public WorldMate Clone() => new WorldMate { Id = Id, Robot = Robot, Kind = Kind, A = A.Clone(), B = B.Clone(), C = C?.Clone(), D = D?.Clone(), Value = Value, Value2 = Value2, PressFit = PressFit };
    }

    public enum MateState
    {
        /// <summary>Parts can still move without breaking a mate (<see cref="MateResult.Freedom"/> > 0).</summary>
        UnderConstrained,

        /// <summary>Every moving part is placed.</summary>
        FullyConstrained,

        /// <summary>Placed, but some mates repeat what others already hold.</summary>
        Redundant,

        /// <summary>The mates contradict each other; nothing was moved.</summary>
        Conflicting
    }

    public sealed class MateResult
    {
        public MateState State { get; internal set; }

        /// <summary>The ways the mated parts can still move (6 for each free part, less what the mates hold).</summary>
        public int Freedom { get; internal set; }

        /// <summary>The largest mate error after solving (metres, or the sine of an angle).</summary>
        public double Residual { get; internal set; }

        public int Iterations { get; internal set; }

        /// <summary>Mates that repeat others (Redundant), or that cannot all hold (Conflicting).</summary>
        public List<string> Culprits { get; } = new List<string>();

        /// <summary>The objects the solve moved.</summary>
        public List<string> Moved { get; } = new List<string>();

        /// <summary>Freedom of each set of parts the mates join, by object.</summary>
        internal Dictionary<string, int> FreedomByObject { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The freedom left to the parts mated with this one (its own set, not the whole world's); null when unmated.</summary>
        public int? FreedomOf(string objectId) => FreedomByObject.TryGetValue(objectId, out int f) ? f : (int?)null;

        public bool Solved => State != MateState.Conflicting;
    }

    /// <summary>
    /// [mate] Assembly mates: parts placed by relations between their faces and axes (against, level, on one axis,
    /// parallel, square, at a distance, at an angle), solved together as CAD assemblies do. A part screwed or grouped to
    /// others moves with them; a fixed part, and in each set of mated parts with none fixed the first mate's first part,
    /// stays put. The solver moves the rest as little as it can, counts the freedom left (a shaft in a hole keeps two:
    /// it slides and turns), names mates that repeat others, and leaves everything where it was when they contradict.
    /// </summary>
    public static class WorldMates
    {
        /// <summary>
        /// [mate-suggest] The relation two picked features most likely mean, from how they lie now (as SolidWorks' smart
        /// mates guess it): two faces turned towards each other rest on each other, two facing the same way are flush, two
        /// shafts or holes in line share their axis, a shaft standing on a face is perpendicular to it and one lying along
        /// it parallel; crosswise, perpendicular; anything else keeps its angle. Within about 25° of each case. Null for a point.
        /// </summary>
        public static MateKind? Likely(MateFeatureKind a, Vec3 da, MateFeatureKind b, Vec3 db)
        {
            if (a == MateFeatureKind.Point || b == MateFeatureKind.Point || da.Length < 1e-12 || db.Length < 1e-12) return null;
            double dot = da.Normalized().Dot(db.Normalized()), along = Math.Abs(dot);
            const double inLine = 0.9, across = 0.15;
            if (a == MateFeatureKind.Plane && b == MateFeatureKind.Plane)
                return dot < -inLine ? MateKind.Mate : dot > inLine ? MateKind.Flush : along < across ? MateKind.Perpendicular : MateKind.Angle;
            if (a == MateFeatureKind.Axis && b == MateFeatureKind.Axis)
                return along > inLine ? MateKind.Concentric : along < across ? MateKind.Perpendicular : MateKind.Angle;
            // a face and an axis: the axis along the face's normal stands on it
            return along > inLine ? MateKind.Perpendicular : along < across ? MateKind.Parallel : MateKind.Angle;
        }

        /// <summary>Whether a relation can join these two kinds of feature.</summary>
        public static bool Fits(MateKind kind, MateFeatureKind a, MateFeatureKind b) => kind switch
        {
            MateKind.Mate or MateKind.Flush => a == MateFeatureKind.Plane && b == MateFeatureKind.Plane,
            MateKind.Concentric => a == MateFeatureKind.Axis && b == MateFeatureKind.Axis,
            MateKind.Parallel or MateKind.Perpendicular or MateKind.Angle or MateKind.LimitAngle => a != MateFeatureKind.Point && b != MateFeatureKind.Point,
            MateKind.Distance or MateKind.LimitDistance => a == MateFeatureKind.Plane,
            MateKind.Symmetric => a == b,   // [mate-adv] its plane comes third
            MateKind.Width => a == MateFeatureKind.Plane && b == MateFeatureKind.Plane,
            MateKind.Gear => a == MateFeatureKind.Axis && b == MateFeatureKind.Axis,
            _ => false
        };

        /// <summary>Whether a whole mate fits: its first two features, and the plane or faces that symmetric and width take besides.</summary>
        public static bool Fits(WorldMate m) => Fits(m.Kind, m.A.Kind, m.B.Kind) && m.Kind switch
        {
            MateKind.Symmetric => m.C?.Kind == MateFeatureKind.Plane,
            MateKind.Width => m.C?.Kind == MateFeatureKind.Plane && m.D?.Kind == MateFeatureKind.Plane,
            _ => true
        };

        /// <summary>Adds a mate between two features and solves; one that contradicts the others is taken back.</summary>
        /// <param name="c">[mate-adv] Symmetric: the symmetry plane. Width: the groove's other face (on <paramref name="a"/>'s part).</param>
        /// <param name="d">[mate-adv] Width: the tab's other face (on <paramref name="b"/>'s part).</param>
        public static (WorldMate Mate, MateResult Result) Add(WorldDocument w, MateKind kind, MateFeature a, MateFeature b, double value = 0, double value2 = 0, MateFeature? c = null, MateFeature? d = null)
        {
            w.Mates ??= new List<WorldMate>();
            var used = new HashSet<string>(w.Mates.Select(m => m.Id), StringComparer.Ordinal);
            string id = "";
            for (int i = 1; ; i++)
            {
                id = "MT" + i;
                if (!used.Contains(id)) break;
            }

            var mate = new WorldMate { Id = id, Kind = kind, A = a, B = b, C = c, D = d, Value = value, Value2 = value2 };
            w.Mates.Add(mate);
            var r = Solve(w);
            if (r.State == MateState.Conflicting)
            {
                w.Mates.Remove(mate);
                if (w.Mates.Count == 0) w.Mates = null;
            }

            return (mate, r);
        }

        /// <summary>
        /// A part's own axis in its frame, where it has one: a cylinder's, a wheel's, a drive part's (gear, pulley,
        /// bearing, shaft, lead screw, nut, coupler).
        /// </summary>
        public static (Vec3 Origin, Vec3 Direction)? AxisOf(WorldObject o)
        {
            if (DriveParts.Of(o) is { } s) return (s.AxisOrigin, s.AxisLocal.Normalized());
            if (o.Kind != WorldObjectKind.Body) return null;
            return o.Shape switch
            {
                "cylinder" => (new Vec3(0, 0, 0), new Vec3(0, 0, 1)),
                "wheel" => (new Vec3(0, 0, o.SizeX / 2), new Vec3(0, 1, 0)),
                _ => ((Vec3, Vec3)?)null
            };
        }

        /// <summary>Drops the mates whose parts are gone; an empty list becomes null.</summary>
        public static void Prune(WorldDocument w)
        {
            if (w.Mates == null) return;
            w.Mates.RemoveAll(m => m.Features.Any(f => w.Find(f.Object) == null) || m.A.Object == m.B.Object || !Fits(m));
            if (w.Mates.Count == 0) w.Mates = null;
        }

        /// <summary>The mates naming an object.</summary>
        public static IEnumerable<WorldMate> Of(WorldDocument w, string objectId) =>
            w.Mates?.Where(m => m.Features.Any(f => f.Object == objectId)) ?? Enumerable.Empty<WorldMate>();

        // ------------------------------------------------------------------ solving

        private sealed class Group
        {
            public readonly List<WorldObject> Members = new List<WorldObject>();
            public readonly List<(Vec3 Position, Quat Orientation)> Start = new List<(Vec3, Quat)>();
            public Vec3 Pivot;
            public bool Grounded;
            public int Index = -1;   // first of its six unknowns
        }

        /// <param name="explain">Find the mates a contradiction comes from (a solve per mate): off while dragging.</param>
        /// <param name="freedom">Count the freedom left and look for repeated mates: off between the steps of a drag.</param>
        public static MateResult Solve(WorldDocument w, bool explain = true, bool freedom = true)
        {
            Prune(w);
            var mates = w.Mates ?? new List<WorldMate>();
            var result = new MateResult();
            if (mates.Count == 0)
            {
                result.State = MateState.FullyConstrained;
                return result;
            }

            var groups = Groups(w, mates);
            var movable = groups.Values.Distinct().Where(g => !g.Grounded).ToList();
            for (int i = 0; i < movable.Count; i++) movable[i].Index = 6 * i;
            int n = 6 * movable.Count;
            var start = new double[n];
            var active = new HashSet<int>();   // [mate-limit] the limits standing at one of their ends: those hold like an equation
            var (sol, r, it) = LeastSquares.MinNorm(new MateEquations(mates, groups, n, rank: false), start, 1e-10);
            result.Iterations = it;
            result.Residual = r.Length == 0 ? 0 : LeastSquares.Max(r);
            if (result.Residual > 1e-7)
            {
                result.State = MateState.Conflicting;
                if (explain && mates.Count <= ExplainUpTo)
                    foreach (var m in mates)
                        if (Meet(w, mates.Where(x => x != m).ToList())) result.Culprits.Add(m.Id);

                return result;
            }

            if (!freedom)
            {
                Apply(movable, sol);
                result.State = MateState.UnderConstrained;
                return result;
            }

            // The freedom left and the mates that add nothing, from the rank of the equations at the answer. A limit inside
            // its range holds nothing and gives no row (nor is it a repeat); at an end it holds like an equation there.
            for (int k = 0; k < mates.Count; k++)
            {
                if (Limit(mates[k], groups, sol) is { } l && Math.Min(Math.Abs(l.Value - l.Lo), Math.Abs(l.Value - l.Hi)) <= 1e-7) active.Add(k);
            }

            var j = LeastSquares.Jacobian(new MateEquations(mates, groups, n, rank: true, active), sol);
            var owners = j.Owners;
            var dependent = LeastSquares.DependentRows(j, out int rank);
            result.Freedom = n - rank;
            Components(mates, groups, owners, dependent, result);
            Apply(movable, sol);
            foreach (var g in movable)
                foreach (var o in g.Members)
                    result.Moved.Add(o.Id);
            // A mate repeats the others when none of its rows adds anything (a face against a face on a shaft already
            // square to it only adds the distance: that is the usual way to seat a shaft, not a repeat).
            var dependentSet = new HashSet<int>(dependent);
            var adds = new HashSet<int>(Enumerable.Range(0, owners.Count).Where(row => !dependentSet.Contains(row)).Select(row => owners[row]));
            var redundant = owners.Distinct().Where(i => !adds.Contains(i)).Select(i => mates[i].Id).ToList();
            if (redundant.Count > 0)
            {
                result.State = MateState.Redundant;
                result.Culprits.AddRange(redundant);
            }
            else result.State = result.Freedom == 0 ? MateState.FullyConstrained : MateState.UnderConstrained;

            return result;
        }

        /// <summary>The most mates whose contradiction is traced to its mates.</summary>
        private const int ExplainUpTo = 80;

        /// <summary>Whether these mates can all hold from where the parts stand (nothing is moved).</summary>
        private static bool Meet(WorldDocument w, List<WorldMate> mates)
        {
            if (mates.Count == 0) return true;
            var groups = Groups(w, mates);
            var movable = groups.Values.Distinct().Where(g => !g.Grounded).ToList();
            for (int i = 0; i < movable.Count; i++) movable[i].Index = 6 * i;
            int n = 6 * movable.Count;
            var (_, r, _) = LeastSquares.MinNorm(new MateEquations(mates, groups, n, rank: false), new double[n], 1e-10);
            return r.Length == 0 || LeastSquares.Max(r) <= 1e-7;
        }

        /// <summary>
        /// Each mated object's rigid group (screwed together by fixed joints, or put in one group), which ones stay put,
        /// and where each group turns about.
        /// </summary>
        private static Dictionary<string, Group> Groups(WorldDocument w, List<WorldMate> mates)
        {
            var parent = new Dictionary<string, string>(StringComparer.Ordinal);
            string Root(string id)
            {
                while (parent.TryGetValue(id, out var p) && p != id) id = p;
                return id;
            }

            void Union(string a, string b)
            {
                string ra = Root(a), rb = Root(b);
                if (ra != rb) parent[ra] = rb;
            }

            foreach (var o in w.Objects) parent[o.Id] = o.Id;
            foreach (var j in w.Joints)
                if (j.Kind == WorldJointKind.Fixed && j.ObjectA != null && j.ObjectB != null && parent.ContainsKey(j.ObjectA) && parent.ContainsKey(j.ObjectB))
                    Union(j.ObjectA, j.ObjectB);
            foreach (var o in w.Objects)
                if (WorldBuilding.GroupOf(o) != null)
                    foreach (var mateO in WorldBuilding.GroupMates(w, o))
                        Union(o.Id, mateO.Id);

            var byRoot = new Dictionary<string, Group>(StringComparer.Ordinal);
            var result = new Dictionary<string, Group>(StringComparer.Ordinal);
            var involved = new HashSet<string>(mates.SelectMany(m => m.Features.Select(f => Root(f.Object))), StringComparer.Ordinal);
            foreach (var o in w.Objects)
            {
                string root = Root(o.Id);
                if (!involved.Contains(root)) continue;
                if (!byRoot.TryGetValue(root, out var g)) byRoot[root] = g = new Group();
                g.Members.Add(o);
                g.Start.Add((o.Pose.Position, o.Pose.Orientation));
                if (o.IsStatic) g.Grounded = true;
                result[o.Id] = g;
            }

            foreach (var g in byRoot.Values)
            {
                var sum = new Vec3(0, 0, 0);
                foreach (var (p, _) in g.Start) sum += p;
                g.Pivot = sum / g.Start.Count;
            }

            // In each set of groups the mates join with none fixed, the first mate's first part holds still.
            foreach (var set in Sets(mates, result))
                if (!set.Any(g => g.Grounded)) set[0].Grounded = true;

            return result;
        }

        /// <summary>The groups the mates join, set by set in the mates' order, each beginning with its first mate's first part.</summary>
        private static List<List<Group>> Sets(List<WorldMate> mates, Dictionary<string, Group> groups)
        {
            var beside = new Dictionary<Group, List<Group>>();
            foreach (var m in mates)
            {
                var joined = m.Features.Select(f => groups[f.Object]).Distinct().ToList();   // [mate-adv] three or four parts
                foreach (var g in joined)
                {
                    if (!beside.TryGetValue(g, out var list)) beside[g] = list = new List<Group>();
                    list.AddRange(joined);
                }
            }

            var sets = new List<List<Group>>();
            var seen = new HashSet<Group>();
            foreach (var m in mates)
            {
                var first = groups[m.A.Object];
                if (!seen.Add(first)) continue;
                var set = new List<Group> { first };
                for (int i = 0; i < set.Count; i++)
                    foreach (var other in beside[set[i]])
                        if (seen.Add(other)) set.Add(other);
                sets.Add(set);
            }

            return sets;
        }

        /// <summary>
        /// The joint a part's mates leave it, for the physics: none left, a fixed joint; one turning left, a hinge about that
        /// axis; one sliding left, a slider along it. Null (with why) when more is left, the part does not move, or a screw
        /// motion is left. The joint holds the part to the part its first mate names.
        /// </summary>
        public static (WorldJoint? Joint, string? Why) JointFor(WorldDocument w, string objectId)
        {
            var (joint, why) = JointOf(w, objectId);
            return (joint, why?.Turkish);
        }

        /// <summary>[montaj-api] <see cref="JointFor"/>, why there is none in both languages.</summary>
        public static (WorldJoint? Joint, Told? Why) JointOf(WorldDocument w, string objectId)
        {
            var mates = w.Mates?.Where(m => m.Features.All(f => w.Find(f.Object) != null)).ToList() ?? new List<WorldMate>();
            var mine = mates.FirstOrDefault(m => m.Kind != MateKind.Gear && m.Features.Any(f => f.Object == objectId));   // a gear places nothing
            if (mine == null) return (null, new Told("ilişkisi yok", "it has no mates"));
            var groups = Groups(w, mates);
            var g = groups[objectId];
            if (g.Grounded) return (null, new Told("bu parça yerinde duruyor; eklemi ona bağlanan parçada kurun", "it stays where it is: make the joint of the part mated to it"));
            var movable = groups.Values.Distinct().Where(x => !x.Grounded).ToList();
            for (int i = 0; i < movable.Count; i++) movable[i].Index = 6 * i;
            int n = 6 * movable.Count;
            var x0 = new double[n];
            var j = LeastSquares.Jacobian(new MateEquations(mates, groups, n, rank: true), x0);
            var owners = j.Owners;
            // This part's six columns, over the rows of the mates that touch its group.
            var cols = Enumerable.Range(g.Index, 6).ToArray();
            var mineRows = Enumerable.Range(0, owners.Count).Where(r => mates[owners[r]].Features.Any(f => groups[f.Object] == g)).ToList();
            var basis = new List<double[]>();
            foreach (int r in mineRows)
            {
                var v = cols.Select(c => Array.IndexOf(j.Columns[r], c) is >= 0 and var at ? j.Values[r][at] : 0).ToArray();
                foreach (var b in basis)
                {
                    double d = Dot(v, b);
                    for (int k = 0; k < 6; k++) v[k] -= d * b[k];
                }

                double norm = Math.Sqrt(Dot(v, v));
                if (norm > 1e-7) basis.Add(v.Select(e => e / norm).ToArray());
            }

            int freedom = 6 - basis.Count;
            string other = mine.A.Object == objectId ? mine.B.Object : mine.A.Object;
            var o = w.Find(objectId)!;
            var joint = new WorldJoint { Id = w.NextId("J"), ObjectA = objectId, ObjectB = other, AnchorX = o.Pose.X, AnchorY = o.Pose.Y, AnchorZ = o.Pose.Z };
            if (freedom == 0)
            {
                joint.Kind = WorldJointKind.Fixed;
                return (joint, null);
            }

            if (freedom > 1) return (null, new Told($"{freedom} serbestlik kaldı; eklem için bir ya da hiç kalmamalı", $"its mates leave it {freedom} ways to move; a joint needs one or none"));
            // The one way it can move: the unit vector the rows leave out.
            double[] best = new double[6];
            double bestNorm = 0;
            for (int i = 0; i < 6; i++)
            {
                var e = new double[6];
                e[i] = 1;
                foreach (var b in basis)
                {
                    double d = Dot(e, b);
                    for (int k = 0; k < 6; k++) e[k] -= d * b[k];
                }

                double norm = Math.Sqrt(Dot(e, e));
                if (norm > bestNorm)
                {
                    bestNorm = norm;
                    best = e.Select(v => v / norm).ToArray();
                }
            }

            var omega = new Vec3(best[0], best[1], best[2]);
            var tau = new Vec3(best[3], best[4], best[5]);
            if (omega.Length < 1e-6 * Math.Max(1, tau.Length))
            {
                var along = tau.Normalized();
                joint.Kind = WorldJointKind.Slider;
                (joint.AxisX, joint.AxisY, joint.AxisZ) = (along.X, along.Y, along.Z);
                return (joint, null);
            }

            var axis = omega.Normalized();
            // A point moves by w x (x - pivot) + t: about an axis through q when t = w x (pivot - q); any pitch is a screw.
            if (Math.Abs(tau.Dot(axis)) > 1e-6 * Math.Max(1e-3, omega.Length)) return (null, new Told("kalan hareket vida gibi; menteşe ya da kızak değil", "the way left to move is a screw's, neither a hinge's nor a slider's"));
            var q = g.Pivot + omega.Cross(tau) / omega.Dot(omega);
            joint.Kind = WorldJointKind.Hinge;
            (joint.AxisX, joint.AxisY, joint.AxisZ) = (axis.X, axis.Y, axis.Z);
            (joint.AnchorX, joint.AnchorY, joint.AnchorZ) = (q.X, q.Y, q.Z);
            return (joint, null);
        }

        private static double Dot(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        /// <summary>Each set of parts the mates join gets its own freedom: its parts' unknowns less the rows of its mates that add something.</summary>
        private static void Components(List<WorldMate> mates, Dictionary<string, Group> groups, List<int> owners, List<int> dependent, MateResult result)
        {
            var setOf = new Dictionary<Group, int>();
            var sets = Sets(mates, groups);
            for (int i = 0; i < sets.Count; i++)
                foreach (var g in sets[i]) setOf[g] = i;
            // a row shares no unknown with another set's: what repeats does so within its own
            var rank = new int[sets.Count];
            var repeats = new HashSet<int>(dependent);
            for (int r = 0; r < owners.Count; r++)
                if (!repeats.Contains(r)) rank[setOf[groups[mates[owners[r]].A.Object]]]++;
            for (int i = 0; i < sets.Count; i++)
            {
                int freedom = 6 * sets[i].Count(g => !g.Grounded && g.Index >= 0) - rank[i];
                foreach (var g in sets[i])
                    foreach (var o in g.Members) result.FreedomByObject[o.Id] = freedom;
            }
        }

        /// <summary>A group's rotation and shift for its six unknowns: a rotation vector and a translation.</summary>
        private static (Quat R, Vec3 T) Motion(Group g, double[] x)
        {
            if (g.Grounded || g.Index < 0) return (Quat.Identity, new Vec3(0, 0, 0));
            var rv = new Vec3(x[g.Index], x[g.Index + 1], x[g.Index + 2]);
            double angle = rv.Length;
            var q = angle > 1e-15 ? Quat.FromAxisAngle(rv / angle, angle) : Quat.Identity;
            return (q, new Vec3(x[g.Index + 3], x[g.Index + 4], x[g.Index + 5]));
        }

        /// <summary>Where a feature is (point and direction, world) for the unknowns.</summary>
        private static (Vec3 P, Vec3 D) Place(MateFeature f, Dictionary<string, Group> groups, double[] x, ISet<int>? reads = null)
        {
            var g = groups[f.Object];
            if (reads != null && !g.Grounded && g.Index >= 0)
                for (int c = 0; c < 6; c++) reads.Add(g.Index + c);
            int i = g.Members.FindIndex(o => o.Id == f.Object);
            var (p0, q0) = g.Start[i];
            var (r, t) = Motion(g, x);
            var position = g.Pivot + r.Rotate(p0 - g.Pivot) + t;
            var orientation = r * q0;
            return (position + orientation.Rotate(f.Origin), orientation.Rotate(f.Direction).Normalized());
        }

        /// <summary>Two unit vectors square to <paramref name="d"/> and to each other.</summary>
        private static (Vec3 U, Vec3 V) Square(Vec3 d)
        {
            var u = (Math.Abs(d.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0)).Cross(d).Normalized();
            return (u, d.Cross(u).Normalized());
        }

        /// <summary>
        /// The equations of the mates, each zero when it holds. Solving, a face against a face is n_A + n_B = 0 (one
        /// answer); for the rank it is the two independent rows of it, so the freedom count stays honest.
        /// </summary>
        /// <summary>[mate-limit] A limit mate's present value and its range (cosines for an angle, so the larger angle is the lower end); null for other mates.</summary>
        private static (double Value, double Lo, double Hi)? Limit(WorldMate m, Dictionary<string, Group> groups, double[] x)
        {
            if (m.Kind is not (MateKind.LimitDistance or MateKind.LimitAngle)) return null;
            var (pa, da) = Place(m.A, groups, x);
            var (pb, db) = Place(m.B, groups, x);
            if (m.Kind == MateKind.LimitDistance) return ((pb - pa).Dot(da), Math.Min(m.Value, m.Value2), Math.Max(m.Value, m.Value2));
            double c1 = Math.Cos(m.Value * Math.PI / 180), c2 = Math.Cos(m.Value2 * Math.PI / 180);
            return (da.Dot(db), Math.Min(c1, c2), Math.Max(c1, c2));
        }

        /// <summary>[seyrek-cozum] The mates as equations of their groups' unknowns: each mate reads those of the parts it names.</summary>
        private sealed class MateEquations : IEquations
        {
            private readonly List<WorldMate> _mates;
            private readonly Dictionary<string, Group> _groups;
            private readonly bool _rank;
            private readonly HashSet<int>? _active;

            public MateEquations(List<WorldMate> mates, Dictionary<string, Group> groups, int unknowns, bool rank, HashSet<int>? active = null)
            {
                _mates = mates;
                _groups = groups;
                Unknowns = unknowns;
                _rank = rank;
                _active = active;
            }

            public int Unknowns { get; }

            public int Blocks => _mates.Count;

            public void Write(int block, double[] x, List<double> rows, ISet<int>? reads) => WorldMates.Write(_mates[block], block, _groups, x, _rank, rows, reads, _active);
        }

        private static void Write(WorldMate m, int k, Dictionary<string, Group> groups, double[] x, bool rank, List<double> rows, ISet<int>? reads, HashSet<int>? active)
        {
            var (pa, da) = Place(m.A, groups, x, reads);
            var (pb, db) = Place(m.B, groups, x, reads);
            var (u, v) = Square(da);
            switch (m.Kind)
            {
                case MateKind.Mate:
                case MateKind.Flush:
                {
                    double sign = m.Kind == MateKind.Mate ? 1 : -1;
                    if (rank)
                    {
                        rows.Add(u.Dot(db));
                        rows.Add(v.Dot(db));
                    }
                    else
                    {
                        var e = db + da * sign;
                        rows.Add(e.X);
                        rows.Add(e.Y);
                        rows.Add(e.Z);
                    }

                    rows.Add((pb - pa).Dot(da) - m.Value);
                    break;
                }

                case MateKind.Concentric:
                    rows.Add(u.Dot(db));
                    rows.Add(v.Dot(db));
                    rows.Add((pb - pa).Dot(u));
                    rows.Add((pb - pa).Dot(v));
                    break;
                case MateKind.Parallel:
                    rows.Add(u.Dot(db));
                    rows.Add(v.Dot(db));
                    break;
                case MateKind.Perpendicular:
                    rows.Add(da.Dot(db));
                    break;
                case MateKind.Distance:
                    rows.Add((pb - pa).Dot(da) - m.Value);
                    break;
                case MateKind.Angle:
                    rows.Add(da.Dot(db) - Math.Cos(m.Value * Math.PI / 180));
                    break;
                case MateKind.Symmetric:
                {
                    // [mate-adv] B is A mirrored in the plane C: its point, and its direction for a face or an axis
                    var (pc, dc) = Place(m.C!, groups, x, reads);
                    var nc = dc.Normalized();
                    var ra = pa - nc * (2 * (pa - pc).Dot(nc));
                    var rd = da - nc * (2 * da.Dot(nc));
                    if (m.A.Kind == MateFeatureKind.Point)
                    {
                        var e = pb - ra;
                        rows.Add(e.X);
                        rows.Add(e.Y);
                        rows.Add(e.Z);
                        break;
                    }

                    var (ru, rv) = Square(rd);
                    if (m.A.Kind == MateFeatureKind.Plane)
                    {
                        if (rank)
                        {
                            rows.Add(ru.Dot(db));
                            rows.Add(rv.Dot(db));
                        }
                        else
                        {
                            var e = db - rd;
                            rows.Add(e.X);
                            rows.Add(e.Y);
                            rows.Add(e.Z);
                        }

                        rows.Add((pb - ra).Dot(rd));
                    }
                    else
                    {
                        rows.Add(ru.Dot(db));
                        rows.Add(rv.Dot(db));
                        rows.Add((pb - ra).Dot(ru));
                        rows.Add((pb - ra).Dot(rv));
                    }

                    break;
                }

                case MateKind.Width:
                {
                    // [mate-adv] the tab's middle plane on the groove's: square to the groove's faces, half way between them
                    var (pc, dc) = Place(m.C!, groups, x, reads);
                    var (pd, dd) = Place(m.D!, groups, x, reads);
                    var across = da - dc;
                    var n = across.Length > 1e-9 ? across.Normalized() : da;
                    var tab = db - dd;
                    var t = tab.Length > 1e-9 ? tab.Normalized() : db;
                    var (nu, nv) = Square(n);
                    rows.Add(nu.Dot(t));
                    rows.Add(nv.Dot(t));
                    rows.Add(((pb + pd) * 0.5 - (pa + pc) * 0.5).Dot(n) - m.Value);
                    break;
                }

                case MateKind.LimitDistance:
                case MateKind.LimitAngle:
                {
                    var (value, lo, hi) = Limit(m, groups, x)!.Value;
                    if (!rank) rows.Add(value < lo ? value - lo : value > hi ? value - hi : 0);   // zero anywhere inside
                    else if (active != null && active.Contains(k)) rows.Add(value - (Math.Abs(value - lo) <= Math.Abs(value - hi) ? lo : hi));
                    break;
                }
            }
        }

        /// <summary>[montaj-ortami] One part's motions left by the mates (world): directions it slides along, axes it turns about.</summary>
        internal sealed class Motions
        {
            public int Freedom;
            public bool Grounded;
            public readonly List<Vec3> Slides = new List<Vec3>();
            public readonly List<Vec3> Turns = new List<Vec3>();
            public readonly List<Vec3> TurnPoints = new List<Vec3>();
        }

        /// <summary>
        /// [montaj-ortami] Each mated part's motions where the parts stand now: the mates' equations linearised there
        /// (every free group's turn about its pivot and shift), their null space, and that space seen from each group's
        /// six unknowns. A part's own freedom counts what the parts it hangs on can still do (an elbow turns about the
        /// shoulder too). Its motions are split into pure slides and turns, each turn with a point on its axis.
        /// </summary>
        internal static Dictionary<string, Motions> FreeMotions(WorldDocument w)
        {
            var result = new Dictionary<string, Motions>(StringComparer.Ordinal);
            var mates = w.Mates?.Where(m => m.Features.All(f => w.Find(f.Object) != null)).ToList() ?? new List<WorldMate>();
            if (mates.Count == 0) return result;
            var groups = Groups(w, mates);
            var movable = groups.Values.Distinct().Where(g => !g.Grounded).ToList();
            for (int i = 0; i < movable.Count; i++) movable[i].Index = 6 * i;
            int n = 6 * movable.Count;
            var free = n == 0 ? null : new FreeSpace(LeastSquares.Jacobian(new MateEquations(mates, groups, n, rank: true), new double[n]));
            foreach (var g in groups.Values.Distinct())
            {
                var motions = new Motions { Grounded = g.Grounded };
                if (!g.Grounded && free != null)
                {
                    var basis = Span(free, g.Index, n);
                    motions.Freedom = basis.Count;
                    Split(basis, g.Pivot, motions);
                }

                foreach (var o in g.Members) result[o.Id] = motions;
            }

            return result;
        }

        /// <summary>An orthonormal basis of what the free moves do to one group's six unknowns (from <paramref name="at"/>).</summary>
        private static List<double[]> Span(FreeSpace free, int at, int n)
        {
            var m = new double[6, 6];
            for (int a = 0; a < 6; a++)
            {
                var one = new double[n];
                one[at + a] = 1;
                var moved = free.Of(one);
                for (int b = a; b < 6; b++) m[a, b] = m[b, a] = moved[at + b];
            }

            var (values, vectors) = NaturalModes.Jacobi(m);
            double top = values.Max(Math.Abs);
            var basis = new List<double[]>();
            for (int k = 0; k < 6; k++)
            {
                if (values[k] <= 1e-9 * Math.Max(top, 1e-12) || values[k] <= 1e-12) continue;
                var b = new double[6];
                for (int i = 0; i < 6; i++) b[i] = vectors[i, k];
                basis.Add(b);
            }

            return basis;
        }

        /// <summary>A group's motions as pure slides and turns: the combinations that turn nothing are slides, the rest turns.</summary>
        private static void Split(List<double[]> basis, Vec3 pivot, Motions into)
        {
            int d = basis.Count;
            if (d == 0) return;
            var rr = new double[d, d];
            for (int a = 0; a < d; a++)
                for (int b = 0; b < d; b++)
                    rr[a, b] = basis[a][0] * basis[b][0] + basis[a][1] * basis[b][1] + basis[a][2] * basis[b][2];
            var (values, vectors) = NaturalModes.Jacobi(rr);
            double top = values.Max(Math.Abs);
            for (int k = 0; k < d; k++)
            {
                var r = Vec3.Zero;
                var t = Vec3.Zero;
                for (int a = 0; a < d; a++)
                {
                    double c = vectors[a, k];
                    r += new Vec3(basis[a][0], basis[a][1], basis[a][2]) * c;
                    t += new Vec3(basis[a][3], basis[a][4], basis[a][5]) * c;
                }

                if (values[k] <= 1e-9 * Math.Max(top, 1e-12) || r.Length < 1e-9)
                {
                    if (t.Length > 1e-12) into.Slides.Add(Tidy(t.Normalized()));
                    continue;
                }

                // a turn r with the pivot moving t: its axis passes where the motion has no part across it
                into.Turns.Add(Tidy(r.Normalized()));
                into.TurnPoints.Add(pivot + r.Cross(t) / r.LengthSquared);
            }
        }

        /// <summary>A direction with its rounding noise cleared (a slide along x reads (1, 0, 0)).</summary>
        private static Vec3 Tidy(Vec3 v)
        {
            double C(double x) => Math.Abs(x) < 1e-9 ? 0 : x;
            var u = new Vec3(C(v.X), C(v.Y), C(v.Z));
            // the larger part positive, so a direction reads the same each time
            double big = Math.Abs(u.X) >= Math.Abs(u.Y) && Math.Abs(u.X) >= Math.Abs(u.Z) ? u.X : Math.Abs(u.Y) >= Math.Abs(u.Z) ? u.Y : u.Z;
            return big < 0 ? -u : u;
        }

        /// <summary>
        /// [montaj-ortami] Moves a part's origin towards <paramref name="target"/> (world) only as its mates allow, the parts
        /// mated to it following: each step projects the wanted move onto what the mates leave free (least squares over
        /// the null space), takes it, and lets the mates pull everything back on (a turn's arc). A set of parts with
        /// nothing anchored moves whole. False when it could not move at all.
        /// </summary>
        internal static bool Drag(WorldDocument w, string objectId, Vec3 target)
        {
            var o = w.Find(objectId);
            if (o == null || o.IsStatic) return false;
            var mates = w.Mates?.Where(m => m.Features.All(f => w.Find(f.Object) != null)).ToList() ?? new List<WorldMate>();
            if (!mates.Any(m => m.Features.Any(f => f.Object == objectId)))
            {
                // unmated: it goes where it is dragged
                o.Pose.X = target.X;
                o.Pose.Y = target.Y;
                o.Pose.Z = target.Z;
                return true;
            }

            bool moved = false;
            for (int step = 0; step < 12; step++)
            {
                var groups = Groups(w, mates);
                var g = groups[objectId];
                var delta = target - o.Pose.Position;
                if (delta.Length < 1e-7) break;
                if (g.Grounded)
                {
                    // nothing anchored in its set: the whole set goes with it
                    if (w.Objects.Any(ob => groups.TryGetValue(ob.Id, out var gx) && gx.Grounded && ob.IsStatic && Joined(groups, mates, gx, g))) break;
                    foreach (var ob in w.Objects)
                        if (groups.TryGetValue(ob.Id, out var gx) && Joined(groups, mates, gx, g))
                        {
                            ob.Pose.X += delta.X;
                            ob.Pose.Y += delta.Y;
                            ob.Pose.Z += delta.Z;
                        }

                    return true;
                }

                var movable = groups.Values.Distinct().Where(x => !x.Grounded).ToList();
                for (int i = 0; i < movable.Count; i++) movable[i].Index = 6 * i;
                int n = 6 * movable.Count;
                // the origin moves by t + r × (origin − pivot): what of that the mates leave free, a direction of the world at a time
                var free = new FreeSpace(LeastSquares.Jacobian(new MateEquations(mates, groups, n, rank: true), new double[n]));
                var arm = o.Pose.Position - g.Pivot;
                var ways = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ };
                var moves = new double[3][];
                for (int i = 0; i < 3; i++)
                {
                    var turned = arm.Cross(ways[i]);
                    var v = new double[n];
                    (v[g.Index], v[g.Index + 1], v[g.Index + 2]) = (turned.X, turned.Y, turned.Z);
                    (v[g.Index + 3], v[g.Index + 4], v[g.Index + 5]) = (ways[i].X, ways[i].Y, ways[i].Z);
                    moves[i] = free.Of(v);
                }

                Vec3 Origin(double[] v)
                {
                    var r = new Vec3(v[g.Index], v[g.Index + 1], v[g.Index + 2]);
                    return new Vec3(v[g.Index + 3], v[g.Index + 4], v[g.Index + 5]) + r.Cross(arm);
                }

                // least squares: the free move whose origin comes nearest to the wanted one, the smallest of them (damped: a far
                // target is reached in steps)
                var reachOf = new double[3, 3];
                for (int i = 0; i < 3; i++)
                {
                    var at = Origin(moves[i]);
                    for (int m = 0; m < 3; m++) reachOf[m, i] = at.Dot(ways[m]) + (m == i ? 1e-12 : 0);
                }

                var c = SolveSmall(reachOf, new[] { delta.X, delta.Y, delta.Z });
                if (c == null) break;
                var x = new double[n];
                for (int i = 0; i < 3; i++)
                    for (int e = 0; e < n; e++) x[e] += c[i] * moves[i][e];
                // no more than a tenth of a turn a step: the arc is followed, not its tangent
                double turn = 0;
                for (int i = 0; i < movable.Count; i++) turn = Math.Max(turn, new Vec3(x[6 * i], x[6 * i + 1], x[6 * i + 2]).Length);
                if (turn > 0.6)
                    for (int e = 0; e < n; e++) x[e] *= 0.6 / turn;
                if (Math.Sqrt(LeastSquares.Sum(x)) < 1e-12) break;
                Apply(movable, x);
                Solve(w, explain: false, freedom: false);
                moved = true;
            }

            return moved;
        }

        /// <summary>Whether two groups are in one set of mated parts.</summary>
        private static bool Joined(Dictionary<string, Group> groups, List<WorldMate> mates, Group a, Group b)
        {
            if (a == b) return true;
            var seen = new HashSet<Group> { a };
            var stack = new Stack<Group>();
            stack.Push(a);
            while (stack.Count > 0)
            {
                var g = stack.Pop();
                foreach (var m in mates)
                {
                    var joined = m.Features.Select(f => groups[f.Object]).ToList();
                    if (!joined.Contains(g)) continue;
                    foreach (var other in joined)
                    {
                        if (other == b) return true;
                        if (seen.Add(other)) stack.Push(other);
                    }
                }
            }

            return false;
        }

        /// <summary>A small symmetric system by Gaussian elimination with pivoting; null when singular.</summary>
        private static double[]? SolveSmall(double[,] a, double[] b)
        {
            int n = b.Length;
            var m = (double[,])a.Clone();
            var x = (double[])b.Clone();
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
                if (Math.Abs(m[piv, col]) < 1e-300) return null;
                if (piv != col)
                {
                    for (int c2 = 0; c2 < n; c2++) (m[col, c2], m[piv, c2]) = (m[piv, c2], m[col, c2]);
                    (x[col], x[piv]) = (x[piv], x[col]);
                }

                for (int r = col + 1; r < n; r++)
                {
                    double f = m[r, col] / m[col, col];
                    for (int c2 = col; c2 < n; c2++) m[r, c2] -= f * m[col, c2];
                    x[r] -= f * x[col];
                }
            }

            for (int r = n - 1; r >= 0; r--)
            {
                double s = x[r];
                for (int c2 = r + 1; c2 < n; c2++) s -= m[r, c2] * x[c2];
                x[r] = s / m[r, r];
            }

            return x;
        }

        private static void Apply(List<Group> movable, double[] x)
        {
            foreach (var g in movable)
            {
                var (r, t) = Motion(g, x);
                for (int i = 0; i < g.Members.Count; i++)
                {
                    var o = g.Members[i];
                    var (p0, q0) = g.Start[i];
                    var p = g.Pivot + r.Rotate(p0 - g.Pivot) + t;
                    var (roll, pitch, yaw) = (r * q0).Normalized().ToEuler();
                    o.Pose.X = Clean(p.X);
                    o.Pose.Y = Clean(p.Y);
                    o.Pose.Z = Clean(p.Z);
                    o.Pose.Roll = Clean(roll * 180 / Math.PI);
                    o.Pose.Pitch = Clean(pitch * 180 / Math.PI);
                    o.Pose.Yaw = Clean(yaw * 180 / Math.PI);
                }
            }
        }

        private static double Clean(double v)
        {
            double r = Math.Round(v, 9);
            return r == 0 ? 0 : r;
        }
    }
}
