using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Vec3 = RobotTwin.CoreSim.Mechanics.Vec3;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [arm] Robot cell in the 3D view: arm links follow the physics (or the start pose while
    /// editing), tools sit on their flange, gripper fingers / suction cups / conveyor belts move,
    /// indicator lamps show the machine state, feeder cartons and light-curtain beams are drawn.
    /// WorldScene.cs only calls <see cref="UpdateCell"/>.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _cellExtras = new ModelVisual3D();
        private readonly Dictionary<string, (Model3DGroup Group, MatrixTransform3D Transform)> _cartons = new Dictionary<string, (Model3DGroup, MatrixTransform3D)>(StringComparer.Ordinal);
        private Model3DGroup? _cellGroup;
        private readonly Model3DGroup _beamGroup = new Model3DGroup();

        /// <summary>Called by UpdateKinematics after poses are resolved, before they are applied.</summary>
        private void UpdateCell()
        {
            if (World == null) return;
            bool live = Session != null && Session.State != Simulation.SimState.Stopped;
            var run = live ? Session!.Engine?.View : null;
            var pb = run == null ? Playback : null;   // [analysis] a render's replay: the machines' recorded channels
            foreach (var it in _items.Values)
            {
                if (it.Model.Instance is not { } inst || !CellParts.IsCellPart(it.Object.PartId)) continue;
                var state = pb != null ? CellState.Recorded(it.Object, key => pb.Value("machine/" + it.Object.Id + "/" + key)) : run != null ? run.CellOf(it.Object.Id) : CellState.Of(it.Object, null);
                if (state != null) ObjectModels.PlacePieces(inst, state);
            }

            if (run == null) SeatToolVisuals();
            TakeCellExtras(run, pb);
            if (!_inFrame) BuildCellExtras();
        }

        private static Matrix3D Mat(Transform3 t) => ObjectModels.MatrixOf(t);

        /// <summary>While editing, tools fixed to a robot flange are drawn on the flange of the start pose.</summary>
        private void SeatToolVisuals()
        {
            foreach (var j in World!.Joints)
            {
                if (j.ObjectB == null || !string.Equals(j.PortB, "flange", StringComparison.OrdinalIgnoreCase)) continue;
                if (!_items.TryGetValue(j.ObjectA, out var tool) || !_items.TryGetValue(j.ObjectB, out var arm)) continue;
                if (arm.Object.PartId != CellParts.ArmId) continue;
                var model = CellGeometry.ModelOf(arm.Object);
                // [analysis] in a replay, on the flange where the recorded axes put it
                var q = CellGeometry.StartJoints(arm.Object);
                if (Playback is { } pb)
                {
                    var rec = new double[model.Dof];
                    bool ok = true;
                    for (int k = 0; k < rec.Length; k++)
                    {
                        rec[k] = pb.Value("machine/" + arm.Object.Id + "/q" + (k + 1));
                        ok &= double.IsFinite(rec[k]);
                    }

                    if (ok) q = rec;
                }

                var flange = ArmKinematics.Forward(model, q);
                tool.Current = Mat(flange) * arm.Current;
            }
        }

        // ================================================================ feeder cartons, light-curtain beams

        // [per-kilit] The feeder's cartons and the beams as the run has them, taken while the gate is held; the scene's
        // models are updated from them after it is given back (BuildCellExtras, from the frame). Beams that did not change
        // keep their models.
        private readonly List<CellScene.Carton> _cartonTake = new List<CellScene.Carton>();
        private readonly List<CellScene.Beam> _beamTake = new List<CellScene.Beam>();
        private readonly List<CellScene.Beam> _beamShown = new List<CellScene.Beam>();
        private bool _cellExtrasTaken;

        private void TakeCellExtras(IEngineView? run, IScenePlayback? pb)
        {
            _cellExtrasTaken = true;
            _cartonTake.Clear();
            _beamTake.Clear();
            if (run != null)
            {
                var (cartons, beams) = run.CellExtras();
                _cartonTake.AddRange(cartons);
                _beamTake.AddRange(beams);
            }
            else if (pb != null)
                CellScene.Take(World!.Objects, pb.SpawnIds, pb.Value, id => pb.PoseOf(id) is { } at ? new Transform3(at.Position, at.Orientation) : (Transform3?)null, _cartonTake, _beamTake);
        }

        /// <summary>[per-kilit] The cartons and beams the frame took, into the scene (no gate held).</summary>
        private void BuildCellExtras()
        {
            if (!_cellExtrasTaken) return;
            _cellExtrasTaken = false;
            if (_cartonTake.Count == 0 && _beamTake.Count == 0)
            {
                if (_cellExtras.Content != null)
                {
                    _cellExtras.Content = null;
                    _cellGroup = null;
                    _cartons.Clear();
                    _beamShown.Clear();
                }

                return;
            }

            if (!_view.Children.Contains(_cellExtras)) _view.Children.Add(_cellExtras);
            if (_cellGroup == null)
            {
                _cellGroup = new Model3DGroup();
                _cellGroup.Children.Add(_beamGroup);
                _cellExtras.Content = _cellGroup;
                _beamShown.Clear();
                _beamGroup.Children.Clear();
            }

            var alive = new HashSet<string>(StringComparer.Ordinal);
            foreach (var carton in _cartonTake)
            {
                alive.Add(carton.Id);
                if (!_cartons.TryGetValue(carton.Id, out var c))
                {
                    var t = new MatrixTransform3D();
                    var g = Carton(carton.Size);
                    g.Transform = t;
                    _cellGroup.Children.Add(g);
                    c = (g, t);
                    _cartons[carton.Id] = c;
                }

                c.Transform.Matrix = Mat(carton.At);
            }

            foreach (var id in _cartons.Keys.Where(k => !alive.Contains(k)).ToList())
            {
                _cellGroup.Children.Remove(_cartons[id].Group);
                _cartons.Remove(id);
            }

            if (_beamShown.SequenceEqual(_beamTake)) return;   // the same beams: their models stay
            _beamShown.Clear();
            _beamShown.AddRange(_beamTake);
            _beamGroup.Children.Clear();
            foreach (var beam in _beamTake)
            {
                var (r, g, b) = beam.Lit ? CellScene.LitBeam : CellScene.DimBeam;
                var light = new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(r, g, b)));
                var pts = new List<Point3D> { new Point3D(beam.From.X, beam.From.Y, beam.From.Z), new Point3D(beam.To.X, beam.To.Y, beam.To.Z) };
                _beamGroup.Children.Add(new GeometryModel3D(Tube(pts, beam.Radius, 5), light));
                if (beam.Spot > 0) _beamGroup.Children.Add(new GeometryModel3D(M.Sphere(beam.Spot, beam.To.X, beam.To.Y, beam.To.Z, 8), light));
            }
        }

        /// <summary>A carton centred on its body's origin, in metres.</summary>
        private static Model3DGroup Carton(Vec3 size)
        {
            var mm = new Model3DGroup { Transform = new ScaleTransform3D(0.001, 0.001, 0.001) };
            mm.Children.Add(Models3D.ComponentModels.Instance(RobotTwin.CoreSim.Models3D.WorldModels.Carton(size.X * 1000, size.Y * 1000, size.Z * 1000)).Root);
            return new Model3DGroup { Children = { mm } };
        }
    }
}
