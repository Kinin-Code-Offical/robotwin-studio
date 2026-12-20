using System;
using System.Diagnostics;
using System.Threading.Tasks;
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

        /// <summary>A whole step has ended (before the next one's bodies start): for whoever keeps what the bodies show while they run.</summary>
        public Action? StepDone { get; set; }

        private Task? _bodiesRun;
        private int _bodiesAt = -1;
        private long _bodiesTicks;

        /// <summary>
        /// The time (Stopwatch ticks) the bodies' steps beside the circuit took, by the logical processor each ended on (its
        /// number modulo 64): a host that knows its processor's kinds of core says from it where the step ran.
        /// </summary>
        public long[] BodiesTicksByProcessor { get; } = new long[64];

        /// <summary>A bodies' step is under way, or done and waiting for <see cref="Finish"/>: the bodies are not to be read without <see cref="WaitBodies"/>.</summary>
        public bool BodiesRunning => _bodiesRun != null;

        /// <summary>Waits for the bodies' step under way (the rest of the plan stays for <see cref="Finish"/>): for whoever must read the bodies now.</summary>
        public void WaitBodies()
        {
            try
            {
                _bodiesRun?.Wait();
            }
            catch (AggregateException)
            {
                // what it threw is Finish's to say
            }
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
                if (beside && ReferenceEquals(op, PhysicsOperator.Bodies) && Due(op))
                {
                    _bodiesAt = i;
                    _bodiesTicks = 0;
                    double step = Step;
                    _bodiesRun = Task.Run(() =>
                    {
                        long since = Stopwatch.GetTimestamp();
                        // a team of its own, half the cores: the circuit's lanes keep the shared one
                        Mechanics.WorkTeam.Mine = Mechanics.WorkTeam.Wide(Math.Max(2, Environment.ProcessorCount / 2));
                        try
                        {
                            Scene.Step(step);
                            _bodiesTicks = Stopwatch.GetTimestamp() - since;
                            StepRopesAhead(step);   // [yan-kablo] the ropes against the bodies as they stand now, on this thread too
                        }
                        finally
                        {
                            Mechanics.WorkTeam.Mine = null;
                            if (_bodiesTicks == 0) _bodiesTicks = Stopwatch.GetTimestamp() - since;
                            BodiesTicksByProcessor[System.Threading.Thread.GetCurrentProcessorId() & 63] += Stopwatch.GetTimestamp() - since;
                        }
                    });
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

        /// <summary>Waits for the bodies' step left under way and runs the rest of its plan (nothing to do when none is).</summary>
        public void Finish()
        {
            var running = _bodiesRun;
            if (running == null) return;
            _bodiesRun = null;
            try
            {
                running.GetAwaiter().GetResult();
            }
            finally
            {
                // its cost is its own time, not the caller's slices that ran beside it
                long now = Stopwatch.GetTimestamp();
                _opStamp = now - _bodiesTicks;
                _lapStamp = now - _bodiesTicks;
            }

            var op = PlanOrder[_bodiesAt];
            AfterBodies();
            _movedSinceTake = true;
            Mark(op);
            _entries[op.Index].After?.Invoke();
            RunPlan(_bodiesAt + 1, false);
        }
    }
}
