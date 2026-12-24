using System;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>The shapes and plug places the scene draws, taken on the UI thread, for a run, a render or a drawing made on another.</summary>
    internal sealed class CapturedGeometry : IWorldGeometry
    {
        private readonly Dictionary<string, WorldBodyGeometry> _bodies = new Dictionary<string, WorldBodyGeometry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, double> _cables = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CablePins> _pins = new Dictionary<string, CablePins>(StringComparer.OrdinalIgnoreCase);
        private readonly IWorldGeometry? _live;
        private int _askedLate;

        public CapturedGeometry(WorldDocument world, Func<WorldObject, WorldBodyGeometry> body, Func<WorldCable, double> cable, Func<WorldCable, CablePins?>? pins = null)
        {
            foreach (var o in world.Objects) _bodies[o.Id] = body(o);
            foreach (var c in world.Cables)
            {
                _cables[c.Id] = cable(c);
                if (pins?.Invoke(c) is { } p) _pins[c.Id] = p;   // [route] so a headless run lays the same ropes
            }
        }

        /// <summary>[baslat-arkada] What <paramref name="live"/> says of a world now; of what is not in it yet (a part the run adds) it is asked then.</summary>
        public CapturedGeometry(WorldDocument world, IWorldGeometry live) : this(world, live.GeometryOf, live.CableLength, live.PinsOf) => _live = live;

        /// <summary>How often something was asked that had not been taken.</summary>
        public int AskedLate => Volatile.Read(ref _askedLate);

        public CablePins? PinsOf(WorldCable cable) => _pins.TryGetValue(cable.Id, out var p) ? p : _cables.ContainsKey(cable.Id) ? null : Late()?.PinsOf(cable);

        public WorldBodyGeometry GeometryOf(WorldObject o) => _bodies.TryGetValue(o.Id, out var g) ? g : Late()?.GeometryOf(o)
            ?? new WorldBodyGeometry { Min = new Vec3(-0.01, -0.01, 0), Max = new Vec3(0.01, 0.01, 0.02), MassKg = 0.01 };

        public double CableLength(WorldCable cable) => _cables.TryGetValue(cable.Id, out var l) ? l : Late()?.CableLength(cable) ?? 0.2;

        private IWorldGeometry? Late()
        {
            Interlocked.Increment(ref _askedLate);
            return _live;
        }
    }
}
