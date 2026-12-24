using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [suzul] Which moment of a run a frame draws. The run publishes when it ends a piece, at uneven moments: drawn as they came, a frame
    /// without a new one stood still and the next jumped, and a follow camera easing onto the part made it go back and forth on the screen
    /// (a flying plane). As a game engine draws a networked world: a clock of the frame's own runs at the run's speed a little behind the
    /// newest frame published, never backwards, and each object is drawn between the two either side of it. Allocates nothing once it runs.
    /// </summary>
    public sealed class FrameClock
    {
        private const int Kept = 6;

        private readonly List<WorldFrame> _drawn = new List<WorldFrame>(Kept + 1);
        private readonly Stack<WorldFrame> _spare = new Stack<WorldFrame>(Kept + 1);
        private readonly WorldFrame _between = new WorldFrame();
        private WorldFrame _next = new WorldFrame();
        private double _drawTime = double.NaN;     // the simulated time the last frame drew
        private double _drawWall;                  // the wall clock at that frame
        private double _publishGap = 1.0 / 60;     // simulated time between published frames, smoothed
        private double _pace = double.NaN;         // simulated seconds a wall second the run keeps up with, smoothed
        private double _arrivedWall;               // the wall clock when the newest came

        /// <summary>The newest frame taken; null before the first.</summary>
        public WorldFrame? Newest => _drawn.Count > 0 ? _drawn[_drawn.Count - 1] : null;

        /// <summary>A run that does not go on: what it had published last is not drawn when it does again.</summary>
        public void Stop(Func<WorldFrame, bool>? take)
        {
            Clear();
            take?.Invoke(_next);
        }

        private void Clear()
        {
            foreach (var f in _drawn) _spare.Push(f);
            _drawn.Clear();
            _drawTime = double.NaN;
            _pace = double.NaN;
        }

        /// <summary>
        /// The frame to draw at <paramref name="now"/> of the wall clock (s), good until the next call; null before the run has published one.
        /// <paramref name="take"/> brings the newest (<see cref="WorldPhysics.TakeFrame"/>); <paramref name="speed"/>: how fast the run was asked to go.
        /// </summary>
        public WorldFrame? Next(Func<WorldFrame, bool> take, double now, double speed)
        {
            if (take(_next)) Came(now, speed);
            if (!(Newest is { } latest)) return null;
            if (double.IsNaN(latest.Time)) return latest;
            double target = latest.Time - _publishGap;   // a gap behind the newest: a later one to draw toward
            double t = double.IsNaN(_drawTime) ? target : _drawTime + Math.Max(0, now - _drawWall) * (double.IsNaN(_pace) ? speed : _pace) + (target - _drawTime) * 0.1;
            if (!double.IsNaN(_drawTime)) t = Math.Max(_drawTime, t);   // never backwards
            t = Math.Min(latest.Time, Math.Max(_drawn[0].Time, t));
            _drawTime = t;
            _drawWall = now;
            int i = _drawn.Count - 1;
            while (i > 0 && _drawn[i - 1].Time > t) i--;
            if (i == 0 || t >= latest.Time) return i == 0 ? _drawn[0] : latest;
            var a = _drawn[i - 1];
            var b = _drawn[i];
            _between.Between(a, b, b.Time > a.Time ? (t - a.Time) / (b.Time - a.Time) : 1, t);
            return _between;
        }

        private void Came(double now, double speed)
        {
            if (Newest is { } last)
            {
                double gained = _next.Time - last.Time;
                if (double.IsNaN(gained) || gained <= 0) Clear();   // a run started again: its clock with it
                else
                {
                    _publishGap += (Math.Min(0.1, gained) - _publishGap) * 0.2;
                    // the pace the run keeps up with (a heavy world runs slower than real time: the clock goes with it)
                    if (now > _arrivedWall) _pace = double.IsNaN(_pace) ? speed : _pace + (Math.Min(4 * speed, gained / (now - _arrivedWall)) - _pace) * 0.1;
                }
            }

            _arrivedWall = now;
            _drawn.Add(_next);
            if (_drawn.Count > Kept)
            {
                _spare.Push(_drawn[0]);
                _drawn.RemoveAt(0);
            }

            _next = _spare.Count > 0 ? _spare.Pop() : new WorldFrame();
        }
    }
}
