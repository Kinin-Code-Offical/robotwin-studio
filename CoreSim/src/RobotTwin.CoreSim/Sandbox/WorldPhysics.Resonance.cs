using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>[rezonans-uyari] How close a source's frequency comes to a natural one before it is reported (share).</summary>
        public const double ResonanceBand = 0.10;

        /// <summary>[rezonans-uyari] How far it must go again before it is reported anew (share).</summary>
        private const double ResonanceRelease = 0.15;

        /// <summary>[rezonans-uyari] How often the modes are found again as the mechanism moves (s).</summary>
        public const double ModesEvery = 1.0;

        private List<NaturalModes.Mode> _modes = new List<NaturalModes.Mode>();
        private double _modesAt = double.NegativeInfinity;
        private readonly HashSet<(string Source, int Mode)> _resonant = new HashSet<(string, int)>();
        private readonly Dictionary<string, double> _shakerHz = new Dictionary<string, double>();

        /// <summary>
        /// [rezonans-uyari] The mechanism's natural modes where it stood when last found (lowest first; every
        /// <see cref="ModesEvery"/> s while something turns): its joints' springs, position drives, servos' position loops
        /// and gravity against the bodies' inertia (Mechanics/NaturalModes.cs).
        /// </summary>
        public IReadOnlyList<NaturalModes.Mode> NaturalFrequencies
        {
            get
            {
                if (double.IsNegativeInfinity(_modesAt)) FindModes();
                return _modes;
            }
        }

        private void FindModes()
        {
            _modesAt = Scene.Time;
            var servo = new Dictionary<SceneJoint, double>();
            foreach (var it in _items.Values)
            {
                if (it.ServoMotor is not { } m || it.RotorJoint == null || double.IsNaN(m.CommandAngle)) continue;
                // a hobby servo's position loop holds like a spring: full stall torque across its proportional band
                double v = Math.Max(0, m.SupplyVoltage / Math.Max(0.1, m.RatedVoltage));
                servo[it.RotorJoint] = m.StallTorque * v / Math.Max(1e-6, m.ProportionalBand);
            }

            _modes = NaturalModes.Of(Scene, j => servo.TryGetValue(j, out double k) ? k : 0);
        }

        /// <summary>
        /// [rezonans-uyari] What shakes the mechanism this step, at which frequency (Hz): a motor's output shaft once a
        /// turn (its imbalance) and its own rotor before a gearbox, a propeller once a turn and at its blades' passing.
        /// </summary>
        private IEnumerable<(Item It, string What, string WhatEn, double Hz)> Shakers()
        {
            foreach (var it in _items.Values)
            {
                if (it.Motor is not { } m || it.RotorJoint == null) continue;
                double f = Math.Abs(it.RotorJoint.Speed) / (2 * Math.PI);
                yield return (it, "mili", "its shaft", f);
                if (m.GearRatio > 1.0001) yield return (it, "motorunun rotoru", "its motor's rotor", f * m.GearRatio);
            }

            foreach (var pm in _props)
            {
                var j = pm.Motor?.RotorJoint;
                if (j == null) continue;
                double f = Math.Abs(j.Speed) / (2 * Math.PI);
                yield return (pm.It, "dönüşü", "its turning", f);
                if (pm.Spec.Blades > 1) yield return (pm.It, "pal geçişi", "its blades' passing", f * pm.Spec.Blades);
            }
        }

        /// <summary>
        /// [rezonans-uyari] Each step: a source within <see cref="ResonanceBand"/> of a natural frequency is reported once
        /// (resonance_near), again only after it has gone <see cref="ResonanceRelease"/> away; the modes are found again
        /// every <see cref="ModesEvery"/> s while anything turns.
        /// </summary>
        private void StepResonance()
        {
            if (_items.Count == 0) return;
            bool any = false;
            foreach (var (it, what, whatEn, hz) in Shakers())
            {
                string source = it.Object.Id + "/" + what;
                double was = _shakerHz.TryGetValue(source, out double w) ? w : hz;
                _shakerHz[source] = hz;
                if (!(hz > 0.5) && !(was > 0.5)) continue;
                if (!any)
                {
                    any = true;
                    if (Scene.Time - _modesAt >= ModesEvery) FindModes();
                }

                // a motor spinning up passes a band of a few hertz within a step: what it swept over the step counts
                double lo = Math.Min(was, hz), hi = Math.Max(was, hz);
                for (int k = 0; k < _modes.Count; k++)
                {
                    var mode = _modes[k];
                    double off = Math.Abs(hz / mode.Frequency - 1);
                    var key = (source, k);
                    bool swept = lo <= mode.Frequency * (1 + ResonanceBand) && hi >= mode.Frequency * (1 - ResonanceBand);
                    if (!swept)
                    {
                        if (off > ResonanceRelease) _resonant.Remove(key);
                        continue;
                    }

                    if (!_resonant.Add(key)) continue;
                    string joint = mode.Joint.Id;
                    Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Information, EventCodes.ResonanceNear,
                        string.Format(CultureInfo.InvariantCulture, "{0}: {1} {2:0.0} Hz, mekanizmanın {3}. doğal frekansına ({4:0.0} Hz, en çok {5}) yakın; rezonans", it.Object.Name, what, hz, k + 1, mode.Frequency, joint),
                        string.Format(CultureInfo.InvariantCulture, "{0}: {1} at {2:0.0} Hz is near the mechanism's natural frequency {3} ({4:0.0} Hz, mostly {5}): resonance", it.Object.Name, whatEn, hz, k + 1, mode.Frequency, joint),
                        mode.Frequency, false));
                }
            }
        }
    }
}
