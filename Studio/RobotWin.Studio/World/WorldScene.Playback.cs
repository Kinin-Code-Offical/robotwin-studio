using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    /// <summary>Poses of a recorded / rendered run at the replay's current time.</summary>
    public interface IScenePlayback
    {
        (Vec3 Position, Quat Orientation)? PoseOf(string objectId);

        double PortAngle(string objectId);

        /// <summary>A recorded channel's value at the replay frame (NaN when it was not recorded).</summary>
        double Value(string channel);

        /// <summary>Simulation time of the replay frame (s).</summary>
        double Time { get; }

        /// <summary>
        /// [liquid] A liquid's recorded particles at the replay frame (null when none were recorded), and their velocity from
        /// the previous recorded frame (null for the first one).
        /// </summary>
        (float[] Positions, double Spacing, string Kind, float[]? Velocities)? LiquidAt(string objectId) => null;

        /// <summary>[flex] A flexible body's pieces in its own frame at the replay frame (null when they were not recorded).</summary>
        System.Collections.Generic.List<(Vec3 Position, Quat Orientation, double Length)>? FlexPiecesLocal(string objectId) => null;

        /// <summary>[canli-kirilma] A broken part's pieces (world) at the replay frame (null while it is whole).</summary>
        System.Collections.Generic.List<(RobotTwin.CoreSim.Mechanics.MeshModel Mesh, Vec3 Position, Quat Orientation)>? BrokenAt(string objectId) => null;

        /// <summary>[canli-kirilma] The parts that broke anywhere in the recording.</summary>
        System.Collections.Generic.IReadOnlyList<string> BrokenIds => System.Array.Empty<string>();

        /// <summary>[catlak-kayit] The cracks that had stopped in a part by the replay frame (world), null where it had none.</summary>
        System.Collections.Generic.List<(System.Collections.Generic.IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksAt(string objectId) => null;

        /// <summary>[catlak-kayit] The parts a crack stopped in anywhere in the recording.</summary>
        System.Collections.Generic.IReadOnlyList<string> CrackedIds => System.Array.Empty<string>();

        /// <summary>[kumas-zar] A cloth's particles (world, x y z each) and its grid at the replay frame (null when not recorded).</summary>
        (float[] Positions, int Nx, int Ny)? ClothAt(string objectId) => null;

        /// <summary>[mesh-bolge] A split model's pieces in its own frame at the replay frame (null when they were not recorded).</summary>
        System.Collections.Generic.List<(Vec3 Position, Quat Orientation)>? RegionPiecesLocal(string objectId) => null;

        /// <summary>[vapour] The puffs of vapour at the replay frame (null when none were recorded).</summary>
        System.Collections.Generic.IReadOnlyList<RobotTwin.CoreSim.Analysis.VapourTrack.Puff>? VapourNow => null;

        /// <summary>[buhar-hacim] The recording's steam, all its frames (null when none was recorded).</summary>
        RobotTwin.CoreSim.Analysis.VapourTrack? VapourTrack => null;

        /// <summary>[vapour] The liquids recorded that are no object of the world (made during the run: the room's dew fallen).</summary>
        System.Collections.Generic.IReadOnlyList<string> MadeLiquidIds => System.Array.Empty<string>();

        /// <summary>[vapour] The condensate on the parts at the replay frame (null when none was recorded).</summary>
        System.Collections.Generic.IReadOnlyList<RobotTwin.CoreSim.Analysis.VapourTrack.Drop>? DropsNow => null;

        /// <summary>[render] A cable's simulated rope at the replay frame (null when it was not recorded).</summary>
        (System.Collections.Generic.IReadOnlyList<Vec3> Points, bool PlugA, bool PlugB)? CableAt(string cableId) => null;

        /// <summary>[analysis] The parts a feeder brought in during the recorded run (their channels are "spawn/&lt;id&gt;/…").</summary>
        System.Collections.Generic.IReadOnlyList<string> SpawnIds => System.Array.Empty<string>();
    }

    // [render] The scene can show a rendered run: objects take their recorded poses and an overlay
    // (stress meshes, force arrows, flow field) is drawn in world coordinates.
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _replay = new ModelVisual3D();

        /// <summary>Cable colour override during a replay (e.g. by recorded current); null = normal colours.</summary>
        public System.Func<RobotTwin.CoreSim.Sandbox.WorldCable, System.Windows.Media.Color?>? CableColor { get; set; }

        /// <summary>
        /// [render-yeni-fizik] A cable's heat during a replay, from the run's record (its copper's temperature, its insulation,
        /// whether it has melted through and arcs, the gap, its current): it glows, smokes, parts and arcs as it did live.
        /// </summary>
        public System.Func<RobotTwin.CoreSim.Sandbox.WorldCable, (double TempC, int Insulation, bool Melted, bool Arcing, double Gap, double Amps)?>? CableHeatSource { get; set; }

        /// <summary>Recorded poses to show instead of the live simulation (null = normal scene).</summary>
        public IScenePlayback? Playback { get; set; }

        private readonly System.Collections.Generic.Dictionary<string, Model3D?> _hidden = new System.Collections.Generic.Dictionary<string, Model3D?>();

        /// <summary>Hides the normal model of these objects (their stress mesh is drawn instead); null shows all again.</summary>
        public void SetHidden(System.Collections.Generic.ICollection<string>? ids)
        {
            foreach (var kv in _hidden)
                if (_items.TryGetValue(kv.Key, out var it) && (ids == null || !ids.Contains(kv.Key))) it.Visual.Content = kv.Value;
            var keep = new System.Collections.Generic.Dictionary<string, Model3D?>();
            foreach (var kv in _hidden)
                if (ids != null && ids.Contains(kv.Key)) keep[kv.Key] = kv.Value;
            _hidden.Clear();
            foreach (var kv in keep) _hidden[kv.Key] = kv.Value;
            if (ids == null) return;
            foreach (var id in ids)
            {
                if (_hidden.ContainsKey(id) || !_items.TryGetValue(id, out var it)) continue;
                _hidden[id] = it.Visual.Content;
                it.Visual.Content = null;
            }
        }

        /// <summary>
        /// [gizli-cizim] An item's bounds in its own frame. A liquid's own box and a part whose stresses are shown are put away while the liquid or the
        /// stress mesh is drawn instead: theirs are the put-away picture's (framing such a one ended in an error). Empty when it has none.
        /// </summary>
        private Rect3D PictureBounds(Item it) =>
            (it.Visual.Content ?? (_liquidHidden.TryGetValue(it.Object.Id, out var liquid) ? liquid : null) ?? (_hidden.TryGetValue(it.Object.Id, out var away) ? away : null))?.Bounds ?? Rect3D.Empty;

        /// <summary>World-space bounds of an object's visible model as currently posed (null when it has none).</summary>
        public System.Windows.Media.Media3D.Rect3D? WorldBoundsOf(string id)
        {
            if (!_items.TryGetValue(id, out var it) || it.Visual.Content is not { } m) return null;
            var b = m.Bounds;
            if (b.IsEmpty) return null;
            return it.Visual.Transform is { } tf ? tf.TransformBounds(b) : b;
        }

        /// <summary>Points the camera at a world point keeping its distance and angle (replay follow).</summary>
        public void CenterOn(Vec3 p, double distance = 0)
        {
            _target = new System.Windows.Media.Media3D.Point3D(p.X, p.Y, p.Z);
            if (distance > 0) _distance = distance;
            UpdateCamera();
        }

        /// <summary>Tints objects (emissive) during a replay, e.g. by temperature; null clears every tint.</summary>
        public void SetTints(System.Collections.Generic.IReadOnlyDictionary<string, System.Windows.Media.Color>? tints)
        {
            foreach (var kv in _items)
            {
                if (kv.Value.Model.Heat.Brush is not System.Windows.Media.SolidColorBrush b || b.IsFrozen) continue;
                b.Color = tints != null && tints.TryGetValue(kv.Key, out var c) ? c : System.Windows.Media.Colors.Black;
            }
        }

        /// <summary>Moves every object to the playback pose and replaces the replay overlay.</summary>
        /// <summary>
        /// [r-deger] The playback overlay's surface under a screen point (the model in front there, if it is the overlay's):
        /// the model, the hit triangle's three vertices with their weights, and the point in the world.
        /// </summary>
        public (GeometryModel3D Model, int A, int B, int C, double Wa, double Wb, double Wc, Point3D World)? PlaybackHitAt(Point screen)
        {
            (GeometryModel3D, int, int, int, double, double, double, Point3D)? found = null;
            VisualTreeHelper.HitTest(_view, null, r =>
            {
                if (r is not RayMeshGeometry3DHitTestResult hit) return HitTestResultBehavior.Continue;
                if (hit.VisualHit == _replay && hit.ModelHit is GeometryModel3D gm)
                    found = (gm, hit.VertexIndex1, hit.VertexIndex2, hit.VertexIndex3, hit.VertexWeight1, hit.VertexWeight2, hit.VertexWeight3, hit.PointHit);
                return HitTestResultBehavior.Stop;   // the nearest surface only: what is in front is what was clicked
            }, new PointHitTestParameters(screen));
            return found;
        }

        /// <summary>[r-esnek-igne] The model in front at a screen point (any of the scene's), and the point it was met at.</summary>
        public (Model3D Model, Point3D World)? ModelAt(Point screen)
        {
            (Model3D, Point3D)? found = null;
            VisualTreeHelper.HitTest(_view, null, r =>
            {
                if (r is not RayMeshGeometry3DHitTestResult hit) return HitTestResultBehavior.Continue;
                found = (hit.ModelHit, hit.PointHit);
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(screen));
            return found;
        }

        /// <summary>[r-deger] A world point on the view (this control's coordinates), and whether it is in front of the camera.</summary>
        public (Point Screen, bool Visible) ToScreen(Point3D world)
        {
            var (screen, _, visible) = Project(world);
            return (screen, visible);
        }

        public void ShowPlayback(Model3D? overlay)
        {
            UpdateKinematics();
            RebuildCables();
            LiquidFrame(true);   // [liquid] World/WorldScene.Liquids.cs
            VapourFrame(true);   // [vapour] World/WorldScene.Vapour.cs
            _replay.Content = overlay;
        }
    }
}
