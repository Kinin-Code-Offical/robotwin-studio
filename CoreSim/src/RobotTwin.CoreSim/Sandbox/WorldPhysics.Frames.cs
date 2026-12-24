using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[per-surec] The frames a run hands to who draws it.</summary>
    public sealed partial class WorldPhysics
    {
        private volatile FrameMemory? _frames;   // (another block where what is in the world changed, or a wire outgrew its room)
        private Item[] _frameItems = Array.Empty<Item>();
        private CableLink[] _frameWires = Array.Empty<CableLink>();

        /// <summary>
        /// [per-kilit] The newest frame published, when one came since the last call: read without the simulation's lock, by one reader.
        /// </summary>
        public bool TakeFrame(WorldFrame into) => _frames is { } frames && into.TakeFrom(frames);

        /// <summary>
        /// [per-kilit] Publishes the objects' poses, ports, wings and wires as a frame draws them (the thread that advances the world,
        /// at the end of a piece a frame asked for): the frame reads them without holding the simulation back.
        /// </summary>
        public void PublishRender(double time = double.NaN)
        {
            var frames = _frames is { } last && FramesFit(last.Layout) ? last : LayOutFrames();
            var v = frames.Write();
            for (int i = 0; i < _frameItems.Length; i++)
            {
                var it = _frameItems[i];
                int at = FrameLayout.ObjectAt(i);
                var (p, q) = DrawnPose(it);
                WorldFrame.Write(v, at, p, q);
                v[at + FrameLayout.PortAt] = it.RotorJoint?.Angle ?? 0;
                v[at + FrameLayout.WingAt] = 0;
            }

            for (int k = _wings.Count - 1; k >= 0; k--)   // (backwards: an object's first is its own)
            {
                int i = _wings[k].Item.FrameAt;
                if (i >= 0) v[FrameLayout.ObjectAt(i) + FrameLayout.WingAt] = DeflectionOf(_wings[k]);
            }

            for (int i = 0; i < _frameWires.Length; i++)
            {
                var points = WireNow(_frameWires[i]);
                int at = frames.Layout.WireAt(i), n = points.Count > 1 ? points.Count : 0;
                v[at] = n;
                var moved = CarrierMove(_frameWires[i]);
                for (int k = 0; k < n; k++)
                {
                    var p = moved.Of(points[k]);
                    (v[at + 3 * k + 1], v[at + 3 * k + 2], v[at + 3 * k + 3]) = (p.X, p.Y, p.Z);
                }
            }

            frames.Publish(time);
            _frames = frames;
        }

        /// <summary>Whether the world still is what the frames' block was laid out for.</summary>
        private bool FramesFit(FrameLayout layout)
        {
            if (_frameItems.Length != _items.Count || _frameWires.Length != _cables.Count) return false;
            int n = 0;
            foreach (var it in _items.Values)
                if (!ReferenceEquals(_frameItems[n++], it)) return false;
            for (int i = 0; i < _frameWires.Length; i++)
                if (!ReferenceEquals(_frameWires[i], _cables[i]) || WireNow(_cables[i]).Count > layout.Rooms[i]) return false;
            return true;
        }

        private FrameMemory LayOutFrames()
        {
            foreach (var it in _frameItems) it.FrameAt = -1;
            _frameItems = _items.Values.ToArray();
            for (int i = 0; i < _frameItems.Length; i++) _frameItems[i].FrameAt = i;
            _frameWires = _cables.ToArray();
            return new FrameMemory(new FrameLayout(_items.Keys.ToArray(), _frameWires.Select(c => c.Cable.Id).ToArray(), _frameWires.Select(c => WireNow(c).Count).ToArray()));
        }

        /// <summary>A wire's points as they may be read now: where they were last shown while the ropes run beside the caller.</summary>
        private IReadOnlyList<Vec3> WireNow(CableLink c) => RopesRunning ? c.Rope.Shown : c.Rope.Points;
    }
}
