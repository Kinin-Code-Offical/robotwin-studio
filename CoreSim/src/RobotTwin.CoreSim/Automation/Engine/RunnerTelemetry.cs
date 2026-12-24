using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What a run in this process tells of its own work.</summary>
    internal sealed class RunnerTelemetry : IEngineTelemetry
    {
        private readonly WorldRunner _run;
        private readonly WorldPhysics _world;

        public RunnerTelemetry(WorldRunner run, WorldPhysics world) => (_run, _world) = (run, world);

        public PhysicsTimes Times => _world.Times.Copy();

        public StepReading Step
        {
            get
            {
                var s = _world.Scene;
                return new StepReading(_world.Step, s.MaxSubstep, s.StepMode == StepMode.Adaptive, s.LastFinestSubstep, s.LastCoarsestSubstep, s.LastStepError);
            }
        }

        public IReadOnlyList<(string Name, LiquidReading Liquid)> Liquids => _world.Liquids.Select(l => (l.Object.Name, RunnerEngine.Reading(l.Body))).ToList();
        public double CableSeconds => _world.CableSeconds;
        public (double Exits, double Routes, double Laying, double Relaxing) CableStart => _world.LastCableTimes;
        public (int All, int InPart) ViewCasts => (_world.ViewCasts, _world.ViewCastsInPart);
        public IReadOnlyList<long> BodiesTicksByProcessor() => (long[])_world.BodiesTicksByProcessor.Clone();
        public bool StepUnderWay => _world.BodiesRunning;
        public (int Parts, int Rejoins) CircuitParts => _run.Simulator is { } s ? (s.PartCount, s.Rejoins) : (0, 0);
        public double TopSpeed => _world.Scene.Bodies.Select(b => b.Velocity.Length).DefaultIfEmpty().Max();

        public SortedDictionary<string, long> Digest()
        {
            _world.Settled();
            var d = new SortedDictionary<string, long>(StringComparer.Ordinal);
            void Put(string key, double v) => d[key] = BitConverter.DoubleToInt64Bits(v);
            void PutVec(string key, Vec3 v)
            {
                Put(key + ".x", v.X);
                Put(key + ".y", v.Y);
                Put(key + ".z", v.Z);
            }

            foreach (var b in _world.Scene.Bodies)
            {
                PutVec("gövde " + b.Id, b.Position);
                PutVec("hız " + b.Id, b.Velocity);
                PutVec("dönüş " + b.Id, new Vec3(b.Orientation.X, b.Orientation.Y, b.Orientation.Z));
            }

            foreach (var c in _run.World.Cables)
                if (_world.CablePoints(c.Id) is { } points)
                    PutVec("tel " + c.Id, points.Aggregate(Vec3.Zero, (a, p) => a + p));
            if (_run.Simulator is { } sim)
            {
                Put("zaman", sim.Time);
                foreach (var kv in sim.Signals) Put("sinyal " + kv.Key, kv.Value);
            }

            foreach (var b in ((IProbeSource)_run).ProbeBoards)
                if (b.Avr != null) d["kart " + b.RefDes] = (long)b.Avr.Mcu.Cycles;
            return d;
        }

        public string Report()
        {
            var sb = new StringBuilder();
            void Line(string format, params object?[] values) => sb.AppendLine(string.Format(CultureInfo.InvariantCulture, format, values));
            var world = _run.World;
            sb.AppendLine("---- gövdeler (simülasyon sonunda) ----");
            foreach (var b in _world.Scene.Bodies.Where(x => !x.IsStatic))
                Line("{0} {1} | p ({2:0.0000},{3:0.0000},{4:0.0000}) | v ({5:0.000},{6:0.000},{7:0.000}) | w {9:0.0} rad/s | m {8:0.0000}",
                    b.Id, (b.Tag as WorldObject)?.Name, b.Position.X, b.Position.Y, b.Position.Z, b.Velocity.X, b.Velocity.Y, b.Velocity.Z, b.Mass, b.AngularVelocity.Length);
            foreach (var l in _world.Liquids)   // [liquid]
            {
                var (lo, hi) = l.Body.Bounds();
                var mesh = LiquidSurface.Build(l.Body.Snapshot(), l.Body.Spacing);
                var middle = l.Body.CentreOfMass();
                Line("sıvı {0}: {1} parçacık, kutu ({2:0.000},{3:0.000},{4:0.000})–({5:0.000},{6:0.000},{7:0.000}), sıkışma {8:0.000}, yüzey {9} köşe / {10} üçgen, {11} damla, ağırlık merkezi ({12:0.000},{13:0.000},{14:0.000})",
                    l.Object.Name, l.Body.Count, lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z, l.Body.MaxCompression, mesh.VertexCount, mesh.TriangleCount, mesh.Drops.Length / 3, middle.X, middle.Y, middle.Z);
            }

            sb.AppendLine("---- kablolar ----");
            foreach (var c in world.Cables)
                if (_world.RopeOf(c.Id) is { } rope && _world.CablePoints(c.Id) is { } pts)
                    Line("{0} {1}.{2} – {3}.{4}: gerilim {5:0.00} / {6:0.00} N, en alçak z {7:0.0000}, en yüksek z {8:0.0000}",
                        c.Id, world.Find(c.A.ObjectId)?.Name, c.A.Pin, world.Find(c.B.ObjectId)?.Name, c.B.Pin, rope.A.Tension, rope.B.Tension, pts.Min(q => q.Z), pts.Max(q => q.Z));
            Line("kablo adımı: {0:0.00} s", _world.CableSeconds);
            sb.AppendLine("---- denetim ----");   // [audit] what the collision filter hides: joined parts in each other, wires through solids
            foreach (var i in _world.JoinedOverlaps()) sb.AppendLine("gömülü: " + i.Message);
            foreach (var i in _world.CableCrossings()) sb.AppendLine("kablo: " + i.Message);
            foreach (var i in _world.ShellFit(world)) sb.AppendLine("sığma: " + i.Message);
            foreach (var c in world.Cables)
            {
                if (_world.RopeOf(c.Id) is not { } rope) continue;
                var route = _world.RouteOf(c.Id);
                Line("rota {0}: {1} | uç A ({2:0.000},{3:0.000},{4:0.000}) çıkış ({5:0.00},{6:0.00},{7:0.00}) | uç B ({8:0.000},{9:0.000},{10:0.000}) çıkış ({11:0.00},{12:0.00},{13:0.00}) | kablo {14:0} mm",
                    c.Id, route == null ? "yok" : $"{route.Count} nokta, {CableRouter.Length(route) * 1000:0} mm",
                    rope.A.World.X, rope.A.World.Y, rope.A.World.Z, rope.A.ExitWorld.X, rope.A.ExitWorld.Y, rope.A.ExitWorld.Z,
                    rope.B.World.X, rope.B.World.Y, rope.B.World.Z, rope.B.ExitWorld.X, rope.B.ExitWorld.Y, rope.B.ExitWorld.Z, rope.Length * 1000);
            }

            return sb.ToString();
        }
    }
}
