using System.Collections.Generic;
using System.Linq;
using RobotWin.Studio.Shell;
using RobotTwin.CoreSim.Sandbox;
using System.Globalization;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [hull] Görünüm → Çarpışma şekilleri: the rigid bodies the physics really collides — the running
    /// simulation's, or (stopped) the ones a run would build from the parts' 3D models.
    /// </summary>
    public partial class WorldPage
    {
        public bool CollisionView { get; private set; }

        private object? _collisionSource;

        public void SetCollisionView(bool on)
        {
            CollisionView = on;
            _collisionSource = null;
            if (!on) Scene.SetCollisionShapes(null);
            else UpdateCollisionView();
        }

        /// <summary>Rebuilds the drawn bodies (world loaded, edited, or the run stopped).</summary>
        private void RefreshCollisionView()
        {
            _collisionSource = null;
            UpdateCollisionView();
        }

        private void UpdateCollisionView()
        {
            if (!CollisionView || World is not { } world) return;
            var running = _session.State == SimState.Stopped ? null : _session.Engine;
            object source = (object?)running ?? world;
            if (!ReferenceEquals(source, _collisionSource))
            {
                _collisionSource = source;
                Scene.SetCollisionShapes(running?.View ?? new RobotTwin.CoreSim.Automation.PhysicsView(WorldPhysics.Build(world, Scene.GeometryOf, null)));
            }
            else
            {
                Scene.UpdateCollisionShapes();
            }
        }

        private readonly Dictionary<(object Mesh, string Cut), ShapeAudit?> _audits = new Dictionary<(object, string), ShapeAudit?>();

        /// <summary>[carpisma-denetim] A model's collision shape against the model itself, measured once for each mesh and how finely it is cut.</summary>
        private ShapeAudit? AuditOf(WorldObject o)
        {
            if (o.Mesh == null) return null;
            string Cut(string key) => o.Parameters.TryGetValue(key, out var v) ? v : string.Empty;
            var key = (o.Mesh, Cut("collision.tolerance") + "/" + Cut("collision.pieces") + "/" + Cut(WorldPhysics.CollisionShapeKey));
            if (_audits.TryGetValue(key, out var known)) return known;
            var alone = new WorldDocument();
            alone.Objects.Add(o);
            if (_audits.Count > 64) _audits.Clear();
            return _audits[key] = WorldPhysics.Build(alone, Scene.GeometryOf, null).AuditShape(o, new SceneGeometry(Scene));
        }

        /// <summary>
        /// [d10-3] The collision shape against the part's 3D model, in numbers: which shape the physics collides, its volume
        /// as a share of the model's, and the box a headless run uses without baked geometry. Null for a primitive body,
        /// whose shape is its model.
        /// </summary>
        private string? CollisionFitNote(WorldObject o)
        {
            if (o.Kind == WorldObjectKind.Body && o.Shape is "box" or "plate" or "sphere" or "cylinder" or "wheel") return null;
            var model = Scene.ModelOf(o.Id);
            if (model == null) return null;
            var (vertices, triangles) = RobotWin.Studio.World.ModelHulls.Triangles(model);
            if (vertices.Count < 4) return null;
            var g = Scene.GeometryOf(o);
            if (g.Shape == "mesh")
            {
                // a model collides with its own mesh (in convex pieces), in the app and headless alike; split by its
                // flexible regions, with each rigid piece's own
                if (RobotTwin.CoreSim.Sandbox.WorldPhysics.SplitByRegions(o) is { } split)
                    return string.Format(CultureInfo.CurrentCulture, Lang.T("Çarpışma şekli: modelin kendi ağı, esnek bölgeleriyle {0} rijit parça ve {1} bant"), split.Pieces.Count, split.Bands.Count);
                if (AuditOf(o) is not { } a) return Lang.T("Çarpışma şekli: modelin kendi ağı (dışbükey parçalara bölünür; başsız koşuda da)");
                string says = string.Format(CultureInfo.CurrentCulture, Lang.T("Çarpışma şekli: {0} dışbükey parça · hacim oranı %{1:0} (model %100)"), a.Pieces, a.Ratio * 100);
                if (a.ShapeBeyond > 0.0001) says += " · " + string.Format(CultureInfo.CurrentCulture, Lang.T("modelden en çok {0:0.#} mm taşar"), a.ShapeBeyond * 1000);
                if (a.Holes.Any(h => h.Blocked))
                    says += " · " + Lang.T("kapalı delik") + ": " + string.Join(", ", a.Holes.Where(h => h.Blocked).Select(h => "Ø" + (h.Diameter * 1000).ToString("0.#", CultureInfo.CurrentCulture)).Distinct().Take(6)) + " mm";
                return says.Replace("%", "%\u2060");
            }

            var fit = RobotTwin.CoreSim.Sandbox.CollisionFit.Of(vertices, triangles, g);
            if (!(fit.ModelVolume > 0)) return null;
            string shape = g.Shape switch
            {
                "hull" => Lang.T("dışbükey zarf"),
                "sphere" => Lang.T("küre"),
                "cylinder-x" or "cylinder-y" or "cylinder-z" => Lang.T("silindir"),
                _ => Lang.T("kutu")
            };
            string text = string.Format(CultureInfo.CurrentCulture, Lang.T("Çarpışma şekli: {0} · hacim oranı %{1:0} (model %100)"), shape, fit.ShapeRatio * 100);
            // [d10-3b] where the shape and the model part most: the air it adds at its worst point, and a tab or pin it leaves out
            if (double.IsFinite(fit.ShapeBeyond))
                text += " · " + string.Format(CultureInfo.CurrentCulture, Lang.T("modelden en çok {0:0.#} mm taşar"), fit.ShapeBeyond * 1000);
            if (fit.ModelBeyond > 0.0005)
                text += " · " + string.Format(CultureInfo.CurrentCulture, Lang.T("model şeklin {0:0.#} mm dışına çıkar"), fit.ModelBeyond * 1000);
            if (g.Shape != "box")
                text += " · " + string.Format(CultureInfo.CurrentCulture, Lang.T("pişirilmiş geometri olmadan başsız koşuda kutu: %{0:0}"), fit.BoxRatio * 100);
            return text.Replace("%", "%\u2060");   // the sign stays with its number at a line's end
        }
    }
}
