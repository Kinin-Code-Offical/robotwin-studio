using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kirik-zaman] A step lived again. A blow that breaks a part was worked out as if the part held; once it is in pieces the same blow comes again, on them, from where the step began.
    /// It comes in the same step: they were put back and left for the next one, and each piece that came off cost all that the blow reached a step of its time (a ball at 60 m/s stood
    /// still in the air for twenty steps before the strip it broke), its fall in it, and what pushed it.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private HashSet<SceneBody>? _again;   // while a step is lived again: who lives it. The others stand where it left them, as what sleeps does

        private bool SitsOut(SceneBody? b) => _again != null && b is { IsStatic: false } && !_again.Contains(b);

        private bool SitsOut(SceneBody? a, SceneBody? b) => _again != null && !(a != null && _again.Contains(a)) && !(b != null && _again.Contains(b));

        private bool SitsOut(SceneJoint j) => SitsOut(j.ChildBody, j.ParentBody);

        /// <summary>
        /// The last step once more for <paramref name="again"/>, taken back to where it began (<see cref="TakeBack"/>): with what pushed them in it, and all they come to touch that had
        /// stood aside with them (added to the set).
        /// </summary>
        internal void StepAgain(HashSet<SceneBody> again) => LiveAgain(again, false);

        /// <summary>
        /// [kirbac-geri] The step under way is lived again from what it began with, before it ends (Mechanics/PhysicsScene.LateArcs.cs): all that is worked out once a step (who sleeps, which
        /// joints are held, what the welds and joints bore, the next step's length) is worked out as it ends, from the last life.
        /// </summary>
        private bool _mends;

        private bool[] _asleepOnce = Array.Empty<bool>();

        /// <param name="asBegun">Whether what presses on them starts from what it pushed as the step began, else from what it came to in the step (a blow's own end).</param>
        private void LiveAgain(HashSet<SceneBody> again, bool asBegun)
        {
            if (_stepContacts == null || !(_pairStep > 0)) return;
            var outer = _again;   // (a step that is lived again after a break is itself taken back)
            double ends = Time;
            if (asBegun)
            {
                if (_asleepOnce.Length < _asleep.Length) _asleepOnce = new bool[_asleep.Length];
                Array.Copy(_asleep, _asleepOnce, _asleep.Length);
            }

            bool Lives(int slot) => slot >= 0 && slot < Bodies.Count && again.Contains(Bodies[slot]);
            for (int more = 0; ; more++)
            {
                MergeWarm();
                foreach (long key in _stepContacts.Where(s => Lives(s.Value.A) || Lives(s.Value.B)).Select(s => s.Key).ToList())
                {
                    if (_stepContacts[key].Fresh && !asBegun) _warm.Remove(key);   // (it is met anew)
                    _stepContacts.Remove(key);
                }

                _stepBeside.RemoveWhere(key => PairKeys.Of(key) is var (a, b) && (Lives(a) || Lives(b)));   // [itip-biten]
                if (asBegun) TakeBackWarm(Lives);

                // the others' last contacts, and what their next ones start from: [bekleyen-temas] of all of them, at whatever rate they went (the contacts are those of the last pass alone)
                var kept = new List<Contact>();
                var from = _warm.Where(w => !Lives(w.Value.A) && !Lives(w.Value.B)).ToList();
                for (int i = 0; i < _contactCount; i++)
                {
                    var c = _contacts[i];
                    if (Lives(c.A) || Lives(c.B)) continue;
                    c.Film = 0;   // (its patch's is worked out anew)
                    kept.Add(c);
                }

                var next = again.Select(b => (Body: b, b.Force, b.Torque)).ToList();   // (what pushes them in the step to come)
                foreach (var b in again) (b.Force, b.Torque) = (b.StepFrom.Force, b.StepFrom.Moment);
                Time = _stepFrom;
                (_again, _mends) = (again, asBegun);
                try
                {
                    Step(_pairStep);
                }
                finally
                {
                    (_again, _mends) = (outer, false);
                }

                if (asBegun)
                {
                    Array.Copy(_asleepOnce, _asleep, _asleepOnce.Length);
                    Time = ends;
                }

                foreach (var (b, force, torque) in next) (b.Force, b.Torque) = (force, torque);
                if (!asBegun)
                    foreach (var b in again) MeterPairMean(b);
                if (_contacts.Length < _contactCount + kept.Count) Array.Resize(ref _contacts, 2 * (_contactCount + kept.Count));
                foreach (var c in kept) _contacts[_contactCount++] = c;
                foreach (var (key, push) in from) _warm[key] = push;

                var met = new List<SceneBody>();
                foreach (var s in _stepContacts.Values)
                    if (s.B >= 0 && Lives(s.A) != Lives(s.B) && Bodies[Lives(s.A) ? s.B : s.A] is { IsStatic: false } other && !(asBegun && SitsOut(other))) met.Add(other);
                foreach (long key in _stepBeside)   // [itip-biten]
                    if (PairKeys.Of(key) is var (a, b) && Lives(a) != Lives(b) && Bodies[Lives(a) ? b : a] is { IsStatic: false } other && !(asBegun && SitsOut(other))) met.Add(other);
                if (met.Count == 0 || more == 8) return;
                var contacts = new List<ContactSample>();
                CopyStepContacts(contacts);
                again.UnionWith(TakeBack(again.Concat(met).ToList(), contacts, asBegun));
                if (asBegun) TakeBackBegun(again);
            }
        }
    }
}
