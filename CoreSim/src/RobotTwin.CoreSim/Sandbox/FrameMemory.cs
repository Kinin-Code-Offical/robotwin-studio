using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [per-surec] What stands where in a frame: each object and each wire by number, a wire with the room its points have. Sent once,
    /// when a world is built or something in it changes; the frames after it are numbers alone.
    /// </summary>
    public sealed class FrameLayout
    {
        internal const int TimeAt = 0, NumberAt = 1, Head = 2;

        /// <summary>An object's numbers: its place, its turn (w, x, y, z), its port's angle and its wing's deflection.</summary>
        internal const int PerObject = 9, PortAt = 7, WingAt = 8;

        private readonly Dictionary<string, int> _objects = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _wires = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly int[] _wireAt;

        public FrameLayout(IReadOnlyList<string> objects, IReadOnlyList<string> wires, IReadOnlyList<int> rooms)
        {
            Objects = objects;
            Wires = wires;
            Rooms = rooms;
            for (int i = 0; i < objects.Count; i++) _objects.TryAdd(objects[i], i);
            _wireAt = new int[wires.Count];
            int at = Head + PerObject * objects.Count;
            for (int i = 0; i < wires.Count; i++)
            {
                _wires.TryAdd(wires[i], i);
                _wireAt[i] = at;
                at += 1 + 3 * rooms[i];
            }

            Length = at;
        }

        public IReadOnlyList<string> Objects { get; }
        public IReadOnlyList<string> Wires { get; }

        /// <summary>How many points each wire has room for.</summary>
        public IReadOnlyList<int> Rooms { get; }

        /// <summary>How many numbers a frame is.</summary>
        public int Length { get; }

        /// <summary>An object's number; -1 for one that is not in the frame.</summary>
        public int ObjectOf(string id) => _objects.TryGetValue(id, out int i) ? i : -1;

        /// <summary>A wire's number; -1 for one that is not in the frame.</summary>
        public int WireOf(string id) => _wires.TryGetValue(id, out int i) ? i : -1;

        internal static int ObjectAt(int i) => Head + PerObject * i;

        /// <summary>Where a wire's numbers begin: how many points it has (0: it is not drawn), then each point's three.</summary>
        internal int WireAt(int i) => _wireAt[i];
    }

    /// <summary>
    /// [per-surec] The frames of a run on their way to who draws them: three places in one block, one being written, one last published,
    /// one being read. The writer never waits and never allocates; the reader never sees half a frame. One writer and one reader.
    /// Everything the two share is in the block, so that it can lie in memory two programs share.
    /// </summary>
    public sealed class FrameMemory
    {
        // the first number of the block: which place was last published, and whether it has been taken
        private const int Fresh = 4, Head = 8;   // (a cache line of its own)

        private readonly double[] _block;
        private int _writing, _reading = 1;
        private double _number;

        public FrameMemory(FrameLayout layout)
        {
            Layout = layout;
            _block = new double[Head + 3 * layout.Length];
            Published = 2;
        }

        public FrameLayout Layout { get; }

        private ref int Published => ref MemoryMarshal.Cast<double, int>(_block.AsSpan(0, 1))[0];

        private Span<double> Place(int i) => _block.AsSpan(Head + i * Layout.Length, Layout.Length);

        /// <summary>The place to write the next frame in: what an earlier one left is still there.</summary>
        public Span<double> Write() => Place(_writing);

        /// <summary>Hands the frame written out.</summary>
        public void Publish(double time)
        {
            var frame = Place(_writing);
            frame[FrameLayout.TimeAt] = time;
            frame[FrameLayout.NumberAt] = ++_number;
            _writing = Interlocked.Exchange(ref Published, _writing | Fresh) & ~Fresh;
        }

        /// <summary>The newest frame, when one came since the last call: it stays as it is until the next.</summary>
        public bool Take(out ReadOnlySpan<double> frame)
        {
            bool came = (Volatile.Read(ref Published) & Fresh) != 0;
            if (came) _reading = Interlocked.Exchange(ref Published, _reading) & ~Fresh;
            frame = came ? Place(_reading) : default;
            return came;
        }
    }

    /// <summary>
    /// [per-kilit] What a frame draws the world's objects with, all of one moment: each object's pose as <see cref="WorldPhysics.RenderPoseOf"/>
    /// gives it, its port's angle, its wing's deflection and the wires. A copy of the reader's own, written over at its next use.
    /// </summary>
    public sealed class WorldFrame
    {
        private double[] _v = Array.Empty<double>();
        private Wire?[] _wires = Array.Empty<Wire?>();

        /// <summary>What stands where in it; null before its first use.</summary>
        public FrameLayout? Layout { get; private set; }

        /// <summary>[suzul] The simulated time it was taken at (NaN: not given): a frame draws between two of them by it.</summary>
        public double Time => _v.Length > 0 ? _v[FrameLayout.TimeAt] : double.NaN;

        /// <summary>Which of its run's frames it is, counted from 1.</summary>
        public double Number => _v.Length > 0 ? _v[FrameLayout.NumberAt] : 0;

        public (Vec3 Position, Quat Orientation)? PoseOf(string objectId)
        {
            int i = Layout?.ObjectOf(objectId) ?? -1;
            return i < 0 ? ((Vec3, Quat)?)null : Pose(FrameLayout.ObjectAt(i));
        }

        public double? PortAngle(string objectId) => Of(objectId, FrameLayout.PortAt);

        public double? WingDeflection(string objectId) => Of(objectId, FrameLayout.WingAt);

        /// <summary>[kare-kablo] A wire, end A to end B (world), as it lay with these poses; null for one that is not drawn.</summary>
        public IReadOnlyList<Vec3>? WireOf(string cableId)
        {
            int i = Layout?.WireOf(cableId) ?? -1;
            if (i < 0 || _v[Layout!.WireAt(i)] < 2) return null;
            return _wires[i] ??= new Wire(this, i);
        }

        private double? Of(string objectId, int what)
        {
            int i = Layout?.ObjectOf(objectId) ?? -1;
            return i < 0 ? (double?)null : _v[FrameLayout.ObjectAt(i) + what];
        }

        private (Vec3 Position, Quat Orientation) Pose(int at) =>
            (new Vec3(_v[at], _v[at + 1], _v[at + 2]), new Quat(_v[at + 3], _v[at + 4], _v[at + 5], _v[at + 6]));

        internal static void Write(Span<double> v, int at, Vec3 p, Quat q)
        {
            (v[at], v[at + 1], v[at + 2]) = (p.X, p.Y, p.Z);
            (v[at + 3], v[at + 4], v[at + 5], v[at + 6]) = (q.W, q.X, q.Y, q.Z);
        }

        private void LaidOut(FrameLayout layout)
        {
            if (ReferenceEquals(Layout, layout)) return;
            Layout = layout;
            _v = new double[layout.Length];
            _wires = new Wire?[layout.Wires.Count];
        }

        /// <summary>The newest frame of a run, when one came since the last call; else it stays as it is.</summary>
        public bool TakeFrom(FrameMemory memory)
        {
            if (!memory.Take(out var frame)) return false;
            LaidOut(memory.Layout);
            frame.CopyTo(_v);
            return true;
        }

        /// <summary>
        /// The world between two frames, <paramref name="f"/> of the way from <paramref name="a"/> to the later <paramref name="b"/>. A
        /// port's angle and a wing's deflection as the later has them (a spinning shaft's angle wraps round), and so what only it has:
        /// a new part, a wire laid anew with other points.
        /// </summary>
        public void Between(WorldFrame a, WorldFrame b, double f, double time)
        {
            var layout = b.Layout!;
            bool same = ReferenceEquals(a.Layout, layout);
            LaidOut(layout);
            b._v.CopyTo(_v, 0);
            _v[FrameLayout.TimeAt] = time;
            for (int i = 0; i < layout.Objects.Count; i++)
            {
                int was = same ? i : a.Layout!.ObjectOf(layout.Objects[i]);
                if (was < 0) continue;
                int at = FrameLayout.ObjectAt(i);
                var (p0, q0) = a.Pose(FrameLayout.ObjectAt(was));
                var (p1, q1) = b.Pose(at);
                if (q0.W * q1.W + q0.X * q1.X + q0.Y * q1.Y + q0.Z * q1.Z < 0) q1 = new Quat(-q1.W, -q1.X, -q1.Y, -q1.Z);   // the short way round
                Write(_v, at, p0 + (p1 - p0) * f,
                    new Quat(q0.W + (q1.W - q0.W) * f, q0.X + (q1.X - q0.X) * f, q0.Y + (q1.Y - q0.Y) * f, q0.Z + (q1.Z - q0.Z) * f).Normalized());
            }

            for (int i = 0; i < layout.Wires.Count; i++)
            {
                int was = same ? i : a.Layout!.WireOf(layout.Wires[i]);
                if (was < 0) continue;
                int from = a.Layout!.WireAt(was), at = layout.WireAt(i), n = 3 * (int)_v[at];
                if (a._v[from] != _v[at]) continue;
                for (int k = 1; k <= n; k++) _v[at + k] = a._v[from + k] + (b._v[at + k] - a._v[from + k]) * f;
            }
        }

        private sealed class Wire : IReadOnlyList<Vec3>
        {
            private readonly WorldFrame _frame;
            private readonly int _at;

            public Wire(WorldFrame frame, int i)
            {
                _frame = frame;
                _at = frame.Layout!.WireAt(i);
            }

            public int Count => (int)_frame._v[_at];

            public Vec3 this[int i]
            {
                get
                {
                    if ((uint)i >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(i));
                    int k = _at + 1 + 3 * i;
                    return new Vec3(_frame._v[k], _frame._v[k + 1], _frame._v[k + 2]);
                }
            }

            public IEnumerator<Vec3> GetEnumerator()
            {
                for (int i = 0; i < Count; i++) yield return this[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
