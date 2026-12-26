using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-uyku] A sheet that lies still is not worked out again until something stirs it, as a rope and a body are: a tablecloth that had come to rest cost as
    /// much in every step for hours as while it fell. It goes on pushing what it lies on and hangs from as it last did.
    /// </summary>
    public sealed partial class ClothSheet
    {
        /// <summary>It lies still when nothing of it has gone further than this (m) for so long (s).</summary>
        private const double LiesWithin = 2e-5, LiesFor = 0.4;

        /// <summary>How fast (m/s) and how far (m) a body beside it may go, and by what share of its own weight the air and the pushes on it may change, before it wakes.</summary>
        private const double BesideSpeed = 1e-3, BesideWay = 5e-6, ShareOfWeight = 0.01;

        /// <summary>How fast what stands on it alone comes back to its place while it sleeps (1/s): its last push is out by a hair, and nothing else would undo that.</summary>
        private const double Holds = 100;

        private bool _asleep, _leaning;   // the pushes of this step are kept
        private double _lain;
        private Vec3[] _lay = Array.Empty<Vec3>(), _layPush = Array.Empty<Vec3>();
        private Vec3 _layGravity, _layGust;
        private int _layNear;
        private readonly List<(SceneBody Body, Vec3 At, Quat Turned, Vec3 Belt)> _beside = new List<(SceneBody, Vec3, Quat, Vec3)>();   // those near it, then those that only hold it
        private readonly List<(SceneBody Body, Vec3 F, Vec3 T)> _leans = new List<(SceneBody, Vec3, Vec3)>();
        private readonly List<(SceneBody Body, Vec3 At, Quat Turned)> _carried = new List<(SceneBody, Vec3, Quat)>();   // those that stand on nothing but it

        /// <summary>Whether it lies asleep: not stepped until a body beside it, what holds it, the air, gravity or a push on it changes.</summary>
        public bool Asleep => _asleep;

        /// <summary>Has it stepped again from the next step on.</summary>
        public void Wake() => (_asleep, _lain) = (false, 0);

        /// <summary>The air's pressure on what faces it, for a square metre at rest and without its shape (Pa).</summary>
        private static Vec3 Gust(PhysicsScene scene) => scene.Wind * (0.5 * PlateNormalCoefficient * Math.Max(0, scene.AirDensity) * scene.Wind.Length);

        /// <summary>Whether it sleeps on through this step; it then leans on its bodies as it did.</summary>
        private bool Resting(PhysicsScene scene)
        {
            if (!_asleep) return false;
            if (Stirred(scene))
            {
                Wake();
                return false;
            }

            _pushed.Clear();   // (as Weigh leaves it: a step after it wakes knows what it pushed)
            foreach (var b in _near)
                if (!b.IsStatic) _pushed[b] = (b.Velocity, Vec3.Zero);
            foreach (var (b, f, t) in _leans)
            {
                b.AddForce(f);
                b.AddTorque(t);
                _pushed[b] = (b.Velocity, f);
            }

            foreach (var (b, at, turned) in _carried)
            {
                b.AddForce(((b.Position - at) * -Holds - b.Velocity * 2) * (Holds * b.Mass));
                b.AddTorque(b.InverseInertiaWorld().Inverse() * ((Turned(b.Orientation, turned) * -Holds - b.AngularVelocity * 2) * Holds));
            }

            return true;
        }

        private bool Stirred(PhysicsScene scene)
        {
            var g = scene.Gravity;
            if ((g - _layGravity).LengthSquared > 1e-18 * g.LengthSquared) return true;
            double weight = ShareOfWeight * g.Length;
            if ((Gust(scene) - _layGust).Length > weight * Stiffness.Areal) return true;
            for (int k = 0; k < _push.Length; k++)
                if ((_push[k] - _layPush[k]).Length > weight * _m[k]) return true;
            if (_near.Count != _layNear) return true;
            for (int i = 0; i < _beside.Count; i++)
            {
                var (b, at, turned, belt) = _beside[i];
                if (i < _near.Count && _near[i] != b || (b.SurfaceVelocity - belt).LengthSquared > 0) return true;
                double r = b.WireShape?.BoundingRadius ?? 0.05;
                if ((b.Position - at).Length + r * Turned(b.Orientation, turned).Length > (b.Goes ? BesideWay : 0)) return true;
                if (b.Goes && b.Velocity.Length + r * b.AngularVelocity.Length > BesideSpeed) return true;
            }

            return false;
        }

        /// <summary>The small turn from one way to stand to another (rad).</summary>
        private static Vec3 Turned(Quat to, Quat from)
        {
            var d = to * from.Conjugate;
            return new Vec3(d.X, d.Y, d.Z) * (d.W < 0 ? -2 : 2);
        }

        /// <summary>A push of this step on a body that can go, kept while it may be the last before it sleeps.</summary>
        private void Leans(SceneBody b, Vec3 f, Vec3 t)
        {
            if (!_leaning) return;
            for (int i = 0; i < _leans.Count; i++)
                if (_leans[i].Body == b)
                {
                    _leans[i] = (b, _leans[i].F + f, _leans[i].T + t);
                    return;
                }

            _leans.Add((b, f, t));
        }

        /// <summary>After a step: whether it has lain still for long enough, on what lies still.</summary>
        private void LieDown(PhysicsScene scene, double dt)
        {
            bool still = _lay.Length == _x.Length;
            for (int k = 0; still && k < _x.Length; k++) still = (_x[k] - _lay[k]).LengthSquared <= LiesWithin * LiesWithin;
            if (!still)
            {
                if (_lay.Length != _x.Length) _lay = new Vec3[_x.Length];
                Array.Copy(_x, _lay, _x.Length);
                _lain = 0;
                return;
            }

            _lain += dt;
            if (!_leaning) return;
            foreach (var v in _v)
                if (v.LengthSquared > BesideSpeed * BesideSpeed) return;
            _carried.Clear();
            foreach (var l in _loose)
                if (l.Count > 0 && l.Rests.Count == 0) _carried.Add((l.Body, l.Body.Position, l.Body.Orientation));
            _beside.Clear();
            foreach (var b in _near) Beside(b);
            _layNear = _near.Count;
            SceneBody? last = null;
            for (int k = 0; k < _pinBody.Length; k++)
            {
                if (!_pinned[k] || _pinBody[k] is not { } holder || holder == last || _beside.Exists(o => o.Body == holder)) continue;
                Beside(last = holder);
            }

            foreach (var (b, _, _, _) in _beside)
                if (b.Goes && b.Velocity.Length + (b.WireShape?.BoundingRadius ?? 0.05) * b.AngularVelocity.Length > BesideSpeed) return;
            (_layGravity, _layGust, _layPush) = (scene.Gravity, Gust(scene), (Vec3[])_push.Clone());
            Array.Clear(_v, 0, _v.Length);
            _asleep = true;

            void Beside(SceneBody b) => _beside.Add((b, b.Position, b.Orientation, b.SurfaceVelocity));
        }
    }
}
