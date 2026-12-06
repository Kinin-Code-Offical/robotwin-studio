using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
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

        private static readonly Color LampOff = Color.FromRgb(0x10, 0x10, 0x10);

        /// <summary>Called by UpdateKinematics after poses are resolved, before they are applied.</summary>
        private void UpdateCell()
        {
            if (World == null) return;
            bool live = Session != null && Session.State != Simulation.SimState.Stopped;
            var physics = live ? Session!.Physics : null;
            var pb = physics == null ? Playback : null;   // [analysis] a render's replay: the machines' recorded channels
            foreach (var it in _items.Values)
            {
                var v = CellModels.VisualOf(it.Model);
                if (v == null) continue;
                if (pb != null)
                {
                    ReplayCell(it, v, pb);
                    continue;
                }

                switch (v.PartId)
                {
                    case CellParts.ArmId:
                        UpdateArmVisual(it, v, physics);
                        break;
                    case CellParts.GripperId:
                    {
                        var tool = physics?.ToolOf(it.Object.Id);
                        var travel = tool?.FingerTravel;
                        for (int i = 0; i < v.Fingers.Length; i++)
                        {
                            double t = travel != null && i < travel.Length ? travel[i] : 0;
                            v.Fingers[i].T.OffsetY = -v.Fingers[i].Side * t;
                        }

                        break;
                    }

                    case CellParts.VacuumId:
                        if (v.Cup != null) v.Cup.OffsetZ = physics?.ToolOf(it.Object.Id)?.CupTravel ?? 0;
                        break;
                    case CellParts.ConveyorId:
                    {
                        var cv = physics?.ConveyorOf(it.Object.Id);
                        if (v.Belt != null) v.Belt.OffsetX = cv == null ? 0 : cv.Travel % v.BeltPitch;
                        if (v.Lamp != null) v.Lamp.Color = cv == null ? LampOff : cv.SensorOn ? Color.FromRgb(0xF2, 0xA3, 0x3B) : Color.FromRgb(0x24, 0x70, 0x34);
                        break;
                    }

                    case CellParts.CurtainId:
                    {
                        var lc = physics?.CurtainOf(it.Object.Id);
                        if (v.Lamp != null) v.Lamp.Color = lc == null ? LampOff : lc.Blocked ? Color.FromRgb(0xE5, 0x30, 0x30) : Color.FromRgb(0x3C, 0xD0, 0x64);
                        break;
                    }

                    case CellParts.PlcId:   // [plc] RUN green, STOP red
                    {
                        var plc = physics?.PlcOf(it.Object.Id);
                        if (v.Lamp != null) v.Lamp.Color = plc == null ? LampOff : plc.Running ? Color.FromRgb(0x3C, 0xD0, 0x64) : Color.FromRgb(0xE5, 0x30, 0x30);
                        break;
                    }

                    case CellParts.CylinderId:   // [pneu] the rod where the piston is; the coil lamp
                    case CellParts.RotaryId:   // [d9-8] the table where the pinion has turned it
                    {
                        var cy = physics?.CylinderOf(it.Object.Id);
                        if (v.Rod != null) v.Rod.OffsetX = cy?.Position ?? 0;
                        if (v.Table != null) v.Table.Angle = (cy?.TableAngle ?? 0) * 180 / Math.PI;
                        if (v.Lamp != null) v.Lamp.Color = cy?.Energised == true ? Color.FromRgb(0xF2, 0xA3, 0x3B) : LampOff;
                        break;
                    }

                    case CellParts.PhotoId:
                        if (v.Lamp != null) v.Lamp.Color = physics?.PhotoOf(it.Object.Id)?.Output == true ? Color.FromRgb(0xF2, 0xA3, 0x3B) : LampOff;
                        break;
                    case CellParts.HydraulicCylinderId:   // [hydr] the rod where the piston is; lit while a coil holds the spool over
                    {
                        var hc = physics?.HydraulicCylinderOf(it.Object.Id);
                        if (v.Rod != null) v.Rod.OffsetX = hc?.Position ?? 0;
                        if (v.Lamp != null) v.Lamp.Color = hc != null && hc.Spool != 0 ? Color.FromRgb(0xF2, 0xA3, 0x3B) : LampOff;
                        break;
                    }

                    case CellParts.HydraulicUnitId:   // [hydr] lit while it runs
                        if (v.Lamp != null) v.Lamp.Color = physics?.HydraulicUnitOf(it.Object.Id) != null ? Color.FromRgb(0x3C, 0xD0, 0x64) : LampOff;
                        break;
                    case CellParts.CompressorId:   // [pneu] lit while the motor runs
                        if (v.Lamp != null) v.Lamp.Color = physics?.CompressorOf(it.Object.Id)?.Running == true ? Color.FromRgb(0x3C, 0xD0, 0x64) : LampOff;
                        break;
                    case CellParts.ModbusIoId:   // [modbus] lit while the world runs it
                        if (v.Lamp != null) v.Lamp.Color = physics?.ModbusDevices.Any(d => d.Object.Id == it.Object.Id) == true ? Color.FromRgb(0x3C, 0xD0, 0x64) : LampOff;
                        break;
                }
            }

            if (physics == null) SeatToolVisuals();
            if (pb != null) ReplayCellExtras(pb);
            else UpdateCellExtras(physics);
        }

        /// <summary>
        /// [analysis] A machine as the render recorded it: the rod where the piston was, the arm on its recorded axes, the
        /// fingers, the cup, the belt and the lamps as they were at the replay's frame.
        /// </summary>
        private void ReplayCell(Item it, CellVisual v, IScenePlayback pb)
        {
            string id = it.Object.Id;
            double R(string key) => pb.Value("machine/" + id + "/" + key);
            bool On(string key) => R(key) is var x && double.IsFinite(x) && x > 0.5;
            double Or0(double x) => double.IsFinite(x) ? x : 0;
            var amber = Color.FromRgb(0xF2, 0xA3, 0x3B);
            var green = Color.FromRgb(0x3C, 0xD0, 0x64);
            var red = Color.FromRgb(0xE5, 0x30, 0x30);
            switch (v.PartId)
            {
                case CellParts.ArmId:
                {
                    var model = v.Arm!;
                    var q = new double[model.Dof];
                    bool recorded = true;
                    for (int k = 0; k < q.Length; k++)
                    {
                        q[k] = R("q" + (k + 1));
                        recorded &= double.IsFinite(q[k]);
                    }

                    var T = ArmKinematics.LinkTransforms(model, recorded ? q : CellGeometry.StartJoints(it.Object));
                    for (int k = 0; k < v.Links.Length && k < T.Length; k++) v.Links[k].Matrix = Mat(T[k]);
                    if (v.Lamp != null) v.Lamp.Color = recorded ? green : LampOff;
                    break;
                }

                case CellParts.GripperId:
                    for (int k = 0; k < v.Fingers.Length; k++) v.Fingers[k].T.OffsetY = -v.Fingers[k].Side * Or0(R("finger"));
                    break;
                case CellParts.VacuumId:
                    if (v.Cup != null) v.Cup.OffsetZ = Or0(R("cup"));
                    break;
                case CellParts.ConveyorId:
                    if (v.Belt != null) v.Belt.OffsetX = Or0(R("travel")) % v.BeltPitch;
                    if (v.Lamp != null) v.Lamp.Color = !double.IsFinite(R("run")) ? LampOff : On("sensor") ? amber : Color.FromRgb(0x24, 0x70, 0x34);
                    break;
                case CellParts.CurtainId:
                    if (v.Lamp != null) v.Lamp.Color = !double.IsFinite(R("blocked")) ? LampOff : On("blocked") ? red : green;
                    break;
                case CellParts.PlcId:
                    if (v.Lamp != null) v.Lamp.Color = !double.IsFinite(R("run")) ? LampOff : On("run") ? green : red;
                    break;
                case CellParts.CylinderId:
                case CellParts.RotaryId:
                    if (v.Rod != null) v.Rod.OffsetX = Or0(R("x"));
                    if (v.Table != null) v.Table.Angle = Or0(R("angle"));
                    if (v.Lamp != null) v.Lamp.Color = On("coil") ? amber : LampOff;
                    break;
                case CellParts.HydraulicCylinderId:
                    if (v.Rod != null) v.Rod.OffsetX = Or0(R("x"));
                    if (v.Lamp != null) v.Lamp.Color = Math.Abs(Or0(R("spool"))) > 0.5 ? amber : LampOff;
                    break;
                case CellParts.PhotoId:
                    if (v.Lamp != null) v.Lamp.Color = On("out") ? amber : LampOff;
                    break;
                case CellParts.HydraulicUnitId:
                    if (v.Lamp != null) v.Lamp.Color = double.IsFinite(R("p")) ? green : LampOff;
                    break;
                case CellParts.CompressorId:
                    if (v.Lamp != null) v.Lamp.Color = On("run") ? green : LampOff;
                    break;
            }
        }

        /// <summary>[analysis] The cartons a feeder brought in, where the render recorded them at the replay's frame.</summary>
        private void ReplayCellExtras(IScenePlayback pb)
        {
            var ids = pb.SpawnIds;
            if (!_view.Children.Contains(_cellExtras)) _view.Children.Add(_cellExtras);
            if (_cellGroup == null)
            {
                _cellGroup = new Model3DGroup();
                _cellGroup.Children.Add(_beamGroup);
                _cellExtras.Content = _cellGroup;
            }

            _beamGroup.Children.Clear();
            var alive = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                double V(string k) => pb.Value("spawn/" + id + "/" + k);
                double px = V("px");
                if (!double.IsFinite(px)) continue;   // not there yet, or already taken away
                alive.Add(id);
                if (!_cartons.TryGetValue(id, out var c))
                {
                    var t = new MatrixTransform3D();
                    var g = Carton(V("sx"), V("sy"), V("sz"));
                    g.Transform = t;
                    _cellGroup.Children.Add(g);
                    c = (g, t);
                    _cartons[id] = c;
                }

                var q = new RobotTwin.CoreSim.Mechanics.Quat(V("qw"), V("qx"), V("qy"), V("qz"));
                c.Transform.Matrix = Mat(new Transform3(new RobotTwin.CoreSim.Mechanics.Vec3(px, V("py"), V("pz")), q));
            }

            foreach (var id in _cartons.Keys.Where(k => !alive.Contains(k)).ToList())
            {
                _cellGroup.Children.Remove(_cartons[id].Group);
                _cartons.Remove(id);
            }

            ReplayBeams(pb);
        }

        /// <summary>
        /// [analysis] The light curtains' and photoelectric sensors' light at the replay's frame, from the render's beam channels:
        /// a cut beam ends where it was cut, bright, with a spot.
        /// </summary>
        private void ReplayBeams(IScenePlayback pb)
        {
            var cutColor = Color.FromRgb(0xFF, 0x3B, 0x30);
            var dim = Color.FromRgb(0x7A, 0x1E, 0x1E);
            void Beam(Point3D a, Point3D b, bool cut, double thick, double thin, double spot)
            {
                var color = cut ? cutColor : dim;
                _beamGroup.Children.Add(new GeometryModel3D(Tube(new List<Point3D> { a, b }, cut ? thick : thin, 5), new EmissiveMaterial(new SolidColorBrush(color))));
                if (cut && spot > 0) _beamGroup.Children.Add(new GeometryModel3D(M.Sphere(spot, b.X, b.Y, b.Z, 8), new EmissiveMaterial(new SolidColorBrush(color))));
            }

            foreach (var it in _items.Values)
            {
                string id = it.Object.Id;
                if (it.Object.PartId == CellParts.CurtainId)
                {
                    if (!double.IsFinite(pb.Value("machine/" + id + "/b1"))) continue;   // a render from before the beams were recorded
                    if (!_beamShapes.TryGetValue(id, out var shape)) _beamShapes[id] = shape = WorldPhysics.CurtainBeams(it.Object);
                    for (int k = 0; k < shape.Count; k++)
                    {
                        double reach = pb.Value("machine/" + id + "/b" + (k + 1));
                        if (!double.IsFinite(reach)) reach = 1;
                        var (la, lb) = shape[k];
                        var a = it.Current.Transform(new Point3D(la.X, la.Y, la.Z));
                        var b = it.Current.Transform(new Point3D(la.X + (lb.X - la.X) * reach, la.Y + (lb.Y - la.Y) * reach, la.Z + (lb.Z - la.Z) * reach));
                        Beam(a, b, reach < 0.999, 0.0018, 0.0008, 0.006);
                    }
                }
                else if (it.Object.PartId == CellParts.PhotoId)
                {
                    double dist = pb.Value("machine/" + id + "/dist"), seen = pb.Value("machine/" + id + "/seen");
                    if (!double.IsFinite(dist)) continue;
                    if (!_photoShapes.TryGetValue(id, out var line)) _photoShapes[id] = line = WorldPhysics.PhotoBeam(it.Object);
                    double reach = dist > 0 ? dist : line.Range;
                    var a = it.Current.Transform(new Point3D(line.From.X, line.From.Y, line.From.Z));
                    var b = it.Current.Transform(new Point3D(line.From.X + line.Dir.X * reach, line.From.Y + line.Dir.Y * reach, line.From.Z + line.Dir.Z * reach));
                    bool present = double.IsFinite(seen) && seen > 0.5;
                    var color = present ? cutColor : dim;
                    _beamGroup.Children.Add(new GeometryModel3D(Tube(new List<Point3D> { a, b }, present ? 0.0015 : 0.0007, 5), new EmissiveMaterial(new SolidColorBrush(color))));
                    if (dist > 0) _beamGroup.Children.Add(new GeometryModel3D(M.Sphere(0.004, b.X, b.Y, b.Z, 8), new EmissiveMaterial(new SolidColorBrush(color))));
                }
            }
        }

        private readonly Dictionary<string, IReadOnlyList<(RobotTwin.CoreSim.Mechanics.Vec3 A, RobotTwin.CoreSim.Mechanics.Vec3 B)>> _beamShapes =
            new Dictionary<string, IReadOnlyList<(RobotTwin.CoreSim.Mechanics.Vec3, RobotTwin.CoreSim.Mechanics.Vec3)>>(StringComparer.Ordinal);

        private readonly Dictionary<string, (RobotTwin.CoreSim.Mechanics.Vec3 From, RobotTwin.CoreSim.Mechanics.Vec3 Dir, double Range)> _photoShapes =
            new Dictionary<string, (RobotTwin.CoreSim.Mechanics.Vec3, RobotTwin.CoreSim.Mechanics.Vec3, double)>(StringComparer.Ordinal);

        private static Matrix3D Mat(Transform3 t) => CellModels.MatrixOf(t);

        private void UpdateArmVisual(Item it, CellVisual v, WorldPhysics? physics)
        {
            var arm = physics?.ArmOf(it.Object.Id);
            var model = v.Arm!;
            if (arm != null)
            {
                var inv = arm.BasePose.Inverse();
                var frames = arm.LinkFrames();
                for (int i = 0; i < v.Links.Length && i < frames.Length; i++) v.Links[i].Matrix = Mat(inv * frames[i]);
                if (v.Lamp != null)
                {
                    v.Lamp.Color = arm.Controller.State switch
                    {
                        ArmState.Running => Color.FromRgb(0x3C, 0xD0, 0x64),
                        ArmState.Moving => Color.FromRgb(0x3C, 0xD0, 0x64),
                        ArmState.Paused => Color.FromRgb(0xF2, 0xA3, 0x3B),
                        ArmState.SafetyStop => Color.FromRgb(0xE5, 0x30, 0x30),
                        ArmState.Fault => Color.FromRgb(0xE5, 0x30, 0x30),
                        _ => Color.FromRgb(0x3E, 0x7C, 0xC8)
                    };
                }

                return;
            }

            var T = ArmKinematics.LinkTransforms(model, CellGeometry.StartJoints(it.Object));
            for (int i = 0; i < v.Links.Length && i < T.Length; i++) v.Links[i].Matrix = Mat(T[i]);
            if (v.Lamp != null) v.Lamp.Color = LampOff;
        }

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
        private readonly List<(string Id, Vec3 Size, Transform3 Pose)> _cartonTake = new List<(string, Vec3, Transform3)>();
        private readonly List<(Vec3 From, Vec3 To, bool Lit, double Radius, double Dot)> _beamTake = new List<(Vec3, Vec3, bool, double, double)>();
        private readonly List<(Vec3 From, Vec3 To, bool Lit, double Radius, double Dot)> _beamShown = new List<(Vec3, Vec3, bool, double, double)>();
        private bool _cellExtrasTaken, _cellExtrasNone;

        private void UpdateCellExtras(WorldPhysics? physics)
        {
            TakeCellExtras(physics);
            if (!_inFrame) BuildCellExtras();
        }

        private void TakeCellExtras(WorldPhysics? physics)
        {
            _cellExtrasTaken = true;
            _cartonTake.Clear();
            _beamTake.Clear();
            _cellExtrasNone = physics == null || (physics.SpawnedParts.Count == 0 && physics.Curtains.Count == 0 && physics.PhotoSensors.Count == 0);
            if (_cellExtrasNone) return;
            foreach (var sp in physics!.SpawnedParts) _cartonTake.Add((sp.Id, sp.Size, new Transform3(sp.Body.Position, sp.Body.Orientation)));
            foreach (var lc in physics.Curtains)
                foreach (var (from, to, cut) in lc.Beams) _beamTake.Add((from, to, cut, cut ? 0.0018 : 0.0008, cut ? 0.006 : 0));
            foreach (var ph in physics.PhotoSensors)   // [cell] the photoelectric sensors' light
            {
                var (from, to, hit) = ph.Beam;
                _beamTake.Add((from, to, ph.Present, ph.Present ? 0.0015 : 0.0007, hit ? 0.004 : 0));
            }
        }

        /// <summary>[per-kilit] The cartons and beams the frame took, into the scene (no gate held).</summary>
        private void BuildCellExtras()
        {
            if (!_cellExtrasTaken) return;
            _cellExtrasTaken = false;
            if (_cellExtrasNone)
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
            foreach (var (id, size, pose) in _cartonTake)
            {
                alive.Add(id);
                if (!_cartons.TryGetValue(id, out var c))
                {
                    var t = new MatrixTransform3D();
                    var g = Carton(size.X, size.Y, size.Z);
                    g.Transform = t;
                    _cellGroup.Children.Add(g);
                    c = (g, t);
                    _cartons[id] = c;
                }

                c.Transform.Matrix = Mat(pose);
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
            foreach (var (from, to, lit, radius, dot) in _beamTake)
            {
                var color = lit ? Color.FromRgb(0xFF, 0x3B, 0x30) : Color.FromRgb(0x7A, 0x1E, 0x1E);
                var pts = new List<Point3D> { new Point3D(from.X, from.Y, from.Z), new Point3D(to.X, to.Y, to.Z) };
                _beamGroup.Children.Add(new GeometryModel3D(Tube(pts, radius, 5), new EmissiveMaterial(new SolidColorBrush(color))));
                if (dot > 0) _beamGroup.Children.Add(new GeometryModel3D(M.Sphere(dot, to.X, to.Y, to.Z, 8), new EmissiveMaterial(new SolidColorBrush(color))));
            }
        }

        /// <summary>Corrugated carton centred on its body origin: brown board, tape over the top, a white label.</summary>
        private static Model3DGroup Carton(double sx, double sy, double sz)
        {
            var g = new Model3DGroup();
            g.Children.Add(M.Model(M.Box(0, 0, 0, sx, sy, sz), M.Matte(Color.FromRgb(0xB8, 0x8A, 0x57), 0.05)));
            g.Children.Add(M.Model(M.Box(0, 0, sz / 2 + 0.0004, sx + 0.0008, Math.Min(0.05, sy * 0.35), 0.0008), M.Matte(Color.FromRgb(0xD8, 0xB8, 0x86), 0.1)));
            g.Children.Add(M.Model(M.Box(sx * 0.12, -sy / 2 - 0.0004, 0, sx * 0.45, 0.0008, sz * 0.45), M.Matte(Color.FromRgb(0xF0, 0xF0, 0xEC), 0.05)));
            g.Children.Add(M.Model(M.Box(sx * 0.12, -sy / 2 - 0.0009, -sz * 0.08, sx * 0.3, 0.0004, sz * 0.06), M.Matte(Color.FromRgb(0x22, 0x22, 0x24), 0.0)));
            return g;
        }
    }
}
