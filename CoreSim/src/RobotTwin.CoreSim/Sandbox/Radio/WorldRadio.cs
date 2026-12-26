using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// Builds the radio environment of a world: an ESP32 node per ESP32 board, controllers,
    /// routers, beacons, IR remotes / IR LEDs / IR receivers, and the world's obstacles and
    /// bodies as attenuators. Positions are read live from the objects' poses.
    /// </summary>
    public static class WorldRadio
    {
        private static readonly byte[] EspressifOui = { 0x24, 0x0A, 0xC4 };
        private static readonly byte[] SonyOui = { 0xA0, 0xAB, 0x51 };
        private static readonly byte[] MicrosoftOui = { 0x98, 0x7A, 0x14 };
        private static readonly byte[] RouterOui = { 0x5C, 0x49, 0x79 };

        /// <summary>Deterministic MAC for an object (vendor prefix + hash of the id); the last byte is a multiple of 4 so ESP32 +1/+2 stay inside.</summary>
        public static byte[] MacFor(string objectId, byte[] oui)
        {
            ulong h = RadioRandom.Hash("mac:" + objectId);
            return new[] { oui[0], oui[1], oui[2], (byte)(h >> 8), (byte)(h >> 16), (byte)((h >> 24) & 0xFC) };
        }

        public static bool IsEsp32(PartDefinition def) => def.Id.StartsWith("esp32", StringComparison.OrdinalIgnoreCase);

        private static double Num(IReadOnlyDictionary<string, string> p, string key, double fallback) =>
            p.TryGetValue(key, out var v) ? SiValue.Parse(v, fallback) : fallback;

        private static string Text(IReadOnlyDictionary<string, string> p, string key, string fallback = "") =>
            p.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

        /// <summary>Antenna/aperture position of an object: its pose plus a small height.</summary>
        public static Func<Vec3> PositionOf(WorldObject o, double up = 0.01) => () => o.Pose.Position + new Vec3(0, 0, up);

        /// <summary>A local direction of an object in world coordinates.</summary>
        public static Func<Vec3> Axis(WorldObject o, Vec3 local) => () => o.Pose.Orientation.Rotate(local).Normalized();

        /// <summary>
        /// [shared] How much a body shadows a 2.4 GHz ray through it (dB), from the material the physics gives it (its Turkish
        /// or English name alike): metal blocks it, carbon fibre conducts, concrete and water absorb, wood and plastics barely.
        /// </summary>
        public static double RadioLossDb(WorldObject o)
        {
            if (WorldPhysics.IsLiquid(o)) return 20.0;   // water absorbs 2.4 GHz within centimetres
            double loss = Mechanics.Materials.Canonical(o.Material) switch
            {
                "steel" or "aluminium" or "brass" or "zinc" or "copper" or "lead" or "invar" => 20.0,   // [shared] every metal of the material list
                "carbon" => 12.0,
                "concrete" or "asphalt" => 12.0,
                "wood" or "mdf" or "tile" => 4.0,
                "paper" or "foam" or "balsa" => 1.0,   // balsa: a wood of 160 kg/m³, mostly air (ε_r ≈ 1.3), as light as a foam to the waves
                _ => 2.0,
            };

            // A propeller's outline is its disc, but its blades cover only their share of it (the expanded area ratio; an air
            // screw's blade about 6 % of the disc): the field through the disc is 1 − σ·(1 − τ), τ a blade's own transmission.
            // As a solid disc an 8" prop beside a flight board took 1–3 dB off its link.
            if (ReadyParts.Of(o) is { Kind: ReadyPartKind.Propeller } prop)
            {
                double share = Math.Min(1, prop.AreaRatio > 0 ? prop.AreaRatio : 0.064 * Math.Max(1, prop.Blades));
                double through = 1 - share * (1 - Math.Pow(10, -loss / 20));
                loss = -20 * Math.Log10(Math.Max(1e-6, through));
            }

            return loss;
        }

        /// <summary>
        /// Builds the medium. <paramref name="simulator"/> (optional) lets IR LEDs sample their
        /// drive; <paramref name="position"/> overrides object positions (live 3D poses), <paramref name="orientation"/> their
        /// turn: a moving body then shadows the radios where it is now. [e-radyo-engel] With <paramref name="physics"/> a model's
        /// body shadows with each of its convex pieces (a hollow or L-shaped part lets the wave through its gaps), not its box.
        /// </summary>
        public static RadioMedium Build(WorldDocument world, WorldCircuit? circuit, PartLibrary library, Func<WorldObject, Vec3>? position = null, Func<WorldObject, Quat>? orientation = null,
            WorldPhysics? physics = null, double? clock = null)
        {
            var m = new RadioMedium();
            m.Propagation.Seed = RadioRandom.Hash("world:" + world.Title) ^ 0x5EED;
            Func<Vec3> Pos(WorldObject o, double up) => position == null ? PositionOf(o, up) : () => position(o) + new Vec3(0, 0, up);

            // ---- environment: obstacles (wood/plaster ≈ 5 dB) and bodies (metal ≈ 20 dB)
            var env = world.Environment;
            if (env.HasWalls)
            {
                m.Propagation.ArenaHalfWidth = Math.Max(0.25, env.Width / 2);
                m.Propagation.ArenaHalfDepth = Math.Max(0.25, env.Depth / 2);
            }

            foreach (var ob in env.Obstacles)
            {
                m.Propagation.Obstacles.Add(new RadioObstacle(new Vec3(ob.X, ob.Y, ob.Height / 2), new Vec3(ob.SizeX / 2, ob.SizeY / 2, ob.Height / 2), 0, 5.0, true, "engel"));
            }

            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model))   // [e-radyo-engel] an imported model shadows too (before, not at all)
            {
                double loss = RadioLossDb(o);   // [shared] "steel" shadowed as plastic (2 dB) while "çelik" blocked 20
                // [e-radyo-engel] a model split into convex pieces: each piece its own box, where the body is now; an imported
                // model the physics has not split, the box round its own surface
                void Piece(Vec3 centre, Vec3 half, Quat turn)
                {
                    var piece = new RadioObstacle(o.Pose.Position + o.Pose.Orientation.Rotate(centre), half, o.Pose.Orientation * turn, loss, true, o.Name);
                    if (position == null || o.IsStatic)
                    {
                        m.Propagation.Obstacles.Add(piece);
                        return;
                    }

                    var owner = o;
                    m.AddMovingObstacle(piece, () =>
                    {
                        var q = orientation?.Invoke(owner) ?? owner.Pose.Orientation;
                        return (position(owner) + q.Rotate(centre), q * turn);
                    });
                }

                if (physics?.ConvexPieces(o.Id) is { Count: > 0 } pieces)
                {
                    foreach (var (centre, half, turn) in pieces) Piece(centre, half, turn);
                    continue;
                }

                if (o.Kind == WorldObjectKind.Model)
                {
                    if (o.Mesh == null) continue;
                    var bounds = MeshModel.FromEmbedded(o.Mesh).Bounds;
                    if ((bounds.Max - bounds.Min).Length < 0.002) continue;
                    Piece((bounds.Min + bounds.Max) * 0.5, (bounds.Max - bounds.Min) * 0.5, Quat.Identity);
                    continue;
                }

                double sx = o.SizeX, sy = o.Shape == "wheel" || o.Shape == "cylinder" || o.Shape == "sphere" ? o.SizeX : o.SizeY;
                double sz = o.Shape == "wheel" || o.Shape == "sphere" ? o.SizeX : o.SizeZ;
                // [e-radyo-engel] a small part shadows little, by its own size beside the 12 cm wave (the diffraction gives it);
                // a speck under 2 mm is left out
                if (Math.Max(sx, Math.Max(sy, sz)) < 0.002) continue;
                var shape = o.Shape == "sphere" ? RadioObstacleShape.Sphere : o.Shape == "cylinder" ? RadioObstacleShape.Cylinder : RadioObstacleShape.Box;
                var box = new RadioObstacle(o.Pose.Position + new Vec3(0, 0, sz / 2), new Vec3(sx / 2, sy / 2, sz / 2), o.Pose.Yaw * Math.PI / 180, loss, true, o.Name, shape);
                if (position == null || o.IsStatic)
                {
                    m.Propagation.Obstacles.Add(box);
                    continue;
                }

                // [shared] a moving body (a robot's metal chassis, a door, a vehicle, a box tumbling) shadows the radios where the
                // physics has it now, turned as it is turned
                var body = o;
                double up = sz / 2;
                m.AddMovingObstacle(box, () =>
                {
                    var q = orientation?.Invoke(body) ?? body.Pose.Orientation;
                    return (position(body) + q.Rotate(new Vec3(0, 0, up)), q);
                });
            }

            // ---- ESP32 boards (free-standing or on designed boards)
            if (circuit != null)
            {
                foreach (var prog in circuit.Programmables.Where(p => IsEsp32(p.Definition) || Rp2040Parts.IsPicoW(p.Definition.Id)))
                {
                    var o = world.Find(prog.ObjectId);
                    if (o == null) continue;
                    string id = prog.ObjectId + (o.Kind == WorldObjectKind.Board ? "/" + prog.InnerRefDes : string.Empty);
                    // [pico-w] a Pico W's CYW43439 on the same medium, under Raspberry Pi's address block
                    bool picoW = Rp2040Parts.IsPicoW(prog.Definition.Id);
                    var oui = picoW ? new byte[] { 0x28, 0xCD, 0xC1 } : EspressifOui;
                    var node = m.Add(new Esp32RadioNode(id, o.Name + (o.Kind == WorldObjectKind.Board ? " " + prog.InnerRefDes : string.Empty), MacFor(id, oui),
                        picoW ? RadioNodeKind.PicoW : RadioNodeKind.Esp32));
                    node.Position = Pos(o, 0.012);
                    node.IsOn = () => false;   // switched on when its co-simulation attaches
                }
            }

            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId != null))
            {
                var def = library.Find(o.PartId!);
                if (def == null) continue;
                var preset = o.PresetId != null ? library.FindPreset(o.PresetId) : null;
                var p = library.ResolveParameters(def, preset, o.Parameters);
                switch (def.Id)
                {
                    case WirelessParts.GamepadId:
                    {
                        string model = Text(p, "model", "DualSense");
                        var kind = model.Contains("DualShock") ? GamepadModel.DualShock4 : model.Contains("Xbox") ? GamepadModel.Xbox : GamepadModel.DualSense;
                        var pad = m.Add(new GamepadNode(o.Id, o.Name, MacFor(o.Id, kind == GamepadModel.Xbox ? MicrosoftOui : SonyOui), kind));
                        pad.Position = Pos(o, 0.02);
                        pad.TxPowerDbm = Num(p, "txpower", 4.0);
                        pad.PoweredOn = !string.Equals(Text(p, "power", "true"), "false", StringComparison.OrdinalIgnoreCase);
                        string paired = Text(p, "pairedWith");
                        if (paired.Length > 0)
                        {
                            var host = m.Nodes.OfType<Esp32RadioNode>().FirstOrDefault(n => string.Equals(n.Id, paired, StringComparison.OrdinalIgnoreCase) || n.Id.StartsWith(paired + "/", StringComparison.OrdinalIgnoreCase));
                            if (host != null) pad.BondedHost = host.BluetoothMacText;
                        }

                        break;
                    }

                    case WirelessParts.RouterId:
                    {
                        var net = new WifiNetwork
                        {
                            Ssid = Text(p, "ssid", "RoboTwin-Ev"),
                            Password = p.TryGetValue("password", out var pw) ? pw : string.Empty,
                            Channel = (int)Num(p, "channel", 6),
                            Gateway = RadioMedium.Ip(192, 168, 1, 1),
                            NextHost = 100
                        };
                        var ap = m.Add(new AccessPointNode(o.Id, o.Name, MacFor(o.Id, RouterOui), net));
                        ap.Position = Pos(o, 0.12);
                        ap.TxPowerDbm = Num(p, "txpower", 20.0);
                        break;
                    }

                    case WirelessParts.NetServerId:   // [netsrv] Sandbox/Radio/NetServer.cs
                    {
                        bool On(string key) => !string.Equals(Text(p, key, "açık"), "kapalı", StringComparison.OrdinalIgnoreCase);
                        uint ip = m.ResolveName(Text(p, "ip", "10.0.0.1"));
                        var srv = new NetServer(o.Id, o.Name, ip != 0 ? ip : RadioMedium.Ip(10, 0, 0, 1))
                        {
                            AnyName = On("any_name"), Mqtt = On("mqtt"), Http = On("http"), Ntp = On("ntp"), Tls = On("tls"),
                            HttpBody = Text(p, "http_body", "Merhaba RobotWin"),
                            Latency = Math.Max(0, Num(p, "latency", 0.01)),
                            EpochAtStart = clock ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
                        };
                        string host = Text(p, "hostname", "sunucu.robotwin");
                        if (host.Length > 0) srv.Hostnames.Add(host);
                        if (o.Parameters.TryGetValue(NetServer.IdentityKey, out var identity) && !string.IsNullOrWhiteSpace(identity)) srv.Identity = identity;
                        m.AddServer(srv);
                        break;
                    }

                    case WirelessParts.BeaconId:
                    {
                        var b = m.Add(new BeaconNode(o.Id, o.Name, MacFor(o.Id, new byte[] { 0xC0, 0x4B, 0x24 })));
                        b.Position = Pos(o, 0.005);
                        b.AdvName = Text(p, "name", "RW-Beacon");
                        b.AdvIntervalS = Math.Max(0.02, Num(p, "interval", 0.1));
                        b.TxPowerDbm = Num(p, "txpower", 0.0);
                        break;
                    }

                    case WirelessParts.IrRemoteId:
                    {
                        var e = new IrEmitter(o.Id, o.Name) { Position = Pos(o, 0.008), Direction = Axis(o, Vec3.UnitX), HalfAngleDeg = 30, RangeM = Num(p, "range", 8.0) };
                        m.Ir.Emitters.Add(e);
                        break;
                    }
                }
            }

            if (circuit != null) AddIrParts(m, world, circuit, library, Pos);
            m.ImplicitNetworkEnabled = !m.Nodes.OfType<AccessPointNode>().Any();
            return m;
        }

        /// <summary>
        /// [hc05-at] At the end of a run each HC-05's settings (its flash: what AT commands changed) go back into its world
        /// object's parameters, as a module keeps them through a power cut. True when one changed. A setting no AT command
        /// touched stays as the object has it: one changed by hand while the run went on was put back to the old one.
        /// </summary>
        public static bool KeepModuleSettings(RadioMedium m, WorldDocument world)
        {
            bool changed = false;
            foreach (var module in m.SerialModules)
            {
                if (module.ObjectId == null || world.Find(module.ObjectId) is not { } o) continue;
                var started = module.AtPowerUp.ToParameters().ToDictionary(p => p.Key, p => p.Value);
                var held = Hc05Settings.FromParameters(o.Parameters).ToParameters().ToDictionary(p => p.Key, p => p.Value);
                foreach (var (key, value) in module.Settings.ToParameters())
                {
                    if (started[key] == value || held[key] == value) continue;
                    o.Parameters[key] = value;
                    changed = true;
                }
            }

            return changed;
        }

        private static void AddIrParts(RadioMedium m, WorldDocument world, WorldCircuit circuit, PartLibrary library, Func<WorldObject, double, Func<Vec3>> pos)
        {
            var resistors = circuit.Compiled.Circuit.Devices.OfType<Resistor>().ToList();
            var pins = circuit.Compiled.Circuit.Devices.OfType<DigitalPin>().ToList();
            foreach (var o in world.Objects)
            {
                foreach (var (fullRef, def, parameters) in PartsOf(world, o, circuit, library))
                {
                    if (def.Id == WirelessParts.Hc05Id)   // [spp] a Bluetooth serial module on its UART pins
                    {
                        var rx = circuit.Compiled.Device<DigitalPin>(fullRef + ".RXD");
                        var tx = circuit.Compiled.Device<DigitalPin>(fullRef + ".TXD");
                        var sense = circuit.Compiled.Device<DigitalPin>(fullRef + ".VSENSE");
                        var settings = Hc05Settings.FromParameters(parameters);   // [hc05-at] what its flash holds
                        var node = m.Add(new Esp32RadioNode(fullRef, o.Name + " " + settings.Name, MacFor(o.Id + "/" + fullRef, new byte[] { 0x98, 0xD3, 0x31 }), RadioNodeKind.BtModule));
                        node.Position = pos(o, 0.004);
                        node.BtTxPowerDbm = 4.0;   // a class 2 radio (its Bluetooth Classic power)
                        var line = new Industrial.UartLine(rx, tx, settings.Baud, settings.Format);
                        m.SerialModules.Add(new BtSerialModule(node, line, settings)
                        {
                            ObjectId = o.PartId == WirelessParts.Hc05Id ? o.Id : null,
                            En = circuit.Compiled.Device<DigitalPin>(fullRef + ".EN"),
                            State = circuit.Compiled.Device<DigitalPin>(fullRef + ".STATE"),
                            Load = circuit.Compiled.Device<Resistor>(fullRef + ".ISUPPLY"),
                            WaitingCurrent = Num(parameters, "isupply", 0.035),
                            Supply = sense != null ? () => circuit.Compiled.Burnt(fullRef) ? 0 : sense.Voltage : null
                        });
                    }
                    else if (def.Id == WirelessParts.IrReceiverId)
                    {
                        var output = circuit.Compiled.Device<DigitalPin>(fullRef + ".OUT");
                        var vs = circuit.Compiled.PinNode(fullRef, "VS");
                        var gnd = circuit.Compiled.PinNode(fullRef, "GND");
                        var r = new IrReceiver(fullRef, o.Name) { Position = pos(o, 0.006), Facing = Axis(o, Vec3.UnitX), Output = output };
                        r.SupplyNode = vs;
                        r.Dead = () => circuit.Compiled.Burnt(fullRef);
                        r.GroundNode = gnd;
                        m.Ir.Receivers.Add(r);
                    }
                    else if (def.Id == "led" && string.Equals(Text(parameters, "color"), "ir", StringComparison.OrdinalIgnoreCase))
                    {
                        var led = circuit.Compiled.DevicesOf(fullRef).OfType<Led>().FirstOrDefault();
                        if (led == null) continue;
                        var driver = FindDriver(led.Anode, resistors, pins);
                        double peak = 0;   // peak detector: the LED current is pulsed by the carrier
                        var e = new IrEmitter(fullRef, o.Name + " IR LED")
                        {
                            Position = pos(o, 0.008),
                            Direction = Axis(o, Vec3.UnitZ),
                            HalfAngleDeg = 20,
                            RangeM = 6.0,
                            Drive = () => Math.Max(0.05, peak / Math.Max(1e-3, led.RatedCurrent)),
                            LiveCarrier = () =>
                            {
                                peak = Math.Max(Math.Abs(led.Current), peak * 0.97);
                                if (led.IsFailed) return false;
                                if (driver != null)
                                {
                                    // A TSOP only responds to the 30–60 kHz carrier, not to a steady LED.
                                    return driver.PwmActive && driver.PwmDuty > 0.02 && driver.PwmFrequency >= 30e3 && driver.PwmFrequency <= 60e3;
                                }

                                return led.Current > 1e-3;
                            }
                        };
                        m.Ir.Emitters.Add(e);
                    }
                }
            }
        }

        /// <summary>A GPIO driving a node directly or through up to three resistive hops (cables, series resistor).</summary>
        private static DigitalPin? FindDriver(int node, List<Resistor> resistors, List<DigitalPin> pins)
        {
            var seen = new HashSet<int> { node };
            var frontier = new List<int> { node };
            for (int depth = 0; depth < 4 && frontier.Count > 0; depth++)
            {
                foreach (var n in frontier)
                {
                    var pin = pins.FirstOrDefault(p => p.Pin == n);
                    if (pin != null) return pin;
                }

                var next = new List<int>();
                foreach (var n in frontier)
                {
                    foreach (var r in resistors)
                    {
                        if (r.Resistance > 20e3) continue;   // pull-ups/downs are not drive paths
                        if (r.A == n && seen.Add(r.B)) next.Add(r.B);
                        if (r.B == n && seen.Add(r.A)) next.Add(r.A);
                    }
                }

                frontier = next;
            }

            return null;
        }

        private static IEnumerable<(string FullRef, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> PartsOf(WorldDocument world, WorldObject o, WorldCircuit circuit, PartLibrary library)
        {
            if (o.Kind == WorldObjectKind.Board)
            {
                var sch = world.CircuitOf(o);   // [varyant-her-yerde] a radio left off the board does not transmit
                if (sch == null) yield break;
                foreach (var p in sch.Parts)
                {
                    var def = library.Find(p.PartId);
                    if (def != null) yield return (WorldCircuit.Prefix(o.Id) + p.RefDes, def, sch.ResolveParameters(library, p));
                }
            }
            else if (o.Kind == WorldObjectKind.Component && o.PartId != null)
            {
                var def = library.Find(o.PartId);
                var r = circuit.ComponentRef(o.Id);
                if (def == null || r == null) yield break;
                var preset = o.PresetId != null ? library.FindPreset(o.PresetId) : null;
                yield return (r, def, library.ResolveParameters(def, preset, o.Parameters));
            }
        }

        /// <summary>The radio node of an ESP32 programmable (null when not an ESP32).</summary>
        public static Esp32RadioNode? NodeOf(RadioMedium medium, WorldProgrammable prog, WorldDocument world)
        {
            var o = world.Find(prog.ObjectId);
            if (o == null) return null;
            string id = prog.ObjectId + (o.Kind == WorldObjectKind.Board ? "/" + prog.InnerRefDes : string.Empty);
            return medium.Find(id) as Esp32RadioNode;
        }

        /// <summary>The 21-key NEC remote found in Arduino kits: label → command.</summary>
        public static IReadOnlyList<(string Label, byte Command)> RemoteKeys { get; } = new List<(string, byte)>
        {
            ("CH−", 0x45), ("CH", 0x46), ("CH+", 0x47),
            ("⏮", 0x44), ("⏭", 0x40), ("⏯", 0x43),
            ("VOL−", 0x07), ("VOL+", 0x15), ("EQ", 0x09),
            ("0", 0x16), ("100+", 0x19), ("200+", 0x0D),
            ("1", 0x0C), ("2", 0x18), ("3", 0x5E),
            ("4", 0x08), ("5", 0x1C), ("6", 0x5A),
            ("7", 0x42), ("8", 0x52), ("9", 0x4A)
        };

        public static byte ParseByte(string? text, byte fallback = 0)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            string t = text!.Trim();
            try
            {
                return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToByte(t.Substring(2), 16) : byte.Parse(t, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException)
            {
                return fallback;
            }
        }
    }
}
