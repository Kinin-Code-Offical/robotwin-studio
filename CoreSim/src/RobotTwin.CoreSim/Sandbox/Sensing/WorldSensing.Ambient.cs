using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [ambient] The sensors that read the world around them: a thermistor, an LM35 / TMP36 and a barometer's die take the
    /// temperature of the object they are on from the heat network; an LDR the light falling on its face (the room's, what
    /// the surfaces round it reflect, the world's LEDs and lamps with their beams, shadows and floor bounce); a PIR the warm
    /// things moving across its view; a microphone module the buzzers' sound; an IR obstacle and a reflectance module what
    /// is in front of / under them; a soil probe the liquid its prongs stand in; a Hall sensor the magnetic field along its
    /// axis. Each part used to keep the value set in
    /// its parameters.
    /// </summary>
    public sealed partial class WorldSensing
    {
        private readonly List<ThermoUnit> _thermos = new List<ThermoUnit>();
        private readonly List<LdrUnit> _ldrs = new List<LdrUnit>();
        private readonly List<LightUnit> _emitters = new List<LightUnit>();
        private readonly List<PirUnit> _pirs = new List<PirUnit>();
        private readonly List<MicUnit> _mics = new List<MicUnit>();
        private readonly List<(WorldObject Object, Buzzer Device)> _buzzers = new List<(WorldObject, Buzzer)>();
        private readonly List<ModuleUnit> _modules = new List<ModuleUnit>();
        private double _lightNext, _pirNext, _micNext, _moduleNext, _probeNext;

        /// <summary>The room's illuminance on the floor (lux): the world's light level dimmed by its workshop lighting.</summary>
        public double RoomLux => Environment.AmbientLux * Math.Max(0, Math.Min(1, _world.RoomLight));

        /// <summary>[isik] The world's scene lights (a light component on any object) as emitters beside its LEDs and lamps.</summary>
        private void BindSceneLights()
        {
            if (_physics == null) return;
            foreach (var o in _world.Objects)
                if (WorldLights.IsSceneLight(o))
                    _emitters.Add(new LightUnit { Object = o, Emitter = WorldLights.SceneEmitter(o) });
        }

        /// <summary>
        /// [bas-isik] The LEDs and lamps on the design boards, each where its lens is on its board: only a part standing on its own
        /// lit the world, a board's LED lit neither an LDR beside it nor a picture.
        /// </summary>
        private void BindBoardLights(WorldCircuit circuit)
        {
            if (_physics == null) return;
            // (to the micrometre: the last bit of a model's sines is not the same on every processor)
            static double Micron(double mm) => Math.Round(mm * 1e3) * 1e-6;
            var library = PartLibrary.Default;
            foreach (var o in _world.Objects)
            {
                if (o.Kind != WorldObjectKind.Board || _world.FindDesign(o.DesignId)?.Package.Schematic is not { } drawn) continue;
                var design = Variants.Active(drawn);   // [varyant-her-yerde]
                Pcb.BoardDocument? board = null;
                foreach (var part in design.Parts)
                {
                    if (library.Find(part.PartId) is not { } def || !WorldLights.IsLight(def)) continue;
                    var p = design.ResolveParameters(library, part);
                    var lights = WorldLights.EmittersOf(def, p, circuit.DevicesOf(o.Id, part.RefDes));
                    if (lights.Count == 0) continue;
                    board ??= PinPlaces.BoardOf(drawn, library);
                    if (board?.Components.FirstOrDefault(c => c.RefDes == part.RefDes) is not { } at || Pcb.FootprintLibrary.Get(at.FootprintId) is not { } footprint) continue;
                    var place = Models3D.PartModels.Placement(at, board.Width, board.Height, PinPlaces.BoardThickness);
                    var lens = Models3D.PartModels.OnBoard(footprint, def, p, at.Value, at.RefDes).Lens?.Positions;
                    double x = 0, y = 0, top = lens == null ? PinPlaces.BodyHeight(footprint) : 0, low = double.PositiveInfinity;
                    foreach (var v in lens ?? new List<Models3D.Shapes.Point3D>()) (x, y, top, low) = (x + v.X / lens!.Count, y + v.Y / lens.Count, Math.Max(top, v.Z), Math.Min(low, v.Z));
                    foreach (var e in lights)
                    {
                        // out of its lens' top, or out of the middle of one that shines all round
                        var o1 = place.Transform(new Models3D.Shapes.Point3D(x, y, e.Exponent < 0 && low < top ? (low + top) / 2 : top));
                        _emitters.Add(new LightUnit
                        {
                            Object = o, Emitter = e, Part = part.RefDes, Out = new Vec3(Micron(o1.X), Micron(o1.Y), Micron(o1.Z)), Up = at.Side == Pcb.CopperLayer.Bottom ? -Vec3.UnitZ : Vec3.UnitZ
                        });
                    }
                }
            }
        }

        /// <summary>[oda-isisi] The thermometers on the design boards: each as warm as the board it is on, which only a part standing on its own was.</summary>
        private void BindBoardThermometers(WorldCircuit circuit)
        {
            if (_physics == null) return;
            var library = PartLibrary.Default;
            foreach (var o in _world.Objects)
            {
                if (o.Kind != WorldObjectKind.Board || _world.FindDesign(o.DesignId)?.Package.Schematic is not { } drawn) continue;
                var design = Variants.Active(drawn);
                foreach (var part in design.Parts)
                {
                    if (library.Find(part.PartId) is not { } def) continue;
                    var devices = circuit.DevicesOf(o.Id, part.RefDes);
                    foreach (var ntc in devices.OfType<Thermistor>()) _thermos.Add(new ThermoUnit { Object = o, Ntc = ntc });
                    if (def.Id == "sensor-module" && devices.OfType<ControlledSource>().FirstOrDefault() is { } source) BindThermometer(o, source, design.ResolveParameters(library, part));
                }
            }
        }

        /// <summary>An LM35's or a TMP36's output follows the temperature of the object it is on; false: the module is neither.</summary>
        private bool BindThermometer(WorldObject o, ControlledSource source, IReadOnlyDictionary<string, string> p)
        {
            string Text(string key) => p.TryGetValue(key, out var v) ? v : string.Empty;
            if (HandWorked.Thermometer(Text("quantity"), Text("model")) is not { } tmp36) return false;
            _thermos.Add(new ThermoUnit { Object = o, Source = source, Tmp36 = tmp36 });
            return true;
        }

        private void BindAmbient(WorldObject o, string refDes, Dictionary<string, string> p, IReadOnlyList<AnalogDevice> devices)
        {
            if (_physics == null) return;   // a world without its physics keeps the values its parts were given
            var def = o.PartId != null ? PartLibrary.Default.Find(o.PartId) : null;
            foreach (var d in devices)
            {
                switch (d)
                {
                    case Thermistor t:
                        _thermos.Add(new ThermoUnit { Object = o, Ntc = t });
                        break;
                    case Photoresistor cell:
                        _ldrs.Add(new LdrUnit { Object = o, Cell = cell });
                        break;
                    case Buzzer b:
                        _buzzers.Add((o, b));
                        break;
                }

                BindSound(o, p, d);   // [ses] WorldSensing.Sound.cs
            }

            if (def != null && WorldLights.IsLight(def))
                foreach (var e in WorldLights.EmittersOf(def, p, devices))
                    _emitters.Add(new LightUnit { Object = o, Emitter = e });

            if (def?.Id != "sensor-module" || devices.OfType<ControlledSource>().FirstOrDefault() is not { } source || BindThermometer(o, source, p)) return;
            string quantity = p.TryGetValue("quantity", out var q) ? q : string.Empty;
            switch (quantity)
            {
                case "motion":
                    _pirs.Add(new PirUnit { Object = o, Source = source, RefDes = refDes });
                    break;
                case "sound":
                    _mics.Add(new MicUnit { Object = o, Source = source, RefDes = refDes });
                    break;
                case "magnetic":
                    _halls.Add(new HallUnit { Object = o, Source = source });
                    break;
                case "obstacle":
                case "reflectance":
                case "moisture":
                    _modules.Add(new ModuleUnit { Object = o, Source = source, Quantity = quantity });
                    break;
            }
        }

        private void AdvanceAmbient(double time, double dt)
        {
            AdvanceSound(time);   // [ses] WorldSensing.Sound.cs
            foreach (var t in _thermos) SampleTemperature(t);
            foreach (var h in _halls) SampleHall(h);
            if (_ldrs.Count > 0)
            {
                if (time >= _lightNext)
                {
                    _lightNext = time + 1.0 / LightGeometryRate;
                    foreach (var l in _ldrs) LookAround(l);
                }

                foreach (var e in _emitters) e.Shine(dt);
                foreach (var l in _ldrs) SampleLdr(l, dt);
            }

            if (_pirs.Count > 0 && time >= _pirNext)
            {
                _pirNext = time + 1.0 / PirRate;
                foreach (var u in _pirs) SamplePir(u, time);
            }

            if (_mics.Count > 0 && time >= _micNext)
            {
                _micNext = time + 0.01;
                foreach (var u in _mics) SampleMic(u, time);
            }

            if (_modules.Count > 0 && time >= _moduleNext)
            {
                _moduleNext = time + 2e-3;
                bool probes = time >= _probeNext;
                if (probes) _probeNext = time + 0.1;
                foreach (var u in _modules)
                {
                    if (u.Quantity == "obstacle") SampleObstacle(u);
                    else if (u.Quantity == "reflectance") SampleReflectance(u);
                    else if (probes) SampleProbe(u);
                }
            }
        }

        // ================================================================ magnetic field

        private readonly List<HallUnit> _halls = new List<HallUnit>();

        private sealed class HallUnit
        {
            public WorldObject Object = null!;
            public ControlledSource Source = null!;
        }

        /// <summary>
        /// [em-alan] A linear Hall sensor's output as a share of its supply at a flux density <paramref name="gauss"/> along
        /// its axis (G, + toward a south pole at its face): half at none, 1.4 mV/G at 5 V (ratiometric), saturating at
        /// 0.86 and 4.21 V of 5 V (Honeywell SS49E, typical).
        /// </summary>
        public static double HallRatio(double gauss) => Math.Max(0.172, Math.Min(0.842, 0.5 + 2.8e-4 * gauss));

        /// <summary>[modul-yonu] Where the Hall element sits in the standing TO-92 (m): half a millimetre behind the middle of its branded flat face.</summary>
        public static readonly Vec3 HallElement = new Vec3(0.00254, 0.0011, 0.0056);

        /// <summary>
        /// The field at its element through its branded flat face (+Y): the world's cables, coils and magnets and the Earth's.
        /// [modul-yonu] It was taken along its legs (Z) at its first pin, so a magnet held to its face read almost nothing.
        /// </summary>
        private void SampleHall(HallUnit u)
        {
            var (at, q) = PoseOf(u.Object);
            var b = _physics!.MagneticFieldAt(at + q.Rotate(HallElement));
            double gauss = b.Dot(q.Rotate(Vec3.UnitY)) * 1e4;
            double level = HallRatio(gauss);
            if (Math.Abs(u.Source.Level - level) > 1e-5) u.Source.Level = level;   // 0.036 G: every new level is a step edge
        }

        // ================================================================ temperature

        private sealed class ThermoUnit
        {
            public WorldObject Object = null!;
            public Thermistor? Ntc;
            public ControlledSource? Source;
            public bool Tmp36;
        }

        /// <summary>
        /// An LM35's output (V) at a temperature: 10 mV/°C from 0 °C, the basic circuit's 2–150 °C range (it cannot go
        /// below its ground); a TMP36's 500 mV at 0 °C, 10 mV/°C over −40…125 °C.
        /// </summary>
        public static double TemperatureVolts(bool tmp36, double c) =>
            tmp36 ? Math.Max(0.1, Math.Min(1.75, 0.5 + 0.01 * c)) : Math.Max(0, Math.Min(1.5, 0.01 * c));

        private void SampleTemperature(ThermoUnit u)
        {
            double c = TemperatureOf(u.Object);
            if (u.Ntc != null && Math.Abs(u.Ntc.SensedTempC - c) > 1e-3) u.Ntc.SensedTempC = c;
            if (u.Source != null)
            {
                double v = TemperatureVolts(u.Tmp36, c);
                if (Math.Abs(u.Source.Level - v) > 2e-4) u.Source.Level = v;   // a change of 0.02 °C: every new level is a step edge
            }
        }

        // ================================================================ light

        /// <summary>How often an LDR's surroundings are looked at again (Hz); the lights' flux is read every step.</summary>
        public const double LightGeometryRate = 20;

        /// <summary>Surfaces closer than this shade what they cover; farther ones are lit like the room (m).</summary>
        public const double ShadeReach = 1.0;

        private const int LightRays = 32, ShadeRays = 8;
        private static readonly Vec3[] Hemisphere = CosineSpiral(LightRays), SmallHemisphere = CosineSpiral(ShadeRays);

        private sealed class LdrUnit
        {
            public WorldObject Object = null!;
            public Photoresistor Cell = null!;

            /// <summary>Lux on the face per lux of room light (what of the room it sees, directly and off surfaces).</summary>
            public double Room = 1;

            /// <summary>Lux on the face per lumen of each world light (its beam, its shadows, the bounce off what it lights).</summary>
            public double[] PerLumen = Array.Empty<double>();

            /// <summary>[isik] Lux on the face per lux of the sun: its beam, its shadow, the bounce off what it lights.</summary>
            public double Sun;

            /// <summary>The light the CdS cell's carriers stand for (lx), lagging the light on it, and the way that light goes; −1 before the first look.</summary>
            public double State = -1, Trend;

            public bool Looked;
        }

        private sealed class LightUnit
        {
            public WorldObject Object = null!;
            public WorldLights.Emitter Emitter = null!;
            public Vec3 Position, Axis;

            /// <summary>[bas-isik] The part it is on a board (its reference), empty for a part on its own; where its light comes out in the board's frame, and the way it points there.</summary>
            public string Part = string.Empty;
            public Vec3 Out, Up = Vec3.UnitZ;

            /// <summary>[darbe-isik] Its flux over the last step (lm): at the step's end alone a LED on a pulse of 1 kHz was always lit or always dark.</summary>
            public double Flux;
            private double _dose = double.NaN;

            public void Shine(double dt)
            {
                if (Emitter.Device is not Analog.Devices.Led led)
                {
                    Flux = Emitter.Flux;
                    return;
                }

                double dose = led.LightDose;
                Flux = Emitter.Lumens * Math.Min(2.5, dt > 0 && dose >= _dose ? (dose - _dose) / dt : led.Brightness);
                _dose = dose;
            }
        }

        /// <summary>[hf-cizge] Each light lighting an LDR's face: the light's object, the sensor's and the light's share there (lx).</summary>
        private IEnumerable<Interaction> LightInteractions()
        {
            foreach (var l in _ldrs)
            {
                if (!l.Looked) continue;
                for (int i = 0; i < l.PerLumen.Length && i < _emitters.Count; i++)
                {
                    double lux = l.PerLumen[i] * _emitters[i].Flux;
                    if (lux > 0 && _emitters[i].Object != Carrier(l.Object)) yield return new Interaction(_emitters[i].Object.Id, Carrier(l.Object).Id, InteractionKind.Light, PhysicsOperator.Sensing, lux);
                }
            }
        }

        /// <summary>Illuminance on an LDR's face right now (lux), before its cell's lag.</summary>
        public double LuxAt(string objectId) =>
            _ldrs.FirstOrDefault(l => string.Equals(l.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) is { Looked: true } l ? Illuminance(l) : double.NaN;

        private double Illuminance(LdrUnit l)
        {
            double lux = RoomLux * l.Room + Environment.SunLux * l.Sun;   // [isik] the sun
            for (int i = 0; i < l.PerLumen.Length && i < _emitters.Count; i++)
                if (l.PerLumen[i] > 0)
                    lux += l.PerLumen[i] * _emitters[i].Flux;
            return lux;
        }

        private void SampleLdr(LdrUnit l, double dt)
        {
            if (!l.Looked) return;
            double light = Math.Max(0.01, Illuminance(l));
            if (l.State < 0) l.State = l.Trend = light;
            else
            {
                // A CdS cell's response (GL55 series): its conductance, lux^γ, is 63 % up in 20 ms when it is lit and 63 % down in 30 ms in the dark.
                // [darbe-isik] The light frees its carriers in proportion, so light that flickers faster counts by its mean; whether it grows or
                // falls is told over 5 ms, or a pulse's halves would each have their own pace.
                double gamma = Math.Max(0.1, l.Cell.Gamma), fallen = Math.Exp(-1);
                l.Trend += (light - l.Trend) * (1 - Math.Exp(-dt / 0.005));
                double lit = -0.02 / Math.Log(1 - Math.Pow(1 - fallen, 1 / gamma)), dark = 0.03 * gamma;
                double way = Math.Max(-1, Math.Min(1, 4 * (l.Trend - l.State) / (l.Trend + l.State)));   // −1 falling, 1 growing, about even in between
                double tau = 0.5 * (lit + dark) + 0.5 * way * (lit - dark);
                l.State += (light - l.State) * (1 - Math.Exp(-dt / tau));
            }

            double lux = l.State;
            if (Math.Abs(lux - l.Cell.Lux) > 1e-3 * Math.Max(0.01, lux)) l.Cell.Lux = lux;
        }

        /// <summary>
        /// Looks round an LDR: rays over its hemisphere (cosine-weighted, so the mean radiance is the illuminance) see the
        /// room above or the surfaces round it; each surface sends back its reflectance times the light on it, that light
        /// estimated the same way one bounce deeper (what covers it within <see cref="ShadeReach"/> shades it). The world's
        /// lights add their beams, I(θ)·cos φ / d² where nothing stands between, on the face and on the surfaces it sees.
        /// </summary>
        /// <summary>Where a light shines from now and where it points.</summary>
        private void Place(LightUnit e)
        {
            var (pos, q) = e.Part.Length > 0 && _physics?.PoseOfPart(e.Object.Id, e.Part) is { } on ? on : PoseOf(e.Object);   // [parca-kopma]
            if (e.Emitter.Kind != SceneKind.Part)
            {
                // [isik] a scene light: from the object's origin, along its −Z
                e.Axis = q.Rotate(-Vec3.UnitZ);
                e.Position = pos;
                return;
            }

            e.Axis = q.Rotate(e.Up);
            e.Position = e.Part.Length > 0 ? pos + q.Rotate(e.Out) : e.Emitter.Exponent < 0 ? CentreOf(e.Object, pos) : FacePoint(e.Object, e.Axis, 0);
        }

        /// <summary>[bas-isik] The world's lights as they shine now (the scene lights and the circuit's LEDs and lamps): each one, where it shines from, where it points, its object and its part on a board.</summary>
        internal List<(WorldLights.Emitter Emitter, Vec3 Position, Vec3 Axis, string ObjectId, string Part)> LightsNow()
        {
            var list = new List<(WorldLights.Emitter, Vec3, Vec3, string, string)>(_emitters.Count);
            foreach (var e in _emitters)
            {
                Place(e);
                list.Add((e.Emitter, e.Position, e.Axis, e.Object.Id, e.Part));
            }

            return list;
        }

        private void LookAround(LdrUnit l)
        {
            foreach (var e in _emitters) Place(e);

            var (_, lq) = PoseOf(l.Object);
            var n = lq.Rotate(Vec3.UnitZ);
            var face = FacePoint(l.Object, n, 1e-3);
            string self = Carrier(l.Object).Id;
            Func<SceneBody, bool> notSelf = b => !string.Equals(ObjectIdOf(b), self, StringComparison.OrdinalIgnoreCase);
            if (l.PerLumen.Length != _emitters.Count) l.PerLumen = new double[_emitters.Count];
            for (int i = 0; i < _emitters.Count; i++) l.PerLumen[i] = Beam(_emitters[i], face, n, self);
            var (t, b) = Frame(n);
            double room = 0;
            var bounce = new double[_emitters.Count];
            // [isik] the sun: straight onto the face where nothing shades it, and off the floor and the parts it lights
            Vec3? toSun = Environment.SunLux > 0 ? Environment.ToSun() : null;
            double sun = toSun is { } ts0 ? SunOn(face, n, ts0, self) : 0, sunBounce = 0;
            foreach (var h in Hemisphere)
            {
                var dir = t * h.X + b * h.Y + n * h.Z;
                var s = Trace(face, dir, 20, notSelf);
                if (!s.Hit)
                {
                    room += dir.Z > 0 ? 1 : Environment.FloorReflectance;
                    if (dir.Z <= 0 && toSun is { } tf) sunBounce += Environment.FloorReflectance * Math.Max(0, tf.Z);   // open floor far off
                    continue;
                }

                room += s.Reflectance * RoomOn(s.Point, s.Normal);
                if (toSun is { } ts) sunBounce += s.Reflectance * SunOn(s.Point + s.Normal * 1e-3, s.Normal, ts, null);
                for (int i = 0; i < _emitters.Count; i++)
                    if (!string.Equals(s.ObjectId, _emitters[i].Object.Id, StringComparison.OrdinalIgnoreCase))   // a light's own body is not lit by it
                        bounce[i] += s.Reflectance * Beam(_emitters[i], s.Point + s.Normal * 1e-3, s.Normal, null);
            }

            l.Room = room / Hemisphere.Length;
            l.Sun = sun + sunBounce / Hemisphere.Length;
            for (int i = 0; i < _emitters.Count; i++) l.PerLumen[i] += bounce[i] / Hemisphere.Length;
            l.Looked = true;
        }

        /// <summary>Room light on a surface per lux of it: the room above and the floor below, less what covers it nearby.</summary>
        private double RoomOn(Vec3 p, Vec3 n)
        {
            var (t, b) = Frame(n);
            var origin = p + n * 1e-3;
            double sum = 0;
            foreach (var h in SmallHemisphere)
            {
                var dir = t * h.X + b * h.Y + n * h.Z;
                var s = Trace(origin, dir, ShadeReach, null);
                if (!s.Hit) sum += dir.Z > 0 ? 1 : Environment.FloorReflectance;
                else if (s.Floor && !Trace(s.Point + Vec3.UnitZ * 1e-3, Vec3.UnitZ, ShadeReach, null).Hit) sum += s.Reflectance;   // floor open above it is lit
            }

            return sum / SmallHemisphere.Length;
        }

        /// <summary>[isik] The sun's share on a surface (point, normal): its cosine, where nothing stands between it and the sun.</summary>
        private double SunOn(Vec3 p, Vec3 n, Vec3 toSun, string? receiver)
        {
            double cos = n.Dot(toSun);
            if (cos <= 0) return 0;
            var s = Trace(p, toSun, 100, b => !string.Equals(ObjectIdOf(b), receiver, StringComparison.OrdinalIgnoreCase));
            return s.Hit ? 0 : cos;
        }

        /// <summary>Lux per lumen a world light sends onto a surface (point, normal) where nothing stands between them.</summary>
        private double Beam(LightUnit e, Vec3 p, Vec3 n, string? receiver)
        {
            if (e.Emitter.Kind == SceneKind.Directional)
            {
                // [isik] parallel light (its flux is lux): on the face as its cosine where nothing stands in the way up its rays
                var toLight = -e.Axis;
                double cosSun = n.Dot(toLight);
                if (cosSun <= 0) return 0;
                string sunId = e.Object.Id;
                var sun = Trace(p, toLight, 100, b =>
                {
                    string id = ObjectIdOf(b);
                    return !string.Equals(id, receiver, StringComparison.OrdinalIgnoreCase) && !string.Equals(id, sunId, StringComparison.OrdinalIgnoreCase);
                });
                return sun.Hit ? 0 : cosSun;
            }

            var v = e.Position - p;
            double d = v.Length;
            if (d < 1e-4) return 0;
            var u = v / d;
            double cosPhi = n.Dot(u);
            if (cosPhi <= 0) return 0;
            double perLumen = e.Emitter.IntensityPerLumen(-u.Dot(e.Axis));
            if (perLumen <= 0) return 0;
            string source = e.Object.Id;
            var s = Trace(p, u, d, b =>
            {
                string id = ObjectIdOf(b);
                return !string.Equals(id, source, StringComparison.OrdinalIgnoreCase) && !string.Equals(id, receiver, StringComparison.OrdinalIgnoreCase);
            });
            if (s.Hit && s.Distance < d - 1e-4) return 0;
            return perLumen * cosPhi / Math.Max(d * d, 2.5e-5) * e.Emitter.Window(d);   // closer than 5 mm the die is no point source; [isik] a scene light fades out at its reach
        }

        private struct Surface
        {
            public bool Hit, Floor;
            public double Distance, Reflectance;
            public Vec3 Point, Normal;
            public string? ObjectId;
        }

        /// <summary>The first surface along a ray: a physics body, the room's walls or the floor.</summary>
        private Surface Trace(Vec3 origin, Vec3 dir, double max, Func<SceneBody, bool>? filter)
        {
            var s = new Surface { Distance = double.PositiveInfinity };
            // [d20-9] light goes through clear bodies: a window lets the daylight in, a glass box shows what is in it
            if (_physics != null && _physics.Settled().Scene.RaycastOptical(origin, dir, max, out var hit, out double through, filter, false))
            {
                var normal = hit.Normal.Dot(dir) > 0 ? hit.Normal * -1 : hit.Normal;
                s = new Surface
                {
                    Hit = true, Distance = hit.Distance, Point = hit.Point, Normal = normal, Reflectance = MechatronicSystem.Reflectance(hit.Material ?? string.Empty) * through,
                    ObjectId = hit.Body != null ? ObjectIdOf(hit.Body) : null
                };
            }

            if (_physics != null && _physics.Settled().ClothAlong(origin, dir, Math.Min(s.Distance, max), out var cloth, out var sheet))   // [isin-kumas] a curtain keeps the light out
                s = new Surface { Hit = true, Distance = cloth.Distance, Point = cloth.Point, Normal = cloth.Normal, Reflectance = MechatronicSystem.Reflectance(cloth.Material ?? string.Empty), ObjectId = sheet.Id };

            var env = _world.Environment;
            if (_physics == null && env.HasWalls)
            {
                foreach (var (min, mx) in WorldPhysics.RoomWalls(env))
                {
                    double t = RayBox(origin, dir, min, mx);
                    if (t >= 0 && t < s.Distance && t <= max)
                    {
                        var normal = Math.Abs(dir.X) > Math.Abs(dir.Y) ? new Vec3(-Math.Sign(dir.X), 0, 0) : new Vec3(0, -Math.Sign(dir.Y), 0);
                        s = new Surface { Hit = true, Distance = t, Point = origin + dir * t, Normal = normal, Reflectance = 0.35 };
                    }
                }
            }

            if (Ground != null || (dir.Z < -1e-6 && origin.Z >= 0))
            {
                double t = Ground is { } hills ? hills.Raycast(origin, dir, Math.Min(s.Distance, max)) : -origin.Z / dir.Z;   // [arazi-isin]
                if (t >= 0 && t < s.Distance && t <= max)
                {
                    var p = origin + dir * t;
                    s = new Surface { Hit = true, Floor = true, Distance = t, Point = p, Normal = Ground?.Normal(p.X, p.Y) ?? Vec3.UnitZ, Reflectance = Floor.At(p.X, p.Y).Diffuse };
                }
            }

            return s;
        }

        /// <summary>Cosine-weighted directions over a hemisphere about +Z (a Fibonacci spiral: even, and the same every run).</summary>
        private static Vec3[] CosineSpiral(int count)
        {
            var dirs = new Vec3[count];
            double golden = Math.PI * (3 - Math.Sqrt(5));
            for (int i = 0; i < count; i++)
            {
                double u = (i + 0.5) / count, r = Math.Sqrt(u), phi = i * golden;
                dirs[i] = new Vec3(r * Math.Cos(phi), r * Math.Sin(phi), Math.Sqrt(1 - u));
            }

            return dirs;
        }

        private static (Vec3 T, Vec3 B) Frame(Vec3 n)
        {
            var t = n.Cross(Math.Abs(n.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized();
            return (t, n.Cross(t));
        }

        /// <summary>An object's world bounding box (its physics body's; a centimetre box round its pose without one).</summary>
        private Aabb BoundsOf(WorldObject o)
        {
            if (SeatOf(o) is { } seat)
            {
                var (centre, x, y, z) = BoxOf(o, seat);
                var reach = new Vec3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
                return new Aabb(centre - reach, centre + reach);
            }

            var body = BodyOf(o);
            if (body?.Shape != null) return body.Shape.WorldBounds(body.Position, body.Orientation);
            var (pos, _) = PoseOf(o);
            return new Aabb(pos - new Vec3(0.005, 0.005, 0.005), pos + new Vec3(0.005, 0.005, 0.005));
        }

        private Vec3 CentreOf(WorldObject o, Vec3 fallback) => SeatOf(o) is { } seat ? BoxOf(o, seat).Centre : BodyOf(o) is { } b ? b.Position : fallback;

        /// <summary>The point where a ray from an object's centre along <paramref name="dir"/> leaves its bounds, plus a gap.</summary>
        private Vec3 FacePoint(WorldObject o, Vec3 dir, double gap)
        {
            var box = BoundsOf(o);
            var size = box.Size;
            double reach = (Math.Abs(dir.X) * size.X + Math.Abs(dir.Y) * size.Y + Math.Abs(dir.Z) * size.Z) / 2;
            return box.Center + dir * (reach + gap);
        }

        /// <summary>How far an object's own body reaches from its centre along <paramref name="dir"/> (m), turned as it is.</summary>
        private double Reach(WorldObject o, Vec3 dir)
        {
            if (SeatOf(o) is { } seat)
            {
                var (_, x, y, z) = BoxOf(o, seat);
                return Math.Abs(x.Dot(dir)) + Math.Abs(y.Dot(dir)) + Math.Abs(z.Dot(dir));
            }

            if (BodyOf(o) is not { EffectiveShape: { Vertices: { Count: > 0 } points } } body) return 0.005;
            double far = double.NegativeInfinity;
            foreach (var v in points) far = Math.Max(far, (body.ToWorld(v) - body.Position).Dot(dir));
            return far;
        }

        // ================================================================ PIR (HC-SR501)

        /// <summary>
        /// The HC-SR501: a minute to settle after power-up, then high (3.3 V) for its hold time after it sees motion,
        /// retriggered while the motion goes on (the H jumper), then blind for its block time; 7 m and a 110° cone.
        /// </summary>
        public const double PirWarmUp = 60, PirHold = 5, PirBlock = 2.5, PirRange = 7, PirHalfAngleDeg = 55;

        /// <summary>
        /// What the dual pyroelectric element must see to trigger: Σ ΔT·Ω·(ω + 0.2·|ḋ|/d) over the warm things in view (K·sr/s),
        /// a person (≈10 K warmer than the room, 0.7 m²) walking across at 1 m/s at the sheet's 7 m.
        /// </summary>
        public const double PirThreshold = 0.02;

        private const double PirRate = 50;

        private sealed class PirUnit
        {
            public WorldObject Object = null!;
            public ControlledSource Source = null!;
            public string RefDes = string.Empty;
            public double PoweredAt = double.NaN, HighUntil = double.NegativeInfinity, BlindUntil = double.NegativeInfinity;
            public bool High;
        }

        private void SamplePir(PirUnit u, double time)
        {
            bool powered = Supply(u.RefDes, "VCC", "GND") >= 4.5;
            if (!powered) u.PoweredAt = double.NaN;
            else if (double.IsNaN(u.PoweredAt)) u.PoweredAt = time;
            bool ready = powered && time - u.PoweredAt >= PirWarmUp;
            if (ready && time >= u.BlindUntil && PirSignal(u) >= PirThreshold) u.HighUntil = time + PirHold;
            bool high = ready && time < u.HighUntil;
            if (u.High && !high) u.BlindUntil = time + PirBlock;
            u.High = high;
            double level = high ? 3.3 : 0;
            if (u.Source.Level != level) u.Source.Level = level;
        }

        /// <summary>The pyroelectric signal of what moves in a PIR's view (K·sr/s): see <see cref="PirThreshold"/>.</summary>
        private double PirSignal(PirUnit u)
        {
            if (_physics == null) return 0;
            var (pos, q) = PoseOf(u.Object);
            var axis = q.Rotate(Vec3.UnitZ);
            var (vs, ws) = MotionOf(u.Object);
            double air = _world.Environment.AmbientC, cosHalf = Math.Cos(PirHalfAngleDeg * Math.PI / 180), signal = 0;
            string self = Carrier(u.Object).Id;
            foreach (var o in _world.Objects)
            {
                if (string.Equals(o.Id, self, StringComparison.OrdinalIgnoreCase) || SameAssembly(self, o.Id)) continue;
                var body = BodyOf(o);
                if (body == null) continue;
                double dT = Math.Abs(TemperatureOf(o) - air);
                if (dT < 0.5) continue;
                var c = body.Position;
                var v = c - pos;
                double d = v.Length;
                if (d < 0.05 || d > PirRange) continue;
                var dir = v / d;
                if (dir.Dot(axis) < cosHalf) continue;
                if (Trace(pos + axis * 0.005, dir, d, b => !SameAssembly(self, ObjectIdOf(b))) is { Hit: true } s && s.Distance < d
                    && !string.Equals(s.ObjectId, o.Id, StringComparison.OrdinalIgnoreCase)) continue;   // something else stands between
                var size = BoundsOf(o).Size;
                double area = Math.Abs(dir.X) * size.Y * size.Z + Math.Abs(dir.Y) * size.X * size.Z + Math.Abs(dir.Z) * size.X * size.Y;
                var (vo, _) = MotionOf(o);
                var rel = vo - vs;
                double radial = rel.Dot(dir);
                var across = (rel - dir * radial) / d - ws.Cross(dir);
                signal += dT * area / (d * d) * (across.Length + 0.2 * Math.Abs(radial) / d);
            }

            return signal;
        }

        private bool SameAssembly(string a, string b) => _assembly.TryGetValue(a, out int ga) && _assembly.TryGetValue(b, out int gb) && ga == gb;

        // ================================================================ microphone module

        /// <summary>An active 12 mm buzzer at its rated drive: 85 dB SPL at 10 cm, 2.3 kHz (its sheet's resonance).</summary>
        public const double BuzzerSpl10cm = 85, BuzzerHz = 2300;

        /// <summary>The module's electret into its 10 kΩ bias resistor, straight to the output with no preamplifier: 28 mV/Pa (−31 dBV/Pa).</summary>
        public const double MicVoltsPerPascal = 0.028;

        private sealed class MicUnit
        {
            public WorldObject Object = null!;
            public ControlledSource Source = null!;
            public string RefDes = string.Empty;
            public readonly Dictionary<string, MicTone> Tones = new Dictionary<string, MicTone>(StringComparer.Ordinal);
            public readonly List<(double Time, double Amplitude, double Hz, double Decay)> Rings = new List<(double, double, double, double)>();
            public MicTone[] Wave = Array.Empty<MicTone>();

            /// <summary>[ses] The module's output wave at a time (the level's units): its tones and rings.</summary>
            public double Pressure(double t)
            {
                double v = 0;
                foreach (var tone in Wave) v += tone.Amplitude * Math.Sin(tone.Phase + 2 * Math.PI * tone.Hz * (t - tone.Since));
                foreach (var (start, amplitude, hz, decay) in Rings)
                    if (t >= start) v += amplitude * Math.Exp(-(t - start) / (2 * decay)) * Math.Sin(2 * Math.PI * hz * (t - start));
                return v;
            }
        }

        /// <summary>[ses] One tone a microphone hears: its phase at <see cref="Since"/>, its frequency and its peak (the level's units).</summary>
        private sealed class MicTone
        {
            public double Phase, Since, Hz, Amplitude;
        }

        /// <summary>
        /// [ses] The module hears the world's sound as a wave (WorldSensing.Sound.cs): every source's tones, each keeping its
        /// phase as its frequency changes, and the rings of impacts, each from when it was struck.
        /// </summary>
        private void SampleMic(MicUnit u, double time)
        {
            var at = CentreOf(u.Object, PoseOf(u.Object).Position);
            double vcc = Math.Max(1, Supply(u.RefDes, "VCC", "GND"));
            double volts = Math.Sqrt(2) * MicVoltsPerPascal / (u.Source.Ratiometric ? vcc : 1);   // peak volts per rms pascal
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in SoundSources())
            {
                double r = Math.Max(0.02, (s.At - at).Length);
                for (int k = 0; k < s.Tones.Count; k++)
                {
                    string key = s.Key + "#" + k;
                    seen.Add(key);
                    if (!u.Tones.TryGetValue(key, out var tone))
                    {
                        uint hash = 2166136261;   // its starting phase from its key (FNV-1a): the same in every run
                        foreach (char ch in key) hash = (hash ^ ch) * 16777619;
                        u.Tones[key] = tone = new MicTone { Phase = hash / (double)uint.MaxValue * 2 * Math.PI, Since = time };
                    }

                    tone.Phase += 2 * Math.PI * tone.Hz * (time - tone.Since);
                    tone.Since = time;
                    tone.Hz = s.Tones[k].Hz;
                    tone.Amplitude = s.Tones[k].Pascal / r * volts;
                }
            }

            foreach (var key in u.Tones.Keys.Where(k => !seen.Contains(k)).ToList()) u.Tones.Remove(key);
            u.Rings.Clear();
            foreach (var ring in ImpactRings)
                u.Rings.Add((ring.Time, ring.Pascal / Math.Max(0.02, (ring.At - at).Length) * volts, ring.Hz, ring.Decay));
            u.Wave = u.Tones.Values.ToArray();
            u.Source.Wave ??= u.Pressure;
        }

        // ================================================================ IR obstacle, reflectance and soil modules

        /// <summary>
        /// An FC-51-class IR obstacle module: its emitter's light back off what is in front of it (along its −Y, as the
        /// ultrasonic module) against the comparator set as shipped: white (0.85) seen from 15 cm, black (0.05) from 3.6 cm.
        /// </summary>
        public const double ObstacleWhiteRange = 0.15;

        /// <summary>A resistive soil probe's cell constant (m⁻¹): tap water (0.05 S/m) gives 5.3 kΩ, ≈ 0.35 of the supply on its 10 kΩ divider.</summary>
        public const double ProbeCellConstant = 265, ProbePullUp = 10e3;

        private sealed class ModuleUnit
        {
            public WorldObject Object = null!;
            public ControlledSource Source = null!;
            public string Quantity = string.Empty;
            public bool On;
        }

        private void SampleObstacle(ModuleUnit u)
        {
            var (_, q) = PoseOf(u.Object);
            var dir = q.Rotate(Vec3.UnitX);   // [modul-yonu] away from its pins, the way its two LEDs point (it looked out of its long side)
            var (d, refl) = Cast(u.Object.Id, FacePoint(u.Object, dir, 1e-3), dir, 0.6);
            double seen = double.IsInfinity(d) ? 0 : refl / Math.Max(1e-4, d * d);
            double threshold = 0.85 / (ObstacleWhiteRange * ObstacleWhiteRange);
            u.On = u.On ? seen >= threshold / 1.21 : seen >= threshold;   // the comparator's hysteresis: ≈10 % in distance
            double level = u.On ? 0 : 1;   // low while it sees something
            if (u.Source.Level != level) u.Source.Level = level;
        }

        private void SampleReflectance(ModuleUnit u)
        {
            // The vehicle's rule for the same module: the reflectance in front of its eye, fading over 1–3 cm.
            // [modul-yonu] The eye stands on the board's component side, 2.9 mm from the end away from its pins; it was the
            // middle of the solder side, so a module hung over the line as it is in a real car read nothing.
            var (_, q) = PoseOf(u.Object);
            Vec3 look = q.Rotate(Vec3.UnitZ), far = q.Rotate(Vec3.UnitX);
            var eye = CentreOf(u.Object, PoseOf(u.Object).Item1) + look * (Reach(u.Object, look) + 1e-3) + far * (Reach(u.Object, far) - 0.0029);
            var (d, refl) = Cast(u.Object.Id, eye, look, 0.05);
            double seen = double.IsInfinity(d) ? 0 : refl * Math.Max(0, Math.Min(1, (0.03 - d) / 0.02));
            double level = Math.Max(0.02, Math.Min(0.97, 0.97 - seen));
            if (Math.Abs(level - u.Source.Level) > 0.004) u.Source.Level = level;
        }

        /// <summary>Conductivity of a liquid (S/m): what a resistive probe in it measures.</summary>
        public static double Conductivity(string kind) => kind switch
        {
            "seawater" => 5.0,
            "milk" => 0.5,
            "honey" => 0.03,
            "ethanol" => 1e-4,
            "glycerol" => 6e-6,
            "oil" => 1e-11,
            _ => 0.05   // tap water
        };

        private void SampleProbe(ModuleUnit u)
        {
            if (_physics == null) return;
            // [modul-yonu] The blade: the last 6 cm of the module along +X, from its tip back to the "max depth" line, sampled
            // every centimetre. (It was felt for under the board's flat side: the blade pushed into the ground read dry.)
            var (_, q) = PoseOf(u.Object);
            Vec3 up = q.Rotate(-Vec3.UnitX), flat = q.Rotate(Vec3.UnitZ), centre = CentreOf(u.Object, PoseOf(u.Object).Item1);
            var tip = centre - up * Reach(u.Object, -up);
            double front = Reach(u.Object, flat), back = Reach(u.Object, -flat), conductance = 0;
            foreach (var l in _physics.Liquids)
            {
                // [prob-su] in it by the rule every model asks by: within three quarters of a spacing of a particle, a point between
                // the water's particles (0.87 of one from each) read dry
                // either side of the blade: the liquid stands against its faces, half a spacing off, not inside it
                double wet = 0, off = l.Body.Spacing / 2;
                for (int k = 0; k < 6; k++)
                {
                    var at = tip + up * (0.005 + 0.01 * k);
                    if (l.Body.Surrounds(at + flat * (front + off))) wet += 0.5;
                    if (l.Body.Surrounds(at - flat * (back + off))) wet += 0.5;
                }

                conductance += Conductivity(l.Body.Kind.Id) * wet / 6.0 / ProbeCellConstant;
            }

            // [e-toprak] prongs in loose soil read its moisture: the pore water's conductivity through the soil, Archie's law with
            // m = n = 2 (σ = σ_water·θ², G. E. Archie 1942), each centimetre of prong in the soil a sixth of the cell
            if (_physics.TerrainRun is { } run)
            {
                var m = run.Map;
                double water = Conductivity("water");
                for (int k = 0; k < 6; k++)
                {
                    var p = tip + up * (0.005 + 0.01 * k);
                    if (!m.Contains(p.X, p.Y) || p.Z > _physics.Scene.GroundHeight(p.X, p.Y) || !m.LayerAt(p.X, p.Y).IsLoose) continue;
                    double theta = run.MoistureAt(p.X, p.Y);
                    conductance += water * theta * theta / 6.0 / ProbeCellConstant;
                }
            }

            double level = conductance <= 0 ? 1 : 1 / (1 + ProbePullUp * conductance);   // R/(10k + R), R = 1/G
            if (Math.Abs(level - u.Source.Level) > 1e-3) u.Source.Level = level;
        }
    }
}
