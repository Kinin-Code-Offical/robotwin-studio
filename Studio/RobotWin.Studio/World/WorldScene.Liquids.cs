using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    // [liquid] Liquids drawn as a surface: while the world runs from the live particles, in a replay from the recorded
    // ones; in the editor the object's own volume (ObjectModels) stands for the liquid it will become.
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _liquidVisual = new ModelVisual3D();
        private readonly Dictionary<string, Model3D?> _liquidHidden = new Dictionary<string, Model3D?>(StringComparer.OrdinalIgnoreCase);
        private DateTime _liquidBuilt;
        private double _liquidPlaybackTime = double.NaN;
        private System.Threading.Tasks.Task? _liquidTask;
        private int _liquidGeneration;

        /// <summary>[per-kilit] A surface the worker finished: shown by the next frame's build, with no gate held.</summary>
        private sealed class LiquidLanding
        {
            public int Generation;
            public List<(LiquidKind Kind, MeshGeometry3D Mesh)> Meshes = null!;
            public double Ms;
        }

        private LiquidLanding? _liquidReady;
        private readonly Dictionary<string, System.Windows.Media.Media3D.Material> _liquidLooks = new Dictionary<string, System.Windows.Media.Media3D.Material>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The surface material of a liquid kind, made once (its gradient brushes cost more than the frame's other work).</summary>
        private System.Windows.Media.Media3D.Material LiquidLookOf(LiquidKind kind)
        {
            if (!_liquidLooks.TryGetValue(kind.Name, out var m)) _liquidLooks[kind.Name] = m = LiquidLook.Surface(kind);
            return m;
        }

        /// <summary>Grid cell of the surface as a fraction of the particle spacing (finer for a render).</summary>
        public double LiquidSurfaceCell { get; set; } = 0.5;

        private void LiquidFrame(bool force = false)
        {
            if (World == null) return;
            var sources = new List<(WorldObject Object, LiquidKind Kind, float[] Xyz, double Spacing, float[]? Vel)>();
            var physics = Session != null && Session.State != Simulation.SimState.Stopped ? Session.Physics : null;
            // [per-kilit] live, the particles are copied (under the frame's gate) only when a new surface is due: 30 a second,
            // none while the last is still being meshed
            if (!force && Playback == null && physics != null && physics.Liquids.Count > 0
                && ((DateTime.Now - _liquidBuilt).TotalMilliseconds < 33 || _liquidTask is { IsCompleted: false })) return;
            if (Playback is { } pb)
            {
                if (!force && pb.Time == _liquidPlaybackTime) return;
                _liquidPlaybackTime = pb.Time;
                foreach (var o in World.Objects)
                    if (WorldPhysics.IsLiquid(o) && pb.LiquidAt(o.Id) is { } rec)
                        sources.Add((o, LiquidKind.Find(rec.Kind), rec.Positions, rec.Spacing, rec.Velocities));
                // [vapour] a liquid the run made (the room's dew fallen): no object of the world
                foreach (var id in pb.MadeLiquidIds)
                    if (pb.LiquidAt(id) is { } made)
                        sources.Add((new WorldObject { Id = id, Name = id }, LiquidKind.Find(made.Kind), made.Positions, made.Spacing, made.Velocities));
            }
            else if (physics != null)
            {
                foreach (var l in physics.Liquids) sources.Add((l.Object, l.Body.Kind, l.Body.Snapshot(), l.Body.Spacing, l.Body.VelocitySnapshot()));
            }

            if (sources.Count == 0)
            {
                if (_liquidVisual.Content != null) _liquidVisual.Content = null;
                RestoreLiquidVolumes();
                return;
            }

            // Live: 30 surfaces a second are plenty (the physics runs at 1 kHz).
            var now = DateTime.Now;
            if (!force && Playback == null && (now - _liquidBuilt).TotalMilliseconds < 33) return;
            var eye = _view.Camera is ProjectionCamera cam ? cam.Position : new Point3D(1, 1, 1);
            if (!force && Playback == null)
            {
                // [perf] Live, the surface is meshed on a worker from the particles copied now (11 ms a frame on the UI
                // thread for the water glass); the frame shows the last finished one, and the next starts when it lands.
                if (_liquidTask is { IsCompleted: false }) return;
                _liquidBuilt = now;
                int generation = ++_liquidGeneration;
                double cell = LiquidSurfaceCell;
                foreach (var (o, _, _, _, _) in sources) HideLiquidVolume(o.Id);
                var jobs = Joined(sources).Select(x => (x.Kind, x.Xyz, x.Spacing, x.Vel)).ToList();
                _liquidTask = System.Threading.Tasks.Task.Run(() =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var meshes = jobs.Select(j => (j.Kind, LiquidLook.Mesh(LiquidSurface.Build(j.Xyz, j.Spacing, cell, 2_000_000, j.Vel), 0.55 * j.Spacing, eye))).ToList();
                    // [per-kilit] handed to the next frame's build (LiquidLanded), which needs no gate: a dispatched
                    // operation would run under the gate the dispatcher's hooks take
                    System.Threading.Volatile.Write(ref _liquidReady, new LiquidLanding { Generation = generation, Meshes = meshes, Ms = clock.Elapsed.TotalMilliseconds });
                });
                return;
            }

            _liquidBuilt = now;
            _liquidGeneration++;   // a surface built here wins over one still on its way
            var group = new Model3DGroup();
            foreach (var (o, _, _, _, _) in sources) HideLiquidVolume(o.Id);
            foreach (var (o, kind, xyz, spacing, vel) in sources.Any(x => ThermalColourOf(x.Object.Id) != null) ? sources : Joined(sources))
            {
                using (Shell.Perf.Measure("sıvı yüzeyi"))
                {
                    var surface = LiquidSurface.Build(xyz, spacing, Playback != null ? (xyz.Length / 3 > 20000 ? 0.5 : 0.33) : LiquidSurfaceCell, Playback != null ? 6_000_000 : 2_000_000, vel);
                    // [render] under the thermal camera, in its temperature's colour (World/WorldScene.ColourModes.cs)
                    var look = ThermalColourOf(o.Id) is System.Windows.Media.Color hot ? TintMaterial(hot) : LiquidLookOf(kind);
                    group.Children.Add(new GeometryModel3D(LiquidLook.Mesh(surface, 0.55 * spacing, eye), look));
                }
            }

            group.Freeze();
            _liquidVisual.Content = group;
            OrderLiquid();
        }

        /// <summary>[per-kilit] The surface the worker finished, shown (in FrameBuild, no gate held); a stopped run's or an older one is dropped.</summary>
        private void LiquidLanded()
        {
            if (System.Threading.Interlocked.Exchange(ref _liquidReady, null) is not { } ready) return;
            Shell.Perf.Add("sıvı yüzeyi (arka)", ready.Ms);
            if (ready.Generation != _liquidGeneration || Session == null || Session.State == Simulation.SimState.Stopped || Playback != null) return;
            var live = new Model3DGroup();
            foreach (var (kind, mesh) in ready.Meshes) live.Children.Add(new GeometryModel3D(mesh, LiquidLookOf(kind)));
            live.Freeze();
            _liquidVisual.Content = live;
            OrderLiquid();
        }

        /// <summary>[sivi-karismaz] Those of one kind lying against each other as one body (<see cref="LiquidSurface.Joined"/>).</summary>
        private static List<(WorldObject Object, LiquidKind Kind, float[] Xyz, double Spacing, float[]? Vel)> Joined(List<(WorldObject Object, LiquidKind Kind, float[] Xyz, double Spacing, float[]? Vel)> sources) =>
            sources.Count < 2 ? sources
                : LiquidSurface.Joined(sources.Select(x => (x.Kind.Id, x.Spacing, x.Xyz, x.Vel)).ToList())
                    .Select(j => (sources[j.First].Object, sources[j.First].Kind, j.Xyz, sources[j.First].Spacing, j.Velocities)).ToList();

        private void HideLiquidVolume(string id)
        {
            if (_liquidHidden.ContainsKey(id) || !_items.TryGetValue(id, out var it)) return;
            _liquidHidden[id] = it.Visual.Content;
            it.Visual.Content = null;
        }

        private void RestoreLiquidVolumes()
        {
            if (_liquidHidden.Count == 0) return;
            foreach (var kv in _liquidHidden)
                if (_items.TryGetValue(kv.Key, out var it) && it.Visual.Content == null)
                    it.Visual.Content = kv.Value;
            _liquidHidden.Clear();
        }

        /// <summary>
        /// WPF blends transparent surfaces in drawing order and does not sort them: the liquid is drawn after every opaque
        /// part and before the see-through ones (a glass), so it shows through the glass and the glass in front of it.
        /// </summary>
        private void OrderLiquid()
        {
            if (World == null) return;
            var clear = World.Objects.Where(o => IsSeeThrough(o.Material) && _items.ContainsKey(o.Id)).Select(o => (Visual3D)_items[o.Id].Visual).ToList();
            int at = _view.Children.IndexOf(_liquidVisual);
            if (at >= 0)
            {
                // Already in order: only see-through parts after the liquid, and all of them after it.
                bool ok = true;
                for (int i = at + 1; i < _view.Children.Count && ok; i++) ok = clear.Contains(_view.Children[i]);
                foreach (var v in clear) ok &= _view.Children.IndexOf(v) is var k && (k < 0 || k > at);
                if (ok) return;
                _view.Children.Remove(_liquidVisual);
            }

            foreach (var v in clear)
                if (_view.Children.Contains(v))
                    _view.Children.Remove(v);
            _view.Children.Add(_liquidVisual);
            foreach (var v in clear) _view.Children.Add(v);
        }

        private static bool IsSeeThrough(string? material) => RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.RefractiveIndexOf(material) > 1;   // [optics]
    }
}
