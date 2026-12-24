using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Analog;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yan-yana] The rigid bodies' step beside the circuit's next millisecond (docs/gelistirici/tasarim/yan-yana-adim.md). A
    /// world's millisecond ran in a row: the boards' firmware and the circuit, then every operator of the physics plan. The
    /// bodies' step touches no circuit, and it is the plan's heaviest part: with <see cref="SideBySide"/> on, the last step of a
    /// call to <see cref="Advance"/> runs the plan up to the bodies, leaves their step to another thread and returns, so the
    /// caller goes on with the circuit and the firmware; the next step that falls due (or <see cref="Finish"/>) waits for it
    /// and runs the rest of the plan. What the plan's later operators give the circuit (a motor's load, a servo's angle, a
    /// part's temperature) reaches it a step later than in a row; the run is as repeatable as before, since where the two meet
    /// again does not depend on which of them ends first.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The bodies' step runs beside the caller's next slices (off: every operator in a row, as before).</summary>
        public bool SideBySide { get; set; }

        /// <summary>
        /// [halat-yaninda] The ropes' step alone runs beside the caller's next slices: the bodies are stepped in a row and stand,
        /// the plan stops at the cables instead, and the ropes move against the standing bodies on another thread while the
        /// caller goes on with the circuit and the firmware. The rest of the plan (what reads the ropes: fields, heat, …)
        /// waits for <see cref="Finish"/> as with <see cref="SideBySide"/>, which comes first when both are on (the ropes then
        /// go with the bodies). A car's 25 wires took a quarter of its solvers' time while it drove.
        /// </summary>
        public bool RopesBeside { get; set; }

        private bool _flightHasBodies;   // what is under way is a bodies' step (with its ropes), not the ropes alone

        /// <summary>[halat-yaninda] Ropes are being stepped beside the caller (with the bodies or alone): a rope is read as it was last shown, not as it moves.</summary>
        public bool RopesRunning => _flight;

        /// <summary>
        /// [uc-serit] With <see cref="SideBySide"/>, the ropes go beside the bodies' step too, against the bodies as they will stand
        /// at its end (<see cref="Mechanics.PhysicsScene.SeeBodies"/>): bodies, ropes and circuit run at once, and a millisecond takes as
        /// long as the longest of them. Not where the ground gives way under the parts: their step digs it while the ropes read it.
        /// </summary>
        private bool RopesOnTheirOwn => _cables.Count > 0 && _terrainRun == null;

        /// <summary>
        /// [uc-serit] The bodies' own team and the ropes', apart from the circuit's (the shared one): a third of the cores each. On a car of 53
        /// bodies and 25 wires (24 cores, in turns) the bodies' step took the same with 3, 4 and 8, the ropes' a sixth less with 8 than
        /// with 4 and a third less than with 2: the drive ran at 1.66, 1.77 and 1.54 of real time.
        /// </summary>
        private static readonly int LaneCores = Math.Max(2, Environment.ProcessorCount / 3);

        /// <summary>The ropes' team when they alone are beside the circuit.</summary>
        private static readonly int RopesAloneCores = Math.Max(4, Environment.ProcessorCount / 2);

        private bool _flight;                                  // a step has been handed over, and Finish has not met it yet
        private StepLane? _bodiesRun, _ropesRun, _lateRun;     // the threads it is on; none: the caller did it itself, at once

        // [uc-serit] What is worth another thread. A step handed over is computed the same wherever it runs, so the run is the same to the
        // bit; handing over costs some 20 to 40 µs (two threads kept awake, the caches), which a car of ten parts did not earn back.
        private const double LaneFrom = 60e-6, LaneUntil = 40e-6;   // s of the caller's time a thread would save
        private double _bodiesWork, _ropesWork, _lateWork, _meanwhile;   // stopwatch ticks a step, smoothed; the last: what the caller does before it needs the bodies
        private bool _bodiesApart, _ropesApart, _lateApart;
        private long _handedOver;

        /// <summary>For tests: every step handed over goes to a thread of its own (true), or none does (false).</summary>
        internal bool? ForceLanes { get; set; }

        /// <summary>
        /// For tests, with <see cref="ForceLanes"/>: what goes to a thread is done only when it is waited for, the bodies before the ropes
        /// beside them. A run that differs from the one where the caller does it all at once, the ropes first, has a part of the step
        /// reading what another writes: threads show that now and then, this order at every run.
        /// </summary>
        internal bool LanesLast { get; set; }

        /// <summary>[uc-serit] How many steps of the bodies, or of the ropes, went to a thread of their own.</summary>
        public long StepsOnLanes { get; private set; }

        private static void Learn(ref double mean, long ticks) => mean += (ticks - mean) / 16;

        private bool Worth(ref bool apart, double saved)
        {
            apart = ForceLanes ?? saved > (apart ? LaneUntil : LaneFrom) * Stopwatch.Frequency && StepLane.Free;
            if (apart) StepsOnLanes++;
            return apart;
        }

        /// <summary>The caller needs what it handed over: until now it was busy with its own.</summary>
        private void Needed()
        {
            if (_handedOver == 0) return;
            Learn(ref _meanwhile, Stopwatch.GetTimestamp() - _handedOver);
            _handedOver = 0;
        }

        /// <summary>
        /// [uc-serit] How many steps of a rope ran beside the bodies' step, and how many after it, on a light part's account
        /// (<see cref="AnswersFrom"/>), with <see cref="SideBySide"/>.
        /// </summary>
        public long RopeStepsBesideBodies { get; private set; }

        public long RopeStepsAfterBodies { get; private set; }

        /// <summary>A whole step has ended (before the next one's bodies start): for whoever keeps what the bodies show while they run.</summary>
        public Action? StepDone { get; set; }

        /// <summary>[ornek-serit] The circuit's time at which the last step begun ends (its bodies are that moment's once <see cref="StepDone"/> has said so).</summary>
        public double StepEndsAt { get; private set; }

        /// <summary>[ornek-serit] A step is beside the caller's slices, or held back: the bodies are not yet those of the time the circuit is at.</summary>
        public bool UnderWay => _flight || _owed;

        private double _circuitAhead;   // s the circuit has gone on since the step whose plan is being ended (0 in a row)
        private int _bodiesAt = -1;
        private long _bodiesTicks;

        /// <summary>
        /// The time (Stopwatch ticks) the bodies' steps beside the circuit took, by the logical processor each ended on (its
        /// number modulo 64): a host that knows its processor's kinds of core says from it where the step ran.
        /// </summary>
        public long[] BodiesTicksByProcessor { get; } = new long[64];

        /// <summary>
        /// [uc-serit] Asked with <see cref="SideBySide"/> as one step has ended and before the next one's bodies are left to their
        /// thread: true, and that step waits for <see cref="Go"/>. Whoever wants to look at the world then finds a whole step and nothing
        /// under way, and what runs beside the circuit was never waited for. The run is the same whether it is held or not.
        /// </summary>
        public Func<bool>? HoldBetween { get; set; }

        private bool _owed;
        private AnalogSimulator? _owedSim;

        /// <summary>[uc-serit] A step has fallen due and is held back (<see cref="HoldBetween"/>): the bodies stand where the one before left them.</summary>
        public bool StepOwed => _owed;

        /// <summary>[uc-serit] Begins the step held back, if one is: before the circuit goes on, and before anyone asks for the bodies it moves.</summary>
        public void Go()
        {
            if (!_owed) return;
            _owed = false;
            var sim = _owedSim;
            _owedSim = null;
            RunDue(sim);
        }

        private double _publishDue = double.NaN;

        /// <summary>
        /// [uc-serit] <see cref="PublishRender"/> as soon as the step under way is whole, by whoever ends it, as the state at
        /// <paramref name="time"/>: a frame that asks for the poses holds nothing up.
        /// </summary>
        public void PublishWhenWhole(double time)
        {
            if (!_flight) PublishRender(_owed ? time - Step : time);
            else _publishDue = time;
        }

        /// <summary>A bodies' step is under way, or done and waiting for <see cref="Finish"/>: the bodies are not to be read without <see cref="WaitBodies"/>.</summary>
        public bool BodiesRunning => _flight && _flightHasBodies;

        /// <summary>Waits for the bodies' step under way (the rest of the plan stays for <see cref="Finish"/>): for whoever must read the bodies now.</summary>
        public void WaitBodies()
        {
            Go();
            if (!_flight || !_flightHasBodies) return;   // [halat-yaninda] ropes alone are under way: the bodies stand
            Needed();
            _bodiesRun?.Join();   // (what it threw is Finish's to say)
        }

        /// <summary>Itself, once the bodies' step under way has ended: for a reader of the bodies outside the plan (a sensor's ray).</summary>
        public WorldPhysics Settled()
        {
            WaitBodies();
            return this;
        }

        /// <summary>The plan from <paramref name="from"/> on; with <paramref name="beside"/>, the bodies' step is left to another thread (false: not done yet).</summary>
        private bool RunPlan(int from, bool beside)
        {
            for (int i = from; i < PlanOrder.Length; i++)
            {
                var op = PlanOrder[i];
                var (run, after) = _entries[op.Index];
                if (beside && !SideBySide && RopesBeside && ReferenceEquals(op, PhysicsOperator.Cables) && Due(op) && _cables.Count > 0 && !_ropesAhead)
                {
                    // [halat-yaninda] the bodies have been stepped and stand: the ropes alone go beside the caller's slices
                    LeaveRopes(i);
                    return false;
                }

                if (beside && SideBySide && ReferenceEquals(op, PhysicsOperator.Bodies) && Due(op))
                {
                    LeaveBodies(i);
                    return false;
                }

                bool ran = Due(op) && run();
                if (ran && ((op.Writes | op.Adds) & PhysicsPlan.Mechanical) != 0) _movedSinceTake = true;
                if (ran || op.TimeScale == OperatorTimeScale.EveryStep) Mark(op);
                after?.Invoke();
            }

            Times.Steps++;
            StepDone?.Invoke();
            return true;
        }

        /// <summary><paramref name="job"/> on a thread of its own, with a team of its own of this many cores (the circuit's lanes keep the shared one).</summary>
        private StepLane Apart(int cores, Action job)
        {
            void Do()
            {
                var team = Mechanics.WorkTeam.Mine;
                Mechanics.WorkTeam.Mine = Mechanics.WorkTeam.Wide(cores);
                try
                {
                    job();
                }
                finally
                {
                    Mechanics.WorkTeam.Mine = team;
                }
            }

            return LanesLast ? StepLane.Keep(Do) : StepLane.Take(Do);
        }

        private long _besideTicks, _lateTicks;   // of the step handed over: its ropes beside the bodies, and those after them

        private void StepBodies(double step)
        {
            long since = Stopwatch.GetTimestamp();
            try
            {
                Scene.Step(step);
            }
            finally
            {
                _bodiesTicks = Stopwatch.GetTimestamp() - since;
                BodiesTicksByProcessor[System.Threading.Thread.GetCurrentProcessorId() & 63] += _bodiesTicks;
            }
        }

        private void LateRopes(double step)
        {
            Scene.SeeBodies();
            _lateTicks = RopesAhead(_ropesAfter, step);
        }

        private void LeaveRopes(int at)
        {
            _bodiesAt = at;
            _bodiesTicks = _besideTicks = _lateTicks = 0;
            _flightHasBodies = false;
            double step = Step;
            HoldRopes();
            Scene.SeeBodies();
            if (Worth(ref _ropesApart, Math.Min(_ropesWork, _meanwhile))) _ropesRun = Apart(RopesAloneCores, () => _besideTicks = RopesAhead(_cables, step));
            else _besideTicks = RopesAhead(_cables, step);
            _flight = true;
            _handedOver = Stopwatch.GetTimestamp();
        }

        private void LeaveBodies(int at)
        {
            _bodiesAt = at;
            _bodiesTicks = _besideTicks = _lateTicks = 0;
            _flightHasBodies = true;
            double step = Step;
            if (RopesOnTheirOwn)
            {
                PartRopes();
                RopeStepsBesideBodies += _ropesBeside.Count;
                RopeStepsAfterBodies += _ropesAfter.Count;
                HoldRopes();
                Scene.SeeBodies(step);
            }
            else
            {
                // [yan-kablo] where the ground gives way: every rope against the bodies as they stand once they are stepped
                _ropesBeside.Clear();
                _ropesAfter.Clear();
                _ropesAfter.AddRange(_cables);
                if (_cables.Count > 0) HoldRopes();
            }

            try
            {
                bool some = _ropesBeside.Count > 0, late = _ropesAfter.Count > 0;
                bool ropesApart = some && Worth(ref _ropesApart, Math.Min(_ropesWork, _bodiesWork + _meanwhile));
                var ropes = ropesApart ? _ropesRun = Apart(LaneCores, () => _besideTicks = RopesAhead(_ropesBeside, step)) : null;
                bool mine = some && !ropesApart;
                if (mine && late) _besideTicks = RopesAhead(_ropesBeside, step);   // before the later ones renew the view these read
                bool bodiesApart = Worth(ref _bodiesApart, Math.Min(_bodiesWork + _lateWork, _meanwhile + (mine ? _ropesWork : 0)));
                if (bodiesApart)
                    _bodiesRun = Apart(LaneCores, () =>
                    {
                        StepBodies(step);
                        if (!late) return;
                        ropes?.Join();
                        LateRopes(step);
                    });
                if (mine && !late) _besideTicks = RopesAhead(_ropesBeside, step);
                if (!bodiesApart)
                {
                    StepBodies(step);
                    if (late)
                    {
                        // the bodies stand, and these wires read a view of them: beside whatever the caller goes on with
                        ropes?.Join();
                        if (Worth(ref _lateApart, Math.Min(_lateWork, _meanwhile))) _lateRun = Apart(LaneCores, () => LateRopes(step));
                        else LateRopes(step);
                    }
                }
            }
            catch
            {
                Land();
                throw;
            }

            _flight = true;
            _handedOver = Stopwatch.GetTimestamp();
        }

        /// <summary>Waits for the threads a step was handed to; the first thing one of them threw is thrown.</summary>
        private void Land()
        {
            var (bodies, ropes, late) = (_bodiesRun, _ropesRun, _lateRun);
            _bodiesRun = _ropesRun = _lateRun = null;
            _flight = false;
            _handedOver = 0;
            try
            {
                bodies?.Wait();
            }
            finally
            {
                try
                {
                    ropes?.Wait();
                }
                finally
                {
                    late?.Wait();
                }
            }
        }

        /// <summary>Waits for the bodies' step left under way and runs the rest of its plan (nothing to do when none is).</summary>
        public void Finish()
        {
            Go();
            if (!_flight) return;
            Needed();
            try
            {
                Land();
            }
            finally
            {
                // its cost is its own time, not the caller's slices that ran beside it
                long now = Stopwatch.GetTimestamp();
                _opStamp = now - _bodiesTicks;
                _lapStamp = now - _bodiesTicks;
            }

            if (_flightHasBodies) Learn(ref _bodiesWork, _bodiesTicks);
            Learn(ref _ropesWork, _besideTicks);
            Learn(ref _lateWork, _lateTicks);
            if (!_flightHasBodies)
            {
                // [halat-yaninda] the ropes alone were under way: the plan goes on from the cables themselves, whose turn
                // hands over what the ropes held back (their pushes, the plugs they pulled out, their contacts)
                RunPlan(_bodiesAt, false);
                return;
            }

            var op = PlanOrder[_bodiesAt];
            _circuitAhead = _pending;
            try
            {
                AfterBodies();
                _movedSinceTake = true;
                Mark(op);
                _entries[op.Index].After?.Invoke();
                RunPlan(_bodiesAt + 1, false);
            }
            finally
            {
                _circuitAhead = 0;
            }

            if (double.IsNaN(_publishDue)) return;
            double shown = _publishDue;
            _publishDue = double.NaN;
            PublishRender(shown);
        }
    }
}
