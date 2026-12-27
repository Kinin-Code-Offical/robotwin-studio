using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// Geometry of world objects without the app's 3D models: bodies from their size, common parts
    /// (TT / can motors, SG90-class servos, HC-SR04, batteries, boards) from datasheet dimensions.
    /// Close to, but not identical with, what the app derives from its procedural models — bake the
    /// app's geometry (<see cref="BakedGeometry"/>, RobotWinStudio --bake-geometry) for identical physics.
    /// </summary>
    public sealed class ApproximateGeometry : IWorldGeometry
    {
        private readonly WorldDocument _world;
        private readonly PartLibrary _library;

        public ApproximateGeometry(WorldDocument world, PartLibrary library)
        {
            _world = world;
            _library = library;
        }

        private readonly Dictionary<string, Dictionary<string, Vec3>> _boardPins = new Dictionary<string, Dictionary<string, Vec3>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [api-fis] Plug the cables in at the pins the core places (<see cref="PinPlaces"/>), so each runs as a rope; off (the
        /// default), they have no plug positions and carry their current without physics, as a headless run always did. A
        /// design board's pins are the app's own; a part's are laid out from its footprint, close to its model's but not the
        /// same, and a rope from a guessed pin can drag a light part or snag where the app's would not.
        /// </summary>
        public bool Pins { get; set; }

        internal WorldDocument World => _world;

        /// <summary>
        /// [api-fis] Where a cable's plugs sit without the app's models (<see cref="Pins"/> on): a design board's connectors and
        /// headers where the app's board model has them (Sandbox/PinPlaces), a part's pins over its body as its footprint lays
        /// its pads, the top of anything else.
        /// </summary>
        public CablePins? PinsOf(WorldCable cable)
        {
            if (!Pins) return null;
            var a = _world.Find(cable.A.ObjectId);
            var b = _world.Find(cable.B.ObjectId);
            if (a == null || b == null) return null;
            return new CablePins(PinPlace(a, cable.A.Pin), PinPlace(b, cable.B.Pin));
        }

        /// <summary>[api-fis] A pin's place in its object's frame (metres).</summary>
        public Vec3 PinPlace(WorldObject o, string pin)
        {
            if (o.Kind == WorldObjectKind.Board)
            {
                if (!_boardPins.TryGetValue(o.Id, out var pins)) _boardPins[o.Id] = pins = PinPlaces.OfBoard(_world, o, _library);
                if (pins.TryGetValue(pin, out var at)) return at;
            }

            var body = GeometryOf(o);
            if (o.Kind == WorldObjectKind.Component && Models3D.ModelBody.PlaceOn(o, pin, body, _library) is { } at3) return at3;   // where its model has it
            return PinPlaces.OfComponent(o, pin, _library, body) ?? new Vec3((body.Min.X + body.Max.X) / 2, (body.Min.Y + body.Max.Y) / 2, body.Max.Z);
        }

        /// <summary>
        /// [tek-kutle] What an object weighs when it is given no weight of its own (kg): the one rule for a run without a window,
        /// the app's bodies and its inspector. The app had two copies of it, and both weighed a tube as a full round bar and a
        /// board as 0.8 g a part.
        /// </summary>
        public double MassOf(WorldObject o) => Sandbox.CellGeometry.MassOf(o) ?? GeometryOf(o).MassKg;

        public WorldBodyGeometry GeometryOf(WorldObject o)
        {
            if (ReadyParts.Geometry(o) is { } ready) return ready;   // ready props, wheels, casters: same shapes as in the app (a prop is its swept disc)
            if (DriveParts.Geometry(o) is { } drive) return drive;   // [drive] gears, bearings, shafts, screws
            switch (o.Kind)
            {
                case WorldObjectKind.Empty:   // [empty] a point: no volume, (almost) no mass
                    return new WorldBodyGeometry { Min = Vec3.Zero, Max = Vec3.Zero, Shape = "box", MassKg = 1e-6 };
                case WorldObjectKind.Body:
                    return BodyGeometry(o);
                case WorldObjectKind.Model when o.Mesh != null:
                    try
                    {
                        var mesh = MeshModel.FromEmbedded(o.Mesh);
                        var mb = mesh.Bounds;
                        mesh.Translate(new Vec3(-(mb.Min.X + mb.Max.X) / 2, -(mb.Min.Y + mb.Max.Y) / 2, -mb.Min.Z));
                        var b = mesh.Bounds;
                        double density = MechatronicSystem.EffectiveDensity(o.Material, o.Infill);   // infill lightens a print only, as the part editor weighs it
                        double mass = Math.Abs(MassProperties.FromMesh(mesh, density).Mass);
                        return new WorldBodyGeometry { Min = b.Min, Max = b.Max, Shape = "mesh", Mesh = mesh, MassKg = Math.Max(1e-9, mass) };
                    }
                    catch (FormatException)
                    {
                        return Box(0.02, 0.02, 0.02, 0.01);
                    }

                case WorldObjectKind.Board:
                    if (!_boards.TryGetValue(o.Id, out var board)) _boards[o.Id] = board = BoardGeometry(o);
                    return new WorldBodyGeometry { Min = board.Min, Max = board.Max, MassKg = board.Mass, Shape = board.Hull != null ? "hull" : "box", Hull = board.Hull };
                case WorldObjectKind.Component:
                    return AsDrawn(o, ComponentGeometry(o));   // [govde-zarf]
                default:
                    return Box(0.02, 0.02, 0.01, 0.01);
            }
        }

        private readonly Dictionary<string, (Vec3 Min, Vec3 Max, double Mass, List<Vec3>? Hull)> _boards = new Dictionary<string, (Vec3, Vec3, double, List<Vec3>?)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [kart-kutle] A design's board as it is built: its layout's outline (laid out here when it has none yet), as high as its
        /// tallest part, its laminate and every part on it weighed. It was 12 mm high and 12 g over its laminate whatever it
        /// carried, and one not laid out had an Uno's outline. [govde-zarf] Its body is the hull of its laminate and of its parts
        /// where they sit on it: as a box as high as its one terminal block it weighed as much at that height all over.
        /// </summary>
        private (Vec3 Min, Vec3 Max, double Mass, List<Vec3>? Hull) BoardGeometry(WorldObject o)
        {
            var drawn = _world.FindDesign(o.DesignId)?.Package.Schematic;
            var board = drawn == null ? null : PinPlaces.BoardOf(drawn, _library);
            var off = drawn == null ? null : Variants.LeftOff(drawn);
            double w = board != null && board.Width > 0 ? board.Width * 1e-3 : 0.0686, h = board != null && board.Height > 0 ? board.Height * 1e-3 : 0.0533;
            const double laminate = PinPlaces.BoardThickness * 1e-3;
            double mass = w * h * laminate * MaterialDensity.Fr4 + PartMasses(o).Values.Sum(), top = PinPlaces.BoardHeight(board, off) * 1e-3;
            return (new Vec3(-w / 2, -h / 2, 0), new Vec3(w / 2, h / 2, top), mass, board != null ? BoardBody.Hull(board, off) : null);
        }

        /// <summary>What each part standing on a design's board weighs (kg), by its designator; those the chosen alternative leaves off are not on it.</summary>
        internal Dictionary<string, double> PartMasses(WorldObject o)
        {
            var masses = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (_world.FindDesign(o.DesignId)?.Package.Schematic is not { } drawn || PinPlaces.BoardOf(drawn, _library) is not { } board) return masses;
            var design = Variants.Active(drawn, _library);   // [varyant-her-yerde] what is left off is not on it
            foreach (var on in board.Components)
            {
                if (on.FootprintId.StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase)) continue;   // only its wires are on the board (a battery beside it)
                if (design.FindPart(on.RefDes) is not { } part) continue;
                var body = ComponentGeometry(new WorldObject { Kind = WorldObjectKind.Component, PartId = part.PartId, PresetId = part.PresetId, Parameters = new Dictionary<string, string>(part.Parameters) });
                masses[on.RefDes] = Beside(body, on) is { } header ? header : body.Assumed && !body.Weighed ? 0.0008 : body.MassKg;   // (a part no one has weighed: under a gram, as most on a board)
            }

            return masses;
        }

        /// <summary>
        /// [kart-yani] A motor, a scanner or a breaker is far larger than the header it is wired to: it is beside the board and the header alone
        /// on it, 0.11 g a pin (a strip of 40 weighs 4.4 g). A board weighed its stepper motor's 280 g more. Null for a part that stands on its footprint.
        /// </summary>
        private static double? Beside(WorldBodyGeometry body, Pcb.BoardComponent on)
        {
            if (Pcb.FootprintLibrary.Get(on.FootprintId) is not { } fp) return null;
            double yard = (fp.CourtyardMaxX - fp.CourtyardMinX) * (fp.CourtyardMaxY - fp.CourtyardMinY) * 1e-6;
            return (body.Max.X - body.Min.X) * (body.Max.Y - body.Min.Y) > 3 * yard ? 0.11e-3 * fp.Pads.Count : (double?)null;
        }

        /// <summary>
        /// [cf-parca-boyutu] A through-hole or SMD package's body as it sits on a board (axial parts lying, radial ones
        /// standing), with its usual mass: the body a part's heat leaves through and is stored in. Sizes from the
        /// packages' drawings (JEDEC DO-35 / DO-41 / TO-92 / TO-220, EIA 0805 / 1206, a metal-film resistor's body by its
        /// rating, an aluminium electrolytic by its can); masses from distributors' unit weights. Null for a package not
        /// in the table, which keeps the stand-in.
        /// </summary>
        public static WorldBodyGeometry? PackageBody(string? footprint, string? partId = null)
        {
            string fp = (footprint ?? string.Empty).Trim().ToUpperInvariant();
            if (fp.Length == 0) return null;
            // the body's specific heat by what it is made of (J/kg·K): a resistor's or a diode's ceramic core under epoxy, an
            // epoxy moulding compound (a TO-220's copper tab raises it a little), a ceramic capacitor, an aluminium can with
            // its foil and electrolyte, a stainless sheath, silicone rubber, a Peltier's ceramic plates and bismuth telluride
            const double CeramicEpoxy = 850, Mould = 900, MouldTab = 650, Ceramic = 800, Electrolytic = 1300, Stainless = 500, Silicone = 1300, Tec = 600, Pbt = 1300;
            WorldBodyGeometry With(WorldBodyGeometry g, double c)
            {
                g.SpecificHeat = c;
                return g;
            }

            WorldBodyGeometry Axial(double length, double diameter, double grams, double c = CeramicEpoxy) => With(Box(length, diameter, diameter, grams / 1000), c);
            WorldBodyGeometry Standing(double x, double y, double h, double grams, double c = Mould) => With(Box(x, y, h, grams / 1000), c);
            switch (fp)
            {
                // metal-film resistors by rating: ¼ W, ½ W, 1 W, 2 W
                case "AXIAL-300":
                case "AXIAL-400": return Axial(0.0063, 0.0024, 0.25);
                case "AXIAL-500": return Axial(0.0090, 0.0032, 0.40);
                case "AXIAL-600": return Axial(0.0115, 0.0045, 0.70);
                case "AXIAL-800": return Axial(0.0150, 0.0050, 1.10);
                case "DO35": return Axial(0.0040, 0.0019, 0.13);
                case "DO41": return Axial(0.0052, 0.0027, 0.35);
                case "DO201": return Axial(0.0084, 0.0051, 1.10);   // [paket-isi] (1N5408, 1N5822: 1.08–1.1 g)
                case "R0603": return Standing(0.0016, 0.0008, 0.00045, 0.002, Ceramic);
                case "R0805": return Standing(0.0020, 0.00125, 0.0005, 0.005, Ceramic);
                case "R1206": return Standing(0.0032, 0.0016, 0.00055, 0.010, Ceramic);
                case "LED0805": return Standing(0.0020, 0.00125, 0.0008, 0.005, Ceramic);
                case "TO92": return Standing(0.0046, 0.0036, 0.0046, 0.20);
                case "TO126": return Standing(0.0078, 0.0027, 0.0110, 0.70, MouldTab);
                case "TO220": return Standing(0.0101, 0.0045, 0.0155, 2.00, MouldTab);   // body and tab standing, leads below the board line
                case "LED-5MM": return Standing(0.0058, 0.0058, 0.0086, 0.35);
                case "LED-3MM": return Standing(0.0038, 0.0038, 0.0053, 0.15);
                case "RADIAL-2.5": return partId == "capacitor" ? Standing(0.0050, 0.0025, 0.0050, 0.20, Ceramic) : null;   // a dipped ceramic
                // [cf-aktuator] a cartridge heater (stainless sheath), a silicone pad heater, a 40 × 40 mm Peltier module
                case "HEATER-CARTRIDGE-6X20": return Axial(0.020, 0.006, 4.5, Stainless);
                case "HEATER-PAD-50": return Standing(0.050, 0.050, 0.0015, 6.0, Silicone);
                case "TEC-40X40": return Standing(0.040, 0.040, 0.0039, 22.0, Tec);
                // [cf-aktuator] cased fans: a PBT frame and impeller round a small motor, square by size × depth
                // [cf-aktuator] a solenoid valve's body: its brass seat and coil in a 35 × 25 × 30 mm block
                case "VALVE-SOLENOID": return Standing(0.035, 0.025, 0.030, 60.0, 600);
                // [cf-manyetik] a box-frame solenoid standing on its back, its stop face up (16 × 10.2 × 8 mm, 8.5 g); round
                // holding electromagnets, their pole face up (Ø × height, steel)
                case "SOLENOID-B12": return Standing(0.0102, 0.008, 0.016, 8.5, 600);
                case "ELECTROMAGNET-20": return Standing(0.020, 0.020, 0.015, 30.0, 600);
                case "ELECTROMAGNET-25": return Standing(0.025, 0.025, 0.020, 60.0, 600);
                case var _ when fp.StartsWith("ELECTROMAGNET-", StringComparison.Ordinal) && double.TryParse(fp.Substring(14), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double across) && across > 0:
                    // any other size: its cup four fifths as high as it is wide, a steel and copper body of 6.3 g/cm³ with its potting
                    across *= 1e-3;
                    return Standing(across, across, 0.8 * across, Math.PI / 4 * across * across * 0.8 * across * 6.3e6, 600);
                // [cf-aktuator] a small pump: its motor and impeller in a 40 × 30 × 35 mm plastic housing
                case "PUMP": return Standing(0.040, 0.030, 0.035, 50.0, 1200);
                case "FAN-4010": return Standing(0.040, 0.040, 0.010, 9.0, Pbt);
                case "FAN-6015": return Standing(0.060, 0.060, 0.015, 25.0, Pbt);
                case "FAN-8025": return Standing(0.080, 0.080, 0.025, 55.0, Pbt);
                case "FAN-12025": return Standing(0.120, 0.120, 0.025, 130.0, Pbt);
            }

            if (fp.StartsWith("DIP-", StringComparison.Ordinal) && int.TryParse(fp.Substring(4), out int pins) && pins >= 4 && pins <= 64)
                return Standing((pins / 2) * 0.00254 + 0.0003, 0.0064, 0.0033, 0.075 * pins);   // 0.3" body (DIP-8 10.5 mm), about 75 mg a pin
            if (fp.StartsWith("IND-", StringComparison.Ordinal) && double.TryParse(fp.Substring(4).Split('-')[0], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double drum) && drum >= 3 && drum <= 40)
            {
                // [makara-govde] a ferrite drum wound full of copper under a shrunk sleeve, 12 mm high (Bourns RLB). An estimate from its shape: half its
                // cylinder ferrite (4.8 g/cm³), a sixth copper: 4.2 g/cm³, 3 g of one 8.7 mm across; 650 J/kgK of the two
                return Standing(drum / 1000, drum / 1000, 0.012, 4.2e-3 * Math.PI / 4 * drum * drum * 12, 650);
            }

            if (fp.StartsWith("CP-", StringComparison.Ordinal))
            {
                // an aluminium electrolytic standing on its leads: CP-<can Ø>-<pitch>; its usual height by diameter
                var parts = fp.Substring(3).Split('-');
                if (double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) && d >= 3 && d <= 40)
                {
                    double h = d <= 5 ? 11 : d <= 6.3 ? 11 : d <= 8 ? 12 : d <= 10 ? 16 : d <= 13 ? 21 : 2 * d;
                    double cm3 = Math.PI * d * d / 4 * h / 1000;
                    return Standing(d / 1000, d / 1000, h / 1000, 1.35 * cm3, Electrolytic);   // can, foil and electrolyte: about 1.35 g/cm³
                }
            }

            return null;
        }

        private static WorldBodyGeometry Box(double x, double y, double z, double mass) =>
            new WorldBodyGeometry { Min = new Vec3(-x / 2, -y / 2, 0), Max = new Vec3(x / 2, y / 2, z), MassKg = mass };

        private static WorldBodyGeometry BodyGeometry(WorldObject o)
        {
            // infill lightens a print only (walls and skins solid, as the part editor weighs it); a metal or wood body is solid
            // [kaucuk-agirlik] a rubber wheel is a tyre on a plastic rim: plastic's density; any other rubber body is rubber (a rubber box weighed as ABS)
            bool tyre = o.Shape == "wheel" && Analysis.Fem.StructuralMaterial.KeyOf(o.Material) == "KAUÇUK";
            double density = tyre ? MechatronicSystem.DensityOf("ABS") : MechatronicSystem.EffectiveDensity(o.Material, o.Infill);
            switch (o.Shape)
            {
                case "wheel":
                    return new WorldBodyGeometry
                    {
                        Min = new Vec3(-o.SizeX / 2, -o.SizeZ / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeZ / 2, o.SizeX),
                        Shape = "cylinder-y", MassKg = Math.Max(1e-9, Sandbox.WorldPhysics.BodyVolume(o) * density)
                    };
                case "cylinder":
                {
                    double volume = Sandbox.WorldPhysics.BodyVolume(o);   // [tube] a tube's own material, not a solid's
                    return new WorldBodyGeometry
                    {
                        Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeZ),
                        Shape = "cylinder-z", MassKg = Math.Max(1e-9, volume * density)
                    };
                }
                case "sphere":
                    return new WorldBodyGeometry
                    {
                        Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeX),
                        Shape = "sphere", MassKg = Math.Max(1e-9, Sandbox.WorldPhysics.BodyVolume(o) * density)
                    };
                case "wing":   // [kanat-govde] a wing's own solid: its dihedral, sweep and taper; a fin stands on its root, its span along z
                {
                    var bounds = Sandbox.WingShape.Mesh(o).Bounds;
                    return new WorldBodyGeometry { Min = bounds.Min, Max = bounds.Max, MassKg = Math.Max(1e-9, Sandbox.WingShape.Volume(o) * density) };
                }
                default:
                    return new WorldBodyGeometry
                    {
                        Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ),
                        MassKg = Math.Max(1e-9, WorldPhysics.MaterialVolume(o) * density)   // [shell] hollow bodies weigh their walls
                    };
            }
        }

        private WorldBodyGeometry ComponentGeometry(WorldObject o)
        {
            // [d9-11] a robot cell's parts are the bodies the app's models collide as (Sandbox/CellGeometry: the same numbers):
            // headless they were all the 30 × 20 × 12 mm stand-in, so the arm stacked its cartons through the pallet onto the
            // floor and nothing stopped at a fence
            if (Sandbox.CellGeometry.For(o) is { } cell) return cell;
            string part = (o.PartId ?? string.Empty).ToLowerInvariant();
            string preset = (o.PresetId ?? string.Empty).ToUpperInvariant();
            o.Parameters.TryGetValue("model", out var modelParam);
            string model = ((modelParam ?? string.Empty) + " " + preset).ToUpperInvariant();
            var def = o.PartId != null ? _library.Find(o.PartId) : null;
            if (part == "coil") return Sandbox.WorldPhysics.CoilGeometry(o);   // [em-induksiyon] hollow, standing on its end

            if (part == "dc-motor" || def?.Id == "dc-motor") return Weighing(MotorKg(model));   // its size and its shaft are its model's

            if (def?.Id == SensingParts.EncoderMotorId)
            {
                // [encoder] a JGA25-370 with its encoder board ~95 g, an N20 ~12 g; its size and its shaft are its model's
                return Weighing(model.Contains("JGA") || model.Contains("25") ? 0.095 : 0.012);
            }

            if (def?.Id == Design.MotionParts.StepperId)
            {
                // [stepper] NEMA 17 standing on its rear cap, its shaft up: 42.3 mm square, ~7 g per mm of body.
                var p = _library.ResolveParameters(def, o.PresetId != null ? _library.FindPreset(o.PresetId) : null, o.Parameters);
                double body = p.TryGetValue("length", out var ls) && double.TryParse(ls, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mm) && mm > 5 ? mm / 1000 : 0.040;
                return new WorldBodyGeometry
                {
                    Min = new Vec3(-0.02115, -0.02115, 0), Max = new Vec3(0.02115, 0.02115, body + 0.002), MassKg = 7.0 * body,
                    PortName = "shaft", PortPivot = new Vec3(0, 0, body + 0.024), PortAxis = Vec3.UnitZ
                };
            }

            if (part.Contains("servo") || def?.Id == "servo")   // MG996R 55 g, DS3218 60 g, MG90S 13.4 g, SG90 9 g
                return Weighing(model.Contains("DS3218") ? 0.060 : Sandbox.ServoLeads.Big(model) ? 0.055 : model.Contains("MG90") ? 0.0134 : 0.009);
            if (part.Contains("sr04") || part.Contains("ultrasonic") || preset.Contains("SR04")) return Weighing(0.009);

            string id = (o.PresetId ?? o.PartId ?? string.Empty).ToLowerInvariant();
            var resolved = def == null ? null : _library.ResolveParameters(def, o.PresetId != null ? _library.FindPreset(o.PresetId) : null, o.Parameters);
            if (resolved != null && def!.Symbol == SymbolKind.Battery)   // (a BAT54 diode is no battery)
            {
                var pack = Weighing(Sandbox.BatteryWeights.Kg(resolved));
                if (Sandbox.BatteryWeights.IsCoin(resolved)) pack.Shape = "cylinder-z";
                return pack;
            }

            if (def?.Id == "esc") return Weighing(0.008);   // [esc] 20 A ESC, shrink-wrapped
            if (AroundTheDesk(def?.Id, id) is { } desk) return desk;
            if (def?.Symbol == SymbolKind.Board)
            {
                if (id.Contains("nano")) return Weighing(0.007);
                if (id.Contains("mini")) return Weighing(0.004);
                if (id.Contains("mega")) return Weighing(0.037);
                if (id.Contains("esp32")) return Weighing(0.010);
                if (id.Contains("esp8266") || id.Contains("nodemcu")) return Weighing(0.009);
                if (id.Contains("pico")) return Weighing(0.003);
                if (def.Id == "flight-controller") return Weighing(0.003);   // a brushed F3's bare board; it weighed an Uno's 25 g, half a small drone
                if (id.Contains("bluepill")) return Weighing(0.008);
                if (id.Contains("nucleo")) return Weighing(0.046);
                return Weighing(0.025);
            }
            // [cf-parca-boyutu] a part with a known package gets that package's body and mass, not the 30 × 20 × 12 mm stand-in
            if (resolved != null && def != null)
            {
                if (PackageBody(Design.PartHeat.BodyKey(def, resolved), def.Id) is { } package) return package;
            }

            var standIn = Weighing(0.01);
            standIn.Assumed = true;   // [badges] no package of its own: its size is its model's where the app has one, its heat its datasheet's
            if (Sandbox.PartWeights.Of(o) is double weight)
            {
                (standIn.MassKg, standIn.Weighed) = (weight, true);
                if (def != null && Sandbox.PartWeights.OnItsBoard(def)) standIn.SpecificHeat = 900;   // [modul-isi] a small board with its chips: glass and epoxy, copper, silicon
            }

            return standIn;
        }

        /// <summary>A part whose size is its model's (<see cref="AsDrawn"/>) and whose weight is this (kg).</summary>
        private static WorldBodyGeometry Weighing(double kg) => new WorldBodyGeometry { Min = Vec3.Zero, Max = Vec3.Zero, MassKg = kg };

        /// <summary>
        /// A DC motor's weight by its name (kg), from its makers' and sellers' sheets: outrunners 2212 50 g and 2204 28 g, a Ø25 mm
        /// gear motor 93 g, an N20 10 g, an FA-130 17 g, a yellow gear motor 30 g, coreless 8520 and 0720 cans 5 and 3 g. All but
        /// the first two and the coreless ones weighed 30 g.
        /// </summary>
        private static double MotorKg(string model)
        {
            bool Is(string name) => model.Contains(name);
            if (Is("2212")) return 0.050;
            if (Is("KV") || Is("BRUSHLESS") || Is("2204") || Is("2306")) return 0.028;
            if (Is("0720")) return 0.003;
            if (Is("8520")) return 0.005;
            if (Is("25GA") || Is("JGA") || Is("370")) return 0.093;
            if (Is("N20")) return 0.010;
            return Is("130") ? 0.017 : 0.030;
        }

        /// <summary>
        /// [ekransiz-govde] What a board talks to from beside it, as large as the app's models are and with the weight such a thing
        /// has: a controller, a laptop, a router and a remote were all 30 × 20 × 12 mm and 10 g.
        /// </summary>
        private static WorldBodyGeometry? AroundTheDesk(string? part, string id)
        {
            static WorldBodyGeometry Around(double x0, double y0, double x1, double y1, double z, double mass) =>
                new WorldBodyGeometry { Min = new Vec3(x0, y0, 0) * 1e-3, Max = new Vec3(x1, y1, z) * 1e-3, MassKg = mass };
            return part switch
            {
                // a DualSense weighs 280 g, a DualShock 4 210 g, an Xbox controller 287 g with its cells
                Design.WirelessParts.GamepadId => Around(-75, -52, 75, 32, 38.4, id.Contains("shock") ? 0.210 : id.Contains("xbox") ? 0.287 : 0.280),
                Design.WirelessParts.UsbHostId => Around(-150, -102.5, 151.5, 156, 215, 1.4),   // a 13" laptop, its screen up and leaning back
                Design.WirelessParts.RouterId => Around(-90, -60, 90, 65, 180, 0.30),
                Design.WirelessParts.NetServerId => Around(-110, -82, 110, 82, 48, 1.5),
                Design.WirelessParts.BeaconId => Around(-15, -15, 15, 15, 7, 0.009),
                Design.WirelessParts.IrRemoteId => Around(-70, -20, 73, 20, 20, 0.060),
                _ => null
            };
        }

        /// <summary>
        /// [govde-uretici] The part as its own model has it (<see cref="Models3D.ModelBody"/>): its body's hull, the shaft, horn or
        /// knob that turns and what a sonar looks out of. What is known here is what the model does not say: its weight and the
        /// package its heat goes out of. The sizes were
        /// written here beside the models', and a part whose parameters made it another size (a lead-acid battery, a 20 × 4
        /// display, a 12 cm fan) kept the size and the weight of the one the library starts with.
        /// </summary>
        private WorldBodyGeometry AsDrawn(WorldObject o, WorldBodyGeometry g)
        {
            if (Models3D.ModelBody.Of(o, _library) is not { } model)
            {
                if (g.Assumed) g.SpecificHeat = double.NaN;   // [modul-isi] (a board of no known size)
                if ((g.Max - g.Min).Length <= 0) (g.Min, g.Max) = (new Vec3(-0.015, -0.01, 0), new Vec3(0.015, 0.01, 0.012));   // no size known: a plain block
                return g;
            }

            (g.PortName, g.PortPivot, g.PortAxis) = model.Port is { } port ? port : (null, Vec3.Zero, Vec3.UnitZ);
            (g.SensorOrigin, g.SensorAxis) = model.Sensor is { } face ? (face.Origin, face.Axis) : ((Vec3?)null, Vec3.UnitX);
            var size = g.Max - g.Min;
            bool machine = Design.CellParts.IsCellPart(o.PartId);   // [hucre-model] a machine's weight at each size is its data sheet's (CellParts.MassOf)
            if (size.Length > 0 && g.HeatSize == null && !machine)
            {
                // a leaded part's heat leaves through its package alone, turned the way its model lies
                double ax = model.Max.X - model.Min.X, ay = model.Max.Y - model.Min.Y;
                g.HeatSize = (ax - ay) * (size.X - size.Y) < 0 ? new Vec3(size.Y, size.X, size.Z) : size;
            }

            if (!machine && Grown(o, g, model) is { } from)
            {
                g.MassKg *= model.Volume / from.Volume;
                if (g.HeatSize is { } h)
                    g.HeatSize = new Vec3(h.X * model.Package.X / from.Package.X, h.Y * model.Package.Y / from.Package.Y, h.Z * model.Package.Z / from.Package.Z);
            }

            (g.Min, g.Max) = (model.Min, model.Max);
            if (g.Shape == "box" && model.Hull != null) (g.Shape, g.Hull) = ("hull", model.Hull.ToList());
            return g;
        }

        /// <summary>
        /// The part as it comes, when the object's own parameters gave it another size and what is known here did not follow (its
        /// weight is still that of the part as it comes): the same stuff, more or less of it.
        /// </summary>
        private Models3D.ModelBody? Grown(WorldObject o, WorldBodyGeometry g, Models3D.ModelBody model)
        {
            if (o.Parameters.Count == 0) return null;
            var plain = new WorldObject { Id = o.Id, Kind = o.Kind, PartId = o.PartId, PresetId = o.PresetId };
            if (Models3D.ModelBody.Of(plain, _library) is not { Volume: > 0 } from || Math.Abs(model.Volume / from.Volume - 1) < 0.05) return null;
            return Math.Abs(ComponentGeometry(plain).MassKg - g.MassKg) < 1e-9 ? from : null;
        }

        /// <summary>
        /// A cable's length: plugged in (<see cref="Pins"/>), from its plugs' span as the app lays it (a little slack, or a tied
        /// run's few millimetres); otherwise from the distance between its objects.
        /// </summary>
        public double CableLength(WorldCable cable)
        {
            var a = _world.Find(cable.A.ObjectId);
            var b = _world.Find(cable.B.ObjectId);
            if (a == null || b == null) return 0.2;
            if (!Pins) return Math.Max(0.03, (a.Pose.Position - b.Pose.Position).Length * 1.25 + 0.05);
            return LengthBetween(cable, a, PinPlace(a, cable.A.Pin), b, PinPlace(b, cable.B.Pin));
        }

        /// <summary>What a cable with no length of its own gets from the distance between its plugs (each in its object's frame).</summary>
        internal static double LengthBetween(WorldCable cable, WorldObject a, Vec3 plugA, WorldObject b, Vec3 plugB)
        {
            double span = (a.Pose.ToWorld(plugA) - b.Pose.ToWorld(plugB)).Length;
            return cable.Tied ? CableRope.TiedLength(span) : CableRope.DefaultLength(span);
        }
    }

    /// <summary>
    /// Geometry captured from the app (its 3D models) and stored next to a world as
    /// "name.rwworld.geometry.json", so a headless run on any OS uses exactly the app's bodies.
    /// </summary>
    public sealed class BakedGeometry : IWorldGeometry
    {
        private readonly Dictionary<string, WorldBodyGeometry> _bodies = new Dictionary<string, WorldBodyGeometry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, double> _cables = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly IWorldGeometry _fallback;

        private BakedGeometry(IWorldGeometry fallback)
        {
            _fallback = fallback;
        }

        public const string Suffix = ".geometry.json";

        public WorldBodyGeometry GeometryOf(WorldObject o)
        {
            if (!_bodies.TryGetValue(o.Id, out var g) || Changed(o)) return _fallback.GeometryOf(o);
            var copy = new WorldBodyGeometry
            {
                Min = g.Min, Max = g.Max, MassKg = g.MassKg, Shape = g.Shape, PortName = g.PortName, PortPivot = g.PortPivot, PortAxis = g.PortAxis,
                SensorOrigin = g.SensorOrigin, SensorAxis = g.SensorAxis, Hull = g.Hull, HeatSize = g.HeatSize, SpecificHeat = g.SpecificHeat, Assumed = g.Assumed, Weighed = g.Weighed
            };
            if (copy.Shape == "mesh")
            {
                // Meshes are not stored twice: rebuilt from the world's own embedded mesh like the app does.
                var mesh = _fallback.GeometryOf(o);
                if (mesh.Mesh != null) copy.Mesh = mesh.Mesh;
                else copy.Shape = "box";
            }

            return copy;
        }

        public double CableLength(WorldCable cable)
        {
            if (!_cables.TryGetValue(cable.Id, out var l)) return _fallback.CableLength(cable);
            if (!_pins.TryGetValue(cable.Id, out var p) || Moved(cable.A) == null && Moved(cable.B) == null) return l;
            var world = ((ApproximateGeometry)_fallback).World;
            return world.Find(cable.A.ObjectId) is { } a && world.Find(cable.B.ObjectId) is { } b
                ? ApproximateGeometry.LengthBetween(cable, a, Moved(cable.A) ?? p.A, b, Moved(cable.B) ?? p.B) : l;
        }

        private readonly Dictionary<string, CablePins> _pins = new Dictionary<string, CablePins>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[route] The cable's plug positions as the app's models place them, when the file has them.</summary>
        public CablePins? PinsOf(WorldCable cable) => !_pins.TryGetValue(cable.Id, out var p) ? (CablePins?)null : new CablePins(Moved(cable.A) ?? p.A, Moved(cable.B) ?? p.B);

        /// <summary>[bayat-govde] What each object was when the file was made: its own key, its parameters and, on a board, its design's.</summary>
        private readonly Dictionary<string, (string Key, Dictionary<string, string> Parameters, string? Design)> _made =
            new Dictionary<string, (string, Dictionary<string, string>, string?)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [bayat-govde] Whether the object has another body now than when the file was made: another size, shape or part, a
        /// parameter its body goes by (a compressor's tank, not a resistor's value) or another layout of its board. It gets the
        /// core's body then; a file kept quietly giving the old one, and of a parameter or a design it did not even say that
        /// it was old. False for a file from before this was kept.
        /// </summary>
        public bool Changed(WorldObject o)
        {
            if (!Edited(o, out var made)) return false;
            return made.Key != ObjectKey(o) || Redesigned(o, made.Design) || !Same(_fallback.GeometryOf(Then(o, made.Parameters)), _fallback.GeometryOf(o));
        }

        /// <summary>The object with the parameters it had when the file was made.</summary>
        private static WorldObject Then(WorldObject o, Dictionary<string, string> parameters)
        {
            var was = o.Clone();
            was.Parameters = new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase);
            return was;
        }

        /// <summary>Whether anything of the object that its body or its plugs may go by was edited since.</summary>
        private bool Edited(WorldObject o, out (string Key, Dictionary<string, string> Parameters, string? Design) made)
        {
            if (!_made.TryGetValue(o.Id, out made)) return false;
            var then = made.Parameters;
            return made.Key != ObjectKey(o) || Redesigned(o, made.Design) || then.Count != o.Parameters.Count || o.Parameters.Any(p => !then.TryGetValue(p.Key, out var v) || v != p.Value);
        }

        /// <summary>Where the core puts a cable's end when an edit of its object moved it; null while the file's place still holds.</summary>
        private Vec3? Moved(CableEnd end)
        {
            if (!(_fallback is ApproximateGeometry core) || core.World.Find(end.ObjectId) is not { } o || !Edited(o, out var made)) return null;
            var now = core.PinPlace(o, end.Pin);
            return Changed(o) || (core.PinPlace(Then(o, made.Parameters), end.Pin) - now).Length > 1e-6 ? now : (Vec3?)null;
        }

        private static bool Same(WorldBodyGeometry a, WorldBodyGeometry b)
        {
            const double near = 1e-6;
            if (a.Shape != b.Shape || (a.Min - b.Min).Length > near || (a.Max - b.Max).Length > near || (a.PortPivot - b.PortPivot).Length > near) return false;
            if (Math.Abs(a.MassKg - b.MassKg) > 1e-6 * Math.Max(a.MassKg, b.MassKg) || a.PortName != b.PortName || a.Hull?.Count != b.Hull?.Count) return false;
            return a.Hull == null || a.Hull.Zip(b.Hull!, (p, q) => (p - q).Length).All(d => d <= near);
        }

        /// <summary>An object's identity, part, shape, size, model and material (not its weight: the run takes that from the object).</summary>
        private static string ObjectKey(WorldObject o) => Short(Line(o, false));

        /// <summary>Whether a board's design is another one now (a design that is not at hand tells nothing).</summary>
        private bool Redesigned(WorldObject o, string? made) => _fallback is ApproximateGeometry core && DesignKey(core.World, o) is { } now && now != made;

        /// <summary>What a design's board takes its body from: its outline and its parts' places as laid out, and which parts they are.</summary>
        private static string? DesignKey(WorldDocument world, WorldObject o)
        {
            if (o.Kind != WorldObjectKind.Board || world.CircuitOf(o) is not { } design) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            foreach (var p in design.Parts.OrderBy(p => p.RefDes, StringComparer.Ordinal)) sb.Append(p.RefDes).Append('|').Append(p.PartId).Append('|').Append(p.PresetId).Append('\n');
            if (design.Board is { } board)
            {
                sb.Append(board.Width.ToString("R", inv)).Append('|').Append(board.Height.ToString("R", inv)).Append('|').Append(board.CornerRadius.ToString("R", inv)).Append('\n');
                foreach (var p in board.OutlinePolygon(0.02)) sb.Append(p.X.ToString("F4", inv)).Append(' ').Append(p.Y.ToString("F4", inv)).Append(' ');
                foreach (var on in board.Components.OrderBy(c => c.RefDes, StringComparer.Ordinal))
                    sb.Append('\n').Append(on.RefDes).Append('|').Append(on.FootprintId).Append('|').Append(on.X.ToString("R", inv)).Append('|').Append(on.Y.ToString("R", inv)).Append('|').Append(on.Rotation).Append('|').Append(on.Side);
            }

            return Short(sb.ToString());
        }

        private static string Short(string text)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text));
            return string.Concat(hash.Take(8).Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static string Line(WorldObject o, bool weight)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return $"{o.Id}|{o.Kind}|{o.PartId}|{o.PresetId}|{o.DesignId}|{o.Shape}|{o.SizeX.ToString("R", inv)}|{o.SizeY.ToString("R", inv)}|{o.SizeZ.ToString("R", inv)}|" +
                   $"{o.MeshName}|{o.ModelSource}|{o.Link}|{o.MirroredLeads}|{(weight ? o.MassKg?.ToString("R", inv) : null)}|{o.Material}\n";
        }

        /// <summary>[h11] The key of the world the file was made from (null in a file from before keys).</summary>
        public string? WorldKey { get; private set; }

        /// <summary>
        /// [h11] What the geometry of a world depends on, as a short key: each object's identity, part, shape, size and
        /// model, and each cable's ends and length (not where things stand, their names or colours). A file made from
        /// another state of the world says so when it is loaded, rather than quietly giving old shapes and plugs.
        /// </summary>
        public static string KeyOf(WorldDocument world)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            foreach (var o in world.Objects.OrderBy(o => o.Id, StringComparer.Ordinal)) sb.Append(Line(o, true));
            foreach (var c in world.Cables.OrderBy(c => c.Id, StringComparer.Ordinal))
                sb.Append(c.Id).Append('|').Append(c.A.ObjectId).Append('.').Append(c.A.Pin).Append('|').Append(c.B.ObjectId).Append('.').Append(c.B.Pin).Append('|')
                  .Append(c.Length.ToString("R", inv)).Append('|').Append(c.Awg.ToString("R", inv)).Append('\n');
            return Short(sb.ToString());
        }

        /// <summary>Writes every object's geometry and cable length of <paramref name="world"/> as JSON.</summary>
        public static string Export(WorldDocument world, IWorldGeometry geometry)
        {
            var objects = new JsonObject();
            foreach (var o in world.Objects)
            {
                var g = geometry.GeometryOf(o);
                var j = new JsonObject { ["shape"] = g.Shape, ["min"] = J.VExact(g.Min), ["max"] = J.VExact(g.Max), ["mass"] = J.Exact(g.MassKg), ["key"] = ObjectKey(o) };
                if (o.Parameters.Count > 0)
                {
                    var p = new JsonObject();
                    foreach (var kv in o.Parameters.OrderBy(kv => kv.Key, StringComparer.Ordinal)) p[kv.Key] = kv.Value;
                    j["parameters"] = p;
                }

                if (DesignKey(world, o) is { } design) j["design"] = design;
                if (g.PortName != null)
                {
                    j["port"] = g.PortName;
                    j["port_pivot"] = J.VExact(g.PortPivot);
                    j["port_axis"] = J.VExact(g.PortAxis);
                }

                if (g.SensorOrigin is { } so)
                {
                    j["sensor_origin"] = J.VExact(so);
                    j["sensor_axis"] = J.VExact(g.SensorAxis);
                }

                // [govde-zarf] what its heat goes by: a file without them is an older one, and has its parts' from the core
                if (g.HeatSize is { } package) j["heat_size"] = J.VExact(package);
                if (!double.IsNaN(g.SpecificHeat)) j["specific_heat"] = J.Exact(g.SpecificHeat);
                if (g.Assumed) j["assumed"] = true;
                if (g.Weighed) j["weighed"] = true;
                if (g.Shape == "hull" && g.Hull != null)
                {
                    var hull = new JsonArray();
                    foreach (var p in g.Hull) hull.Add(J.VExact(p));
                    j["hull"] = hull;
                }

                objects[o.Id] = j;
            }

            var cables = new JsonObject();
            var pins = new JsonObject();
            foreach (var c in world.Cables)
            {
                cables[c.Id] = J.Exact(c.Length > 0 ? c.Length : geometry.CableLength(c));
                if (geometry.PinsOf(c) is { } p) pins[c.Id] = new JsonObject { ["a"] = J.VExact(p.A), ["b"] = J.VExact(p.B) };
            }

            var root = new JsonObject { ["format"] = "robotwin.world-geometry", ["version"] = 2, ["title"] = world.Title, ["world"] = KeyOf(world), ["objects"] = objects, ["cables"] = cables };
            if (pins.Count > 0) root["pins"] = pins;
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        public static BakedGeometry Parse(string json, IWorldGeometry fallback)
        {
            var baked = new BakedGeometry(fallback);
            var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("geometry json");
            baked.WorldKey = root["world"] is JsonValue key && key.TryGetValue(out string? k) ? k : null;
            if (root["objects"] is JsonObject objects)
            {
                foreach (var kv in objects)
                {
                    if (!(kv.Value is JsonObject o)) continue;
                    var g = new WorldBodyGeometry
                    {
                        Shape = J.Str(o, "shape") ?? "box",
                        Min = J.Vec(o, "min") ?? new Vec3(-0.01, -0.01, 0),
                        Max = J.Vec(o, "max") ?? new Vec3(0.01, 0.01, 0.01),
                        MassKg = J.Num(o, "mass", 0, 1e12) ?? 0.01,
                        PortName = J.Str(o, "port"),
                        PortPivot = J.Vec(o, "port_pivot") ?? Vec3.Zero,
                        PortAxis = J.Vec(o, "port_axis") ?? Vec3.UnitZ,
                        SensorOrigin = J.Vec(o, "sensor_origin"),
                        SensorAxis = J.Vec(o, "sensor_axis") ?? Vec3.UnitX
                    };
                    if ((J.Int(root, "version") ?? 1) >= 2)
                    {
                        g.HeatSize = J.Vec(o, "heat_size");
                        g.SpecificHeat = J.Num(o, "specific_heat", 0, 1e9) ?? double.NaN;
                        g.Assumed = o["assumed"] is JsonValue assumed && assumed.TryGetValue(out bool isAssumed) && isAssumed;
                        g.Weighed = o["weighed"] is JsonValue weighed && weighed.TryGetValue(out bool isWeighed) && isWeighed;
                    }

                    if (o["hull"] is JsonArray hull)
                    {
                        g.Hull = new List<Vec3>(hull.Count);
                        foreach (var p in hull)
                        {
                            if (p is JsonArray a && a.Count >= 3 && J.TryNumber(a[0], out double x) && J.TryNumber(a[1], out double y) && J.TryNumber(a[2], out double z))
                                g.Hull.Add(new Vec3(x, y, z));
                        }
                    }

                    baked._bodies[kv.Key] = g;
                    if (J.Str(o, "key") is { } made)
                    {
                        var then = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (o["parameters"] is JsonObject given)
                            foreach (var p in given)
                                if (p.Value is JsonValue v && v.TryGetValue(out string? text) && text != null) then[p.Key] = text;
                        baked._made[kv.Key] = (made, then, J.Str(o, "design"));
                    }
                }
            }

            if (root["cables"] is JsonObject cables)
            {
                foreach (var kv in cables)
                {
                    if (J.TryNumber(kv.Value, out double len)) baked._cables[kv.Key] = len;
                }
            }

            if (root["pins"] is JsonObject pinMap)
            {
                foreach (var kv in pinMap)
                {
                    if (kv.Value is JsonObject pin && J.Vec(pin, "a") is { } a && J.Vec(pin, "b") is { } b) baked._pins[kv.Key] = new CablePins(a, b);
                }
            }

            return baked;
        }

        /// <summary>The baked geometry stored beside a world file, or null.</summary>
        public static BakedGeometry? TryLoadBeside(string worldPath, IWorldGeometry fallback)
        {
            string path = worldPath + Suffix;
            return File.Exists(path) ? Parse(File.ReadAllText(path), fallback) : null;
        }
    }
}
