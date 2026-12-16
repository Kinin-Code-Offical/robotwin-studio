using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [kayit-ortalama] What the contacts and the joints passed since the last sample, step by step: their channels are its mean over that
    /// time, with the hardest of it beside them. A sample was one of the physics' steps, one in ten or fifty, so a box that fell had its
    /// contacts' impulse told as a quarter or four times what it was, by the step, and a joint's blow was seen or missed.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private double _since, _steppedAt = double.NaN;
        private readonly Dictionary<SceneBody, (Vec3 Force, Vec3 Peak)> _pressing = new Dictionary<SceneBody, (Vec3, Vec3)>();

        private void TakeStep()
        {
            if (_channelsOnly || _bodies.Count == 0 && _joints.Count == 0 || !(_runner.Physics?.Scene is { } scene) || scene.Time == _steppedAt) return;
            _steppedAt = scene.Time;
            double h = scene.StepTime;
            if (!(h > 0)) return;
            _since += h;
            TakeContacts(scene);
            _pressing.Clear();
            for (int i = 0; i < _loadContacts.Count; i++)
            {
                var c = _loadContacts[i];
                // a blow's own peak, not the step's mean of it (WorldProbe.Blows.cs)
                double share = i < _met.Count && _met[i].Force > 0 ? _met[i].Share : 1;
                void Press(SceneBody b, Vec3 f)
                {
                    var (force, peak) = _pressing.TryGetValue(b, out var was) ? was : (Vec3.Zero, Vec3.Zero);
                    _pressing[b] = (force + f, peak + f * share);
                }

                Press(c.A, c.ForceOnA);
                if (c.B != null) Press(c.B, -c.ForceOnA);
            }

            foreach (var b in _bodies)
            {
                if (!_pressing.TryGetValue(b.Body, out var p)) continue;
                b.Pressed += p.Force * h;
                b.Peak = Math.Max(b.Peak, p.Peak.Length);
            }

            foreach (var j in _joints)
            {
                var jt = j.Joint;
                Vec3 f = jt.ReactionForce, m = jt.ReactionTorque;
                double drive = jt.DriveTorque + jt.MotorTorque;
                j.Passed += f * h;
                j.Turned += m.Length * h;
                j.Driven += drive * h;
                j.Worked += drive * jt.Speed * h;
                if (_blows.Count > 0 && _blows.TryGetValue(Root(jt.ChildBody), out var blow))
                {
                    // what the blow adds, at its peak, on what the joint bore before it
                    j.MostForce = Math.Max(j.MostForce, (j.Calm + (f - j.Calm) * blow.Share).Length);
                    j.MostTurn = Math.Max(j.MostTurn, (j.CalmTurn + (m - j.CalmTurn) * blow.Share).Length);
                    continue;
                }

                (j.Calm, j.CalmTurn) = (f, m);
                j.MostForce = Math.Max(j.MostForce, f.Length);
                j.MostTurn = Math.Max(j.MostTurn, m.Length);
            }
        }

        /// <summary>A sample the physics took no step for has what the last one had (the dense record's, one step each, what the step says).</summary>
        private double Stands(Channel c, double now) => !_channelsOnly && _store.Count > 1 ? c[_store.Count - 2] : now;

        /// <summary>A sample is taken (or a run is carried on past one): what comes after counts for the next.</summary>
        internal void Forget()
        {
            _since = 0;
            foreach (var b in _bodies) (b.Pressed, b.Peak) = (Vec3.Zero, 0);
            foreach (var j in _joints) (j.Passed, j.Turned, j.Driven, j.Worked, j.MostForce, j.MostTurn) = (Vec3.Zero, 0, 0, 0, 0, 0);
        }
    }
}
