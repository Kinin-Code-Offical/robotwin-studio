using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [couple] A mechanical coupling between two joints: <see cref="B"/>'s speed is <see cref="Ratio"/> times <see cref="A"/>'s
    /// (rad/s or m/s each). A gear pair is a hinge to a hinge with a negative ratio (the teeth turn it the other way), a belt
    /// one with a positive ratio, a lead screw a hinge to a slider with the pitch over 2π. It is a constraint, not a motor:
    /// torque goes through it both ways, so the driven side's load is felt by the driving side. What the mesh loses
    /// (<see cref="Efficiency"/>) is friction at the mesh, proportional to the load it carries: driving through it costs
    /// 1/η of the ideal torque, and the load turning it back gets only (2 − 1/η) of it through, nothing at η ≤ 0.5, which is
    /// why a fine lead screw holds its load with the motor off.
    /// <para>
    /// [sert-bag] A rigid coupling (no play, no stretch) is held as it is, its error mended at the soft step's rate without the soft
    /// step's give: that give is a spring of the row's effective mass × ω², and a coupling's mass is often a light part's. A belt from a
    /// servo horn to a 2.5 g steering knuckle let the knuckle stand 5° from the horn under 1 mN·m and flutter with the tyre's pull.
    /// </para>
    /// </summary>
    public sealed partial class SceneCoupling
    {
        internal SceneCoupling(string id, SceneJoint a, SceneJoint b, double ratio)
        {
            Id = id;
            A = a;
            B = b;
            Ratio = ratio;
            Offset = ratio * a.Angle - b.Angle;
        }

        public string Id { get; }

        public SceneJoint A { get; }

        public SceneJoint B { get; }

        public double Ratio { get; set; }

        /// <summary>
        /// [cam] A coupling that is no fixed ratio: B's place as a function of A's (a cam's lift over its shaft's angle) and
        /// its slope there. Each step the constraint is laid along it: the ratio is the slope, the target the lift.
        /// </summary>
        public Func<double, (double Value, double Slope)>? Profile { get; set; }

        /// <summary>Share of the power the mesh passes on (0.05 … 1; 1 = lossless).</summary>
        public double Efficiency
        {
            get => _efficiency;
            set => _efficiency = Math.Max(0.05, Math.Min(1, value));
        }

        private double _efficiency = 1;

        /// <summary>
        /// Free play, all of it, at <see cref="B"/> (rad or m): printed gears have a few tenths of a degree, a lead screw's
        /// nut a tenth of a millimetre. Inside it the two move apart; at either flank the teeth push.
        /// </summary>
        public double Backlash { get; set; }

        /// <summary>
        /// How much the coupling gives under load, at <see cref="B"/> (N·m/rad or N/m): a belt's stretch, a long shaft's
        /// twist. 0 = rigid.
        /// </summary>
        public double Stiffness { get; set; }

        /// <summary>The impulse the upper flank carries (the other side of the play), ≥ 0.</summary>
        internal double ImpulseHi;

        /// <summary>Where the two joints were when coupled: the teeth mesh from there on.</summary>
        internal double Offset;

        internal double Impulse;

        /// <summary>The generalised force the coupling carries on <see cref="B"/> (N·m or N), averaged over the last step.</summary>
        public double Load { get; internal set; }

        /// <summary>
        /// [bag-yuku] What it pushes <see cref="A"/>'s second body with along that joint's axis (N·m at a hinge, N at a slide),
        /// averaged over the last step; the joint's first body takes the opposite.
        /// </summary>
        public double PushOnA { get; internal set; }

        /// <summary><see cref="PushOnA"/>, on <see cref="B"/>.</summary>
        public double PushOnB { get; internal set; }

        /// <summary>The impulses of the step's substeps on the two, and whether any was solved (a sleeping or a held one keeps what it had).</summary>
        internal double GivenA, GivenB;

        internal bool Given;

        internal double StepImpulse;

        /// <summary>[bag-defteri] The work it has done on the bodies since last taken (J), and what it was stretched by then; as the step began, for one taken back.</summary>
        private double _work, _stretched, _stepWork;

        internal void AddWork(double work) => _work += work;

        internal void KeepBooks() => _stepWork = _work;

        internal void TakeBackBooks() => _work = _stepWork;

        /// <summary>[bag-defteri] The energy its stretch holds (J): ½·k·x² of what it is past its play.</summary>
        public double StretchEnergy
        {
            get
            {
                if (Stiffness <= 0) return 0;
                double past = Math.Max(0, Math.Abs(Ratio * A.Angle - B.Angle - Offset) - Math.Max(0, Backlash) / 2);
                return 0.5 * Stiffness * past * past;
            }
        }

        /// <summary>
        /// [bag-defteri] Since this was last called (J): what its stretch gave back (negative: took in), and the heat it made of the bodies'
        /// motion, a belt's own damping and teeth meeting across their play.
        /// </summary>
        public (double Stretch, double Heat) TakeWork()
        {
            double now = StretchEnergy, given = _stretched - now, heat = given - _work;
            _stretched = now;
            _work = 0;
            return (given, heat);
        }
    }

    public sealed partial class PhysicsScene
    {
        private struct CouplingRow
        {
            public SceneCoupling Coupling;
            public int Count;
            public int B0, B1, B2, B3;
            public Vec3 L0, L1, L2, L3, A0, A1, A2, A3;
            public double Mass, Err;
            public double Own;   // [tasiyici] its own J·M⁻¹·Jᵀ, before what the joints on its carriers give back
            public int Carriers;   // [tasiyici] by body (bit 0 … 3): only what a joint's parent takes of it (Mechanics/PhysicsScene.CoupledChains.cs)
            public double Half;   // half the play; 0 = none
            public double Gamma, BiasCoef;   // a soft (stretching) coupling; Gamma 0 = rigid
            public bool InChain;   // [zincir-disli] solved with the joint chain its parts are in (Mechanics/PhysicsScene.ChainCouplings.cs)
            public double Aim;   // [disli-donus] how much faster its sides part over the substep than their speeds say (Mechanics/PhysicsScene.ChainAims.cs)
            public bool Carried;   // a part that goes itself carries it
            public bool Aimed;
            public double Warm;   // [mafsal-surucu] the impulse it starts the substep with
        }

        private CouplingRow[] _couplingRows = new CouplingRow[4];
        private int _couplingCount;

        public List<SceneCoupling> Couplings { get; } = new List<SceneCoupling>();

        /// <summary>Couples joint <paramref name="b"/>'s speed to <paramref name="ratio"/> × joint <paramref name="a"/>'s, from where they are now.</summary>
        public SceneCoupling AddCoupling(SceneJoint a, SceneJoint b, double ratio, string? id = null)
        {
            if (a.Kind is not (JointKind.Hinge or JointKind.Slider) || b.Kind is not (JointKind.Hinge or JointKind.Slider)) throw new ArgumentException("Sabit bir eklem bağlanamaz: dişli, kayış ve vida menteşe ya da kızak ister.");
            var c = new SceneCoupling(id ?? "coupling" + Couplings.Count, a, b, ratio);
            Couplings.Add(c);
            return c;
        }

        /// <summary>
        /// The joint's speed as a Jacobian scaled by <paramref name="scale"/>, added into the row: a hinge's relative angular
        /// velocity about its axis, a slider's relative velocity along it at its anchor.
        /// </summary>
        private void AddJointSpeed(ref CouplingRow row, SceneJoint j, double scale)
        {
            int p = j.ParentSlot >= 0 ? SolverIndex(j.ParentSlot) : -1, c = SolverIndex(j.ChildSlot);
            var qP = j.ParentBody?.Orientation ?? Quat.Identity;
            var axis = qP.Rotate(j.AxisP);
            if (j.Kind == JointKind.Slider)
            {
                var anchor = j.ChildBody.Position + j.ChildBody.Orientation.Rotate(j.AnchorC);
                Add(ref row, c, axis * scale, (anchor - CentreOf(c)).Cross(axis) * scale, false);
                if (p >= 0) Add(ref row, p, axis * -scale, (anchor - CentreOf(p)).Cross(axis) * -scale, true);
            }
            else
            {
                Add(ref row, c, Vec3.Zero, axis * scale, false);
                if (p >= 0) Add(ref row, p, Vec3.Zero, axis * -scale, true);
            }
        }

        /// <summary>Adds a body's terms to the row, merging a body both joints share (a gearbox's housing).</summary>
        private static void Add(ref CouplingRow r, int body, Vec3 l, Vec3 a, bool carrier)
        {
            // (a body one joint carries and the other turns is turned)
            if (r.Count > 0 && r.B0 == body) { r.L0 += l; r.A0 += a; if (!carrier) r.Carriers &= ~1; return; }
            if (r.Count > 1 && r.B1 == body) { r.L1 += l; r.A1 += a; if (!carrier) r.Carriers &= ~2; return; }
            if (r.Count > 2 && r.B2 == body) { r.L2 += l; r.A2 += a; if (!carrier) r.Carriers &= ~4; return; }
            if (r.Count > 3 && r.B3 == body) { r.L3 += l; r.A3 += a; if (!carrier) r.Carriers &= ~8; return; }
            if (carrier) r.Carriers |= 1 << Math.Min(3, r.Count);
            switch (r.Count)
            {
                case 0: r.B0 = body; r.L0 = l; r.A0 = a; break;
                case 1: r.B1 = body; r.L1 = l; r.A1 = a; break;
                case 2: r.B2 = body; r.L2 = l; r.A2 = a; break;
                default: r.B3 = body; r.L3 = l; r.A3 = a; break;
            }

            r.Count++;
        }

        private double Term(int body, Vec3 l, Vec3 a) => l.Dot(l) * _state[body].InvMass + a.Dot(_state[body].InvI * a);

        private double Velocity(int body, Vec3 l, Vec3 a) => l.Dot(_state[body].V) + a.Dot(_state[body].W);

        /// <summary>A push on a body of a row that is no coupling's (a wrapped tether's), in island <paramref name="island"/>.</summary>
        private void Push(int body, Vec3 l, Vec3 a, double impulse, int island)
        {
            ref var s = ref _state[body];
            s.V += l * (impulse * s.InvMass);
            s.W += s.InvI * (a * impulse);
            if (s.InvMass == 0)
            {
                int k = island + 1;   // [defter-ada]
                _groundLinear[k] -= l * impulse;
                _groundAngular[k] -= s.X.Cross(l * impulse) + a * impulse;
            }
        }

        private void Push(int body, Vec3 l, Vec3 a, double impulse, ref CouplingRow r)
        {
            ref var s = ref _state[body];
            s.V += l * (impulse * s.InvMass);
            s.W += s.InvI * (a * impulse);
            if (s.InvMass == 0)   // [enerji-momentum] a coupling's member that cannot move: the ground takes its share
            {
                int k = 0;   // [defter-ada] in the book of the island its moving members are in
                for (int m = 0; m < r.Count && k == 0; m++) k = GroundPlace(Body(ref r, m));
                _groundLinear[k] -= l * impulse;
                _groundAngular[k] -= s.X.Cross(l * impulse) + a * impulse;
            }
        }

        /// <summary>The couplings' rows for this substep (after the joints have measured their angles), warm-started.</summary>
        private double _couplingStep = 1e-3;

        private void PrepareCouplings(double h)
        {
            _couplingCount = 0;
            _couplingStep = h;
            _throughRows = 0;   // [tasiyici] the joint chains are not known yet (Mechanics/PhysicsScene.CoupledChains.cs)
            _throughAny = false;
            if (Couplings.Count == 0) return;
            if (_couplingRows.Length < Couplings.Count) Array.Resize(ref _couplingRows, Couplings.Count * 2);
            foreach (var c in Couplings)
            {
                c.StepImpulse = 0;
                if (!c.A.Enabled || c.A.Broken || !c.B.Enabled || c.B.Broken)
                {
                    c.Impulse = c.ImpulseHi = 0;   // [bag-yuku] nothing goes through it, nor rubs in its mesh
                    c.Given = true;
                    continue;
                }

                if (JointAsleep(c.A) && JointAsleep(c.B)) continue;
                if (c.Profile != null)
                {
                    var (lift, slope) = c.Profile(c.A.Angle);   // [cam] linearised where the shaft is now
                    c.Ratio = slope;
                    c.Offset = slope * c.A.Angle - lift;
                }

                var row = new CouplingRow { Coupling = c };
                AddJointSpeed(ref row, c.A, c.Ratio);
                AddJointSpeed(ref row, c.B, -1);
                double k = 0;
                if (row.Count > 0) k += Term(row.B0, row.L0, row.A0);
                if (row.Count > 1) k += Term(row.B1, row.L1, row.A1);
                if (row.Count > 2) k += Term(row.B2, row.L2, row.A2);
                if (row.Count > 3) k += Term(row.B3, row.L3, row.A3);
                if (k <= 1e-15) continue;   // both sides held: nothing to solve
                row.Mass = 1 / k;
                row.Own = k;
                row.Err = c.Ratio * c.A.Angle - c.B.Angle - c.Offset;
                row.Half = Math.Max(0, c.Backlash) / 2;
                if (c.Stiffness > 0)
                {
                    // A belt's stretch: a spring on the error, lightly damped (5 % of critical) as a real belt is.
                    double damping = 2 * 0.05 * Math.Sqrt(c.Stiffness * row.Mass), den = damping + h * c.Stiffness;
                    row.Gamma = 1 / (h * den);
                    row.BiasCoef = c.Stiffness / den;
                }

                if (row.Half <= 0) c.ImpulseHi = 0;
                double warm = c.Impulse - c.ImpulseHi;
                row.Warm = warm;
                _couplingRows[_couplingCount++] = row;
                if (warm != 0) Apply(ref _couplingRows[_couplingCount - 1], warm);
            }

            BuildCouplingChains();   // [couple] rigid couplings joined through a body: one system each (CouplingChains.cs)
        }

        /// <summary>
        /// [disli-donus] A coupling's lines turned with its parts over the substep, before the relaxation, as the joints' arms are. A rack was pushed on where it had been, and
        /// back where its pinion's housing had been: on a body tumbling in empty space at 20 rad/s it took 0.4 % of the angular momentum and of the energy with it in a second.
        /// </summary>
        private void TurnCouplings()
        {
            bool turned = false;
            for (int i = 0; i < _couplingCount; i++)
            {
                ref var r = ref _couplingRows[i];
                var c = r.Coupling;
                if (!r.Carried) continue;   // (its lines are the world's)
                (r.Count, r.Carriers) = (0, 0);
                (r.L0, r.L1, r.L2, r.L3) = (r.A0, r.A1, r.A2, r.A3) = (Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero);
                AddJointSpeed(ref r, c.A, c.Ratio);
                AddJointSpeed(ref r, c.B, -1);
                r.Own = OwnOf(ref r);
                r.Mass = 1 / r.Own;
                turned = true;
            }

            if (!turned) return;
            _throughRows = 0;   // (what they lean on is found anew, Mechanics/PhysicsScene.CoupledChains.cs)
            for (int k = 0; k < _chainCount; k++) Factor(_chains[k], true);
        }

        private void Apply(ref CouplingRow r, double impulse)
        {
            if (r.Count > 0) Push(r.B0, r.L0, r.A0, impulse, ref r);
            if (r.Count > 1) Push(r.B1, r.L1, r.A1, impulse, ref r);
            if (r.Count > 2) Push(r.B2, r.L2, r.A2, impulse, ref r);
            if (r.Count > 3) Push(r.B3, r.L3, r.A3, impulse, ref r);
            if (r.Coupling.A.ParentSlot >= 0 && r.Coupling.B.ParentSlot >= 0) return;

            // [disli-zemin] a joint on the world itself has no member there for its share: the ground gave what all the others got
            int k = 0;
            for (int m = 0; m < r.Count && k == 0; m++) k = GroundPlace(Body(ref r, m));
            for (int m = 0; m < r.Count; m++)
            {
                Vec3 l = Lin(ref r, m) * impulse;
                _groundLinear[k] += l;
                _groundAngular[k] += _state[Body(ref r, m)].X.Cross(l) + Ang(ref r, m) * impulse;
            }
        }

        private void SolveCouplings(bool useBias, double biasRate, double massScale, double impulseScale, int k = -1)
        {
            var (cf, ct, ci) = IslandRange(k, _couplingCount, _islCouplingStart, _islCouplingIndex);
            for (int t = cf; t < ct; t++)
            {
                int row = ci == null ? t : ci[t];
                if (_couplingRows[row].InChain) continue;   // [zincir-disli] an axis of its joints' chain
                if (_chainCount > 0 && _chainOf[row] >= 0)
                {
                    var chain = _chains[_chainOf[row]];
                    if (chain.Leader == row) SolveChain(chain, useBias, biasRate, massScale, impulseScale);
                    continue;
                }

                ref var r = ref _couplingRows[row];
                if (!(r.Mass > 0)) continue;   // [tasiyici] the joints hold all it would turn
                if (useBias) AimAgain(ref r);   // [disli-donus]
                double aim = useBias ? r.Aim : 0;
                double cdot = 0;
                if (r.Count > 0) cdot += Velocity(r.B0, r.L0, r.A0);
                if (r.Count > 1) cdot += Velocity(r.B1, r.L1, r.A1);
                if (r.Count > 2) cdot += Velocity(r.B2, r.L2, r.A2);
                if (r.Count > 3) cdot += Velocity(r.B3, r.L3, r.A3);
                var c = r.Coupling;
                double lambda;
                if (r.Half <= 0 && r.Gamma <= 0)
                {
                    // Rigid, no play: an equality.
                    double acc = c.Impulse;
                    lambda = useBias ? -r.Mass * massScale * (cdot + aim + biasRate * r.Err) - impulseScale * acc : -r.Mass * cdot;
                    c.Impulse = acc + lambda;
                }
                else if (r.Gamma > 0)
                {
                    // Stretching: a spring on the error beyond the play, pushing only from the flank it is past.
                    double excess = r.Err - Math.Max(-r.Half, Math.Min(r.Half, r.Err));
                    double acc = c.Impulse;
                    double next = acc - (cdot + r.BiasCoef * excess + r.Gamma * acc) / (1 / r.Mass + r.Gamma);
                    if (r.Half > 0) next = excess > 0 ? Math.Min(0, next) : excess < 0 ? Math.Max(0, next) : 0;
                    lambda = next - acc;
                    c.Impulse = next;
                }
                else
                {
                    // Play: two flanks, each a one-sided limit; the gap to it closes no faster than one step allows.
                    double gapLo = r.Err + r.Half, gapHi = r.Half - r.Err;
                    double biasLo = gapLo > 0 ? gapLo / _couplingStep : useBias ? biasRate * gapLo : 0;
                    double biasHi = gapHi > 0 ? gapHi / _couplingStep : useBias ? biasRate * gapHi : 0;
                    double lo = Math.Max(0, c.Impulse - r.Mass * (cdot + aim + biasLo));
                    double dLo = lo - c.Impulse;
                    c.Impulse = lo;
                    cdot += dLo / r.Mass;
                    double hi = Math.Max(0, c.ImpulseHi - r.Mass * (-cdot - aim + biasHi));
                    double dHi = hi - c.ImpulseHi;
                    c.ImpulseHi = hi;
                    lambda = dLo - dHi;
                }

                c.StepImpulse += lambda;
                Apply(ref r, lambda);
                if (_throughAny && lambda != 0) HandOn(row, lambda);
            }

            if (_throughAny) HandOnDone();
        }

        /// <summary>A coupling's speed: what its two joints differ by.</summary>
        private double RowSpeed(ref CouplingRow r)
        {
            double u = 0;
            if (r.Count > 0) u += Of(r.B0, r.L0, r.A0);
            if (r.Count > 1) u += Of(r.B1, r.L1, r.A1);
            if (r.Count > 2) u += Of(r.B2, r.L2, r.A2);
            if (r.Count > 3) u += Of(r.B3, r.L3, r.A3);
            return u;

            double Of(int i, Vec3 l, Vec3 a) => _state[i].V.Dot(l) + _state[i].W.Dot(a);
        }

        private void FinishCouplings(double h)
        {
            for (int k = 0; k < _couplingCount; k++)
            {
                ref var r = ref _couplingRows[k];
                r.Coupling.AddWork(PushWork(k, ref r));   // [bag-defteri]
                double given = r.Coupling.Impulse - r.Coupling.ImpulseHi;   // [bag-yuku]
                r.Coupling.GivenA += r.Coupling.Ratio * given;
                r.Coupling.GivenB -= given;
                r.Coupling.Given = true;
            }

            // ([kenarda-duran] what sleeps, or waits for its own rate's turn, rubs on as it did: weighed anew it rubbed as many times too hard as this substep was shorter
            // than its own, or without the blow its last one had taken)
            foreach (var c in Couplings)
                if (!JointAsleep(c.A)) c.A.MeshFriction = 0;
            foreach (var c in Couplings)
            {
                if (JointAsleep(c.A)) continue;
                double carried = (c.Impulse - c.ImpulseHi) / h;
                // The mesh's friction for the next substep: Coulomb, proportional to the torque (force) it carries on the
                // driving joint. On either joint it is the same, the two move together.
                if (c.Efficiency < 1) c.A.MeshFriction += (1 / c.Efficiency - 1) * Math.Abs(carried * c.Ratio);
            }
        }

        private void BeginCouplingLoads()
        {
            foreach (var c in Couplings)
            {
                if (_mends && SitsOut(c.A) && SitsOut(c.B)) continue;   // [kirbac-geri]
                (c.GivenA, c.GivenB, c.Given) = (0, 0, false);
                c.A.Totalled = c.B.Totalled = false;
            }
        }

        /// <summary>[bag-yuku] What each coupling pushed its two joints with, over the whole step.</summary>
        private void EndCouplingLoads(double dt)
        {
            foreach (var c in Couplings)
                if (c.Given) (c.PushOnA, c.PushOnB, c.Load) = (c.GivenA / dt, c.GivenB / dt, -c.GivenB / dt);
        }

        /// <summary>
        /// [bag-yuku] A held joint's load is found as a weld's: all that keeps its part where it is, what its gear, belt or screw gives with it.
        /// Of a solved joint that is the coupling's own load, so it is taken out of a held one's too (once its train has been weighed by the whole).
        /// </summary>
        private void TakeCouplingsOutOfHeld()
        {
            foreach (var c in Couplings)
            {
                if (c.Given) continue;
                Take(c.A, c.PushOnA);
                Take(c.B, c.PushOnB);
            }

            static void Take(SceneJoint j, double push)
            {
                if (!j.Totalled || push == 0) return;
                if (j.Kind == JointKind.Slider) j.ReactionForce -= j.WorldAxis * push;
                else j.ReactionTorque -= j.WorldAxis * push;
            }
        }
    }
}
