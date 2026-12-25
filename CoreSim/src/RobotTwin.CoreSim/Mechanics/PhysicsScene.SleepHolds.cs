using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [uyku-uyan] What a sleeping body rests by. Asleep it is left out of the solve, so nothing in the solve notices when that goes: a
    /// shelf taken away left its box in the air, a joint switched off its lamp, a belt started under a part that stayed behind. Each
    /// sleeper keeps how the bodies it touches, the ground under it, its joints and ropes and its own locks were as it fell asleep,
    /// and wakes when one of them is another way, and with it all that fell asleep touching it: a spring under a pile feels what is
    /// taken off its top.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>How far what a sleeper rests on may have gone before it wakes (m), and how much a weight or a setting may have changed.</summary>
        private const double SupportMoved = 2e-5, SupportShare = 0.01;

        /// <summary>A body as another rests on it, or as it holds itself.</summary>
        private struct Standing
        {
            public Vec3 Position, Belt;
            public Quat Orientation;
            public string Material;
            public CollisionShape? Shape;
            public object? Pieces;
            public double Mass;
            public int Locks, Layer;
            public bool Collides, Static;

            public static Standing Of(SceneBody b) => new Standing
            {
                Position = b.Position, Orientation = b.Orientation, Belt = b.SurfaceVelocity, Material = b.Material, Shape = b.EffectiveShape, Pieces = b.Pieces,
                Mass = b.Mass, Locks = b.LockPosition | b.LockRotation << 3, Layer = b.CollisionLayer, Collides = b.Collides, Static = b.IsStatic
            };

            public bool Still(SceneBody b, bool itself) =>
                Collides == b.Collides && Static == b.IsStatic && Layer == b.CollisionLayer && SameSize(Shape, b.EffectiveShape) && ReferenceEquals(Pieces, b.Pieces)
                && (ReferenceEquals(Material, b.Material) || Material == b.Material) && (Belt - b.SurfaceVelocity).LengthSquared < 1e-12
                && (itself ? Locks == (b.LockPosition | b.LockRotation << 3) && Math.Abs(Mass - b.Mass) <= SupportShare * Mass
                    : (Position - b.Position).LengthSquared < SupportMoved * SupportMoved && Math.Abs(QDot(Orientation, b.Orientation)) > 1 - 1e-9);

            /// <summary>A part that warms is given a new shape for every few millionths it grows: only what a support has really grown by counts.</summary>
            private static bool SameSize(CollisionShape? a, CollisionShape? b) =>
                ReferenceEquals(a, b) || (a != null && b != null && a.Kind == b.Kind && a.Vertices.Count == b.Vertices.Count && Math.Abs(a.BoundingRadius - b.BoundingRadius) < SupportMoved
                    && Math.Abs(a.Radius - b.Radius) < SupportMoved && Math.Abs(a.HalfHeight - b.HalfHeight) < SupportMoved && (a.HalfExtents - b.HalfExtents).LengthSquared < SupportMoved * SupportMoved);
        }

        private sealed partial class SleepInfo
        {
            /// <summary>Which pile it fell asleep in (0: awake).</summary>
            public int Pile;

            /// <summary>
            /// [yigin-alti] Whether it was pressed with <see cref="StackRatio"/> times its weight as it fell asleep. Such a one is solved as one
            /// with what it carries: awake by itself it would hold that load with nothing of the load's to move (0.1 g under 1 kg jumped 1 mm).
            /// </summary>
            public bool Bears;

            public Standing Own;
            public readonly List<(SceneBody Body, Standing Was)> On = new List<(SceneBody, Standing)>();

            /// <summary>Where it touches the ground and how high that was.</summary>
            public readonly List<Vec3> Ground = new List<Vec3>();

            public string? GroundMaterial;

            /// <summary>The joints, ropes and holds on it that act, and their settings together.</summary>
            public int Ties;

            public double TieSettings;
        }

        private int[] _ties = Array.Empty<int>();
        private double[] _tieSettings = Array.Empty<double>();
        private double[] _pressed = Array.Empty<double>();   // by body: with what force its contacts press it, all together (N)
        private (bool, double?, object?, int, uint, int) _sleepWorld;
        private int _piles;

        /// <summary>Wakes every sleeper whose support is not what it was.</summary>
        private void WakeUnheld()
        {
            int count = Bodies.Count;
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                Bodies[i].Slot = i;
                if (_anyAsleep) any |= !Bodies[i].IsStatic && IsAsleep(Bodies[i]);   // [uyku-kisa]
            }

            // the ground, the layers and the pairs left out are everyone's
            uint layers = 0;
            foreach (uint m in LayerMasks) layers = layers * 31 + m;
            (bool, double?, object?, int, uint, int) world = (GroundEnabled, GroundFriction, Terrain, Regions.Count, layers, _noCollide.Count);
            bool turned = !world.Equals(_sleepWorld);
            _sleepWorld = world;
            if (!any) return;
            CountTies();
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || !_sleep.TryGetValue(b, out var s) || !s.Asleep) continue;
                if (turned || !StillHeld(b, s, i)) Wake(b);
            }
        }

        private bool StillHeld(SceneBody b, SleepInfo s, int slot)
        {
            if (!s.Own.Still(b, true) || s.Ties != _ties[slot] || Math.Abs(s.TieSettings - _tieSettings[slot]) > SupportShare * Math.Abs(s.TieSettings) + 1e-12) return false;
            foreach (var (body, was) in s.On)
            {
                int k = body.Slot;
                if (k < 0 || k >= Bodies.Count || !ReferenceEquals(Bodies[k], body) || !was.Still(body, false)) return false;
            }

            if (s.Ground.Count > 0 && GroundMaterialAt(b.Position.X, b.Position.Y) != s.GroundMaterial) return false;
            if (Terrain != null)
                foreach (var p in s.Ground)
                    if (Math.Abs(GroundHeight(p.X, p.Y) - p.Z) > SupportMoved) return false;
            return true;
        }

        /// <summary>What ties each body: its joints, ropes and holds that act, and what they are set to.</summary>
        private void CountTies()
        {
            int count = Bodies.Count;
            if (_ties.Length < count)
            {
                _ties = new int[2 * count];
                _tieSettings = new double[2 * count];
            }

            Array.Clear(_ties, 0, count);
            Array.Clear(_tieSettings, 0, count);
            void Tie(SceneBody? b, double settings)
            {
                if (b == null || b.Slot < 0 || b.Slot >= count || !ReferenceEquals(Bodies[b.Slot], b)) return;
                _ties[b.Slot]++;
                _tieSettings[b.Slot] += settings;
            }

            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                double set = Math.Abs(j.Lower ?? 7) + 2 * Math.Abs(j.Upper ?? 11) + 3 * Math.Abs(j.SpringRest) + Math.Abs(j.SpringStiffness) + Math.Abs(j.Friction);
                Tie(j.ChildBody, set);
                Tie(j.ParentBody, set);
            }

            foreach (var t in Tethers)
            {
                if (!t.Enabled) continue;
                Tie(t.A, 100 * t.Length);   // (a hundredth of a rope let out is much: a ten thousandth of it wakes what hangs)
                Tie(t.B, 100 * t.Length);
                foreach (var w in t.Wraps) Tie(w.Body, 100 * t.Length);   // [tel-halka]
            }

            foreach (var o in Holds)
                if (o.Enabled) Tie(o.Body, 0);
            foreach (var c in Couplings)
            {
                Tie(c.A.ChildBody, Math.Abs(c.Ratio));
                Tie(c.B.ChildBody, Math.Abs(c.Ratio));
            }
        }

        /// <summary>The bodies that fall asleep now, with what each rests by.</summary>
        private void NoteSupports(List<int> asleep)
        {
            CountTies();
            var now = new HashSet<int>(asleep);
            if (_pressed.Length < Bodies.Count) _pressed = new double[2 * Bodies.Count];
            Array.Clear(_pressed, 0, Bodies.Count);
            for (int k = 0; k < _contactCount; k++)
            {
                ref var c = ref _contacts[k];
                if (c.A >= 0) _pressed[c.A] += c.Pn / _pass.H;
                if (c.B >= 0) _pressed[c.B] += c.Pn / _pass.H;
            }

            foreach (int i in asleep)
            {
                var s = _sleep[Bodies[i]];
                s.Own = Standing.Of(Bodies[i]);
                s.On.Clear();
                s.Ground.Clear();
                s.GroundMaterial = GroundMaterialAt(Bodies[i].Position.X, Bodies[i].Position.Y);
                s.Ties = _ties[i];
                s.TieSettings = _tieSettings[i];
                s.Bears = _pressed[i] > StackRatio * Bodies[i].Mass * Gravity.Length;
            }

            // one pile for all that touches, with the piles it has come to lie against
            var piles = new Dictionary<int, int>();
            foreach (int i in asleep)
                if (!piles.ContainsKey(_island[i])) piles[_island[i]] = ++_piles;
            for (int i = 0; i < Bodies.Count; i++)
            {
                if (Bodies[i].IsStatic || !piles.TryGetValue(_island[i], out int pile) || !_sleep.TryGetValue(Bodies[i], out var s) || !s.Asleep || s.Pile == pile) continue;
                int old = s.Pile;
                s.Pile = pile;
                if (old == 0) continue;
                foreach (var o in _sleep.Values)
                    if (o.Pile == old) o.Pile = pile;
            }

            for (int k = 0; k < _contactCount; k++)
            {
                ref var c = ref _contacts[k];
                if (!(c.Pn > 0) && c.Sep > 1e-4) continue;
                if (c.A >= 0 && !Bodies[c.A].IsStatic) Rests(c.A, c.B, Bodies[c.A].Position + c.RA);
                if (c.B >= 0 && !Bodies[c.B].IsStatic) Rests(c.B, c.A, default);
            }

            void Rests(int a, int b, Vec3 at)
            {
                if (!now.Contains(a)) return;
                var s = _sleep[Bodies[a]];
                if (b < 0)
                {
                    if (s.Ground.Count < 8) s.Ground.Add(new Vec3(at.X, at.Y, GroundHeight(at.X, at.Y)));
                    return;
                }

                foreach (var (body, _) in s.On)
                    if (ReferenceEquals(body, Bodies[b])) return;
                s.On.Add((Bodies[b], Standing.Of(Bodies[b])));
            }
        }
    }
}
