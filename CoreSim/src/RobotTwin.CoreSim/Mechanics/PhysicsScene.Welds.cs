using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [weld] Parts joined by rigid, unbreakable welds (<see cref="SceneJoint.Weld"/>: glued, screwed for good,
    /// soldered, cut from one piece) move as one rigid body. A chain of separate bodies tied by soft
    /// constraints bends wherever a light part sits in it (a 6 g wire leg between a 400 g airframe and a
    /// wheel let the wheel toe in by degrees); real welded metal does not.
    /// <para>Every step the welded parts are gathered into a group: total mass, centre of mass and the full
    /// inertia tensor (each part's own inertia plus m·(|d|²·E − d·dᵀ)), and its velocity from the parts'
    /// momentum and angular momentum, so nothing done to a part between steps is lost. Forces and torques
    /// on any part (gravity, drag, wings, propellers, motors) are summed onto the group, which is integrated
    /// as one body (implicit gyroscopic term with the full tensor). Each part still collides with its own
    /// shape; the solver applies its contacts and the joints to other bodies to the group, with arms from
    /// the group's centre of mass. Afterwards every part's pose and velocity follow the group exactly.</para>
    /// <para>The welds inside a group are not solved, so their loads come from inverse dynamics: for the
    /// part(s) on one side of a weld, the change of momentum over the step minus every outside force
    /// (applied, contact, other joints) is what the weld carried. Recordings, strain readings and the FEM
    /// loads of the render see the same reaction forces and torques as before.</para>
    /// Breakable fastenings stay ordinary joints: their break test needs the joint's own constraint force.
    /// <para>[kaynak-obek] A group lasts from step to step. It was made anew every step from its parts (lists, a dictionary, each
    /// part's inertia turned to the world three times), its inertia summed over its parts again every substep, and its welds'
    /// tree searched by going over every weld for every part: a car body of 364 parts spent on these a third of the scene's
    /// step, and the loads' share grew with the square of the parts. Now, while the welds are the same ones between the same
    /// places (<see cref="SameWelds"/>), a group is kept; while no part of it has been touched since the group last placed it
    /// (<see cref="Untouched"/>: its pose, velocity, mass and inertia to the bit), it goes on from its own pose and velocity
    /// with nothing gathered. Its inertia is held in its own axes (<see cref="WeldGroup.Local"/>, each part's in
    /// <see cref="WeldGroup.Own"/>) and turned to the world once a substep; the welds' tree is found when the group is made.
    /// A part that anything moved, pushed or changed between two steps has the group gathered from its parts as before, so
    /// nothing done to a part is lost.</para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What a group last gave a part, and the part's mass and inertia as the group was gathered.</summary>
        private struct WeldMark
        {
            public Vec3 X, V, W, Inertia;
            public Quat Q, Axes;
            public double Mass;
        }

        private sealed class WeldGroup
        {
            public int Rep;
            public readonly List<int> Members = new List<int>();
            public readonly List<SceneJoint> Welds = new List<SceneJoint>();
            public double Mass;
            public Vec3 X, V, W;
            public Quat Q;
            public Mat3 InvIWorld;

            /// <summary>[kirbac-geri] Its own state as the step began, where it went on from that and not from its parts.</summary>
            public (Vec3 X, Vec3 V, Vec3 W, Quat Q)? Begun;
            public readonly List<Vec3> Offset = new List<Vec3>();
            public readonly List<Quat> Rel = new List<Quat>();
            public readonly List<Vec3> P0 = new List<Vec3>();
            public readonly List<Vec3> L0 = new List<Vec3>();

            /// <summary>[kaynak-obek] The inertia about the centre of mass in the group's own axes (<see cref="Q"/>), and each part's own there.</summary>
            public Mat3 Local;
            public Mat3[] Own = Array.Empty<Mat3>();
            public WeldMark[] Marks = Array.Empty<WeldMark>();

            /// <summary>[kaynak-obek] The welds' spanning tree from <see cref="Root"/>: the parts in the order found, each one's parent and the weld to it.</summary>
            public int Root = -1, Reached;

            /// <summary>
            /// [duran-kaynak] One of its parts is fixed to a part that cannot move: the group cannot move either. Its welds' tree
            /// starts at that part (one node more than its members, the last), so the welds to it carry what hangs on them.
            /// </summary>
            public bool Anchored;
            public int[] Order = Array.Empty<int>(), Parent = Array.Empty<int>();
            public SceneJoint?[] Edge = Array.Empty<SceneJoint?>();
            public Vec3[] Force = Array.Empty<Vec3>(), Torque = Array.Empty<Vec3>();

            /// <summary>[tutulan-takim] By part, with all beyond it: what parts that cannot move gave it (while a joint of the group is held).</summary>
            public Vec3[] GroundForce = Array.Empty<Vec3>(), GroundTorque = Array.Empty<Vec3>(), GroundAt = Array.Empty<Vec3>();
            public double[] GroundWeight = Array.Empty<double>();

            /// <summary>[tutulan-takim] What all but the ground asked of the group this step (its momentum's change less the ground's push), about its centre, and its size.</summary>
            public Vec3 OtherForce, OtherTorque;
            public double Reach;

            /// <summary>[adim-basi-tarti] Its held joints were weighed as the last step ended.</summary>
            public bool Weighed;

            /// <summary>[adim-basi-tarti] What pushes its parts from outside has changed since then.</summary>
            public bool Ahead;
        }

        private readonly List<WeldGroup> _weldGroups = new List<WeldGroup>();

        // [kaynak-obek] the welds the groups were made from, in the joints' order, and the two places each joined
        private readonly List<SceneJoint> _weldJoints = new List<SceneJoint>();
        private readonly List<long> _weldEnds = new List<long>();
        private int _weldBodies = -1;
        private int[] _weldLocal = new int[16];

        /// <summary>[kaynak-obek] How often the groups were made anew, and how often one was gathered from its parts (for tests and the profiler).</summary>
        internal int WeldGroupings { get; private set; }

        internal int WeldGatherings { get; private set; }

        /// <summary>Solve welded parts as one rigid body (default). Off: every weld is a soft fixed joint, as before.</summary>
        public bool WeldsEnabled { get; set; } = true;

        /// <summary>
        /// [duran-kaynak] A part fixed for good to one that cannot move stands with it: a lid screwed to a fixed box was
        /// held by a soft joint, and tilted 28 times what it does on the same box left free (2.69 mrad against 0.095 under half a
        /// kilogram at its edge), and with a light part between it and what it carries it went off to no number at all. Off:
        /// such a weld is a soft fixed joint.
        /// </summary>
        public bool AnchorWelds { get; set; } = true;
        private int[] _solverOf = new int[16];
        private WeldGroup?[] _groupOf = new WeldGroup?[16];
        private int[] _weldUf = new int[16];
        private bool[] _welded = new bool[16];

        /// <summary>Solver body a body's contacts and joints act on: the group's representative, or itself.</summary>
        private int SolverIndex(int body) => body < 0 ? body : _solverOf[body];

        private bool InWeldGroup(int body) => body >= 0 && _groupOf[body] != null;

        /// <summary>
        /// [kablo-tasima] Whether two bodies move as one rigid body this step: the same body, welded together, or held still on a
        /// joint between them (a shut door on its car).
        /// </summary>
        internal bool RidesWith(SceneBody a, SceneBody b) => ReferenceEquals(a, b) || (a.Slot >= 0 && b.Slot >= 0 && SameWeldGroup(a.Slot, b.Slot));

        /// <summary>
        /// Both bodies are parts of the same welded group (they cannot move relative to each other). Asked before a step has grouped
        /// them (a fast body's substeps), one added since the last step is in none.
        /// </summary>
        private bool SameWeldGroup(int a, int b) =>
            a >= 0 && b >= 0 && a < _groupOf.Length && b < _groupOf.Length && _groupOf[a] != null && ReferenceEquals(_groupOf[a], _groupOf[b]);

        private bool IsActiveWeld(SceneJoint j)
        {
            if (j.Held && j.Enabled && !j.Broken)   // [tutulan-eklem] a joint held still rides as a weld (Mechanics/PhysicsScene.HeldJoints.cs)
            {
                int hp = j.ParentSlot, hc = j.ChildSlot;
                return hp >= 0 && hc >= 0 && hp != hc && !Bodies[hp].IsStatic && !Bodies[hc].IsStatic;
            }

            return IsFixedWeld(j);
        }

        /// <summary>A rigid bond between two parts that move: glue, solder, a part cut from one piece (never a joint held for now).</summary>
        private bool IsFixedWeld(SceneJoint j)
        {
            if (!j.Weld || !j.Enabled || j.Broken || j.Kind != JointKind.Fixed) return false;
            if (!double.IsPositiveInfinity(j.BreakForce) || !double.IsPositiveInfinity(j.BreakTorque)) return false;
            int p = j.ParentSlot, c = j.ChildSlot;
            if (p < 0 || c < 0 || p == c) return false;
            SceneBody parent = Bodies[p], child = Bodies[c];
            if (!parent.IsStatic && !child.IsStatic) return true;
            // [duran-kaynak] one end on what cannot move (not on what is moved by hand, whose parts are carried by their joints)
            return AnchorWelds && parent.IsStatic != child.IsStatic && !(parent.IsStatic ? parent : child).IsKinematic;
        }

        private static bool TreeStands(WeldGroup g) => g.Root == g.Rep && g.Order.Length == g.Members.Count + (g.Anchored ? 1 : 0);

        private int WeldFind(int i)
        {
            while (_weldUf[i] != i)
            {
                _weldUf[i] = _weldUf[_weldUf[i]];
                i = _weldUf[i];
            }

            return i;
        }

        private static Mat3 InertiaWorld(RigidBody b) => Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia);

        private static long WeldEnds(SceneJoint j) => ((long)j.ParentSlot << 32) | (uint)j.ChildSlot;

        /// <summary>[kaynak-obek] Whether the welds are the ones the groups were made from: the same joints, in their order, between the same places.</summary>
        private bool SameWelds(int count)
        {
            if (count != _weldBodies) return false;
            int k = 0;
            foreach (var j in Joints)
            {
                if (!IsActiveWeld(j)) continue;
                if (k >= _weldJoints.Count || !ReferenceEquals(_weldJoints[k], j) || _weldEnds[k] != WeldEnds(j)) return false;
                k++;
            }

            return k == _weldJoints.Count;
        }

        /// <summary>[kaynak-obek] Whether every part is as the group last left it: where, how fast, how heavy.</summary>
        private bool Untouched(WeldGroup g)
        {
            var marks = g.Marks;
            int m = g.Members.Count;
            if (marks.Length < m || g.Offset.Count != m) return false;
            for (int n = 0; n < m; n++)
            {
                var b = Bodies[g.Members[n]];
                ref var k = ref marks[n];
                Vec3 x = b.Position, v = b.Velocity, w = b.AngularVelocity, i = b.Inertia;
                Quat q = b.Orientation, a = b.PrincipalAxes;
                if (b.Mass != k.Mass || x.X != k.X.X || x.Y != k.X.Y || x.Z != k.X.Z || v.X != k.V.X || v.Y != k.V.Y || v.Z != k.V.Z
                    || w.X != k.W.X || w.Y != k.W.Y || w.Z != k.W.Z || q.W != k.Q.W || q.X != k.Q.X || q.Y != k.Q.Y || q.Z != k.Q.Z
                    || i.X != k.Inertia.X || i.Y != k.Inertia.Y || i.Z != k.Inertia.Z || a.W != k.Axes.W || a.X != k.Axes.X || a.Y != k.Axes.Y || a.Z != k.Axes.Z)
                    return false;
            }

            return true;
        }

        /// <summary>Gathers the welded groups for this step (after the slots and sleep states are known).</summary>
        private void BuildWelds(int count)
        {
            if (WeldsEnabled && SameWelds(count))
            {
                // [kaynak-obek] the same welds as at the last step: the groups stay, each from its own state or from its parts
                foreach (var g in _weldGroups)
                    if (!(_mends && SitsOut(Bodies[g.Rep]))) Gather(g, false);   // [kirbac-geri] (theirs has gone through the step already)
                return;
            }

            _weldJoints.Clear();
            _weldEnds.Clear();
            _weldBodies = WeldsEnabled ? count : -1;
            WeldGroupings++;
            if (_solverOf.Length < count)
            {
                int cap = Math.Max(count, _solverOf.Length * 2);
                Array.Resize(ref _solverOf, cap);
                Array.Resize(ref _groupOf, cap);
                Array.Resize(ref _weldUf, cap);
                Array.Resize(ref _welded, cap);
            }

            for (int i = 0; i < count; i++)
            {
                _solverOf[i] = i;
                _groupOf[i] = null;
                _weldUf[i] = i;
                _welded[i] = false;
            }

            _weldGroups.Clear();
            if (!WeldsEnabled) return;
            bool any = false;
            foreach (var j in Joints)
            {
                if (!IsActiveWeld(j)) continue;
                int a = WeldFind(j.ParentSlot), b = WeldFind(j.ChildSlot);
                if (a != b) _weldUf[a] = b;
                _welded[j.ParentSlot] = _welded[j.ChildSlot] = true;
                _weldJoints.Add(j);
                _weldEnds.Add(WeldEnds(j));
                any = true;
            }

            if (!any) return;
            var byRoot = new Dictionary<int, WeldGroup>();
            for (int i = 0; i < count; i++)
            {
                if (Bodies[i].IsStatic || !_welded[i]) continue;
                int r = WeldFind(i);
                if (!byRoot.TryGetValue(r, out var g)) byRoot[r] = g = new WeldGroup();
                g.Members.Add(i);
            }

            foreach (var j in _weldJoints)
                if (byRoot.TryGetValue(WeldFind(j.ChildSlot), out var g))
                    g.Welds.Add(j);

            for (int i = 0; i < count; i++)
                if (Bodies[i].IsStatic && _welded[i] && byRoot.TryGetValue(WeldFind(i), out var on))
                    on.Anchored = true;   // [duran-kaynak]

            foreach (var g in byRoot.Values)
            {
                if (g.Members.Count < (g.Anchored ? 1 : 2)) continue;
                _weldGroups.Add(g);
                Gather(g, true);
            }
        }

        /// <summary>
        /// A group's numbers for this step. From its parts: total mass, centre of mass, velocity from their momenta, and where each
        /// part sits in it. [kaynak-obek] A group kept from the last step whose parts nothing has touched goes on from its own.
        /// </summary>
        private void Gather(WeldGroup g, bool made)
        {
            // A group sleeps or wakes as a whole.
            bool awake = false;
            foreach (int k in g.Members) awake |= !Asleep(k);
            if (awake)
                foreach (int k in g.Members)
                    if (k < _asleep.Length) _asleep[k] = false;

            int m = g.Members.Count;
            g.Begun = null;
            if (!made && Untouched(g))
            {
                g.Begun = (g.X, g.V, g.W, g.Q);
                // the momenta the weld-load balance starts from; the parts are where the group put them, and as fast
                g.InvIWorld = GroupInertia(g).Inverse();
                g.P0.Clear();
                g.L0.Clear();
                StartBalance(g);
                return;
            }

            WeldGatherings++;
            g.Offset.Clear();
            g.Rel.Clear();
            g.P0.Clear();
            g.L0.Clear();
            if (g.Own.Length < m)
            {
                g.Own = new Mat3[m];
                g.Marks = new WeldMark[m];
            }

            int rep = g.Members[0];
            double mass = 0;
            var x = Vec3.Zero;
            foreach (int k in g.Members)
            {
                var b = Bodies[k];
                if (b.Mass > Bodies[rep].Mass) rep = k;
                mass += b.Mass;
                x += b.Position * b.Mass;
            }

            g.Rep = rep;
            g.Mass = mass;
            g.X = x / mass;
            g.Q = Bodies[rep].Orientation;
            var momentum = Vec3.Zero;
            var angular = Vec3.Zero;
            var local = Mat3.Zero;
            for (int n = 0; n < m; n++)
            {
                int k = g.Members[n];
                var b = Bodies[k];
                var d = b.Position - g.X;
                var at = g.Q.InverseRotate(d);
                var rel = g.Q.Conjugate * b.Orientation;
                g.Offset.Add(at);
                g.Rel.Add(rel);
                // its own inertia in the group's axes, and its share of the group's: m·(|d|²·E − d·dᵀ) from where it sits
                g.Own[n] = Mat3.RotatedDiagonal(rel * b.PrincipalAxes, b.Inertia);
                local = local + g.Own[n] + (Mat3.Identity * at.Dot(at) - Mat3.Outer(at, at)) * b.Mass;
                ref var mark = ref g.Marks[n];
                mark.Mass = b.Mass;
                mark.Inertia = b.Inertia;
                mark.Axes = b.PrincipalAxes;
                var p = b.Velocity * b.Mass;
                var l = InertiaWorld(b) * b.AngularVelocity;
                momentum += p;
                angular += l + d.Cross(p);
                _solverOf[k] = rep;
                _groupOf[k] = g;
            }

            g.Local = local;
            g.V = momentum / mass;
            g.InvIWorld = GroupInertia(g).Inverse();
            g.W = g.InvIWorld * angular;
            if (g.Anchored)
            {
                // [duran-kaynak] it stands with what it is fixed to
                g.V = Vec3.Zero;
                g.W = Vec3.Zero;
            }

            if (!TreeStands(g)) FindWeldTree(g);
            // [tutulan-eklem] a joint held from this step on stops what was left of its parts' motion against each other: that
            // impulse is its own, so the balance starts from their momenta before they move together
            bool held = g.Anchored;
            foreach (var j in g.Welds) held |= j.Held;
            if (held)
                foreach (int k in g.Members)
                {
                    var b = Bodies[k];
                    g.P0.Add(b.Velocity * b.Mass);
                    g.L0.Add(InertiaWorld(b) * b.AngularVelocity);
                }

            SyncGroupMembers(g, true);
            // The parts' momenta once they move together: the start of the weld-load balance.
            if (!held) StartBalance(g);
        }

        /// <summary>[kirbac-geri] A group whose parts were put back where the step began goes on from what it went on from then: its own state, or theirs.</summary>
        private void TakeBackGroup(WeldGroup g)
        {
            if (g.Begun is not { } was)
            {
                g.Marks[0].Mass = double.NaN;   // (gathered anew)
                return;
            }

            (g.X, g.V, g.W, g.Q) = was;
            for (int n = 0; n < g.Members.Count; n++)
            {
                var b = Bodies[g.Members[n]];
                ref var mark = ref g.Marks[n];
                (mark.X, mark.Q, mark.V, mark.W) = (b.Position, b.Orientation, b.Velocity, b.AngularVelocity);
            }
        }

        /// <summary>The parts' momenta as they move with the group: each one's angular momentum from its inertia in the group's axes.</summary>
        private void StartBalance(WeldGroup g)
        {
            var turn = Mat3.FromQuat(g.Q);
            var back = turn.Transpose();
            for (int n = 0; n < g.Members.Count; n++)
            {
                var b = Bodies[g.Members[n]];
                g.P0.Add(b.Velocity * b.Mass);
                g.L0.Add(turn * (g.Own[n] * (back * b.AngularVelocity)));
            }
        }

        /// <summary>
        /// Inertia tensor of the group about its centre of mass, world axes: its own axes' tensor turned by its pose (valid from the
        /// step's gathering on, while the parts are where the group puts them).
        /// </summary>
        private Mat3 GroupInertia(WeldGroup g) => g.Local.Rotated(g.Q);

        /// <summary>The same summed over the parts where they are now, about <paramref name="centre"/> (for a push between two steps).</summary>
        private Mat3 PartsInertia(WeldGroup g, Vec3 centre)
        {
            var I = Mat3.Zero;
            foreach (int k in g.Members)
            {
                var b = Bodies[k];
                var d = b.Position - centre;
                I = I + InertiaWorld(b) + (Mat3.Identity * d.Dot(d) - Mat3.Outer(d, d)) * b.Mass;
            }

            return I;
        }

        /// <summary>
        /// [kaynak-obek] The welds' spanning tree from the representative, breadth first, each part's welds in the welds' order (the
        /// tree a search over every weld for every part gave): a weld closing a loop is left out of it.
        /// </summary>
        private void FindWeldTree(WeldGroup g)
        {
            // [duran-kaynak] an anchored group's tree starts at what it is fixed to: one node more, the last, for every part of it
            // that cannot move
            int m = g.Members.Count, welds = g.Welds.Count, nodes = g.Anchored ? m + 1 : m;
            if (g.Order.Length != nodes)
            {
                g.Order = new int[nodes];
                g.Parent = new int[nodes];
                g.Edge = new SceneJoint?[nodes];
                g.Force = new Vec3[nodes];
                g.Torque = new Vec3[nodes];
                g.GroundForce = new Vec3[nodes];
                g.GroundTorque = new Vec3[nodes];
                g.GroundAt = new Vec3[nodes];
                g.GroundWeight = new double[nodes];
            }

            if (_weldLocal.Length < Bodies.Count) _weldLocal = new int[Math.Max(Bodies.Count, 2 * _weldLocal.Length)];
            for (int n = 0; n < m; n++) _weldLocal[g.Members[n]] = n;
            int Local(int slot) => Bodies[slot].IsStatic ? m : _weldLocal[slot];
            // each part's welds, in the welds' order
            var first = new int[nodes + 1];
            foreach (var j in g.Welds)
            {
                first[Local(j.ParentSlot) + 1]++;
                first[Local(j.ChildSlot) + 1]++;
            }

            for (int n = 0; n < nodes; n++) first[n + 1] += first[n];
            var next = new int[nodes];
            var touching = new int[2 * welds];
            for (int e = 0; e < welds; e++)
            {
                int a = Local(g.Welds[e].ParentSlot), b = Local(g.Welds[e].ChildSlot);
                touching[first[a] + next[a]++] = e;
                touching[first[b] + next[b]++] = e;
            }

            var seen = new bool[nodes];
            int root = g.Anchored ? m : _weldLocal[g.Rep], reached = 0;
            Array.Clear(g.Edge, 0, nodes);
            seen[root] = true;
            g.Parent[root] = -1;
            g.Order[reached++] = root;
            for (int q = 0; q < reached; q++)
            {
                int u = g.Order[q];
                for (int e = first[u]; e < first[u + 1]; e++)
                {
                    var j = g.Welds[touching[e]];
                    int a = Local(j.ParentSlot), v = a == u ? Local(j.ChildSlot) : a;
                    if (seen[v]) continue;
                    seen[v] = true;
                    g.Parent[v] = u;
                    g.Edge[v] = j;
                    g.Order[reached++] = v;
                }
            }

            g.Root = g.Rep;
            g.Reached = reached;
        }

        /// <summary>
        /// Puts every part where the group's pose puts it (and, with <paramref name="poses"/> false, only sets velocities), and
        /// keeps what it gave each ([kaynak-obek] a part found otherwise at the next step has been touched).
        /// </summary>
        private void SyncGroupMembers(WeldGroup g, bool poses)
        {
            var marks = g.Marks;
            for (int n = 0; n < g.Members.Count; n++)
            {
                var b = Bodies[g.Members[n]];
                ref var mark = ref marks[n];
                if (poses)
                {
                    b.Position = g.X + g.Q.Rotate(g.Offset[n]);
                    b.Orientation = (g.Q * g.Rel[n]).Normalized();
                    mark.X = b.Position;
                    mark.Q = b.Orientation;
                }

                b.Velocity = g.V + g.W.Cross(b.Position - g.X);
                b.AngularVelocity = g.W;
                mark.V = b.Velocity;
                mark.W = b.AngularVelocity;
            }
        }

        /// <summary>
        /// Forces and torques on the parts → the group's velocity (symplectic Euler with the implicit gyroscopic
        /// term on the full tensor); the parts' accumulators are cleared and their impulses kept for the weld loads.
        /// </summary>
        private void IntegrateWeldVelocities(double h)
        {
            foreach (var g in _weldGroups)
            {
                if (Asleep(g.Rep)) continue;
                var force = Vec3.Zero;
                var torque = Vec3.Zero;
                foreach (int k in g.Members)
                {
                    var b = Bodies[k];
                    // A body's lumped linear damping acts on its centre-of-mass velocity only (as for a single body):
                    // here the group's, at the centre of mass, so it does not brake the rotation.
                    var damping = g.V * (-b.Mass * Math.Max(0, b.LinearDrag));
                    var t = b.Torque - b.AngularVelocity * Math.Max(0, b.AngularDrag);
                    force += b.Force + damping;
                    torque += t + (b.Position - g.X).Cross(b.Force);
                    b.StepApplied += (b.Force + damping) * h;
                    b.StepAppliedAngular += (t + (g.X - b.Position).Cross(damping)) * h;
                    b.Force = Vec3.Zero;
                    b.Torque = Vec3.Zero;
                }

                if (g.Anchored)
                {
                    // [duran-kaynak] its parts' forces are kept for its welds' loads; it does not move: what it is fixed to gives them back
                    Impulse(MomentumSource.Ground, g.X, force * -h, torque * -h);
                    continue;
                }

                var I = GroupInertia(g);
                g.InvIWorld = I.Inverse();
                _state[g.Rep].V0 = g.V;   // [phys] the group's velocity before this substep's forces: its contacts' stick or slip
                _state[g.Rep].W0 = g.W;
                g.V += force / g.Mass * h;
                var w = g.W;
                var iw = I * w;
                if (iw.LengthSquared > 0 && !_spinHeld[g.Rep])   // [rotor-girdap] a fast hinged rotor's momentum is turned by its frame
                {
                    double e0 = w.Dot(iw);
                    iw += CarriedSpin(g.Rep);   // [rotor-tepki] with its drives' rotors'
                    var jac = I + (Mat3.Skew(w) * I - Mat3.Skew(iw)) * h;
                    w -= jac.Inverse() * (w.Cross(iw) * h);
                    w = RigidBody.KeepSpinEnergy(w, I * w, e0);   // [cf-enerji-defteri] it turns ω and does no work
                }

                if (!_spinHeld[g.Rep]) _freeSpin[g.Rep] = g.W + g.InvIWorld * torque * h;   // [acisal-momentum]
                g.W = w + g.InvIWorld * torque * h;
                _spinGiven[g.Rep] = g.W;
                SyncGroupMembers(g, false);
            }
        }

        /// <summary>The group's solver state: one body at the centre of mass with the group's mass and inertia.</summary>
        private void LoadWeldStates()
        {
            foreach (var g in _weldGroups)
            {
                if (Asleep(g.Rep)) continue;
                ref var st = ref _state[g.Rep];
                st.X = g.X;
                st.V = g.V;
                st.W = g.W;
                st.InvMass = g.Anchored ? 0 : 1.0 / g.Mass;   // [duran-kaynak] fixed to what cannot move
                st.InvI = g.Anchored ? Mat3.Zero : g.InvIWorld;
                if (!g.Anchored) continue;
                st.V0 = Vec3.Zero;
                st.W0 = Vec3.Zero;
            }
        }

        /// <summary>Velocities from the solver → the group's pose; the parts follow.</summary>
        private void IntegrateWeldPositions(double h)
        {
            foreach (var g in _weldGroups)
            {
                if (Asleep(g.Rep) || g.Anchored) continue;
                ref var st = ref _state[g.Rep];
                g.V = st.V;
                g.W = st.W;
                var x0 = g.X;
                bool rotor = _onShaft[g.Rep];   // [rotor-girdap] with its frame, then about its hinge
                var w = Turning(g.Rep);   // [rotor-girdap] a frame's and its rotors' midpoint
                g.Q = rotor ? (_turn[g.Rep] * g.Q).Normalized() : g.Q.Spun(w, h);
                g.X += Moving(g.Rep) * h;
                st.DX = g.X - x0;
                st.DTheta = _turnParent[g.Rep] >= 0 ? RotationVector(_turn[g.Rep]) : w * h;
                SyncGroupMembers(g, true);
            }
        }

        /// <summary>Final velocities of the substep (after relaxation and restitution) → the parts.</summary>
        private void FinishWeldVelocities()
        {
            foreach (var g in _weldGroups)
            {
                if (Asleep(g.Rep) || g.Anchored) continue;
                g.V = _state[g.Rep].V;
                g.W = _state[g.Rep].W;
                SyncGroupMembers(g, false);
            }
        }

        /// <summary>A joint's impulse on its bodies, kept for the weld loads of the groups they belong to.</summary>
        private void NoteJointImpulse(SceneJoint j, Vec3 force, Vec3 torque)
        {
            int c = j.ChildSlot, p = j.ParentSlot;
            if (!InWeldGroup(c) && !InWeldGroup(p)) return;
            var anchor = j.WorldAnchor;
            if (InWeldGroup(c))
            {
                var b = Bodies[c];
                b.StepJointImpulse += force;
                b.StepJointAngular += torque + (anchor - b.Position).Cross(force);
            }

            if (InWeldGroup(p))
            {
                var b = Bodies[p];
                b.StepJointImpulse -= force;
                b.StepJointAngular -= torque + (anchor - b.Position).Cross(force);
            }
        }

        private readonly List<BodyLoad> _pulls = new List<BodyLoad>();

        /// <summary>
        /// [bag-yuku] What ropes, holds and couplings gave the parts in weld groups over the step. The solver has them as rows of their own, no joint's
        /// and no force's, so a weld was given all of the rope's pull on the part beside it: a load hung by a hook welded on read four times what it is.
        /// </summary>
        private void NotePulls(double dt)
        {
            if (_weldGroups.Count == 0) return;
            foreach (var r in Tethers)
            {
                if (!r.Enabled || !(r.Tension > 0)) continue;
                Note(r.A, r, null);
                if (!ReferenceEquals(r.B, r.A)) Note(r.B, r, null);
                for (int i = 0; i < r.Wraps.Count; i++)
                {
                    var on = r.Wraps[i].Body;
                    bool told = ReferenceEquals(on, r.A) || ReferenceEquals(on, r.B);
                    for (int k = 0; k < i && !told; k++) told = ReferenceEquals(on, r.Wraps[k].Body);
                    if (!told) Note(on, r, null);
                }
            }

            foreach (var o in Holds)
            {
                if (!o.Enabled || o.Force == 0 || !InWeldGroup(o.Body.Slot)) continue;
                _pulls.Clear();
                _pulls.Add(BodyLoads.OfHold(o));
                Give(o.Body);
            }

            foreach (var c in Couplings)
            {
                // (a held one was not solved: its load is found from the welds', not the other way round)
                if (!c.Given || !c.A.Enabled || c.A.Broken || !c.B.Enabled || c.B.Broken) continue;
                SceneBody a = c.A.ChildBody, b = c.B.ChildBody;
                SceneBody? pa = c.A.Through ?? c.A.ParentBody, pb = c.B.Through ?? c.B.ParentBody;
                Note(a, null, c);
                if (!ReferenceEquals(b, a)) Note(b, null, c);
                if (!ReferenceEquals(pa, a) && !ReferenceEquals(pa, b)) Note(pa, null, c);
                if (!ReferenceEquals(pb, a) && !ReferenceEquals(pb, b) && !ReferenceEquals(pb, pa)) Note(pb, null, c);
            }

            void Note(SceneBody? body, SceneTether? rope, SceneCoupling? coupling)
            {
                if (body == null || !InWeldGroup(body.Slot)) return;
                _pulls.Clear();
                if (rope != null) BodyLoads.OfRope(rope, body, _pulls);
                if (coupling != null) BodyLoads.OfCoupling(coupling, body, _pulls);
                Give(body);
            }

            void Give(SceneBody body)
            {
                foreach (var l in _pulls)
                {
                    body.StepJointImpulse += l.Force * dt;
                    body.StepJointAngular += (l.Torque + (l.Point - body.Position).Cross(l.Force)) * dt;
                }
            }
        }

        /// <summary>
        /// Loads carried by the welds inside each group over the step (inverse dynamics on a spanning tree of
        /// its welds): for the parts beyond a weld, momentum change minus every outside impulse.
        /// </summary>
        private void WeldReactions(double dt)
        {
            foreach (var g in _weldGroups)
            {
                // A sleeping group keeps its last loads (its contacts are not solved while it sleeps).
                if (g.Welds.Count == 0 || Asleep(g.Rep)) continue;
                int m = g.Members.Count;
                // Spanning tree from the representative; a weld closing a loop shares no load (statically indeterminate).
                if (!TreeStands(g)) FindWeldTree(g);   // [kaynak-obek] found as the group was made
                Vec3[] subF = g.Force, subT = g.Torque;   // each part's, then with all beyond it; the torques about the world origin
                if (g.Anchored)
                {
                    subF[m] = Vec3.Zero;
                    subT[m] = Vec3.Zero;
                    g.GroundForce[m] = Vec3.Zero;
                    g.GroundTorque[m] = Vec3.Zero;
                    g.GroundAt[m] = Vec3.Zero;
                    g.GroundWeight[m] = 0;
                }
                var turn = Mat3.FromQuat(g.Q);
                var back = turn.Transpose();
                // [tutulan-takim] with a joint held in it, what the ground gave is kept apart (Mechanics/PhysicsScene.HeldJoints.cs)
                bool held = false;
                foreach (var j in g.Welds) held |= j.Held;
                Vec3[] subG = g.GroundForce, subH = g.GroundTorque;
                Vec3 otherF = Vec3.Zero, otherT = Vec3.Zero;
                for (int n = 0; n < m; n++)
                {
                    var b = Bodies[g.Members[n]];
                    var dp = b.Velocity * b.Mass - g.P0[n];
                    var dl = turn * (g.Own[n] * (back * b.AngularVelocity)) - g.L0[n];
                    var f = (dp - b.StepApplied - b.StepContactImpulse - b.StepJointImpulse) / dt;
                    var t = (dl - b.StepAppliedAngular - b.StepContactAngular - b.StepJointAngular) / dt;
                    subF[n] = f;
                    subT[n] = t + b.Position.Cross(f);
                    if (!held) continue;
                    var gf = b.StepGroundImpulse / dt;
                    subG[n] = gf;
                    subH[n] = b.StepGroundAngular / dt + b.Position.Cross(gf);
                    g.GroundAt[n] = b.StepGroundAt;
                    g.GroundWeight[n] = b.StepGroundWeight;
                    var of = dp / dt - gf;
                    otherF += of;
                    otherT += (dl - b.StepGroundAngular) / dt + (b.Position - g.X).Cross(of);
                }

                int[] order = g.Order, parentOf = g.Parent;
                var parentEdge = g.Edge;
                int reached = g.Reached;
                for (int q = reached - 1; q > 0; q--)
                {
                    int v = order[q], u = parentOf[v];
                    subF[u] += subF[v];
                    subT[u] += subT[v];
                    if (!held) continue;
                    subG[u] += subG[v];
                    subH[u] += subH[v];
                    g.GroundAt[u] += g.GroundAt[v];
                    g.GroundWeight[u] += g.GroundWeight[v];
                }

                g.Weighed = held;
                for (int n = 0; n < m && held; n++)
                {
                    var b = Bodies[g.Members[n]];
                    (b.WeighedForce, b.WeighedTorque) = (b.ExternalForce, b.ExternalTorque);
                }

                if (held)
                {
                    g.OtherForce = otherF;
                    g.OtherTorque = otherT;
                    g.Reach = Math.Sqrt(Math.Max(0, g.Local.M00 + g.Local.M11 + g.Local.M22) / (2 * Math.Max(1e-12, g.Mass)));
                }

                foreach (var j in g.Welds)
                {
                    j.ReactionForce = Vec3.Zero;
                    j.ReactionTorque = Vec3.Zero;
                    j.Carried = false;
                    j.Grounded = false;
                }

                for (int q = 1; q < reached; q++)
                {
                    int v = order[q];
                    var j = parentEdge[v]!;
                    var anchor = j.WorldAnchor;
                    var force = subF[v];                           // on the parts beyond the weld (side v)
                    var torque = subT[v] - anchor.Cross(force);    // about the anchor
                    double sign = j.ChildSlot == g.Members[v] ? 1 : -1;
                    j.ReactionForce = force * sign;
                    j.ReactionTorque = torque * sign;
                    j.ForceFilter = force.Length;
                    j.TorqueFilter = torque.Length;
                    j.DriveTorque = 0;
                    j.Carried = true;
                    j.Totalled = true;
                    if (!held || !j.Held) continue;
                    var groundF = subG[v];
                    var groundT = subH[v] - anchor.Cross(groundF);
                    if (groundF.LengthSquared == 0 && groundT.LengthSquared == 0) continue;
                    var along = j.WorldAxis.Normalized();
                    j.Grounded = true;
                    j.GroundLoad = sign * (j.Kind == JointKind.Slider ? groundF.Dot(along) : groundT.Dot(along));
                    // where the ground meets what hangs beyond it: how far from its axis (a wheel's radius), and from the group's centre
                    var met = g.GroundWeight[v] > 0 ? g.GroundAt[v] / g.GroundWeight[v] : anchor;
                    var from = met - anchor;
                    j.GroundArm = j.Kind == JointKind.Slider ? 0 : (from - along * from.Dot(along)).Length;
                    j.GroundLever = (met - g.X).Length;
                }
            }
        }

        /// <summary>
        /// [kilitli-surucu] A drive between two parts that are rigid with each other (both fixed to one body, or to what cannot
        /// move) turns nothing, and still pushes: a motor whose wheel is fixed to a stop is stalled, and its winding must see the
        /// load. Its row is not solved inside a rigid body, so its torque is set here: a drive that holds a speed gives its most
        /// against what will not turn (rising to it over the speed that counts as still, so a drive asking for none gives none);
        /// a damper toward a speed or a spring toward a place gives that speed's or that place's, up to its most. The motor's
        /// own equation then settles where its torque is the load's: at no speed, with its stall current.
        /// </summary>
        private bool Stands(int slot) =>
            slot < 0 || slot >= Bodies.Count || (Bodies[slot].IsStatic && !Bodies[slot].IsKinematic) || (slot < _groupOf.Length && _groupOf[slot] is { Anchored: true });

        private void LockedDrives()
        {
            foreach (var j in Joints)
            {
                if (j.Drive == JointDrive.None || j.Held || !j.Enabled || j.Broken || j.Kind is not (JointKind.Hinge or JointKind.Slider)) continue;
                int p = j.ParentSlot, c = j.ChildSlot;
                if (!SameWeldGroup(p, c) && !(Stands(p) && Stands(c))) continue;   // one rigid body, or each on what cannot move
                double push;
                if (j.RigidDrive)
                {
                    double still = j.Kind == JointKind.Slider ? 0.1 * HoldStill : HoldStill;
                    push = double.IsInfinity(j.MaxTorque) ? 0 : j.MaxTorque * Math.Max(-1, Math.Min(1, j.TargetSpeed / still));
                }
                else if (j.Drive == JointDrive.Velocity) push = j.DriveInertia > 0 ? j.DriveInertia * j.DriveGain : j.Damping * j.TargetSpeed;   // [rotor-satir]
                else push = j.Stiffness * (j.TargetAngle - j.Angle);

                j.Speed = 0;
                j.DriveTorque = Math.Max(-j.MaxTorque, Math.Min(j.MaxTorque, push));
            }
        }

        private void ClearWeldAccumulators(SceneBody b)
        {
            b.StepApplied = Vec3.Zero;
            b.StepAppliedAngular = Vec3.Zero;
            b.StepContactAngular = Vec3.Zero;
            b.StepJointImpulse = Vec3.Zero;
            b.StepJointAngular = Vec3.Zero;
            b.StepGroundImpulse = Vec3.Zero;
            b.StepGroundAngular = Vec3.Zero;
            b.StepGroundAt = Vec3.Zero;
            b.StepGroundWeight = 0;
        }

        /// <summary>[tutulan-takim] A contact's impulse on a part from one that cannot move, kept apart: what the ground gives is no load of the part's own.</summary>
        private void GroundLoad(int a, int b, Vec3 p, Vec3 at, Vec3 couple)
        {
            int on = b < 0 || Bodies[b].IsStatic ? a : Bodies[a].IsStatic ? b : -1;
            if (on < 0) return;
            double sign = on == a ? 1 : -1, size = p.Length;
            Bodies[on].StepGroundImpulse += p * sign;
            Bodies[on].StepGroundAngular += ((at - Bodies[on].Position).Cross(p) + couple) * sign;
            Bodies[on].StepGroundAt += at * size;
            Bodies[on].StepGroundWeight += size;
        }
    }
}
