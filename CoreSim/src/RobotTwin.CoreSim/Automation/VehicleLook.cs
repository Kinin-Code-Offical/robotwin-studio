using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [arac-resmi] A vehicle as it is put together, for a realistic picture: its deck, motors, wheels, boards and sensors by their own
    /// models, each where the run has it (docs/gelistirici/tasarim/arac-resmi.md). A picture showed the box the physics holds it by.
    /// </summary>
    internal sealed class VehicleLook
    {
        /// <summary>What is drawn in one piece: in the vehicle's frame, or about the wheel's or the propeller's own middle.</summary>
        internal sealed class Piece
        {
            public Piece(LookMesh look) => Look = look;

            public LookMesh Look { get; }

            /// <summary>The part it is, where it can come off or has lamps of its own.</summary>
            public string RefDes { get; init; } = string.Empty;

            /// <summary>Its place among the vehicle's wheels; −1 for none.</summary>
            public int Wheel { get; init; } = -1;

            /// <summary>Its place among the propellers; −1 for none.</summary>
            public int Propeller { get; init; } = -1;

            /// <summary>Where its own middle is on the vehicle (m).</summary>
            public Vec3 At { get; init; }
        }

        private readonly List<Piece> _pieces = new List<Piece>();
        private readonly LookMesh.Builder _still = new LookMesh.Builder();
        private readonly AssemblyDocument _a;
        private readonly Schematic _schematic;
        private readonly PartLibrary _library;

        private VehicleLook(AssemblyDocument a, Schematic schematic, PartLibrary library) => (_a, _schematic, _library) = (a, schematic, library);

        public IReadOnlyList<Piece> Pieces => _pieces;

        /// <summary>The vehicle's own CAD body, in its frame (m), and the colour of what it is made of; null without one.</summary>
        public (MeshBvh Mesh, (double R, double G, double B) Colour)? Chassis { get; private set; }

        public static VehicleLook Of(AssemblyDocument assembly, Schematic schematic, PartLibrary library)
        {
            var look = new VehicleLook(assembly, schematic, library);
            if (assembly.ChassisMesh != null)
            {
                try
                {
                    look.Chassis = (new MeshBvh(MeshModel.FromEmbedded(assembly.ChassisMesh)), Sandbox.SurfacePattern.MaterialColour(assembly.ChassisMaterial));
                }
                catch (System.IO.InvalidDataException)
                {
                    // (a body that cannot be read is held as a box, and is drawn as the deck it would have)
                }
            }

            if (assembly.Kind == VehicleKind.Quadcopter) look.Quadcopter();
            else look.Rover();
            if (!look._still.IsEmpty) look._pieces.Insert(0, new Piece(look._still.Build()));
            return look;
        }

        // ================================================================ a rover

        private void Rover()
        {
            double deck = 1000 * _a.DeckZ, length = 1000 * _a.Length, width = 1000 * _a.Width, ride = 1000 * _a.RideHeight, axle = 1000 * _a.WheelRadius - ride;
            if (Chassis == null) Put(m => m.Box(0, 0, deck / 2 - 2, length, width, 3), 0x2B3138, 0.4);
            if (_a.SecondAxle == null)   // its ball caster; four wheels stand on their own
            {
                Put(m => m.Box(length / 2 - 25, 0, 2 - ride / 2, 12, 12, ride - 12), 0x8A8A90, 0.5);
                Put(m => m.Sphere(length / 2 - 25, 0, 6 - ride, 6, 20), 0xC8C8CC, 0.25, 1);
            }

            var wheel = new LookMesh.Builder();
            double across = 2000 * _a.WheelRadius, wide = 1000 * _a.WheelWidth;
            wheel.Add(PartModels.Of(new ModelRequest("wheel", FormattableString.Invariant($"{across:0.##}|{wide:0.##}|tt"), b => Gen.Wheel(b, across, wide, "tt"))), Matrix3D.Identity, string.Empty, _ => 0);
            var tyre = wheel.Build();
            for (int i = 0; i < _a.WheelRoles.Count; i++)
            {
                string role = _a.WheelRoles[i];
                double side = role[0] == 'L' ? 1 : -1;
                var mount = _a.MotorFor(role);
                if (mount != null || i < 2) GearMotor(mount, role, side, axle);   // a second axle's wheel without a motor turns freely
                _pieces.Add(new Piece(tyre) { Wheel = i, At = new Vec3(_a.WheelX(role), side * (_a.Width / 2 + _a.WheelWidth / 2 + 0.003), axle / 1000) });
            }

            Modules(deck);
            OwnBoard(deck);
            Sensors(deck);
        }

        /// <summary>A gear motor under the deck, its output shaft on the wheel's axle just inside the edge.</summary>
        private void GearMotor(MotorMount? mount, string role, double side, double axle)
        {
            var model = ModelOf(mount?.RefDes) ?? Ready("motor-tt");
            var shaft = model.Moving.FirstOrDefault(m => m.Name == "shaft");
            var axis = shaft?.Axis ?? new Vector3D(0, 1, 0);
            bool through = shaft != null && Math.Abs(axis.Y) > 0.9 && _schematic.FindPart(mount?.RefDes ?? string.Empty)?.PartId != SensingParts.EncoderMotorId;   // a TT motor's leaves on both sides
            var turn = Onto(axis, new Vector3D(0, through ? Math.Sign(axis.Y) : side, 0));
            if (through && _a.BodySide(role) < 0) turn *= Mx.Rz(180);
            var end = turn.Transform(shaft?.Pivot ?? new Point3D(0, 0, 0));
            _still.Add(model, turn * Mx.T(1000 * _a.WheelX(role) - end.X, side * (500 * _a.Width - (through ? 9.4 : 2)) - end.Y, axle - end.Z), string.Empty, _ => 0);
        }

        // ================================================================ a quadcopter

        private void Quadcopter()
        {
            double arm = 1000 * _a.ArmLength;
            foreach (double way in new[] { 45.0, -45.0 })
                if (Chassis == null) Put(m => m.Box(0, 0, 0, 2 * arm + 10, 6, 3), 0x2E2E33, 0.45, 0, Mx.Rz(way));
            double across = 1000 * _a.PropDiameter;
            double[] ways = { 45, -45, -135, 135 };
            for (int i = 0; i < 4; i++)
            {
                double x = arm * Math.Cos(ways[i] * Math.PI / 180), y = arm * Math.Sin(ways[i] * Math.PI / 180);
                var motor = ModelOf(_a.MotorFor("M" + (i + 1))?.RefDes) ?? Ready("motor-8520");
                _still.Add(motor, Mx.Rz(Math.Atan2(-y, -x) * 180 / Math.PI) * Mx.T(x, y, -8.5), string.Empty, _ => 0);   // its leads towards the middle
                Put(m => m.Cylinder(5.5, -7, -1, 20), 0x111114, 0.7, 0, Mx.T(x, y, 0));
                Put(m => m.Box(0.92 * x, 0.92 * y, -6.5, 3, 3, 11), 0x111114, 0.7);
                uint colour = i < 2 ? 0xE5484Du : 0x2B2B30u;   // the front ones red
                var blades = new LookMesh.Builder();
                blades.Add(PartModels.Of(new ModelRequest("prop", FormattableString.Invariant($"{across:0.##}|2|{colour:X6}"), b => Gen.Propeller(b, across, 2, colour))), Mx.T(0, 0, 12.5), string.Empty, _ => 0);
                _pieces.Add(new Piece(blades.Build()) { Propeller = i, At = new Vec3(x / 1000, y / 1000, 0) });
            }

            Modules(3);
            Sensors(1000 * _a.DeckZ);
        }

        // ================================================================ what it carries

        /// <summary>Boards, batteries and the rest, each on its place; on a quadcopter one over the other, the battery under it.</summary>
        private void Modules(double deck)
        {
            double top = deck;
            foreach (var m in _a.Modules)
            {
                if (ModelOf(m.RefDes) is not { } model) continue;
                var b = model.Bounds;
                double z = deck;
                if (_a.Kind == VehicleKind.Quadcopter)
                {
                    if (_library.Find(_schematic.FindPart(m.RefDes)!.PartId)!.Symbol == SymbolKind.Battery) z = -4 - b.SizeZ;
                    else (z, top) = (top, top + b.SizeZ + 2);
                }

                Own(m.RefDes, model, Mx.T(-(b.X + b.SizeX / 2), -(b.Y + b.SizeY / 2), -b.Z) * Mx.Rz(m.Rotation) * Mx.T(1000 * m.X, 1000 * m.Y, z));
            }
        }

        /// <summary>The project's own board with what is soldered on it, on stand-offs over the deck.</summary>
        private void OwnBoard(double deck)
        {
            if (_schematic.Board is not { } board || board.Components.Count == 0) return;
            var off = new HashSet<string>(Variants.LeftOff(_schematic), StringComparer.OrdinalIgnoreCase);
            off.UnionWith(_a.Modules.Select(m => m.RefDes).Concat(_a.Sensors.Select(s => s.RefDes)).Concat(_a.Motors.Select(m => m.RefDes)));
            if (BoardLook.Of(board, _schematic, _library, off) is not { } look) return;
            double x = 10 - 500 * _a.Length + board.Width / 2, z = deck + 13.2;
            _pieces.Add(new Piece(look) { At = new Vec3(x, 0, z) / 1000 });
            foreach (int sx in new[] { -1, 1 })
            foreach (int sy in new[] { -1, 1 })
                Put(m => m.Cylinder(2.2, deck, z, 6), 0xC9A24A, 0.35, 1, Mx.T(x + sx * (board.Width / 2 - 3.5), sy * (board.Height / 2 - 3.5), 0));
        }

        private void Sensors(double deck)
        {
            foreach (var s in _a.Sensors)
            {
                double x = 1000 * s.X, y = 1000 * s.Y, z = 1000 * s.Z + deck;
                if (ModelOf(s.RefDes) is { } model)
                {
                    var b = model.Bounds;
                    double midX = b.X + b.SizeX / 2, midY = b.Y + b.SizeY / 2;
                    var (turn, held) = s.Kind switch
                    {
                        SensorKind.Line => (Mx.Rx(180), new Point3D(b.X + b.SizeX - 3, midY, b.Z + b.SizeZ)),   // upside down, its eye at the front end over the floor
                        SensorKind.Ultrasonic => (Mx.Rz(180), new Point3D(midX, midY, b.Z)),   // its transducers face the model's −x
                        SensorKind.Obstacle => (Matrix3D.Identity, new Point3D(b.X + b.SizeX - 6, midY, b.Z + b.SizeZ / 2)),
                        _ => (Matrix3D.Identity, new Point3D(midX, midY, b.Z))
                    };
                    Own(s.RefDes, model, Mx.T(-held.X, -held.Y, -held.Z) * turn * Mx.Ry(s.Pitch) * Mx.Rz(s.Yaw) * Mx.T(x, y, z));
                }

                if (s.Kind == SensorKind.Line) Put(m => m.Box(x - 12, y, (z + deck - 2) / 2, 2, 8, Math.Max(2, deck - 2 - z)), 0x55555C, 0.6);   // its bracket up to the deck
                else if (s.Z > 0.002)   // what holds it over the deck
                {
                    var (thick, wide) = s.Kind == SensorKind.Lidar ? (20, 20) : (3, 12);
                    Put(m => m.Box(0, 0, (z + deck) / 2, thick, wide, z - deck), 0x55555C, 0.6, 0, Mx.Rz(s.Yaw) * Mx.T(x, y, 0));
                }
            }
        }

        // ================================================================ helpers

        private void Own(string refDes, PartModel model, Matrix3D place)
        {
            var look = new LookMesh.Builder();
            look.Add(model, place, refDes, _ => 0);
            if (!look.IsEmpty) _pieces.Add(new Piece(look.Build()) { RefDes = refDes });
        }

        private void Put(Action<MeshBuilder> draw, uint rgb, double rough, double metal = 0, Matrix3D? place = null)
        {
            var mesh = new MeshBuilder(new Frame());
            draw(mesh);
            _still.Add(mesh, new LookMaterial { Colour = ((rgb >> 16) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0), Rough = rough, Metal = metal }, place ?? Matrix3D.Identity);
        }

        private PartModel? ModelOf(string? refDes) =>
            _schematic.FindPart(refDes ?? string.Empty) is { } part && _library.Find(part.PartId) is { } def ? PartModels.Of(def, _schematic.ResolveParameters(_library, part)) : null;

        private static PartModel Ready(string preset)
        {
            var library = PartLibrary.Default;
            var def = library.Get("dc-motor");
            return PartModels.Of(def, library.ResolveParameters(def, library.FindPreset(preset), null));
        }

        /// <summary>The turn that takes one direction onto another.</summary>
        private static Matrix3D Onto(Vector3D a, Vector3D b)
        {
            a.Normalize();
            b.Normalize();
            var axis = Vector3D.CrossProduct(a, b);
            double along = Math.Max(-1, Math.Min(1, a.X * b.X + a.Y * b.Y + a.Z * b.Z));
            if (axis.Length < 1e-6) return along > 0 ? Matrix3D.Identity : Mx.Rz(180);
            return Mx.R(axis, Math.Acos(along) * 180 / Math.PI);
        }
    }
}
