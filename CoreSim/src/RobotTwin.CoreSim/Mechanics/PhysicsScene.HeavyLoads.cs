using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [agir-yuk] The contacts that carry a load far over the weight of what they hold: a part in a clamp, under a press, in a
    /// gripper, two magnets. A contact's softness is a spring of <see cref="ContactHertz"/> on the mass it sees, which keeps tall
    /// stacks from swaying; under a force it let a 3 g part sink 2.7 mm at 100 N, and fall through the floor at 1000 N. Such a
    /// part's contacts are solved as a heavy load's on a light body are, together and rigidly
    /// (Mechanics/PhysicsScene.ContactStacks.cs): they give nothing, and what was pressed in comes out at the soft step's rate.
    /// <para>
    /// A face is known by the forces that act from outside, followed through the bodies from face to face the way they push (at
    /// once, for a part under 1000 N falls a hundred metres a second faster each substep), or by what it has itself carried for
    /// <see cref="HeavyAfter"/> (a press driven through its joints). Parts built into each other are parted gently all the same:
    /// held firmly as they part, a flexible arch whose flat pieces reach 0.6 mm into the deck it rises from pressed on it with 14 kN.
    /// </para>
    /// <para>
    /// [mentese-sekme] Two parts of one joint that bear on each other push with what the joint pulls: no load from outside, and the face
    /// held rigidly and the joint pulled against each other harder every step, until the joint gave by 2 mm. A lid folded shut on its
    /// other half by 0.1 N·m opened by 29° and slammed shut again eighteen times a second; it closes and stays now.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [agir-yuk] The load on a part from which its contacts are held without softness, in times its weight (on Earth, where gravity is less)
        /// (0: never). Below it a contact at rest gives by some fifty micrometres at most.
        /// </summary>
        public double HeavyLoad { get; set; } = 50;

        /// <summary>How long (s) a face carries such a load before it counts by itself, less as it is heavier (down to a twentieth): a blow does not.</summary>
        private const double HeavyAfter = 2e-2;

        /// <summary>A contact that came to be deeper than this (m) is of two parts built into each other.</summary>
        private const double BuiltIn = 2e-5;

        /// <summary>How far (its size) a part thrown by such a force may go from rest in one substep.</summary>
        private const double ThrownWay = 0.02;

        private readonly List<SceneBody> _thrown = new List<SceneBody>();

        /// <summary>
        /// The parts a force throws: one that gives them more than <see cref="HeavyLoad"/> times gravity and nothing holds them against yet
        /// (it is new, or they gathered speed under it in the last step). 100 N take a 3 g roller 8 mm in half a millisecond, twice
        /// its radius: it met the far facets of a tube it had not reached. Such a part takes a substep in which the force moves it by
        /// a fiftieth of its size; once it rests against something its contacts carry the force at the scene's own.
        /// </summary>
        private void FindThrown()
        {
            double least = HeavyLoad * 9.80665 * _clock * _clock;
            if (!(HeavyLoad > 0)) return;
            FindStrung();   // [dr-zincir-temas] Mechanics/PhysicsScene.ChainContacts.cs
            foreach (var b in Bodies)
            {
                if (SitsOut(b)) continue;
                double was = b.LastLoad;
                b.LastLoad = 0;
                if (b.IsStatic || b.IsKinematic || Asleep(b.Slot)) continue;
                double a = b.ExternalForce.Length / Math.Max(1e-12, _groupOf[b.Slot]?.Mass ?? b.Mass);
                if (!(a > least) || !double.IsFinite(a)) continue;
                b.LastLoad = a;
                if (was > 0.5 * a && b.StepAcceleration.Length < 0.1 * a) continue;   // a contact or a joint holds it
                b.LoadLimit = Math.Min(b.LoadLimit, Math.Max(5e-6, Math.Sqrt(ThrownWay * Math.Max(1e-4, b.EffectiveShape?.BoundingRadius ?? 1e-3) / a)));
                _thrown.Add(b);
            }
        }

        private void EndThrown()
        {
            foreach (var b in _thrown) b.LoadLimit = double.PositiveInfinity;
            _thrown.Clear();
        }

        private bool[] _unitHeavy = new bool[16];
        private double[] _unitLoad = new double[16], _unitAnew = new double[16];   // and how near the points are of a face that bears nothing yet where its bodies pressed each other
        private Vec3[] _unitNormal = new Vec3[16];
        private int[] _firstHeavy = new int[16];
        private double _heavyReach, _heavyBears;   // and the impulse from which a point is one that bore the load

        /// <summary>By a stack's root: how far apart (m) its points may be to be in it.</summary>
        private double[] _unitFarthest = new double[16];
        private double[] _heavySeps = new double[64];
        private Vec3[] _solverForce = Array.Empty<Vec3>();   // by solver body: the step's forces from outside (N), its weight not among them

        /// <summary>
        /// By the pair of bodies: how deep they were in each other as they came to touch (less as they part), the force between them (N), and when they last did (s).
        /// [gomulu-cift] The pair's, wherever it touches: a coupling drawn 1.4 mm too narrow for its shaft wanders on it, and each point it met on the way, shallow
        /// at first, counted as one that had come to touch like any other. Soon all did, the two were taken for a heavy load, held without softness, and pushed with 1.7 MN.
        /// </summary>
        private readonly Dictionary<long, (double Began, double Force, double Until)> _began = new Dictionary<long, (double, double, double)>();

        private readonly Dictionary<long, (double Began, double Force, double Until)> _beganFrom = new Dictionary<long, (double, double, double)>();   // [kirbac-geri] and as the step began, of those that touched since
        private int _beganRoom = 64;

        private static long TouchKey(int a, int b) => PairKey(a, b < 0 ? int.MaxValue : b);

        /// <summary>How deep two bodies were in each other as they came to touch (m); infinite when they did not touch in the last substep.</summary>
        private double BeganOf(int a, int b) =>
            _began.TryGetValue(TouchKey(a, b), out var was) && Math.Abs(was.Until - Time) < 1e-9 ? was.Began : double.PositiveInfinity;

        /// <summary>The force (N) between two bodies in the last substep: a ball rolling on to the next facet of its race has a new contact there that bore nothing yet.</summary>
        private double ForceBetween(int a, int b) => _began.TryGetValue(TouchKey(a, b), out var was) && Math.Abs(was.Until - Time) < 1e-9 ? was.Force : 0;

        /// <summary>After a substep: what its contacts say of each pair.</summary>
        private void KeepBegan(double h)
        {
            double until = Time + h;
            if (_began.Count > _beganRoom)
            {
                // [kenarda-duran] what no longer touches goes, and only that: the islands of one rate had cleared what those of another had touched
                foreach (long key in new List<long>(_began.Keys))
                    if (_began[key].Until < _stepFrom - 1e-9) _began.Remove(key);
                _beganRoom = 64 + 2 * _began.Count;
            }

            for (int i = 0; i < _contactCount;)
            {
                int a = _contacts[i].A, b = _contacts[i].B;
                double deep = 0, force = 0, began = BeganOf(a, b);
                for (; i < _contactCount && _contacts[i].A == a && _contacts[i].B == b; i++)
                {
                    deep = Math.Max(deep, -_contacts[i].Sep);
                    force += _contacts[i].Pn / h;
                }

                long key = TouchKey(a, b);
                if (_stepContacts != null && _began.TryGetValue(key, out var was) && was.Until <= _stepFrom + 1e-9) _beganFrom[key] = was;
                _began[key] = (Math.Min(deep, began), force, until);
            }
        }

        /// <summary>Whether a joint holds two solver bodies to each other.</summary>
        private bool HeldTogether(int a, int b)
        {
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || j.ChildSlot < 0) continue;
                int child = SolverIndex(j.ChildSlot), parent = j.ParentSlot >= 0 ? SolverIndex(j.ParentSlot) : -1;
                if (child == a && parent == b || child == b && parent == a) return true;
            }

            return false;
        }

        /// <summary>The units (faces, treads, single points) under a heavy load, and how many they are.</summary>
        private int FindHeavyUnits()
        {
            if (!(HeavyLoad > 0) || _unitCount == 0) return 0;
            double least = HeavyLoad * 9.80665 * _clock * _clock;   // (as the softness goes with the pull of gravity)
            FindGripped();
            _heapsFound = false;
            bool forces = false;
            for (int i = 0; i < Bodies.Count && !forces; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i)) continue;
                forces = b.ExternalForce.LengthSquared > least * least * b.Mass * b.Mass;
            }

            if (forces)
            {
                // a welded group is pushed by what pushes any of it
                if (_solverForce.Length < Bodies.Count) _solverForce = new Vec3[2 * Bodies.Count];
                Array.Clear(_solverForce, 0, Bodies.Count);
                for (int i = 0; i < Bodies.Count; i++)
                    if (!Bodies[i].IsStatic) _solverForce[SolverIndex(i)] += Bodies[i].ExternalForce;
            }

            if (_unitHeavy.Length < _unitCount)
            {
                int n = Math.Max(_unitCount, 2 * _unitHeavy.Length);
                (_unitHeavy, _unitLoad, _unitAnew, _unitNormal) = (new bool[n], new double[n], new double[n], new Vec3[n]);
            }

            // a slide's motor pushes as a force from outside does
            foreach (var j in Joints)
            {
                if (j.Kind != JointKind.Slider || j.MotorTorque == 0 || !j.Enabled || j.Broken || j.ChildSlot < 0) continue;
                var push = j.WorldAxis * j.MotorTorque;
                Pushed(j.ChildSlot, push);
                if (j.ParentSlot >= 0) Pushed(j.ParentSlot, push * -1);
            }

            // [tutucu-yuk] and so does what holds a part at a speed, with what it starts from
            foreach (var o in Holds)
                if (o.Enabled && !o.Angular && o.Impulse != 0 && TetherSlot(o.Body) is var held && held >= 0) Pushed(held, o.Direction * (o.Impulse / _h));

            void Pushed(int slot, Vec3 push)
            {
                if (Bodies[slot].IsStatic) return;
                if (!forces)
                {
                    if (_solverForce.Length < Bodies.Count) _solverForce = new Vec3[2 * Bodies.Count];
                    Array.Clear(_solverForce, 0, Bodies.Count);
                    forces = true;
                }

                _solverForce[SolverIndex(slot)] += push;
            }

            // what each face carried last, and for how long it has been heavy
            bool any = forces;
            for (int u = 0; u < _unitCount; u++)
            {
                double load = 0, from = HeavyFrom(u, least);
                bool builtIn = false;
                var n = Vec3.Zero;
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                {
                    ref var c = ref _contacts[q];
                    load += c.Pn;
                    n += c.N;
                    builtIn |= c.Began > BuiltIn;
                }

                _unitNormal[u] = n.LengthSquared > 1e-12 ? n.Normalized() : _contacts[_unitStart[u]].N;
                load /= _h;
                bool bears = !builtIn && load > from && !_contacts[_unitStart[u]].Firm && !HeldTogether(_unitA[u], _unitB[u]) && !ButSqueezed(u, load);
                double borne = 0;
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                    if (_contacts[q].Pn > 0 || !(load > 0)) borne = Math.Max(borne, _contacts[q].Borne);   // [eklem-yuku] (by the points that bear it)
                if (!builtIn && (HangsHeavy(_unitA[u]) || HangsHeavy(_unitB[u]))) borne = bears ? 1 : Math.Max(0, borne - _h / HungFor);   // [dr-zincir-temas]
                else borne = bears ? Math.Min(1, borne + _h * Math.Min(20, load / from)) : 0;   // (sooner the heavier it is)
                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++) _contacts[q].Borne = borne;
                _unitLoad[u] = borne > HeavyAfter && !_unitGripped[u] ? Math.Max(load, bears ? 0 : from) : 0;
                _unitHeavy[u] = builtIn;   // (for now: the ones left out)
                any |= _unitLoad[u] > 0;
            }

            any |= MeetHung(least);   // [dr-zincir-temas]
            if (!any)
            {
                Array.Clear(_unitHeavy, 0, _unitCount);
                return 0;
            }

            // the forces from outside, on the faces they press
            if (forces)
                for (int u = 0; u < _unitCount; u++)
                {
                    double press = 0;
                    if (Moves(_unitA[u])) press = Math.Max(press, -_solverForce[_unitA[u]].Dot(_unitNormal[u]));
                    if (Moves(_unitB[u])) press = Math.Max(press, _solverForce[_unitB[u]].Dot(_unitNormal[u]));
                    if (press > HeavyFrom(u, least)) _unitLoad[u] = Math.Max(_unitLoad[u], press);
                }

            // and on through the bodies: what one face pushes a body with, the faces behind it carry
            for (int pass = 0; pass < 4; pass++)
            {
                bool more = false;
                for (int u = 0; u < _unitCount; u++)
                {
                    if (!(_unitLoad[u] > 0)) continue;
                    for (int v = 0; v < _unitCount; v++)
                    {
                        if (u == v || _unitGripped[v]) continue;
                        double through = 0;
                        if (_unitA[v] == _unitA[u] && Moves(_unitA[u])) through = -_unitNormal[u].Dot(_unitNormal[v]);
                        else if (_unitA[v] == _unitB[u] && Moves(_unitB[u])) through = _unitNormal[u].Dot(_unitNormal[v]);
                        else if (_unitB[v] >= 0 && _unitB[v] == _unitA[u] && Moves(_unitA[u])) through = _unitNormal[u].Dot(_unitNormal[v]);
                        else if (_unitB[v] >= 0 && _unitB[v] == _unitB[u] && Moves(_unitB[u])) through = -_unitNormal[u].Dot(_unitNormal[v]);
                        double load = through * _unitLoad[u];
                        if (!(load > 1.01 * _unitLoad[v]) || load < HeavyFrom(v, least)) continue;
                        _unitLoad[v] = load;
                        more = true;
                    }
                }

                if (!more) break;
            }

            SpreadOverChains();   // [dr-zincir-temas]
            int heavy = 0;
            for (int u = 0; u < _unitCount; u++)
            {
                _unitHeavy[u] = !_unitHeavy[u] && _unitLoad[u] > 0 && !Squeezes(u) && !SolvedWithJoints(_unitA[u], _unitB[u]);   // [kama-kilidi]
                if (_unitHeavy[u]) heavy++;
            }

            // how far apart two surfaces may be and still meet in this substep, with what the fastest of these contacts brings
            double fastest = 0, most = 0;
            for (int u = 0; u < _unitCount && heavy > 0; u++)
                if (_unitHeavy[u])
                    for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                    {
                        fastest = Math.Max(fastest, -RelativeVelocity(_contacts[q]).Dot(_contacts[q].N));
                        most = Math.Max(most, _contacts[q].Pn);
                    }

            for (int u = 0; u < _unitCount && heavy > 0; u++)   // (the loaded ones may all have rolled on to new points at once)
                if (_unitHeavy[u] && (u == 0 || _contacts[_unitStart[u]].A != _contacts[_unitStart[u - 1]].A || _contacts[_unitStart[u]].B != _contacts[_unitStart[u - 1]].B))
                    most = Math.Max(most, ForceBetween(_contacts[_unitStart[u]].A, _contacts[_unitStart[u]].B) * _h);

            _heavyReach = 1e-4 + 2 * fastest * _h;
            _heavyBears = 0.02 * most;
            for (int u = 0; u < _unitCount && heavy > 0;)
            {
                // the two bodies' units follow one another (a box's far corners are units of their own)
                ref var first = ref _contacts[_unitStart[u]];
                int end = u;
                double nearest = double.PositiveInfinity;
                bool bears = false;
                for (; end < _unitCount && _contacts[_unitStart[end]].A == first.A && _contacts[_unitStart[end]].B == first.B; end++)
                    for (int q = _unitStart[end]; q < _unitStart[end] + _unitLength[end]; q++)
                    {
                        bears |= _contacts[q].Pn > 0;
                        nearest = Math.Min(nearest, _contacts[q].Sep);
                    }

                double near = !bears && ForceBetween(first.A, first.B) * _h > _heavyBears ? nearest + 1e-5 : double.NegativeInfinity;
                for (; u < end; u++) _unitAnew[u] = near;
            }

            return heavy;
        }

        /// <summary>
        /// [sikisan-parca] Whether a unit that a force from outside presses pushes by far more than all of it: what is over is but the other side's of a squeeze. A roller of 36 g between a wall
        /// and a leaning block, 6 µm too thick, was held by both without softness under 300 N, and each second they pushed it, one against the other, with 275 kN more.
        /// </summary>
        private bool Squeezes(int u)
        {
            double push = 0;
            for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++) push += _contacts[q].Pn;
            push /= _h;
            return push > MostLeverage * _unitLoad[u] && ButSqueezed(u, push);
        }

        /// <summary>Whether a heavy unit's point is in its stack: the far corners of a part meet nothing in this substep, and there is room for few.</summary>
        private bool HeavyPoint(int u, in Contact c, double farthest) =>
            double.IsPositiveInfinity(farthest) ? c.Pn > 0 || c.Sep < _heavyReach : Bore(u, in c) || c.Sep < _heavyReach && c.Sep <= farthest;

        /// <summary>Whether a unit's point bore the load in the last substep, or is where it comes now that its two bodies meet anew.</summary>
        private bool Bore(int u, in Contact c) => c.Pn > _heavyBears || c.Sep < _unitAnew[u];

        /// <summary>A unit's points in its stack.</summary>
        private int StackPoints(int u, bool heavy)
        {
            if (!heavy) return _unitLength[u];
            int n = 0;
            double farthest = _unitFarthest[Root(u)];
            for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                if (HeavyPoint(u, in _contacts[q], farthest)) n++;
            return n;
        }

        /// <summary>
        /// A stack (by its root) of more than <see cref="MaxStack"/> points keeps those that bore the load and then its nearest: a tube of
        /// many flat facets meets a roller with five of them at once, and a bearing's unloaded balls lie as near to their races as the
        /// one that carries the shaft. False when the rest of it (a light body's under a heavy one) leaves no room.
        /// </summary>
        private bool KeepNearest(int root)
        {
            int n = 0, others = 0;
            for (int u = 0; u < _unitCount; u++)
            {
                if (Root(u) != root) continue;
                if (!_unitHeavy[u])
                {
                    others += _unitLength[u];
                    continue;
                }

                for (int q = _unitStart[u]; q < _unitStart[u] + _unitLength[u]; q++)
                {
                    if (!HeavyPoint(u, in _contacts[q], double.PositiveInfinity)) continue;
                    if (Bore(u, in _contacts[q]))
                    {
                        others++;
                        continue;
                    }

                    if (n == _heavySeps.Length) Array.Resize(ref _heavySeps, 2 * n);
                    _heavySeps[n++] = _contacts[q].Sep;
                }
            }

            int room = StackRoom(root) - others;
            if (room < 0 || n <= room) return false;
            if (room == 0)
            {
                _unitFarthest[root] = -1e9;
                return true;
            }

            Array.Sort(_heavySeps, 0, n);
            // (points as near as one another, a face's four corners, are in or out together)
            double farthest = _heavySeps[room];
            int kept = room;
            while (kept > 0 && _heavySeps[kept - 1] > farthest - 1e-7) kept--;
            _unitFarthest[root] = kept > 0 ? 0.5 * (_heavySeps[kept - 1] + farthest) : -1e9;
            return true;
        }

        /// <summary>
        /// The load (N) from which a unit is heavy: <paramref name="least"/> (m/s²) on its lighter moving body; where that one is a
        /// stack already under a heavy one (<see cref="StackRatio"/>), on the heavy one's mass.
        /// </summary>
        private double HeavyFrom(int u, double least)
        {
            double from = double.PositiveInfinity;
            for (int e = 0; e < 2; e++)
            {
                int x = e == 0 ? _unitA[u] : _unitB[u];
                if (!Moves(x)) continue;
                bool under = StackRatio > 0 && _heaviest[x] * _state[x].InvMass >= StackRatio * (1 - 1e-9) && !HangsHeavy(x);
                from = Math.Min(from, under ? _heaviest[x] : 1 / _state[x].InvMass);
            }

            return least * from;
        }

        /// <summary>The heavy units that share a moving body are one stack.</summary>
        private void JoinHeavyUnits()
        {
            if (_firstHeavy.Length < Bodies.Count) _firstHeavy = new int[2 * Bodies.Count];
            for (int u = 0; u < _unitCount; u++)
            {
                _firstHeavy[_unitA[u]] = -1;
                if (_unitB[u] >= 0) _firstHeavy[_unitB[u]] = -1;
            }

            for (int u = 0; u < _unitCount; u++)
            {
                if (!_unitHeavy[u]) continue;
                for (int e = 0; e < 2; e++)
                {
                    int x = e == 0 ? _unitA[u] : _unitB[u];
                    if (!Moves(x)) continue;
                    if (_firstHeavy[x] < 0) _firstHeavy[x] = u;
                    else Join(_firstHeavy[x], u);
                }
            }

            JoinChainedUnits();   // [dr-zincir-temas] Mechanics/PhysicsScene.ChainContacts.cs
            for (int u = 0; u < _unitCount; u++)
                if (_unitHeavy[u] && (HangsHeavy(_unitA[u]) || HangsHeavy(_unitB[u]))) _unitChained[Root(u)] = true;
            if (_unitFarthest.Length < _unitCount) _unitFarthest = new double[Math.Max(_unitCount, 2 * _unitFarthest.Length)];
            for (int u = 0; u < _unitCount; u++) _unitFarthest[u] = double.PositiveInfinity;
        }
    }
}
