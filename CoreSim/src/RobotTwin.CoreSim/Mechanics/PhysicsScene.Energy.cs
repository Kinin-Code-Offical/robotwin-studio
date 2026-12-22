using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [cf-enerji-defteri] The work the scene's own forces do on the bodies, for the world's energy ledger: a force's work is
    /// the force × how far its body went in the substep (and a torque × how far it turned), the way gravity's is the fall in
    /// height. The body keeps its displacement and turn over the step (<see cref="RigidBody.ForceTravel"/>,
    /// <see cref="RigidBody.ForceTurn"/>) for any force applied from outside the scene, and the scene meters its own: the
    /// air's drag and lift on the bodies, the propellers, the wheel model, a joint's motor torque, the bodies' damping. A
    /// joint's drive and its friction push through the solver: their impulse over the substep × how far the joint moved.
    /// A held rotor that does not turn does no work, whatever its motor and its friction do within the step.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MeterAir = 0, MeterProp = 1, MeterWheel = 2, MeterKinds = 3;
        private Vec3[] _mx0 = Array.Empty<Vec3>(), _meterF = Array.Empty<Vec3>(), _meterT = Array.Empty<Vec3>(), _mTravel = Array.Empty<Vec3>(), _mTurn = Array.Empty<Vec3>();
        private Quat[] _mq0 = Array.Empty<Quat>();
        private bool[] _metered = Array.Empty<bool>();
        private double _airWork, _propWork, _wheelWork, _dampingWork;

        /// <summary>Work the air's drag and lift (a body's drag, a free plate's) did on the bodies since last taken (J; negative: they lost it).</summary>
        public double TakeAirWork() => Take(ref _airWork);

        /// <summary>Work the propellers' thrust, in-plane drag and torque did on the bodies since last taken (J).</summary>
        public double TakePropellerWork() => Take(ref _propWork);

        /// <summary>Work the wheel model's tyre forces did on the bodies since last taken (J).</summary>
        public double TakeWheelWork() => Take(ref _wheelWork);

        /// <summary>Kinetic energy the bodies' damping took since last taken (J, positive).</summary>
        public double TakeDampingWork() => Take(ref _dampingWork);

        /// <summary>Work moving surfaces (a conveyor's belt, a kinematic body) did on the bodies they touch since last taken (J).</summary>
        public double TakeSurfaceWork() => Take(ref _surfaceWork);

        private double _surfaceWork;

        /// <summary>
        /// A contact's heat is its slip against the other surface; a surface that moves on its own (a static belt with a
        /// surface speed, a kinematic body) also hands the body its impulse × its own speed, from outside the bodies' stores.
        /// </summary>
        private void MeterSurface(in Contact c)
        {
            var p = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;   // on A; −p on B
            var couple = c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
            if (c.B >= 0 && Bodies[c.B].IsStatic)
            {
                ref var sb = ref _state[c.SB];
                _surfaceWork += p.Dot(sb.V + sb.W.Cross(c.RB)) + couple.Dot(sb.W);
            }

            if (Bodies[c.A].IsStatic)
            {
                ref var sa = ref _state[c.SA];
                _surfaceWork -= p.Dot(sa.V + sa.W.Cross(c.RA)) + couple.Dot(sa.W);
            }
        }

        private static double Take(ref double w)
        {
            double v = w;
            w = 0;
            return v;
        }

        private void MeterBegin(int count)
        {
            if (_mx0.Length < count)
            {
                int n = Math.Max(count, 2 * _mx0.Length);
                _mx0 = new Vec3[n];
                _mq0 = new Quat[n];
                _mTravel = new Vec3[n];
                _mTurn = new Vec3[n];
                _metered = new bool[n];
                _meterF = new Vec3[n * MeterKinds];
                _meterT = new Vec3[n * MeterKinds];
            }

            Array.Clear(_metered, 0, count);
            Array.Clear(_meterF, 0, count * MeterKinds);
            Array.Clear(_meterT, 0, count * MeterKinds);
        }

        private void Meter(int slot, int kind, Vec3 force, Vec3 torque)
        {
            if (slot < 0 || slot * MeterKinds >= _meterF.Length) return;
            _meterF[slot * MeterKinds + kind] += force;
            _meterT[slot * MeterKinds + kind] += torque;
        }

        /// <summary>Where a body starts its substep.</summary>
        private void MeterStart(int i, SceneBody b)
        {
            _mx0[i] = b.Position;
            _mq0[i] = b.Orientation;
            _metered[i] = true;
        }

        /// <summary>After the positions: how far each body went and turned, and the work of the scene's metered forces and joint motors.</summary>
        private void MeterForces(int count, double h)
        {
            for (int i = 0; i < count; i++)
            {
                if (!_metered[i]) continue;
                var b = Bodies[i];
                // How far it went and turned in the substep: its velocity and spin over the step, as the joints' rows count it
                // (RowTravel) and as its kinetic energy changes with them. Its turn read from its orientation (2·dq.xyz) fell
                // short of ω·h as a turn grew: a 65 mm prop at 2650 rad/s turns 1.32 rad in a 0.5 ms substep, and its drag
                // torque's work read 16 % low against the motor's drive row (the prop stand's books were 1.8 % short).
                // [cf-enerji-defteri] over its mean velocity in the substep, the start's and the end's: its kinetic energy changes
                // by exactly Σ impulse · (v₀ + v₁)/2, so each push's share is its impulse over that mean. Over the end's alone a
                // body set going from rest by a steady push was booked (k + 1)/k of what it gained in a step of k substeps: an
                // outside tester's magnet read 81.0 mJ given for 64.8 mJ gained, 25 % over in a 1 ms step of four.
                var travel = (_state[i].V0 + b.Velocity) * (0.5 * h);
                var turn = (_state[i].W0 + b.AngularVelocity) * (0.5 * h);
                _mTravel[i] = travel;
                _mTurn[i] = turn;
                b.ForceTravel += travel;
                b.ForceTurn += turn;
                if (!InWeldGroup(i)) b.Fallen += 0.5 * h * b.Mass * Gravity.Dot(b.Velocity - _state[i].V0);   // [darbe-defteri]
                int k = i * MeterKinds;
                _airWork += _meterF[k + MeterAir].Dot(travel) + _meterT[k + MeterAir].Dot(turn);
                _propWork += _meterF[k + MeterProp].Dot(travel) + _meterT[k + MeterProp].Dot(turn);
                _wheelWork += _meterF[k + MeterWheel].Dot(travel) + _meterT[k + MeterWheel].Dot(turn);
            }

            foreach (var g in _weldGroups)
                if (!Asleep(g.Rep)) Bodies[g.Rep].Fallen += 0.5 * h * g.Mass * Gravity.Dot(_state[g.Rep].V - _state[g.Rep].V0);

            foreach (var j in Joints)
            {
                if (j.SpinPush != 0 && j.ParentBody?.Slot is int s && s >= 0 && s < count && _metered[s]) j.WorkSince += j.SpinPush * _mTurn[s].Dot(j.WorldAxis);   // [rotor-tepki]
                if (!j.Enabled || j.Broken || j.MotorTorque == 0 && j.FlowTorque == 0) continue;
                // the motor's torque (a slider's force) on the child and its reaction on the parent, over their mean motion
                int c = j.ChildBody.Slot, p = j.ParentBody?.Slot ?? -1;
                bool cm = c >= 0 && c < count && _metered[c], pm = p >= 0 && p < count && _metered[p];
                var axis = j.WorldAxis;
                double rel;
                if (j.Kind == JointKind.Slider)
                {
                    var at = j.WorldAnchor;
                    rel = (cm ? Travel(c, at) : Vec3.Zero).Dot(axis) - (pm ? Travel(p, at) : Vec3.Zero).Dot(axis);
                }
                else if (j.Kind == JointKind.Hinge)
                    rel = (cm ? _mTurn[c] : Vec3.Zero).Dot(axis) - (pm ? _mTurn[p] : Vec3.Zero).Dot(axis);
                else continue;

                j.WorkSince += j.MotorTorque * rel;
                j.FrictionSince += j.FlowTorque * rel;   // [canli-hasar] metal that flows warms
            }
        }

        /// <summary>How far a point of a body went in the substep.</summary>
        private Vec3 Travel(int i, Vec3 point) => _mTravel[i] + _mTurn[i].Cross(point - Bodies[i].Position);

        /// <summary>Kinetic energy a body's damping takes as it scales its velocity and spin from these to its solver state's.</summary>
        private void MeterDamping(SceneBody b, Vec3 v, Vec3 w, Vec3 v1, Vec3 w1)
        {
            var frame = b.Orientation * b.PrincipalAxes;
            Vec3 a = frame.InverseRotate(w), c = frame.InverseRotate(w1), I = b.Inertia;
            _dampingWork += 0.5 * b.Mass * (v.LengthSquared - v1.LengthSquared)
                            + 0.5 * (I.X * (a.X * a.X - c.X * c.X) + I.Y * (a.Y * a.Y - c.Y * c.Y) + I.Z * (a.Z * a.Z - c.Z * c.Z));
        }

        /// <summary>A joint's end stops (a hinge's or slider's limits, a configurable joint's linear limit and swing cone).</summary>
        private static bool IsLimitSlot(int slot) => slot == RoleLower || slot == RoleUpper || (slot >= RoleLinLimit && slot <= RoleSwingD);

        /// <summary>How far a row moved in the substep (its Jacobian on the two solver bodies' displacements and turns).</summary>
        private double RowTravel(ref Row r)
        {
            ref var sc = ref _state[r.C];
            double u = r.LC.Dot(sc.DX) + r.AC.Dot(sc.DTheta);
            if (r.P >= 0)
            {
                ref var sp = ref _state[r.P];
                u += r.LP.Dot(sp.DX) + r.AP.Dot(sp.DTheta);
            }

            return u;
        }

        /// <summary>A row's speed on the two solver bodies, as the substep started (before its forces) or now.</summary>
        private double RowSpeed(ref Row r, bool start)
        {
            ref var sc = ref _state[r.C];
            double u = r.LC.Dot(start ? sc.V0 : sc.V) + r.AC.Dot(start ? sc.W0 : sc.W);
            if (r.P >= 0)
            {
                ref var sp = ref _state[r.P];
                u += r.LP.Dot(start ? sp.V0 : sp.V) + r.AP.Dot(start ? sp.W0 : sp.W);
            }

            return u;
        }

        private bool[] _struck = new bool[16];   // by joint: something stopped it or set it off at once in this substep

        /// <summary>
        /// [eklem-defteri] The joints struck in the substep: one whose rigid rows, end stops or anchors start or end it moving
        /// against each other, and every joint it reaches through their bodies. Over the mean of the speeds before and after,
        /// the impulses of all the rows of one blow add up to the energy it took; measured some by that and some by their
        /// travel, a slide hitting its stop off its middle was booked up to half as much again for the rail that kept it straight.
        /// </summary>
        private void FindStruck()
        {
            if (_struck.Length < Joints.Count) _struck = new bool[Math.Max(Joints.Count, 2 * _struck.Length)];
            Array.Clear(_struck, 0, _struck.Length);
            bool any = false;
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (r.Joint < 0 || _struck[r.Joint] || IsDriveSlot(r.Slot) || r.Slot == RoleFriction || r.Slot == RoleSpring || Joints[r.Joint].Impulse[r.Slot] == 0) continue;
                if (Math.Max(Math.Abs(RowSpeed(ref r, true)), Math.Abs(RowSpeed(ref r, false))) > RestitutionThreshold) any = _struck[r.Joint] = true;
            }

            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                if (_struck[pr.Joint] || SameWeldGroup(Joints[pr.Joint].ParentSlot, Joints[pr.Joint].ChildSlot)) continue;
                if (Math.Max(PointSpeed(ref pr, true).Length, PointSpeed(ref pr, false).Length) > RestitutionThreshold) any = _struck[pr.Joint] = true;
            }

            // through the moving bodies they share
            bool more = any && Joints.Count > 1;
            while (more)
            {
                more = false;
                for (int a = 0; a < Joints.Count; a++)
                {
                    if (_struck[a] || !Joints[a].Enabled || Joints[a].Broken) continue;
                    for (int b = 0; b < Joints.Count && !_struck[a]; b++)
                        if (_struck[b] && Share(Joints[a], Joints[b])) _struck[a] = more = true;
                }
            }

            bool Share(SceneJoint a, SceneJoint b)
            {
                bool Same(int p, int q) => p >= 0 && q >= 0 && !Bodies[p].IsStatic && SolverIndex(p) == SolverIndex(q);
                return Same(a.ChildSlot, b.ChildSlot) || Same(a.ChildSlot, b.ParentSlot) || Same(a.ParentSlot, b.ChildSlot) || Same(a.ParentSlot, b.ParentSlot);
            }
        }

        /// <summary>
        /// A joint's row's work over the substep. Held, its force × how far it moved (a hold pulling a sagging
        /// body back up does the work of lifting it). Struck, its impulse over the mean of its speed as the substep started and
        /// as it ends: a joint starts or ends a substep moving only when something after the solve changed the bodies' speeds
        /// (a part bounced off the floor while its joint held it to another), and the joint stops it at once, an inelastic
        /// collision with no travel to measure it by; −½·P·(v₀ + v₁) is the energy it takes, as for a contact's impact. A motor's
        /// and a friction's row always so: what they give or take is the change of the parts' motion, Σ P·(v₀ + v₁)/2. Over the
        /// end's speed alone a drive that set a cam going within a substep was booked twice the energy the cam then had (an
        /// outside tester's cam and follower: 3 % of its work unaccounted for).
        /// </summary>
        private double RowWork(ref Row r, double imp, double h) =>
            _struck[r.Joint] || IsDriveSlot(r.Slot) || r.Slot == RoleFriction ? imp * (RowSpeed(ref r, true) + RowSpeed(ref r, false)) / 2 : imp * RowTravel(ref r) / h;

        private Vec3 PointSpeed(ref PointRow pr, bool start)
        {
            // [eklem-defteri] each speed at the arms of its own moment: the starting speeds at the arms turned since had a fast
            // link's two anchors parting at ω²·r·h with nothing parting them, and the joint was booked for stopping it
            ref var sc = ref _state[pr.C];
            var v = start ? sc.V0 + sc.W0.Cross(pr.RC0) : sc.V + sc.W.Cross(pr.RC);
            if (pr.P >= 0)
            {
                ref var sp = ref _state[pr.P];
                v -= start ? sp.V0 + sp.W0.Cross(pr.RP0) : sp.V + sp.W.Cross(pr.RP);
            }

            return v;
        }

        /// <summary>A joint's point block struck (see <see cref="RowWork"/>): what it took as it stopped the two anchors' parting.</summary>
        private void MeterPoints()
        {
            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                var j = Joints[pr.Joint];
                if (!j.Enabled || j.Broken || SameWeldGroup(j.ParentSlot, j.ChildSlot)) continue;
                if (t < _pointHalves.Length && _pointHalves[t].Struck) j.HoldSince += BlowWork(t, ref pr, j.PointImpulse);   // [darbe-defteri]
                else if (_struck[pr.Joint]) j.HoldSince += j.PointImpulse.Dot(PointSpeed(ref pr, true) + PointSpeed(ref pr, false)) / 2;
            }
        }
    }

    public sealed partial class SceneJoint
    {
        /// <summary>[cf-enerji-defteri] Work its drive and its motor torque did on the bodies since last taken (J).</summary>
        internal double WorkSince;

        /// <summary>[cf-enerji-defteri] Kinetic energy its friction (plain, gear mesh, bearing) took from the bodies since last taken (J).</summary>
        internal double FrictionSince;

        /// <summary>[cf-enerji-defteri] Work its spring, its end stops and its rigid rows (what holds it together) did on the bodies since last taken (J).</summary>
        internal double SpringSince, LimitSince, HoldSince;

        /// <summary>[cf-enerji-defteri] The work its spring, its end stops and its rigid rows have done on the bodies since this was last called (J; a rigid row does none but for the solver's correction of its drift).</summary>
        public (double Spring, double Limits, double Hold) TakeConstraintWork()
        {
            var w = (SpringSince, LimitSince, HoldSince);
            SpringSince = LimitSince = HoldSince = 0;
            return w;
        }

        /// <summary>[cf-enerji-defteri] The heat its friction (its own, its gears' mesh, its bearing's) has made since this was last called (J).</summary>
        public double TakeFrictionHeat()
        {
            double w = FrictionSince;
            FrictionSince = 0;
            return w;
        }

        /// <summary>[cf-enerji-defteri] The work its built-in drive (velocity, position) and its motor torque have done on the bodies since this was last called (J; negative: they braked them).</summary>
        public double TakeDriveWork()
        {
            double w = WorkSince;
            WorkSince = 0;
            return w;
        }
    }
}
