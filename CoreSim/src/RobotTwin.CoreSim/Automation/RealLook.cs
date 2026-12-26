using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [bas-isik] The headless camera's picture with real surfaces and light, where the flat one gives each body one colour under one
    /// light. Every surface has its material's colour, roughness, metalness and pattern (<see cref="SurfacePattern"/>, the app's
    /// own table), and gets its light from:
    /// <list type="bullet">
    /// <item>the sun, a disc 0.53° wide: the shadow of what stands in it is soft as far as it falls;</item>
    /// <item>the sky and the ground, by rays spread over the hemisphere the surface faces (cosine-weighted): what closes it off
    /// darkens it, what stands by it tints it;</item>
    /// <item>what it mirrors, one ray for each look, spread by its roughness (GGX's visible normals) and weighed by Fresnel;</item>
    /// <item>the world's lamps (its scene lights and its circuit's LEDs and bulbs, as bright as their current makes them), by the
    /// same beams the light sensors take (<see cref="WorldLights"/>): a point's intensity over the distance squared, a spot's cone,
    /// a reach, a shadow; a lit LED or bulb shines with its flux spread over its surface.</item>
    /// </list>
    /// The daylight stands for the world's room light: on an open floor it is the world's light level (<c>AmbientLux</c>), and the
    /// lamps' lux are put in that measure; a room dimmed (<c>RoomLight</c>) dims the sky and the sun with it.
    /// Glass and water let the light through by Fresnel and bend it by Snell. The sky's part is averaged over a pixel's neighbours
    /// on the same surface before the surface's own colour goes on it, so few rays are enough and the pattern stays sharp. The
    /// picture depends on the world, the camera and the seed alone, whatever number of cores draws it.
    /// </summary>
    internal sealed class RealLook
    {
        /// <summary>Linear light.</summary>
        internal readonly struct Rgb
        {
            public readonly double R, G, B;

            public Rgb(double r, double g, double b) => (R, G, B) = (r, g, b);

            public static Rgb operator +(Rgb a, Rgb b) => new Rgb(a.R + b.R, a.G + b.G, a.B + b.B);

            public static Rgb operator *(Rgb a, Rgb b) => new Rgb(a.R * b.R, a.G * b.G, a.B * b.B);

            public static Rgb operator *(Rgb a, double k) => new Rgb(a.R * k, a.G * k, a.B * k);

            public double Light => 0.2126 * R + 0.7152 * G + 0.0722 * B;
        }

        /// <summary>What a ray met.</summary>
        private struct Surface
        {
            public Vec3 Point, Normal, Face;
            public double Distance, Rough, Metal, Clear, Index;
            public Rgb Colour;
            public SceneBody? Body;
            public VisualSurface? Mesh;

            /// <summary>What of a part's model it is (its material's number), the light it sends out itself, and whether it is a clear shell light goes straight through.</summary>
            public int Part;
            public Rgb Own;
            public bool Shell;
        }

        private readonly SimRunner _runner;
        private readonly SurfaceTree _meshes;
        private readonly List<SceneBody> _solids;
        private readonly PhysicsScene? _scene;
        private readonly Func<SceneBody, bool> _drawn;
        private readonly Func<SceneBody?, Vec3, (double R, double G, double B)?>? _paint;
        private readonly Vec3 _sun, _sunU, _sunV;
        private readonly double _far, _pixel;   // _pixel: a pixel's width at a metre
        private readonly int _seed;
        private readonly Dictionary<SceneBody, Look> _looks = new Dictionary<SceneBody, Look>();
        private readonly Dictionary<string, Look> _meshLooks = new Dictionary<string, Look>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[bas-isik] A world light as the picture takes it: its beam, where it is and points, its colour, flux now and own body.</summary>
        private readonly struct Lamp
        {
            public Lamp(WorldLights.Emitter emitter, Vec3 position, Vec3 axis, double flux, SceneBody? body, string id, string part, double wide)
            {
                Part = part;
                Wide = Math.Max(2.5e-5, wide);
                (Emitter, Position, Axis, Flux, Body, Object) = (emitter, position, axis, flux, body, id);
                // its colour as much light as one lux is (lux weigh the colours as the eye does): a red LED's lux are a deep red's
                var colour = new Rgb(emitter.R, emitter.G, emitter.B);
                Colour = colour.Light > 1e-9 ? colour * (1 / colour.Light) : colour;
            }

            public readonly WorldLights.Emitter Emitter;
            public readonly Vec3 Position, Axis;
            public readonly Rgb Colour;
            public readonly double Flux;

            /// <summary>
            /// The square of its half width (m²). Close by, a thing is lit by the lens in front of it, not by a point without size: no more
            /// than leaves the lens there. (5 mm where nothing better is known, as the sensors take it.)
            /// </summary>
            public readonly double Wide;
            public readonly SceneBody? Body;
            public readonly string Object;

            /// <summary>The part it is on a board; empty for a part on its own.</summary>
            public readonly string Part;
        }

        private readonly List<Lamp> _lamps = new List<Lamp>();

        /// <summary>[bas-isik] What a lit LED's or bulb's surface sends out every way (its luminance, in the picture's measure).</summary>
        private readonly Dictionary<SceneBody, Rgb> _glow = new Dictionary<SceneBody, Rgb>();

        private readonly Dictionary<string, Rgb> _meshGlow = new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[bas-isik] The same of a part's model: its lens alone, its legs and the board under it dark.</summary>
        private readonly Dictionary<(VisualSurface, int), Rgb> _lensGlow = new Dictionary<(VisualSurface, int), Rgb>();

        /// <summary>[bas-isik] The share of the daylight the room has (its room light), and the picture's light per lux.</summary>
        private readonly double _day = 1, _perLux;

        /// <summary>[buhar-hacim] The steam in the world, as light goes through it.</summary>
        private readonly List<RobotTwin.CoreSim.Analysis.SteamVolume> _steam = new List<RobotTwin.CoreSim.Analysis.SteamVolume>();

        private sealed class Look
        {
            public (double R, double G, double B) Colour;
            public string Top = string.Empty, Side = string.Empty;
            public double Rough = 0.55, Metal, Clear;
            public Vec3 Position;
            public Quat Orientation = Quat.Identity;
            private Rgb _top, _side;

            /// <summary>[resim-hizi] Its colour meant over its pattern, on the face that looks along <paramref name="n"/>.</summary>
            public Rgb Mean(Vec3 n)
            {
                if (Top == Side) return _top;
                n = Orientation.InverseRotate(n);
                return Math.Abs(n.Z) >= Math.Abs(n.X) && Math.Abs(n.Z) >= Math.Abs(n.Y) ? _top : _side;
            }

            /// <summary>Its colours are settled.</summary>
            public Look Meant()
            {
                Rgb Of(string id)
                {
                    if (!SurfacePattern.Has(id)) return Linear(SurfacePattern.Tone(id, Colour));
                    double mean = MeanOf(id);
                    return Linear((Colour.R * mean, Colour.G * mean, Colour.B * mean));
                }

                (_top, _side) = (Of(Top), Of(Side));
                return this;
            }
        }

        /// <summary>The sun's irradiance; a test sets its own light, and one sky the same all round.</summary>
        internal Rgb Sun { get; set; } = new Rgb(2.35, 2.2, 1.95);

        internal Rgb? EvenSky { get; set; }

        /// <summary>The sun's half width (rad).</summary>
        private const double SunRadius = 0.53 / 2 * Math.PI / 180;

        /// <summary>Rays to the sky from each first surface.</summary>
        private const int SkyRays = 12;

        /// <summary>How often light is followed from a mirror or through glass.</summary>
        private const int Deepest = 6;

        public RealLook(SimRunner runner, List<VisualSurface> meshes, Func<SceneBody, bool> drawn, Func<SceneBody?, Vec3, (double R, double G, double B)?>? paint, Vec3 sun, double far, double pixel, int seed)
        {
            _pixel = pixel;
            _runner = runner;
            _meshes = new SurfaceTree(meshes);
            _drawn = drawn;
            _paint = paint;
            _sun = sun;
            _sunU = sun.AnyPerpendicular();
            _sunV = sun.Cross(_sunU);
            _far = far;
            _seed = seed;
            _scene = (runner as WorldRunner)?.Physics?.Scene;
            _solids = _scene != null ? _scene.Bodies.Where(b => b.EffectiveShape != null && drawn(b)).ToList() : new List<SceneBody>();
            foreach (var air in (runner as WorldRunner)?.Physics?.Steam ?? Array.Empty<WorldPhysics.SteamView>())
                if (RobotTwin.CoreSim.Analysis.SteamVolume.Of(air, sun) is { } volume) _steam.Add(volume);
            var world = (runner as WorldRunner)?.World;
            _env = world?.Environment;
            _floorName = FloorPattern.Name(_env?.FloorMaterial);
            FloorPattern.Prepare(_floorName);
            foreach (var patch in runner.Floor?.Regions ?? Enumerable.Empty<SurfaceRegion>()) FloorPattern.Prepare(FloorPattern.Name(patch.Material));
            foreach (var b in _solids)
            {
                var o = world?.Find(runner.LabelOf(b).Id);
                var look = LookOf(o, runner.ColorOf(b));
                look.Clear = Optics.Of(b);
                (look.Position, look.Orientation) = (b.Position, b.Orientation);
                if (look.Clear > 0) (look.Rough, look.Metal, look.Top, look.Side) = (0.03, 0, string.Empty, string.Empty);
                _looks[b] = look;
            }

            foreach (var m in meshes)
            {
                if (m.Look is { HasOwn: false } || _meshLooks.ContainsKey(m.Key)) continue;   // (a part's model carries what its faces are made of)
                var o = world?.Find(m.Key);
                var look = LookOf(m.ReplacesBody ? o : null, m.Colour);
                if (m.Opacity < 1) (look.Rough, look.Clear) = (0.02, 1 - m.Opacity);
                if (m.ReplacesBody && (runner as WorldRunner)?.Physics?.PoseOf(m.Key) is { } pose) (look.Position, look.Orientation) = (pose.Position, pose.Orientation);
                if (m.ReplacesBody && _scene?.Bodies.FirstOrDefault(b => ReferenceEquals(b.Tag, o)) is { } own && Optics.Of(own) is var clear && clear > 0)
                    (look.Rough, look.Metal, look.Clear, look.Top, look.Side) = (0.03, 0, clear, string.Empty, string.Empty);   // [canli-kirilma] a glass part is glass in pieces too
                _meshLooks[m.Key] = look;
            }

            foreach (var look in _looks.Values) look.Meant();
            foreach (var look in _meshLooks.Values) look.Meant();

            // [bas-isik] the world's light: the daylight as its room has it, the lamps in the same measure (the open floor's daylight
            // here is the world's light level in lux)
            if (runner is WorldRunner wr)
            {
                _day = Math.Max(0, Math.Min(1, wr.World?.RoomLight ?? 1));
                if (wr.Sensing is { } sensing)
                {
                    _perLux = FloorDaylight(sun) / Math.Max(1, sensing.Environment.AmbientLux);
                    foreach (var (emitter, at, axis, id, part) in sensing.LightsNow())
                    {
                        double flux = emitter.Flux;
                        if (!(flux > 0)) continue;
                        var body = _solids.FirstOrDefault(b => string.Equals(runner.LabelOf(b).Id, id, StringComparison.OrdinalIgnoreCase));
                        // the lens the light comes out of on the part's own model
                        var lenses = new List<(VisualSurface Mesh, int Part, double Area, double Spread)>();
                        bool modelled = false;
                        if (emitter.Kind == SceneKind.Part)
                        {
                            foreach (var m in meshes)
                            {
                                if (m.Look == null || !string.Equals(m.Key, id, StringComparison.OrdinalIgnoreCase)) continue;
                                modelled = true;
                                foreach (var face in m.Look.LensAreas)
                                    if (m.Look.Materials[face.Key].Lens is { } of && (of.Length == 0 || string.Equals(of, part, StringComparison.OrdinalIgnoreCase))) lenses.Add((m, face.Key, face.Value.Area, face.Value.Spread));
                            }
                        }

                        double area = lenses.Sum(f => f.Area);
                        var lamp = new Lamp(emitter, at, axis, flux, body, id, part, lenses.Count == 0 ? 0 : Math.Max(area / Math.PI, lenses.Max(f => f.Spread)));
                        _lamps.Add(lamp);
                        if (emitter.Kind != SceneKind.Part) continue;
                        foreach (var f in lenses)
                        {
                            var shine = Pure(lamp) * (flux / (Math.PI * area) * _perLux);
                            _lensGlow[(f.Mesh, f.Part)] = _lensGlow.TryGetValue((f.Mesh, f.Part), out var had) ? had + shine : shine;
                        }

                        if (modelled) continue;
                        // a lit LED or bulb: its flux leaves its surface alike every way, L = Φ / (π·A)
                        double radius = body?.EffectiveShape?.BoundingRadius ?? 0.0025;   // (drawn as a model alone: an indicator LED's 5 mm dome)
                        var glow = Pure(lamp) * (flux / (Math.PI * 4 * Math.PI * Math.Max(1e-6, radius * radius)) * _perLux);
                        if (body != null) _glow[body] = _glow.TryGetValue(body, out var g) ? g + glow : glow;
                        _meshGlow[id] = _meshGlow.TryGetValue(id, out var mg) ? mg + glow : glow;
                    }

                    // a die is thousands of times brighter than what it lights: drawn so, every LED is white. Its own face is drawn
                    // no brighter than its brightest colour reaches white, so a red one is red; what it lights keeps all its light
                    foreach (var key in _glow.Keys.ToList()) _glow[key] = Shown(_glow[key]);
                    foreach (var key in _meshGlow.Keys.ToList()) _meshGlow[key] = Shown(_meshGlow[key]);
                    foreach (var key in _lensGlow.Keys.ToList()) _lensGlow[key] = Shown(_lensGlow[key]);
                }
            }
        }

        /// <summary>
        /// [bas-isik] The colour a lit die is drawn in: a coloured LED's light is one narrow band of the spectrum, purer than any colour
        /// the display shows, so its most saturated version; a white LED's or a bulb's, spread over the spectrum, as it is.
        /// </summary>
        private static Rgb Pure(in Lamp lamp)
        {
            var c = lamp.Colour;
            double most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
            if (lamp.Emitter.Device is not RobotTwin.CoreSim.Analog.Devices.Led || most - least < 0.4 * most) return c;
            var pure = new Rgb(c.R - least, c.G - least, c.B - least);
            return pure.Light > 1e-9 ? pure * (1 / pure.Light) : c;
        }

        /// <summary>[bas-isik] A glow as bright as it is drawn: its brightest colour at most where the display's tones reach white.</summary>
        private static Rgb Shown(Rgb glow, double white = GlowMost)
        {
            double most = Math.Max(glow.R, Math.Max(glow.G, glow.B));
            return most > white ? glow * (white / most) : glow;
        }

        /// <summary>Where the display's tones (ACES) give 80 % of white: brighter, a die's other colours would whiten it too.</summary>
        private const double GlowMost = 1;

        /// <summary>[bas-isik] The daylight on an open floor at full day: the sky over it as the picture gathers it, and the sun on it.</summary>
        private double FloorDaylight(Vec3 sun)
        {
            const int n = 512;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double u = (i + 0.5) / n, phi = 2 * Math.PI * i * 0.6180339887498949, r = Math.Sqrt(u);
                sum += Open(new Vec3(r * Math.Cos(phi), r * Math.Sin(phi), Math.Sqrt(Math.Max(0, 1 - u)))).Light;
            }

            return Math.PI * sum / n + Sun.Light * Math.Max(0, sun.Z);
        }

        /// <summary>The sun's light as the room has it.</summary>
        private Rgb Day => _day == 1 ? Sun : Sun * _day;

        private static Look LookOf(WorldObject? o, (double R, double G, double B) colour)
        {
            var look = new Look { Colour = colour };
            if (o == null || o.Kind == WorldObjectKind.Board || o.Kind == WorldObjectKind.Component) return look;
            (look.Top, look.Side) = SurfacePattern.Faces(o);
            if (string.IsNullOrWhiteSpace(o.Color)) look.Colour = SurfacePattern.MaterialColour(o.Material);
            var canonical = Mechanics.Materials.Canonical(o.Material);
            if (look.Side.Length == 0 && canonical is "brass" or "copper" or "zinc" or "lead") (look.Rough, look.Metal) = (0.35, 1);
            else if (look.Side.Length == 0 && canonical is "concrete" or "stone" or "brick") look.Rough = 0.95;
            return look;
        }

        // ------------------------------------------------------------------ numbers spread evenly, the same for the same pixel

        private struct Dice
        {
            private uint _state;

            public Dice(int x, int y, int seed)
            {
                unchecked
                {
                    uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
                    h = (h ^ (h >> 16)) * 0x45d9f3bu;
                    h = (h ^ (h >> 16)) * 0x45d9f3bu;
                    _state = (h ^ (h >> 16)) | 1u;
                }
            }

            public double Next()
            {
                unchecked
                {
                    _state ^= _state << 13;
                    _state ^= _state >> 17;
                    _state ^= _state << 5;
                    return (_state >> 8) / 16777216.0;
                }
            }
        }

        // ------------------------------------------------------------------ the world as light sees it

        private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        internal static Rgb Linear((double R, double G, double B) c) => new Rgb(Linear(Math.Max(0, Math.Min(1, c.R))), Linear(Math.Max(0, Math.Min(1, c.G))), Linear(Math.Max(0, Math.Min(1, c.B))));

        /// <summary>The sky's light from a direction as the room has it.</summary>
        internal Rgb Sky(Vec3 d) => _day == 1 ? Open(d) : Open(d) * _day;

        /// <summary>The sky's light from a direction at full day: paler at the horizon, the ground's own below it.</summary>
        private Rgb Open(Vec3 d)
        {
            if (EvenSky is { } even) return even;
            if (d.Z < 0) return new Rgb(0.20, 0.19, 0.18);
            double t = Math.Pow(Math.Max(0, Math.Min(1, d.Z)), 0.55);
            return new Rgb(0.58 + (0.26 - 0.58) * t, 0.62 + (0.33 - 0.62) * t, 0.67 + (0.46 - 0.67) * t);
        }

        /// <summary>[resim-hizi] What is asked of a thing a ray meets.</summary>
        private enum Ask
        {
            /// <summary>All an eye sees of it.</summary>
            Look,

            /// <summary>What a ray from a matt surface to its sky asks: its colour, a pattern's and a print's meant over a hand's width. Its light is spread over 49 pixels of a surface that blurs it.</summary>
            Colour,

            /// <summary>What a shadow ray asks: how much light it lets through. Half of all rays found a wall's bricks to learn that it stands in the light.</summary>
            Shade
        }

        private bool Cast(Vec3 from, Vec3 dir, double reach, SceneBody? past, VisualSurface? pastMesh, out Surface s, Ask ask = Ask.Look)
        {
            s = default;
            SceneRayHit hit;
            bool any = _scene != null ? _scene.RaycastAmong(from, dir, reach, out hit, past == null ? _solids : Without(past))
                : _runner.RaycastWhere(from, dir, reach, _drawn, out hit);
            double near = any ? hit.Distance : reach;
            var mesh = _meshes.First(from, dir, near, pastMesh, out var meshHit);
            if (mesh == null && !any) return false;
            if (mesh != null)
            {
                s.Point = meshHit.Point;
                s.Normal = s.Face = meshHit.Normal.Dot(dir) > 0 ? -meshHit.Normal : meshHit.Normal;
                s.Distance = meshHit.Distance;
                s.Mesh = mesh;
                if (mesh.Look is { } model) return Made(ref s, mesh, model, meshHit, from, dir, reach, past, pastMesh, ask);
                var look = _meshLooks[mesh.Key];
                if (ask == Ask.Shade)
                {
                    s.Clear = look.Clear;
                    return true;
                }

                if (ask == Ask.Colour)
                {
                    s.Clear = look.Clear;
                    s.Colour = mesh.VertexColours != null ? Linear(mesh.ColourAt(meshHit)) : look.Mean(s.Face);
                    return true;
                }

                Dress(ref s, look, mesh.VertexColours != null ? mesh.ColourAt(meshHit) : look.Colour, mesh.VertexColours != null);
                return true;
            }

            s.Point = hit.Point;
            s.Normal = s.Face = hit.Normal.Dot(dir) > 0 ? -hit.Normal : hit.Normal;
            s.Distance = hit.Distance;
            s.Body = hit.Body;
            if (hit.Body == null)
            {
                if (ask != Ask.Shade) Ground(ref s, ask == Ask.Colour);
                return true;
            }

            var own = _looks.TryGetValue(hit.Body, out var l) ? l : LookOf(null, _runner.ColorOf(hit.Body)).Meant();
            if (ask == Ask.Shade)
            {
                s.Clear = own.Clear;
                return true;
            }

            var painted = _paint?.Invoke(hit.Body, hit.Point);
            if (ask == Ask.Colour)
            {
                s.Clear = own.Clear;
                s.Colour = painted is { } p ? Linear(p) : own.Mean(s.Face);
                return true;
            }

            Dress(ref s, own, painted ?? own.Colour, painted != null);
            return true;
        }

        /// <summary>
        /// [bas-isik] A face of a part's own model: its colour or what is printed on it, how it takes the light, its round faces round.
        /// Where nothing is printed on a clear label, what it lies on shows, or what is behind it.
        /// </summary>
        private bool Made(ref Surface s, VisualSurface mesh, LookMesh model, in RayHit hit, Vec3 from, Vec3 dir, double reach, SceneBody? past, VisualSurface? pastMesh, Ask ask)
        {
            s.Part = model.MaterialAt(hit.Triangle);
            var m = model.Materials[s.Part];
            if (ask == Ask.Shade && (m.Own || m.Picture is not { Clear: true }))
            {
                (s.Clear, s.Shell) = m.Own ? (_meshLooks[mesh.Key].Clear, false) : (m.Clear, m.Clear > 0);
                return true;
            }

            if (ask == Ask.Colour && m.Picture is not { Clear: true } && (m.Screen == null || mesh.Screens == null))
            {
                if (m.Own) (s.Clear, s.Colour) = (_meshLooks[mesh.Key].Clear, _meshLooks[mesh.Key].Mean(s.Face));
                else (s.Clear, s.Shell, s.Colour) = (m.Clear, m.Clear > 0, m.Picture != null ? model.MeanAt(hit, m.Picture) : m.Linear.Colour);
                return true;
            }

            var n = mesh.Turned(model.NormalAt(hit));
            double l = n.Length;
            if (l > 1e-6) s.Normal = n.Dot(s.Face) >= 0 ? n / l : n / -l;
            if (m.Own)
            {
                var own = _meshLooks[mesh.Key];
                Dress(ref s, own, own.Colour, false);
                return true;
            }

            (s.Rough, s.Metal, s.Clear, s.Index, s.Shell) = (m.Rough, m.Metal, m.Clear, 1.5, m.Clear > 0);
            s.Own = m.Linear.Glow;
            if (m.Lamp >= 0 && mesh.Lamps is { } lit && m.Lamp < lit.Count) s.Own = Linear((lit[m.Lamp].R / 255.0, lit[m.Lamp].G / 255.0, lit[m.Lamp].B / 255.0));
            double wide = s.Distance * _pixel / Math.Max(0.2, Math.Abs(s.Face.Dot(dir)));
            if (m.Screen != null && mesh.Screens is { } shown && shown.TryGetValue(s.Part, out var screen))
            {
                var dot = model.ShownAt(hit, screen.Picture, wide);
                var light = new Rgb(dot.R, dot.G, dot.B);
                (s.Colour, s.Own) = screen.Lit ? (m.Linear.Colour, light) : (light, default);   // (a panel or a backlight is as bright as white paper in a lit room)
                return true;
            }

            if (m.Picture == null)
            {
                s.Colour = m.Linear.Colour;
                return true;
            }

            var ink = model.PictureAt(hit, m.Picture, wide);
            s.Colour = new Rgb(ink.R, ink.G, ink.B);
            if (ink.Metal > 0) (s.Metal, s.Rough) = (ink.Metal, s.Rough + (0.25 - s.Rough) * ink.Metal);
            if (ink.A > 0.996) return true;
            const double on = 1e-6;   // (a label lies a few thousandths of a millimetre or more over what it is on)
            double gone = s.Distance + on;
            if (Cast(from + dir * gone, dir, reach - gone, past, pastMesh, out var under, ask))
            {
                under.Distance += gone;
                if (under.Distance - s.Distance < 1e-3 || ink.A < 0.01)
                {
                    under.Colour = under.Colour * (1 - ink.A) + s.Colour * ink.A;
                    under.Metal *= 1 - ink.A;
                    under.Rough += (s.Rough - under.Rough) * ink.A;
                    s = under;
                    return true;
                }
            }
            else if (ink.A < 0.01) return false;

            (s.Clear, s.Shell) = (1 - ink.A, true);
            return true;
        }

        /// <summary>Where a ray goes on from a clear thing it met: past the whole of a body or a liquid, just past a model's shell.</summary>
        private static void Beyond(in Surface s, Vec3 dir, out Vec3 from, out SceneBody? past, out VisualSurface? pastMesh)
        {
            (past, pastMesh) = s.Shell ? (null, null) : (s.Body, s.Mesh);
            from = s.Shell ? s.Point + dir * 1e-5 : s.Point;
        }

        private readonly Dictionary<SceneBody, List<SceneBody>> _without = new Dictionary<SceneBody, List<SceneBody>>();

        private List<SceneBody> Without(SceneBody body)
        {
            lock (_without)
            {
                if (!_without.TryGetValue(body, out var list)) _without[body] = list = _solids.Where(b => !ReferenceEquals(b, body)).ToList();
                return list;
            }
        }

        /// <summary>The floor's material and a track's lines as they are; else a pale floor of 25 cm tiles, its joints a little darker.</summary>
        private void Ground(ref Surface s, bool mean = false)
        {
            s.Rough = 0.75;
            s.Index = 1.5;
            var floor = s.Normal.Z > 0.8 ? _runner.Floor : null;
            if (s.Normal.Z >= 0.9999 && Laid(s.Point, floor) is { } name && floor?.Covered(s.Point.X, s.Point.Y) != true)
            {
                // [zemin-render] the picture the world's scene lays, a pixel as wide as it is there
                var c = mean ? FloorPattern.MeanAt(name, s.Point.X, s.Point.Y, _env!.Width, _env.Depth) : FloorPattern.At(name, s.Point.X, s.Point.Y, _env!.Width, _env.Depth, s.Distance * _pixel);
                s.Colour = new Rgb(Math.Min(1, c.R), Math.Min(1, c.G), Math.Min(1, c.B));
                s.Rough = FloorPattern.Roughness(name);
                s.Metal = FloorPattern.Metallic(name);
                return;
            }

            if (floor != null)
            {
                double r = floor.Reflectance(s.Point.X, s.Point.Y);
                s.Colour = Linear((r, r, r * 0.98));
                return;
            }

            if (s.Normal.Z < 0.9999)
            {
                s.Colour = Linear((0.46, 0.47, 0.40));   // a hill
                return;
            }

            double x = s.Point.X / 0.25, y = s.Point.Y / 0.25, u = Math.Abs(x - Math.Round(x)) * 0.25, v = Math.Abs(y - Math.Round(y)) * 0.25;
            double joint = Math.Min(u, v), tone = 0.50 + 0.03 * (SurfacePattern.Hash((int)Math.Floor(x), (int)Math.Floor(y), 3) - 0.5);
            // (a joint 3 mm wide; from afar as wide as a pixel and as much paler)
            double wide = Math.Max(0.0015, s.Distance * 0.0006), dark = joint < wide ? 0.12 * 0.0015 / wide : 0;
            s.Colour = Linear((tone - dark, tone - dark, (tone - dark) * 0.985));
        }

        /// <summary>The flat ground's own colour at a place seen from this far.</summary>
        internal Rgb GroundAt(double x, double y, double away)
        {
            var s = new Surface { Point = new Vec3(x, y, 0), Normal = Vec3.UnitZ, Distance = away };
            Ground(ref s);
            return s.Colour;
        }

        private readonly WorldSpec? _env;

        /// <summary>[zemin-render] What the floor is made of at a place: a patch's material, else the floor's own as far as it reaches; null where it has no look.</summary>
        private string? Laid(Vec3 p, RunnerFloor? floor)
        {
            if (_env == null) return null;
            if (floor != null)
                foreach (var patch in floor.Regions)
                    if (patch.Contains(p.X, p.Y) && FloorPattern.Name(patch.Material) is { } own) return own;
            return _env.Endless || (Math.Abs(p.X) <= _env.Width / 2 && Math.Abs(p.Y) <= _env.Depth / 2) ? _floorName : null;
        }

        private readonly string? _floorName;

        /// <summary>How much of a part's colour is left in the mean of its pattern.</summary>
        private static double MeanOf(string id) => id is "fircalanmis" or "baski" ? 0.98 : id is "baski-ust" ? 0.975 : 0.97;

        private void Dress(ref Surface s, Look look, (double R, double G, double B) colour, bool painted)
        {
            s.Rough = look.Rough;
            s.Metal = look.Metal;
            s.Clear = look.Clear;
            s.Index = s.Mesh != null && !s.Mesh.ReplacesBody ? 1.333 : 1.5;
            if (painted)
            {
                (s.Rough, s.Metal, s.Colour) = (0.8, 0, Linear(colour));
                return;
            }

            // the pattern where the face it is on lies in the part: across the axis the face looks along
            var n = look.Orientation.InverseRotate(s.Normal);
            double ax = Math.Abs(n.X), ay = Math.Abs(n.Y), az = Math.Abs(n.Z);
            bool top = az >= ax && az >= ay;
            string id = top ? look.Top : look.Side;
            var physical = SurfacePattern.Physical(id);
            if (physical.Roughness > 0) (s.Rough, s.Metal) = (physical.Roughness, Math.Max(0, physical.Metallic));
            if (!SurfacePattern.Has(id))
            {
                s.Colour = Linear(SurfacePattern.Tone(id, colour));
                return;
            }

            var p = look.Orientation.InverseRotate(s.Point - look.Position);
            double tile = SurfacePattern.TileSize(id), step = tile / 512;
            var (eu, ev) = top ? (Vec3.UnitX, Vec3.UnitY) : ax >= ay ? (Vec3.UnitY, Vec3.UnitZ) : (Vec3.UnitX, Vec3.UnitZ);
            double u = p.Dot(eu) / tile, v = p.Dot(ev) / tile;
            // from afar a pattern finer than a pixel is its mean: kept, it would only be noise
            double seen = Math.Max(0, Math.Min(1, 1.5 - 2.5 * s.Distance * _pixel / SurfacePattern.Finest(id)));
            var full = SurfacePattern.Colour(id, u, v, colour, s.Distance * _pixel);
            double mean = MeanOf(id);
            s.Colour = Linear((colour.R * mean + (full.R - colour.R * mean) * seen, colour.G * mean + (full.G - colour.G * mean) * seen, colour.B * mean + (full.B - colour.B * mean) * seen));
            if (physical.Relief > 0 && seen > 0)
            {
                double h = SurfacePattern.Height(id, u, v);
                double du = (SurfacePattern.Height(id, u + step / tile, v) - h) * 6 * physical.Relief * seen, dv = (SurfacePattern.Height(id, u, v + step / tile) - h) * 6 * physical.Relief * seen;
                var bent = (s.Normal - look.Orientation.Rotate(eu) * du - look.Orientation.Rotate(ev) * dv).Normalized();
                s.Normal = bent;
                s.Rough = Math.Max(0.05, Math.Min(1, s.Rough * (1 + physical.Spread * (0.5 - h) * 2 * seen)));
            }
        }

        // ------------------------------------------------------------------ light

        private static double Schlick(double cos, double f0) => f0 + (1 - f0) * Math.Pow(1 - Math.Max(0, Math.Min(1, cos)), 5);

        /// <summary>How much of the sun's disc a point sees along one ray (1 or the share clear things on the way let through).</summary>
        private double SunSeen(Vec3 from, Vec3 dir)
        {
            double share = _steam.Count > 0 ? SteamShade(from, dir) : 1;   // [buhar-hacim]
            SceneBody? past = null;
            VisualSurface? pastMesh = null;
            for (int i = 0; i < 6; i++)
            {
                if (!Cast(from, dir, 50, past, pastMesh, out var s, Ask.Shade)) return share;
                if (!(s.Clear > 0)) return 0;
                share *= s.Clear;
                Beyond(s, dir, out from, out past, out pastMesh);
            }

            return share;
        }

        private Vec3 ToSun(ref Dice dice)
        {
            double r = Math.Sqrt(dice.Next()) * SunRadius, a = 2 * Math.PI * dice.Next();
            return (_sun + _sunU * (r * Math.Cos(a)) + _sunV * (r * Math.Sin(a))).Normalized();
        }

        /// <summary>The light a ray brings: what it meets, lit; the sky where it meets nothing.</summary>
        /// <param name="rays">Rays to the sky from what it meets: as many as the picture's own points get where it only came through something clear, else one.</param>
        /// <param name="glows">Whether it sees a lamp shine: not off a rough thing, whose blurred glint of each lamp is worked out from the lamp itself.</param>
        private Rgb Trace(Vec3 from, Vec3 dir, double reach, SceneBody? past, VisualSurface? pastMesh, int depth, ref Dice dice, int rays = 1, bool glows = true)
        {
            bool any = Cast(from, dir, reach, past, pastMesh, out var s);
            var light = any ? Lit(s, dir, depth, rays, glows, ref dice, out var sky, out var albedo, out var sheen, out var mirrored) + SkyOver(s.Point, s.Face, sky, depth) * albedo + sheen * mirrored : Sky(dir);
            if (_steam.Count > 0 && depth <= 4) light = light * Through(from, dir, any ? s.Distance : reach, ref dice, out var sent) + sent;
            return light;
        }

        /// <summary>
        /// [buhar-hacim] Light that comes along a ray through the steam before it: each piece of steam takes its share out of it and
        /// sends on the sun's and the sky's that reaches it. Droplets of 5 µm take up no light and throw most of it on ahead
        /// (g about 0.85) and a fifth to the sides and back; in a thick cloud it is thrown on many times, each time less one way (the sum of three orders, each half
        /// as strong, as deep and as one-sided as the last: Wrenninge and others 2013).
        /// </summary>
        /// <returns>The share of the light behind it that comes through; <paramref name="sent"/> its own.</returns>
        private double Through(Vec3 from, Vec3 dir, double reach, ref Dice dice, out Rgb sent)
        {
            double left = 1;
            sent = new Rgb();
            foreach (var v in _steam)
            {
                if (!v.Crosses(from, dir, reach, out double near, out double far)) continue;
                int steps = Math.Max(8, Math.Min(96, (int)Math.Ceiling((far - near) / (0.12 * v.Grain))));
                double step = (far - near) / steps, cos = dir.Dot(_sun), off = dice.Next();
                var sky = (Sky(Vec3.UnitZ) * 2 + Sky(new Vec3(1, 0, 0.2)) * 2 + Sky(-Vec3.UnitZ)) * 0.2;
                for (int i = 0; i < steps && left > 0.01; i++)
                {
                    float e = v.Read(from + dir * (near + (i + off) * step), out float sun, out float open);
                    if (!(e > 1e-4f)) continue;
                    double through = Math.Exp(-e * step), lit = 0, depth = -Math.Log(Math.Max(1e-6, sun)), strong = 1;
                    for (int o = 0; o < 3; o++, strong *= 0.5) lit += strong * Math.Exp(-depth * strong) * (o == 0 ? 0.8 * Ahead(cos, 0.85) + 0.2 / (4 * Math.PI) : Ahead(cos, 0.85 * strong));
                    double share = left * (1 - through);
                    sent += (Day * lit + sky * (0.35 + 0.65 * open)) * share;
                    left *= through;
                }
            }

            return left;
        }

        /// <summary>The share of the sun's light that comes to a point through the steam on the way.</summary>
        private double SteamShade(Vec3 from, Vec3 dir)
        {
            double depth = 0;
            foreach (var v in _steam)
            {
                if (!v.Crosses(from, dir, 50, out double near, out double far)) continue;
                const int steps = 12;
                for (int i = 0; i < steps; i++) depth += v.Read(from + dir * (near + (i + 0.5) * (far - near) / steps), out _, out _) * (far - near) / steps;
            }

            return Math.Exp(-depth);
        }

        /// <summary>Henyey and Greenstein's share of light thrown on at an angle (per steradian).</summary>
        private static double Ahead(double cos, double g) => (1 - g * g) / (4 * Math.PI * Math.Pow(Math.Max(1e-6, 1 + g * g - 2 * g * cos), 1.5));

        /// <summary>
        /// The light a surface sends back along a ray but two parts given apart so a picture can average them over its neighbours: the
        /// sky's (still to be looked at: <see cref="SkyOver"/>, and the colour it goes on), and what it mirrors (and the share of it that comes back).
        /// </summary>
        private Rgb Lit(in Surface s, Vec3 dir, int depth, int rays, bool glows, ref Dice dice, out SkyAsked sky, out Rgb albedo, out Rgb sheen, out Rgb mirrored)
        {
            albedo = sheen = mirrored = default;
            sky = default;
            var n = s.Normal.Dot(dir) < -1e-3 ? s.Normal : s.Face;
            double nv = Math.Max(1e-3, -n.Dot(dir));
            var glow = glows ? Glow(s) : s.Own;   // [bas-isik] a lit LED or bulb
            if (s.Clear > 0) return (s.Shell ? Shell(s, dir, n, nv, depth, rays, glows, ref dice) : Through(s, dir, n, nv, depth, rays, glows, ref dice)) + glow;
            double f0d = Math.Pow((s.Index - 1) / (s.Index + 1), 2);
            var f0 = new Rgb(f0d, f0d, f0d) * (1 - s.Metal) + s.Colour * s.Metal;
            albedo = s.Colour * (1 - s.Metal);
            // (what a rough thing mirrors is its blur: a sharp glint there would come as a few white specks)
            double a = Math.Max(rays > 1 ? 0.02 : 0.12, s.Rough * s.Rough);
            var above = s.Point + s.Face * 1e-4;
            var light = new Rgb();

            // the sun
            var l = ToSun(ref dice);
            double nl = n.Dot(l);
            if (nl > 0 && s.Face.Dot(l) > 0)
            {
                double seen = SunSeen(above, l);
                if (seen > 0) light += Reflected(n, dir, l, nv, nl, a, f0, albedo) * Day * (nl * seen);
            }

            // [bas-isik] the world's lamps: each one's light at the point, as far as nothing stands between
            foreach (var lamp in _lamps)
            {
                if (!Toward(lamp, s.Point, out var to, out double e, out double reach)) continue;
                double nlamp = n.Dot(to);
                if (nlamp <= 0 || s.Face.Dot(to) <= 0) continue;
                double through = LampSeen(above, to, reach, lamp);
                // (a lamp with a size is mirrored as wide as it looks from there: Karis 2013)
                double wide = lamp.Emitter.Kind == SceneKind.Directional ? a : Math.Min(1, a + Math.Sqrt(lamp.Wide) / (2 * Math.Max(1e-3, reach)));
                if (through > 0) light += Reflected(n, dir, to, nv, nlamp, wide, f0, albedo) * lamp.Colour * (e * nlamp * through);
            }

            // what it mirrors (Karis' fit of the share a rough surface sends back)
            double q0 = 1 - s.Rough, q1 = 0.0425 - 0.0275 * s.Rough, q2 = 1.04 - 0.572 * s.Rough, q3 = -0.04 + 0.022 * s.Rough;
            double a004 = Math.Min(q0 * q0, Math.Pow(2, -9.28 * nv)) * q0 + q1, ab0 = -1.04 * a004 + q2, ab1 = 1.04 * a004 + q3;
            mirrored = new Rgb(f0.R * ab0 + ab1, f0.G * ab0 + ab1, f0.B * ab0 + ab1);
            if (depth < Deepest && (s.Rough < 0.6 || s.Metal > 0.5))
            {
                int looks = rays > 1 && s.Rough > 0.15 ? 6 : 1;
                var seen = new Rgb();
                for (int i = 0; i < looks; i++)
                {
                    var m = Facet(n, a, ref dice);
                    var r = dir - m * (2 * dir.Dot(m));
                    if (r.Dot(s.Face) <= 1e-3) r = (dir - n * (2 * dir.Dot(n))).Normalized();
                    if (r.Dot(s.Face) <= 1e-3) r = s.Face;
                    // (a rough thing's blur of something small and very bright, a joint right by a lit die: a few rays find it, as specks; no ray counts for more than white)
                    var one = Trace(above, r.Normalized(), _far, null, null, depth + 1, ref dice, 1, s.Rough <= 0.15);
                    seen += s.Rough > 0.15 ? Shown(one) : one;
                }

                sheen = seen * (1.0 / looks);
            }
            else sheen = Sky((dir - n * (2 * dir.Dot(n))).Normalized()) * 0.6;

            albedo *= 1 - mirrored.Light;
            double turn = dice.Next(), shift = dice.Next();
            sky = new SkyAsked(n, turn, shift, rays);
            return light + glow;
        }

        /// <summary>[bas-gpu] What is still to be looked at of a place's sky: the rays over its half of it hang on nothing but this and the place, and nothing on them.</summary>
        private readonly struct SkyAsked
        {
            public SkyAsked(Vec3 normal, double turn, double shift, int rays) => (Normal, Turn, Shift, Rays) = (normal, (float)turn, (float)shift, rays);

            public readonly Vec3 Normal;
            public readonly float Turn, Shift;   // (a die's 24 bits: a float holds them whole)
            public readonly int Rays;            // 0: none are asked
        }

        /// <summary>The sky and what stands between, over π: rays over the hemisphere, close to even for few of them (a Fibonacci spiral turned by the pixel).</summary>
        private Rgb SkyOver(Vec3 point, Vec3 face, in SkyAsked p, int depth)
        {
            var light = new Rgb();
            if (p.Rays == 0) return light;
            Vec3 above = point + face * 1e-4, n = p.Normal;
            var t = n.AnyPerpendicular();
            var b = n.Cross(t);
            for (int i = 0; i < p.Rays; i++)
            {
                double u = (i + (double)p.Shift) / p.Rays, phi = 2 * Math.PI * ((double)p.Turn + i * 0.6180339887498949);
                double r = Math.Sqrt(u), z = Math.Sqrt(Math.Max(0, 1 - u));
                var d = t * (r * Math.Cos(phi)) + b * (r * Math.Sin(phi)) + n * z;
                if (d.Dot(face) <= 1e-3) continue;
                light += depth < 2 ? Shown(Bounce(above, d), 2 * GlowMost) : Sky(d);   // (nor here: see the blur in Lit)
            }

            return light * (1.0 / p.Rays);
        }

        private Rgb Glow(in Surface s) =>
            s.Mesh?.Look != null ? _lensGlow.TryGetValue((s.Mesh, s.Part), out var lit) ? s.Own + lit : s.Own :
            s.Body != null && _glow.TryGetValue(s.Body, out var g) ? g : s.Mesh != null && _meshGlow.Count > 0 && _meshGlow.TryGetValue(s.Mesh.Key, out var m) ? m : default;

        /// <summary>What a surface sends back toward the eye of light coming from <paramref name="l"/>, per unit of irradiance (diffuse and GGX).</summary>
        private static Rgb Reflected(Vec3 n, Vec3 dir, Vec3 l, double nv, double nl, double a, Rgb f0, Rgb albedo)
        {
            var h = (l - dir).Normalized();
            double nh = Math.Max(0, n.Dot(h)), vh = Math.Max(0, -h.Dot(dir)), a2 = a * a, d = nh * nh * (a2 - 1) + 1;
            double k = (a + 1) * (a + 1) / 8, dg = a2 / (Math.PI * d * d) * (nv / (nv * (1 - k) + k)) * (nl / (nl * (1 - k) + k)) / (4 * nv * nl + 1e-4);
            double p = Math.Pow(1 - vh, 5);
            var f = new Rgb(f0.R + (1 - f0.R) * p, f0.G + (1 - f0.G) * p, f0.B + (1 - f0.B) * p);
            var diffuse = new Rgb((1 - f.R) * albedo.R, (1 - f.G) * albedo.G, (1 - f.B) * albedo.B) * (1 / Math.PI);
            return diffuse + f * dg;
        }

        /// <summary>
        /// [bas-isik] A lamp's light at a point: the way to it, the irradiance it gives a face turned to it (the picture's measure),
        /// and how far a shadow ray goes. A point's or a spot's intensity over the distance squared within its reach; a directional
        /// light's lux along its rays.
        /// </summary>
        private bool Toward(in Lamp lamp, Vec3 at, out Vec3 to, out double irradiance, out double reach)
        {
            if (lamp.Emitter.Kind == SceneKind.Directional)
            {
                (to, irradiance, reach) = (-lamp.Axis, lamp.Flux * _perLux, 50);
                return irradiance > 0;
            }

            var v = lamp.Position - at;
            double d = v.Length;
            to = d > 1e-9 ? v / d : Vec3.UnitZ;
            reach = d;
            irradiance = 0;
            if (d < 1e-4) return false;
            double perLumen = lamp.Emitter.IntensityPerLumen(-to.Dot(lamp.Axis));
            irradiance = lamp.Flux * perLumen / Math.Max(d * d, lamp.Wide) * lamp.Emitter.Window(d) * _perLux;
            return irradiance > 0;
        }

        /// <summary>[bas-isik] How much of a lamp a point sees: 1, the share clear things on the way let through, or none; the lamp's own body does not shade it.</summary>
        private double LampSeen(Vec3 from, Vec3 dir, double reach, in Lamp lamp)
        {
            double share = 1;
            SceneBody? past = lamp.Body;
            VisualSurface? pastMesh = null;
            for (int i = 0; i < 6; i++)
            {
                if (!Cast(from, dir, reach, past, pastMesh, out var s, Ask.Shade) || s.Distance >= reach - 1e-4) return share;
                if (s.Body != null && ReferenceEquals(s.Body, lamp.Body)) return share;
                // (of a board only the lens itself: its other parts shade it)
                if (s.Mesh != null && string.Equals(s.Mesh.Key, lamp.Object, StringComparison.OrdinalIgnoreCase) && (lamp.Part.Length == 0 || s.Mesh.Look?.Materials[s.Part].Lens == lamp.Part)) return share;
                if (!(s.Clear > 0)) return 0;
                share *= s.Clear;
                reach -= s.Distance;
                Beyond(s, dir, out from, out past, out pastMesh);
            }

            return share;
        }

        /// <summary>The light that comes to a matt surface from a direction: the sky's, or what a thing there sends on (the sun on it and the sky over it, no further).</summary>
        private Rgb Bounce(Vec3 from, Vec3 d)
        {
            if (!Cast(from, d, 8, null, null, out var s, Ask.Colour)) return Sky(d);
            if (s.Clear > 0) return Sky(d) * s.Clear;
            double nl = s.Face.Dot(_sun);
            var got = Sky(s.Face) * 0.55;
            if (nl > 0 && SunSeen(s.Point + s.Face * 1e-4, _sun) is var seen && seen > 0) got += Day * (nl * seen / Math.PI);
            foreach (var lamp in _lamps)
            {
                // [bas-isik] what a lamp lights there sends on too, where it is worth a ray (a thousandth of the daylight)
                if (!Toward(lamp, s.Point, out var to, out double e, out double reach)) continue;
                double cos = s.Face.Dot(to);
                if (cos <= 0 || e * cos < 1e-3 * _perLux * 400) continue;
                double through = LampSeen(s.Point + s.Face * 1e-4, to, reach, lamp);
                if (through > 0) got += lamp.Colour * (e * cos * through / Math.PI);
            }

            return s.Colour * got;   // (a lit LED seen here sends nothing more: its light came straight from it above)
        }

        /// <summary>A facet's normal about <paramref name="n"/>, GGX's spread of roughness <paramref name="a"/>.</summary>
        private static Vec3 Facet(Vec3 n, double a, ref Dice dice)
        {
            double u = dice.Next() * 0.98, phi = 2 * Math.PI * dice.Next();
            double cos = Math.Sqrt((1 - u) / (1 + (a * a - 1) * u)), sin = Math.Sqrt(Math.Max(0, 1 - cos * cos));
            var t = n.AnyPerpendicular();
            return (t * (sin * Math.Cos(phi)) + n.Cross(t) * (sin * Math.Sin(phi)) + n * cos).Normalized();
        }

        /// <summary>Glass or water: what it mirrors by Fresnel, the rest bent into it and on to what is behind, tinted by it.</summary>
        private Rgb Through(in Surface s, Vec3 dir, Vec3 n, double nv, int depth, int rays, bool glows, ref Dice dice)
        {
            double f0 = Math.Pow((s.Index - 1) / (s.Index + 1), 2), f = Schlick(nv, f0);
            var above = s.Point + s.Face * 1e-4;
            var mirror = (dir - n * (2 * dir.Dot(n))).Normalized();
            var back = depth < Deepest ? Trace(above, mirror, _far, s.Body, s.Mesh, depth + 1, ref dice) : Sky(mirror);
            // the sun's glint on it
            var h = (_sun - dir).Normalized();
            double glint = Math.Pow(Math.Max(0, n.Dot(h)), 1500) * 40;
            if (glint > 1e-3 && SunSeen(above, _sun) > 0) back += Day * glint;
            // into it, bent, and out again where it leaves a solid (water's far side is its floor: the ray goes on from there)
            var bent = Bend(dir, n, 1 / s.Index, out _);
            var from = s.Point - s.Face * 1e-4;
            if (s.Body != null && _scene != null)
            {
                double across = 2.1 * s.Body.EffectiveShape!.BoundingRadius + 1e-3;
                for (int turn = 0; turn < 3; turn++)
                {
                    // the far side of a convex solid: what a ray from beyond it, coming back, meets first
                    if (!_scene.RaycastAmong(from + bent * across, -bent, across, out var end, Only(s.Body), false)) break;
                    var inward = end.Normal.Dot(bent) > 0 ? -end.Normal : end.Normal;
                    var gone = Bend(bent, inward, s.Index, out bool whole);
                    if (whole)
                    {
                        (from, bent) = (end.Point + inward * 1e-4, gone);   // too steep: all of it goes back in
                        continue;
                    }

                    (from, bent) = (end.Point + inward * 1e-4, gone);   // (from just inside it, which the ray looks past: what it stands on may start right there)
                    break;
                }
            }

            var behind = depth < Deepest ? Trace(from, bent, _far, s.Body, s.Mesh, depth + 1, ref dice, rays, glows) : Sky(bent);
            var tint = s.Colour;
            double most = Math.Max(1e-3, Math.Max(tint.R, Math.Max(tint.G, tint.B)));
            var through = new Rgb(1 - (1 - tint.R / most) * (1 - s.Clear), 1 - (1 - tint.G / most) * (1 - s.Clear), 1 - (1 - tint.B / most) * (1 - s.Clear));
            var body = tint * (Sky(n).Light * (1 - s.Clear));
            return back * f + (behind * through * s.Clear + body) * (1 - f);
        }

        /// <summary>
        /// [bas-isik] A clear shell of a part's model (an LED's lens, a bulb, a clear cover): what it mirrors by Fresnel, its own colour as
        /// far as it hides, and the rest straight on through it, tinted by it.
        /// </summary>
        private Rgb Shell(in Surface s, Vec3 dir, Vec3 n, double nv, int depth, int rays, bool glows, ref Dice dice)
        {
            double f = Schlick(nv, Math.Pow((s.Index - 1) / (s.Index + 1), 2)), hides = 1 - s.Clear;
            var above = s.Point + s.Face * 1e-4;
            var mirror = (dir - n * (2 * dir.Dot(n))).Normalized();
            var back = depth == 0 ? Trace(above, mirror, _far, null, null, depth + 1, ref dice) : Sky(mirror);
            var h = (_sun - dir).Normalized();
            double glint = Math.Pow(Math.Max(0, n.Dot(h)), 600) * 16, day = n.Dot(_sun);
            double sun = depth < 2 && (glint > 1e-3 || day > 0) ? SunSeen(above, _sun) : 0;
            if (glint > 1e-3) back += Day * (glint * sun);
            var behind = depth < Deepest ? Trace(s.Point + dir * 1e-5, dir, _far, null, null, depth + 1, ref dice, rays, glows) : Sky(dir);
            double most = Math.Max(1e-3, Math.Max(s.Colour.R, Math.Max(s.Colour.G, s.Colour.B)));
            var tint = new Rgb(1 - (1 - s.Colour.R / most) * hides, 1 - (1 - s.Colour.G / most) * hides, 1 - (1 - s.Colour.B / most) * hides);
            var body = s.Colour * (Sky(n) * 0.8 + Day * (Math.Max(0, day) * sun / Math.PI)) * hides;
            return back * f + (behind * tint * s.Clear + body) * (1 - f);
        }

        /// <summary>A ray through a surface whose normal faces it, by Snell; where it meets it too steeply from within, all of it back.</summary>
        private static Vec3 Bend(Vec3 dir, Vec3 n, double eta, out bool whole)
        {
            double cos = -n.Dot(dir), k = 1 - eta * eta * (1 - cos * cos);
            whole = k < 0;
            return (whole ? dir + n * (2 * cos) : dir * eta + n * (eta * cos - Math.Sqrt(k))).Normalized();
        }

        private readonly Dictionary<SceneBody, SceneBody[]> _only = new Dictionary<SceneBody, SceneBody[]>();

        private SceneBody[] Only(SceneBody body)
        {
            lock (_only)
            {
                if (!_only.TryGetValue(body, out var one)) _only[body] = one = new[] { body };
                return one;
            }
        }

        // ------------------------------------------------------------------ the picture

        private static double Aces(double x) => Math.Max(0, Math.Min(1, x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14)));

        private static byte Display(double c, double exposure)
        {
            double v = Aces(c * exposure);
            v = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Round(255 * Math.Max(0, Math.Min(1, v)));
        }

        /// <summary>
        /// The picture (rgb8): each pixel's ray as <paramref name="ray"/> gives it. Two passes: the light at each pixel, its sky's part
        /// apart; then that part averaged over the pixels round it on the same surface, and the whole put together.
        /// </summary>
        public byte[] Picture(int w, int h, Func<int, int, (Vec3 From, Vec3 Ray, double Reach, double Start)> ray, double exposure, bool oneCore)
        {
            var light = Light(w, h, ray, oneCore);
            var data = new byte[w * h * 3];
            for (int k = 0; k < light.Length; k++)
            {
                data[k * 3] = Display(light[k].R, exposure);
                data[k * 3 + 1] = Display(light[k].G, exposure);
                data[k * 3 + 2] = Display(light[k].B, exposure);
            }

            return data;
        }

        /// <summary>The light at each pixel, before the exposure and the display's tones.</summary>
        internal Rgb[] Light(int w, int h, Func<int, int, (Vec3 From, Vec3 Ray, double Reach, double Start)> ray, bool oneCore)
        {
            var rest = new Rgb[w * h];
            var sky = new Rgb[w * h];
            var colour = new Rgb[w * h];
            var sheen = new Rgb[w * h];
            var mirrored = new Rgb[w * h];
            var rough = new double[w * h];
            var normal = new Vec3[w * h];
            var point = new Vec3[w * h];
            var pixel = new double[w * h];   // a pixel's width there, 0 where the sky is
            void Each(Action<int> row)
            {
                if (oneCore || Environment.ProcessorCount < 2) for (int v = 0; v < h; v++) row(v);
                else RayCamera.Rows(h, row);
            }

            Each(v =>
            {
                var asked = new SkyAsked[w];
                for (int u = 0; u < w; u++)
                {
                    int k = v * w + u;
                    var dice = new Dice(u, v, _seed);
                    var (from, dir, reach, _) = ray(u, v);
                    if (!(reach > 0) || !Cast(from, dir, reach, null, null, out var s))
                    {
                        rest[k] = Sky(dir);
                        if (_steam.Count > 0 && reach > 0) rest[k] = rest[k] * Through(from, dir, reach, ref dice, out var haze) + haze;
                        continue;
                    }

                    rest[k] = Lit(s, dir, 0, SkyRays, true, ref dice, out asked[u], out colour[k], out sheen[k], out mirrored[k]);
                    if (_steam.Count > 0)
                    {
                        // what the steam before it leaves of the surface's light, and its own: the parts averaged later are dimmed alike
                        double kept = Through(from, dir, s.Distance, ref dice, out var own);
                        rest[k] = rest[k] * kept + own;
                        colour[k] *= kept;
                        mirrored[k] *= kept;
                    }

                    rough[k] = s.Rough;
                    normal[k] = s.Face;
                    point[k] = s.Point;
                    pixel[k] = Math.Max(1e-6, s.Distance * 2 / w);
                }

                // [bas-gpu] most of a picture's rays: they are only added up, so whoever finds what they meet may take a row, or the whole picture, at once
                for (int u = 0; u < w; u++) sky[v * w + u] = SkyOver(point[v * w + u], normal[v * w + u], asked[u], 0);
            });

            var picture = new Rgb[w * h];
            const int reachPx = 3;
            Each(v =>
            {
                for (int u = 0; u < w; u++)
                {
                    int k = v * w + u;
                    var sum = sky[k];
                    var shine = sheen[k];
                    if (pixel[k] > 0)
                    {
                        // (a mirror's picture is sharp: only what a rough one blurs anyway is averaged, as wide as it blurs)
                        double weight = 1, shineWeight = 1, blur = rough[k] < 0.12 ? 0 : 1 / (2 * Math.Pow(4 * rough[k], 2));
                        for (int dv = -reachPx; dv <= reachPx; dv++)
                        for (int du = -reachPx; du <= reachPx; du++)
                        {
                            int x = u + du, y = v + dv;
                            if (du == 0 && dv == 0 || x < 0 || y < 0 || x >= w || y >= h) continue;
                            int q = y * w + x;
                            if (!(pixel[q] > 0) || normal[q].Dot(normal[k]) < 0.95) continue;
                            // on the same plane, within a pixel or so of it
                            if (Math.Abs((point[q] - point[k]).Dot(normal[k])) > 1.5 * pixel[k]) continue;
                            double g = Math.Exp(-(du * du + dv * dv) / 6.0);
                            sum += sky[q] * g;
                            weight += g;
                            if (blur <= 0 || Math.Abs(rough[q] - rough[k]) > 0.15) continue;
                            double m = Math.Exp(-(du * du + dv * dv) * blur) * Math.Pow(Math.Max(0, normal[q].Dot(normal[k])), 60);
                            shine += sheen[q] * m;
                            shineWeight += m;
                        }

                        sum *= 1 / weight;
                        shine *= 1 / shineWeight;
                    }

                    picture[k] = rest[k] + sum * colour[k] + shine * mirrored[k];
                }
            });

            return picture;
        }
    }
}
