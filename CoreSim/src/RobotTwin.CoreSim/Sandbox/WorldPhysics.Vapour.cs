using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    // [vapour] What a liquid evaporates and boils off rises into the room as puffs of air carrying its vapour: each one
    // buoyant for its warmth and for the vapour in it (water vapour lighter than air, ethanol's heavier), slowed by the air
    // and growing as it takes the room's air in, so it cools and thins as a real thermal does. Where its vapour is more than
    // the air at its temperature holds, the excess condenses to a mist of droplets (visible steam), giving its latent heat
    // to the puff; diluted further, the mist evaporates again. A puff touching a surface colder than its dew point condenses
    // on it, its latent heat into that part; the film gathers, runs down a slope and drips back as the liquid's own
    // particles. The room's own moisture does the same on a part colder than its dew point (dew), and condensate on a part
    // warmer than that dries back into the room.
    public sealed partial class WorldPhysics
    {
        /// <summary>[vapour] A puff of air carrying a liquid's vapour, and the mist condensed in it.</summary>
        public sealed class VapourParcel
        {
            /// <summary>[vapour] The liquid it rose from.</summary>
            public LiquidItem Source { get; internal set; } = null!;

            /// <summary>[vapour] What it carries ("water", "ethanol").</summary>
            public string Species { get; internal set; } = "water";

            public Vec3 Position { get; internal set; }
            public Vec3 Velocity { get; internal set; }

            /// <summary>[vapour] Its radius (m): it grows as it takes the room's air in.</summary>
            public double Radius { get; internal set; }

            /// <summary>[vapour] The vapour it carries above the room's own (kg).</summary>
            public double Vapour { get; internal set; }

            /// <summary>[vapour] The droplets condensed in it (kg): the mist that makes steam visible.</summary>
            public double Mist { get; internal set; }

            /// <summary>[vapour] Its air's temperature (°C).</summary>
            public double Temperature { get; internal set; }

            /// <summary>[vapour] How long ago it left its liquid (s).</summary>
            public double Age { get; internal set; }

            public double Volume => 4.0 / 3 * Math.PI * Radius * Radius * Radius;

            /// <summary>[vapour] Its vapour's density above the room's (kg/m³).</summary>
            public double VapourDensity => Vapour / Volume;

            /// <summary>[vapour] Its mist's density (kg of droplets per m³).</summary>
            public double MistDensity => Mist / Volume;

            /// <summary>
            /// [vapour] How opaque its mist makes it across its middle (0–1): the droplets' extinction 3·LWC/(2·ρ_l·r_d) over its
            /// diameter, for the 5 µm droplets of fresh steam (<see cref="MistDropletRadius"/>).
            /// </summary>
            public double Opacity => MistOpacity(MistDensity, Radius);
        }

        /// <summary>
        /// [vapour] A film condensing on a part, one drop-spacing-sized spot of it: it runs down a slope and drips back as
        /// particles of its liquid.
        /// </summary>
        private sealed class CondensateSpot
        {
            public SceneBody Body = null!;
            public Vec3 Local, NormalLocal;
            public double Kg, Temperature;

            /// <summary>[f-kiragi] What of it is frozen (kg): frost, or its condensate frozen on a part below 0 °C. It does not run.</summary>
            public double Ice;

            /// <summary>What it is (a liquid's vapour: water off seawater).</summary>
            public string Species = "water";

            /// <summary>The liquid it falls as: the one whose steam it is, the world's own of its kind, or one made when it falls.</summary>
            public LiquidItem? Into;

            /// <summary>It ran down into its liquid's pool (a glass's wall into the water): it joins it a particle at a time.</summary>
            public bool AtPool;
        }

        /// <summary>
        /// [vapour] The condensate on the parts now (not yet dripped): where it is, its surface's normal, its mass (kg) and
        /// what it is (its liquid's vapour: water off seawater).
        /// </summary>
        public IReadOnlyList<(Vec3 Position, Vec3 Normal, double Kg, string Species)> Condensate =>
            _condensate.Values.Where(s => s.Kg > 0)
                .Select(s => (s.Body.Position + s.Body.Orientation.Rotate(s.Local), s.Body.Orientation.Rotate(s.NormalLocal), s.Kg, s.Species)).ToList();

        /// <summary>[f-kiragi] The frost on the parts now: where it is, its surface's normal, its mass (kg).</summary>
        public IReadOnlyList<(Vec3 Position, Vec3 Normal, double Kg)> Frost =>
            _condensate.Values.Where(s => s.Ice > 0)
                .Select(s => (s.Body.Position + s.Body.Orientation.Rotate(s.Local), s.Body.Orientation.Rotate(s.NormalLocal), s.Ice)).ToList();

        /// <summary>[f-kiragi] The frost on each object's parts now (kg), by the object's id.</summary>
        public Dictionary<string, double> FrostByObject()
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var s in _condensate.Values)
                if (s.Ice > 0 && _thermalByBody.TryGetValue(s.Body, out var node))
                {
                    string id = node.Item.Object.Id;
                    d[id] = (d.TryGetValue(id, out double k) ? k : 0) + s.Ice;
                }

            return d;
        }

        /// <summary>[vapour] The condensate on each object's parts now (kg), by the object's id.</summary>
        public Dictionary<string, double> CondensateByObject()
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var s in _condensate.Values)
                if (s.Kg > 0 && _thermalByBody.TryGetValue(s.Body, out var node))
                {
                    string id = node.Item.Object.Id;
                    d[id] = (d.TryGetValue(id, out double k) ? k : 0) + s.Kg;
                }

            return d;
        }

        private readonly List<VapourParcel> _vapour = new List<VapourParcel>();
        private readonly Dictionary<(SceneBody, long, string), CondensateSpot> _condensate = new Dictionary<(SceneBody, long, string), CondensateSpot>();   // [iki-yogusma] a spot of each species: ethanol on dew was counted, dried and dripped as water
        private readonly Dictionary<string, (double Mixed, double Condensed)> _vapourTotals = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<LiquidItem, double> _vapourPending = new Dictionary<LiquidItem, double>();
        private readonly HashSet<SceneBody> _steamed = new HashSet<SceneBody>();   // touched by a puff in the last vapour step
        private readonly Dictionary<SceneBody, List<(Vec3 Local, Vec3 Normal)>> _surfaceSamples = new Dictionary<SceneBody, List<(Vec3, Vec3)>>();

        /// <summary>[vapour] The room's own moisture condensed on the parts so far (dew, kg).</summary>
        public double DewCondensed { get; private set; }

        /// <summary>[vapour] The condensate that dried off the parts back into the room so far (kg).</summary>
        public double CondensateDried { get; private set; }

        private readonly Dictionary<string, double> _driedOf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);   // of it, by the species

        private void Dry(string species, double kg)
        {
            CondensateDried += kg;
            _driedOf[species] = DriedOf(species) + kg;
        }

        private double DriedOf(string species) => _driedOf.TryGetValue(species, out double kg) ? kg : 0;
        private uint _vapourSeed = 2166136261;

        /// <summary>[vapour] The puffs of vapour in the room now.</summary>
        public IReadOnlyList<VapourParcel> Vapour => _shownVapour;

        /// <summary>[vapour] The radius of a mist's droplets (m): fresh steam's 2–5 µm, a fog's 10.</summary>
        public const double MistDropletRadius = 5e-6;

        /// <summary>[vapour] How opaque a puff of mist is across its middle (0–1): exp(−3·LWC/(2·ρ_l·r_d)·2r).</summary>
        public static double MistOpacity(double mistDensity, double radius) => 1 - Math.Exp(-1.5 * mistDensity / (1000 * MistDropletRadius) * 2 * radius);

        /// <summary>[vapour] Most puffs at once: past it the oldest mixes into the room's air.</summary>
        public const int MaxVapourParcels = 3000;

        /// <summary>[vapour] Air's eddy diffusivity in a still room (m²/s): a puff at rest still spreads.</summary>
        private const double RoomEddyDiffusivity = 2e-4;

        /// <summary>
        /// [vapour] A species' vapour now: what is in the air (kg, above the room's), as mist (kg), what has mixed into the
        /// room's air beyond telling apart (kg) and what has condensed on parts (kg).
        /// </summary>
        public (double InAir, double Mist, double Mixed, double Condensed) VapourOf(string species)
        {
            double air = 0, mist = 0;
            foreach (var v in _shownVapour)
            {
                if (!string.Equals(v.Species, species, StringComparison.OrdinalIgnoreCase)) continue;
                air += v.Vapour;
                mist += v.Mist;
            }

            _vapourTotals.TryGetValue(species, out var t);
            return (air, mist, t.Mixed, t.Condensed);
        }

        /// <summary>
        /// [vapour] A liquid's own vapour now: what of it is in the air (kg, above the room's), as mist (kg), and what has
        /// condensed on parts (kg: dripped back into it, and gathering as a film).
        /// </summary>
        public (double InAir, double Mist, double Condensed) VapourFrom(LiquidItem l)
        {
            double air = 0, mist = 0, film = 0;
            foreach (var v in _shownVapour)
            {
                if (v.Source != l) continue;
                air += v.Vapour;
                mist += v.Mist;
            }

            foreach (var s in _condensate.Values)
                if (s.Into == l) film += s.Kg + s.Ice;   // [f-kiragi] frozen on a cold part too
            return (air, mist, l.Condensed + film);
        }

        /// <summary>
        /// [vapour] The air closed in over a liquid: its container's walls all round it and something over it (a lid, a cap).
        /// Found by rays from its surface: one up to the cover (half a metre at most), eight across at half that height to the
        /// walls; open on any side, or with nothing over it, it has none and evaporates into the room. Its volume is the
        /// walls' area there (64 rays) times the height to the cover. What is in the vessel with a way up beside it (a stone
        /// falling in, a spoon) covers nothing: the way up goes on past it.
        /// </summary>
        public sealed class Headspace
        {
            public Vec3 Centre { get; internal set; }

            /// <summary>The radius of a circle of its area.</summary>
            public double Radius { get; internal set; }

            public double Bottom { get; internal set; }
            public double Top { get; internal set; }
            public double Volume => Math.PI * Radius * Radius * Math.Max(0, Top - Bottom);

            /// <summary>[e-buhar-basinc] What covers it (a lid, a cap) and the vessel round it.</summary>
            public SceneBody? Cover { get; internal set; }

            public SceneBody? Vessel { get; internal set; }

            /// <summary>[ici-kapak-degil] What stands or falls over the liquid within the vessel, under the cover, with a way up beside it.</summary>
            internal List<SceneBody>? Within { get; set; }

            /// <summary>Whether a ray through its gas stops at a body: all but what is within it.</summary>
            internal bool Stops(SceneBody b) => Within == null || !Within.Contains(b);

            /// <summary>
            /// [e-buhar-basinc] Its gas's pressure (Pa): the air shut in when the cover came down, at its temperature and
            /// volume now, and the vapour that has gathered in it since. The room's while it is vented.
            /// </summary>
            public double Pressure { get; internal set; }

            /// <summary>[e-buhar-basinc] Its cover is lifted off its seat: its gas goes out round it at the room's pressure.</summary>
            public bool Vented { get; internal set; }

            /// <summary>[faz-degisim-izleme] Its pressure's two parts (Pa): the air shut in, at its temperature and volume now, and the vapour gathered.</summary>
            public double AirPressure { get; internal set; }

            public double VapourPressure { get; internal set; }

            /// <summary>Whether a point is in it.</summary>
            public bool Holds(Vec3 p) =>
                p.Z >= Bottom && p.Z <= Top && (p.X - Centre.X) * (p.X - Centre.X) + (p.Y - Centre.Y) * (p.Y - Centre.Y) <= Radius * Radius;
        }

        private readonly Dictionary<(long, long), double> _levels = new Dictionary<(long, long), double>();

        private readonly Dictionary<LiquidItem, Headspace?> _headspaces = new Dictionary<LiquidItem, Headspace?>();

        /// <summary>[vapour] A liquid's headspace now (see <see cref="Headspace"/>), or null when it evaporates into the room.</summary>
        public Headspace? HeadspaceOf(LiquidItem l) => _headspaces.TryGetValue(l, out var hs) ? hs : null;

        /// <summary>[vapour] Finds a liquid's headspace over its pools' surface now.</summary>
        private Headspace? FindHeadspace(LiquidItem l)
        {
            if (l.Body.Count == 0) return null;
            var pool = l.Body.Pools();
            double top = double.MinValue, sx = 0, sy = 0;
            int n = 0;
            for (int i = 0; i < l.Body.Count; i++)
            {
                if (!pool[i]) continue;
                var q = l.Body.Position(i);
                top = Math.Max(top, q.Z);
                sx += q.X;
                sy += q.Y;
                n++;
            }

            if (n == 0) return null;
            var start = new Vec3(sx / n, sy / n, top + l.Body.Radius + 1e-4);
            double reach = 3 * Math.Sqrt(Math.Max(l.Surface, l.Body.Spacing * l.Body.Spacing) / Math.PI) + 0.05;
            var hs = new Headspace();
            SceneRayHit up;
            while (true)
            {
                if (!Scene.Raycast(start, Vec3.UnitZ, 0.5, out up, hs.Stops, ground: false) || up.Body == null) return null;
                if (!PassedBy(hs, up.Body, start + Vec3.UnitZ * up.Distance, reach)) break;
                (hs.Within ??= new List<SceneBody>()).Add(up.Body);
            }

            var middle = start + Vec3.UnitZ * (up.Distance / 2);
            SceneBody? vessel = null;
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                if (!Scene.Raycast(middle, new Vec3(Math.Cos(a), Math.Sin(a), 0), reach, out var side, hs.Stops, ground: false) || side.Body == null) return null;
                vessel ??= side.Body;
            }

            // its area, ½∮r²dθ: a square bore's by eight rays' mean circle was 14 % over it, and so its gas's push
            const int round = 64;
            double squares = 0;
            for (int k = 0; k < round; k++)
            {
                double a = k * 2 * Math.PI / round;
                if (!Scene.Raycast(middle, new Vec3(Math.Cos(a), Math.Sin(a), 0), reach, out var side, hs.Stops, ground: false) || side.Body == null) return null;
                squares += side.Distance * side.Distance / round;
            }

            // [kapali-gaz] its level is its columns' mean: the highest particle's own hop of half a millimetre was a kilopascal in 50 mm of air
            _levels.Clear();
            double inv = 1 / l.Body.Spacing, level = 0;
            for (int i = 0; i < l.Body.Count; i++)
            {
                if (!pool[i]) continue;
                var q = l.Body.Position(i);
                var column = ((long)Math.Floor(q.X * inv), (long)Math.Floor(q.Y * inv));
                if (!_levels.TryGetValue(column, out double z) || q.Z > z) _levels[column] = q.Z;
            }

            foreach (double z in _levels.Values) level += z / _levels.Count;
            level += l.Body.Spacing / 2;
            (hs.Centre, hs.Radius, hs.Bottom, hs.Top) = (start, Math.Sqrt(squares), Math.Min(level, start.Z + up.Distance), start.Z + up.Distance);
            (hs.Cover, hs.Vessel, hs.Pressure, hs.AirPressure) = (up.Body, vessel, _pressure, _pressure);
            return hs;
        }

        /// <summary>
        /// [ici-kapak-degil] Whether the gas has a way up beside a body over the liquid: in a quarter of the directions or more the vessel's wall
        /// goes on beside it with over 4 mm between them, and straight up along that wall it is not there. Every body over the middle of the
        /// liquid was taken for its lid: a cube let go over a glass of water came down on the air under it as on a sealed cushion, stood
        /// there or was thrown out of the glass.
        /// </summary>
        private bool PassedBy(Headspace hs, SceneBody body, Vec3 under, double reach)
        {
            if (body.EffectiveShape is not { HasSolid: true } shape) return false;
            const int rays = 16;
            int past = 0;
            var from = under - Vec3.UnitZ * LidSeat;
            for (int k = 0; k < rays; k++)
            {
                double a = k * 2 * Math.PI / rays;
                var across = new Vec3(Math.Cos(a), Math.Sin(a), 0);
                if (!Scene.Raycast(from, across, reach, out var side, b => b != body && hs.Stops(b), ground: false) || side.Body == null) continue;   // over the rim: the gap under a lid
                var by = side.Point - across * Math.Min(1e-3, side.Distance / 2);
                if (body.SignedDistanceSolid(shape, body.Orientation.InverseRotate(by - body.Position), 4e-3, out double room, out _) && room <= 4e-3) continue;
                if (!Scene.Raycast(by, Vec3.UnitZ, 0.5, out var over, hs.Stops, ground: false) || over.Body != body) past++;
            }

            return past >= rays / 4;
        }

        /// <summary>[e-buhar-basinc] How far its cover may lift off where it came down before the gas goes out round it (m).</summary>
        internal const double LidSeat = 2e-4;

        /// <summary>[kapali-gaz] The gas shut in over a liquid, carried from step to step with its cover.</summary>
        private sealed class ShutGasState
        {
            public SceneBody? Cover, Vessel;

            /// <summary>The cover's underside and the liquid's level, each in its body's own frame (the world's without a body), and the level last measured.</summary>
            public Vec3 CoverAt, LevelAt, LevelTo;

            /// <summary>The least height a lid came down to, over the vessel (m); a piston has none.</summary>
            public double Seat = double.PositiveInfinity;

            /// <summary>It goes down inside the walls, with room round it: never lifted off, its gas goes by it.</summary>
            public bool Piston;

            public bool Vented;

            /// <summary>The air and the vapour in it, p·V/T (Pa·m³/K); its temperature over the liquid's, the liquid's (K), and its volume last step.</summary>
            public double Air, Vapour, Warm = 1, Liquid, Volume;

            /// <summary>The way round a piston: Δp = LeakSlow·Q + LeakFast·Q² (viscous along it, its way in and out).</summary>
            public double LeakSlow = double.PositiveInfinity, LeakFast;

            /// <summary>The area its pressure pushes the cover over: to the middle of the room round it (m²).</summary>
            public double Push;

            /// <summary>The cover's speed over the vessel and the gas's push in the step before.</summary>
            public double Speed, Force;

            public bool Began;
        }

        private readonly Dictionary<LiquidItem, ShutGasState> _shut = new Dictionary<LiquidItem, ShutGasState>();

        /// <summary>
        /// [e-buhar-basinc] [kapali-gaz] Measured each thermal step: what closes a headspace (a lid on its rim, a piston in its bore with the room
        /// round it, or nothing: a cover over a gap), its liquid's level and the vapour gathered in it. Its pressure is carried in every
        /// physics step (<see cref="PressLids"/>). Kept for the 50 ms of a thermal step, a piston on 50 mm of air, which swings with
        /// a period of 35 ms, was pushed on by what it had compressed half a swing before, and left its bore at 1200 m/s.
        /// </summary>
        private void ShutGas(LiquidItem l, Headspace hs, double vapourKg)
        {
            _shut.TryGetValue(l, out var gas);
            if (gas != null && !ReferenceEquals(gas.Cover, hs.Cover)) gas = null;
            if (gas == null) _shut[l] = gas = new ShutGasState { Cover = hs.Cover, Vented = true };
            gas.Vapour = vapourKg * 8.314462 / Math.Max(l.Body.Kind.MolarMass, 1e-6);
            gas.Liquid = l.T + 273.15;
            gas.Vessel = hs.Vessel;
            gas.CoverAt = Within(hs.Cover, new Vec3(hs.Centre.X, hs.Centre.Y, hs.Top));
            gas.LevelTo = Within(hs.Vessel, new Vec3(hs.Centre.X, hs.Centre.Y, hs.Bottom));
            if (gas.Vented) gas.LevelAt = gas.LevelTo;
            // air thinner than the liquid's particles are apart is not told from their ripple: the liquid itself is under the cover
            if (hs.Top - hs.Bottom < l.Body.Spacing || !Closed(hs, gas)) Vent(hs, gas);
            else if (gas.Vented && (gas.Piston || Height(gas) <= gas.Seat + LidSeat)) Shut(hs, gas);
            if (!gas.Vented) Read(hs, gas);
        }

        private static Vec3 Within(SceneBody? b, Vec3 p) => b == null ? p : b.Orientation.InverseRotate(p - b.Position);

        private static Vec3 At(SceneBody? b, Vec3 local) => b == null ? local : b.Position + b.Orientation.Rotate(local);

        /// <summary>How high the cover's underside stands over the vessel (its own point at the liquid's level when measured).</summary>
        private static double Height(ShutGasState g) => At(g.Cover, g.CoverAt).Z - (g.Vessel?.Position.Z ?? 0);

        private static double Room(Headspace hs, ShutGasState g) => Math.PI * hs.Radius * hs.Radius * Math.Max(1e-4, At(g.Cover, g.CoverAt).Z - At(g.Vessel, g.LevelAt).Z);

        private void Vent(Headspace hs, ShutGasState g)
        {
            g.Vented = hs.Vented = true;
            g.Began = false;
            g.Force = 0;
            hs.Pressure = hs.AirPressure = _pressure;
            hs.VapourPressure = 0;
        }

        /// <summary>The air shut in is at the room's pressure with the vapour in it, as warm as the liquid.</summary>
        private void Shut(Headspace hs, ShutGasState g)
        {
            g.Vented = hs.Vented = false;
            if (!g.Piston) g.Seat = Math.Min(g.Seat, Height(g));
            g.Volume = Room(hs, g);
            g.Warm = 1;
            g.Air = _pressure * g.Volume / g.Liquid - g.Vapour;
            g.Began = false;
            g.Force = 0;
        }

        private static void Read(Headspace hs, ShutGasState g)
        {
            hs.Top = At(g.Cover, g.CoverAt).Z;
            hs.Bottom = Math.Min(hs.Top, At(g.Vessel, g.LevelAt).Z);
            hs.VapourPressure = g.Vapour * g.Liquid * g.Warm / g.Volume;
            hs.AirPressure = g.Air * g.Liquid * g.Warm / g.Volume;
            hs.Pressure = hs.AirPressure + hs.VapourPressure;
        }

        /// <summary>
        /// [e-buhar-basinc] Whether a headspace's cover closes its vessel: thirty-two rays across from just under the cover all meet the vessel's
        /// wall (over a gap they get out under it). [bosluklu-piston] Where the wall goes on up beside the cover it is a piston, and the
        /// gas goes by it through the room between them, g wide: slowly along it, Δp = 12μQ∫dz/g³ over its way round, and with
        /// its way in and out, 1.5·ρu²/2.
        /// </summary>
        private bool Closed(Headspace hs, ShutGasState gas)
        {
            var from = new Vec3(hs.Centre.X, hs.Centre.Y, hs.Top - LidSeat);
            const int rays = 32;
            double reach = 1.5 * hs.Radius + 0.01, flows = 0, open = 0;
            int beside = 0;
            var shape = hs.Cover?.EffectiveShape;
            for (int k = 0; k < rays; k++)
            {
                double a = (k + 0.5) * 2 * Math.PI / rays;
                var across = new Vec3(Math.Cos(a), Math.Sin(a), 0);
                if (!Scene.Raycast(from, across, reach, out var side, hs.Stops, ground: false) || side.Body == null || ReferenceEquals(side.Body, hs.Cover)) return false;
                if (hs.Cover is not { } cover || shape is not { HasSolid: true } || side.Body.EffectiveShape is not { HasSolid: true } walls) continue;
                // how wide the room between them is at a height over the cover's underside; none where the wall has ended (the rim), or the cover has (its top, a neck)
                bool Between(double z, out double room)
                {
                    var at = side.Point + Vec3.UnitZ * (LidSeat + z);
                    room = 0;
                    if (!side.Body.SignedDistanceSolid(walls, side.Body.Orientation.InverseRotate(at + across * 2e-4 - side.Body.Position), 1e-3, out double wall, out _) || wall > 0) return false;
                    if (!cover.SignedDistanceSolid(shape, cover.Orientation.InverseRotate(at - cover.Position), 5e-3, out room, out var off) || room > 4e-3) return false;
                    if (Math.Abs(cover.Orientation.Rotate(off).Z) > 0.7) return false;   // over its edge
                    room = Math.Max(1e-6, room);
                    return true;
                }

                double along = 0, least = double.PositiveInfinity, done = 0, room = 0;
                for (double z = 0.5e-3; z < 0.1; z *= 1.25)
                {
                    if (!Between(z, out double wide))
                    {
                        if (done == 0) break;
                        double lo = done, hi = z;
                        for (int it = 0; it < 6; it++)
                        {
                            double mid = (lo + hi) / 2;
                            if (Between(mid, out _)) lo = mid;
                            else hi = mid;
                        }

                        along += (lo - done) / (room * room * room);
                        break;
                    }

                    along += (z - done) / (wide * wide * wide);
                    least = Math.Min(least, wide);
                    (done, room) = (z, wide);
                }

                if (!(along > 0)) continue;
                beside++;
                double wall = side.Distance * 2 * Math.PI / rays / Math.Max(0.2, Math.Abs(side.Normal.Dot(across)));   // the wall's length in this ray's share
                flows += wall / along;
                open += wall * least;
            }

            gas.Piston = beside > rays / 2;
            gas.Push = Math.PI * hs.Radius * hs.Radius - (gas.Piston ? open / 2 : 0);
            if (gas.Piston)
            {
                double mu = 1.81e-5 * Math.Pow(gas.Liquid / 293.15, 0.7), rho = _pressure * 0.02896 / (8.314462 * gas.Liquid);
                gas.LeakSlow = 12 * mu / flows;
                gas.LeakFast = 1.5 * rho / (2 * open * open);
            }
            else gas.LeakSlow = double.PositiveInfinity;
            return true;
        }

        /// <summary>
        /// [e-buhar-basinc] [kapali-gaz] Each closed headspace's gas over the step: pressed together or let out by its cover it warms or cools as
        /// p·V^γ holds, gives that warmth to the walls and the liquid at the pace still gas conducts it (α·((2.405/R)² + (π/H)²)), and goes
        /// by a piston through the room round it. It presses its cover up by its pressure over the room's across its area (pulls it down when
        /// lower: a cooled pot's lid sticks), and its vessel down as much. A lid lifted more than <see cref="LidSeat"/> lets it out (vented:
        /// the room's pressure); come down again, it shuts the air in afresh.
        /// </summary>
        private void PressLids(double h)
        {
            foreach (var (l, gas) in _shut)
            {
                if (!_headspaces.TryGetValue(l, out var hs) || hs?.Cover is not { } cover) continue;
                if (!gas.Piston && !double.IsInfinity(gas.Seat))
                {
                    double off = Height(gas) - gas.Seat;
                    if (off > LidSeat) Vent(hs, gas);
                    else if (gas.Vented || off < -2e-5) Shut(hs, gas);   // it has come down, or is still coming: what it pushes out goes round it
                }

                if (gas.Vented) continue;
                gas.LevelAt += (gas.LevelTo - gas.LevelAt) * (1 - Math.Exp(-h / 0.2));   // its ripple is no change of volume
                // its gas halfway through the step, where its cover will be by its speed: taken where the cover stands, a piston's swing on its
                // air grew by a thirtieth each time
                var point = At(cover, gas.CoverAt);
                double speed = cover.PointVelocity(point).Z - (gas.Vessel?.PointVelocity(point).Z ?? 0);
                double area = Math.PI * hs.Radius * hs.Radius, volume = Math.Max(1e-4 * area, Room(hs, gas) + area * speed * h / 2), held = gas.Air + gas.Vapour, let = 1;
                const double g = 1.4;
                gas.Warm *= Math.Pow(gas.Volume / volume, g - 1);
                gas.Volume = volume;
                double t = gas.Liquid * gas.Warm, height = volume / area, across = 2.405 / hs.Radius, up = Math.PI / height;
                double spread = 2.2e-5 * Math.Pow(t / 300, 1.8) * 101325 / Math.Max(1e3, hs.Pressure);
                gas.Warm = 1 + (gas.Warm - 1) * Math.Exp(-h * spread * (across * across + up * up));
                double p = held * gas.Liquid * gas.Warm / volume, over = p - _pressure;
                if (gas.Piston && over != 0 && gas.LeakSlow < 1e15)
                {
                    // what goes by in the step with the pressure left after it, Δp − (γp/V)·h·Q = a·Q + b·Q²: the loosest piston's does not overshoot
                    double slow = gas.LeakSlow + g * p / volume * h, off = Math.Abs(over);
                    double q = 2 * off / (slow + Math.Sqrt(slow * slow + 4 * gas.LeakFast * off));
                    double ratio = (p - Math.Sign(over) * g * p / volume * h * q) / p;
                    double kept = Math.Pow(ratio, 1 / g);
                    gas.Air -= held * (1 - kept);
                    gas.Warm *= ratio / kept;
                    p *= ratio;
                    over = p - _pressure;
                    let = 1 + g * p / volume * h * q / Math.Max(1, Math.Abs(over));
                }

                Read(hs, gas);
                if (cover.IsStatic || !double.IsFinite(over)) continue;
                double give = 1 / cover.Mass + (hs.Vessel is { IsStatic: false } v ? 1 / v.Mass : 0);
                // a light lid on little gas would swing faster than the step: its push counts too what moved it in the last step beside the gas (its
                // weight, what it rests on) and what the push itself will move it
                double stiff = g * p * gas.Push * gas.Push / (volume * let), turn = stiff * give * h * h, f = over * gas.Push;
                if (turn > 1 && gas.Began)
                {
                    double ahead = 0.5 * (1 - 1 / turn), rest = speed - gas.Speed - h * give * gas.Force;
                    f = (f - ahead * stiff * h * rest) / (1 + ahead * turn);
                }

                (gas.Speed, gas.Force, gas.Began) = (speed, f, true);
                if (f == 0) continue;
                var force = Vec3.UnitZ * f;
                Scene.Wake(cover);   // a lid at rest on its pot feels its steam
                cover.AddForceAtPoint(force, new Vec3(hs.Centre.X, hs.Centre.Y, hs.Top));
                Act(IdOfBody(cover) ?? InteractionGraph.World, IdOfBody(hs.Vessel) ?? InteractionGraph.World, InteractionKind.Gas, PhysicsOperator.Lids, Math.Abs(f));   // [hf-cizge]
                if (hs.Vessel is { IsStatic: false } vessel)
                {
                    Scene.Wake(vessel);
                    vessel.AddForceAtPoint(-force, new Vec3(hs.Centre.X, hs.Centre.Y, hs.Bottom));
                }
            }
        }

        /// <summary>
        /// [vapour] How far down an open vessel a liquid's surface lies (m): walls all round it (eight rays across from just over
        /// its surface) and nothing over it, the height up to where a ray across first gets out over the rim. 0 when it is not
        /// in a vessel, or the vessel has a lid (its headspace then holds the vapour).
        /// </summary>
        private double OpenColumn(LiquidItem l)
        {
            if (l.Body.Count == 0 || HeadspaceOf(l) != null) return 0;
            var pool = l.Body.Pools();
            double top = double.MinValue, sx = 0, sy = 0;
            int n = 0;
            for (int i = 0; i < l.Body.Count; i++)
            {
                if (!pool[i]) continue;
                var q = l.Body.Position(i);
                top = Math.Max(top, q.Z);
                sx += q.X;
                sy += q.Y;
                n++;
            }

            if (n == 0) return 0;
            var start = new Vec3(sx / n, sy / n, top + l.Body.Radius + 1e-4);
            double reach = 3 * Math.Sqrt(Math.Max(l.Surface, l.Body.Spacing * l.Body.Spacing) / Math.PI) + 0.05;
            bool Walled(double h)
            {
                for (int k = 0; k < 8; k++)
                {
                    double a = k * Math.PI / 4;
                    if (!Scene.Raycast(start + Vec3.UnitZ * h, new Vec3(Math.Cos(a), Math.Sin(a), 0), reach, out var side, ground: false) || side.Body == null) return false;
                }

                return true;
            }

            if (!Walled(0.002)) return 0;   // in the open, or a dish shallower than 2 mm over its surface
            double lo = 0.002, hi = lo;
            while (hi < 0.5 && Walled(hi)) (lo, hi) = (hi, hi * 1.5);
            if (hi >= 0.5) return 0;
            for (int it = 0; it < 10; it++)
            {
                double mid = (lo + hi) / 2;
                if (Walled(mid)) lo = mid;
                else hi = mid;
            }

            return (lo + hi) / 2;
        }

        /// <summary>
        /// [vapour] A liquid's own vapour in its headspace's air above the room's (kg/m³): the puffs of it in there over the
        /// headspace's volume; 0 when it has none.
        /// </summary>
        private double HeadspaceVapour(LiquidItem l)
        {
            var hs = FindHeadspace(l);
            _headspaces[l] = hs;
            if (hs == null || !(hs.Volume > 0))
            {
                _shut.Remove(l);   // [e-buhar-basinc] open to the room
                return 0;
            }

            double kg = 0;
            if (l.Body.Kind.Vapour is { } species)
            {
                foreach (var v in _vapour)
                    if (string.Equals(v.Species, species, StringComparison.OrdinalIgnoreCase) && hs.Holds(v.Position)) kg += v.Vapour;
                kg += SteamIn(hs, species);   // [buhar-hava]
            }

            double vapour = Math.Max(0, kg) / hs.Volume;
            ShutGas(l, hs, Math.Max(0, kg));   // [e-buhar-basinc]
            return l.Body.Kind.Vapour == null ? 0 : vapour;
        }

        /// <summary>[vapour] Whether a puff is shut in a liquid's headspace (it then stays there: it cannot mix into the room).</summary>
        private bool ShutIn(VapourParcel v)
        {
            foreach (var hs in _headspaces.Values)
                if (hs != null && hs.Holds(v.Position)) return true;
            return false;
        }

        /// <summary>[vapour] A liquid's vapour that has left it but is not yet a puff (under 3 mm; it joins the next one), kg.</summary>
        internal double VapourPendingOf(LiquidItem l) => _vapourPending.TryGetValue(l, out double kg) ? kg : 0;

        /// <summary>[vapour] The species the liquids here give off ("water", "ethanol"), in the order first met.</summary>
        public IReadOnlyList<string> VapourSpecies
        {
            get
            {
                var list = new List<string>();
                foreach (var l in _liquids)
                    if (l.Body.Kind.Vapour is { } s && !list.Contains(s)) list.Add(s);
                return list;
            }
        }

        /// <summary>[vapour] The pure liquid a species condenses to: sea water's and milk's vapour is water's.</summary>
        internal static LiquidKind PureOf(string species) => LiquidKind.Find(species) ?? LiquidKind.Water;

        /// <summary>
        /// [vapour] A vapour density at one temperature as the same partial pressure at another (ideal gas, ρ ∝ e/T). What
        /// decides whether vapour condenses on a surface or evaporates off it is its partial pressure against the surface's
        /// saturation pressure: compared as densities at two temperatures, the room's dew point came out 0.45 K low (25 °C, 60 %).
        /// </summary>
        internal static double SamePressure(double density, double fromC, double toC) => density * (fromC + 273.15) / (toC + 273.15);

        /// <summary>[vapour] The room's own vapour of a species (kg/m³): its humidity's water; no other.</summary>
        private double RoomVapour(string species) => species == "water" ? _humidity * LiquidKind.Water.VapourDensity(_ambient) : 0;

        /// <summary>[vapour] A deterministic number in [0, 1) (the same world gives the same puffs).</summary>
        private double VapourRandom()
        {
            _vapourSeed ^= _vapourSeed << 13;
            _vapourSeed ^= _vapourSeed >> 17;
            _vapourSeed ^= _vapourSeed << 5;
            return (_vapourSeed & 0xFFFFFF) / (double)0x1000000;
        }

        /// <summary>
        /// [vapour] What left a liquid as vapour in this thermal step (kg) rises from its surface as a puff of the air just over
        /// it: saturated at the liquid's temperature, so as big as holds that vapour over the room's (V = m/(ρ_sat − ρ_room)),
        /// over a column of its pools' free surface picked at random (the vapour leaves the surface evenly), moving up as fast
        /// as the vapour leaves (its volume flux over the surface: Stefan's outflow, 0.1 m/s off boiling water). Mixing that
        /// saturated hot air with the room's cold air is what makes steam.
        /// </summary>
        private void EmitVapour(LiquidItem l, double kg, double h)
        {
            if (l.Body.Kind.Vapour is not { } species || !(kg > 0) || l.Body.Count == 0) return;
            _vapourPending.TryGetValue(l, out double pending);
            pending += kg;
            if (AirOver(l) is { } solved)
            {
                // [buhar-hava] it steams: into the air over it, solved (WorldPhysics.Steam.cs)
                FeedAir(solved, l, pending, h);
                _vapourPending[l] = 0;
                return;
            }

            double area = Math.Max(l.Surface, l.Body.Spacing * l.Body.Spacing);
            var pure = PureOf(species);
            double saturated = Math.Max(1e-6, pure.VapourDensity(l.T)), excess = saturated - SamePressure(RoomVapour(species), _ambient, l.T);
            // a puff of 3 mm at least: smaller ones join the next steps'
            if (!(excess > 1e-9) || pending < 4.0 / 3 * Math.PI * 27e-9 * excess)
            {
                _vapourPending[l] = pending;
                return;
            }

            double r = Math.Pow(3 * pending / excess / (4 * Math.PI), 1.0 / 3);
            _vapourPending[l] = 0;
            // over its pools' free surface: each spacing-wide column's highest particle, one column picked at random. A splash
            // thrown onto the glass's rim or under a lid, or a drop hanging there, is not its surface: when a splash of a dozen
            // particles under a lid's overhang was taken for it (the highest of the liquid's bulk), every puff after it rose
            // over the lid instead of meeting it, and a billionth of a kelvin decided whether the lid dripped (H14)
            var pool = l.Body.Pools();
            double inv = 1 / l.Body.Spacing;
            var columns = new Dictionary<(long, long), int>();
            var tops = new List<int>();
            for (int i = 0; i < l.Body.Count; i++)
            {
                if (!pool[i]) continue;
                var q = l.Body.Position(i);
                var c = ((long)Math.Floor(q.X * inv), (long)Math.Floor(q.Y * inv));
                if (!columns.TryGetValue(c, out int k))
                {
                    columns[c] = tops.Count;
                    tops.Add(i);
                }
                else if (q.Z > l.Body.Position(tops[k]).Z) tops[k] = i;
            }

            var at = l.Body.Position(tops[(int)(VapourRandom() * tops.Count) % tops.Count]);
            double rise = kg / h / Math.Max(1e-6, saturated * area);
            if (_vapour.Count >= MaxVapourParcels) Dissolve(0);
            _vapour.Add(new VapourParcel
            {
                Source = l,
                Species = species,
                Position = new Vec3(at.X, at.Y, at.Z + l.Body.Radius + 0.5 * r),
                Velocity = Scene.WindAt(at) + new Vec3(0, 0, Math.Min(1.0, rise)),
                Radius = r,
                Vapour = pending,
                Temperature = l.T
            });
        }

        /// <summary>[vapour] A puff gone beyond telling from the room's air: its vapour has mixed into the room.</summary>
        private void Dissolve(int index)
        {
            var v = _vapour[index];
            _vapourTotals.TryGetValue(v.Species, out var t);
            _vapourTotals[v.Species] = (t.Mixed + v.Vapour + v.Mist, t.Condensed);
            _vapour.RemoveAt(index);
        }

        /// <summary>
        /// [vapour] The density of a puff's moist air (kg/m³): its dry air at what pressure is left, its vapour (the room's and
        /// its own) and its mist.
        /// </summary>
        private double ParcelDensity(VapourParcel v, double vapourDensity)
        {
            var pure = PureOf(v.Species);
            double tk = v.Temperature + 273.15;
            double e = Math.Max(0, vapourDensity) * 8.314462 * tk / Math.Max(1e-3, pure.MolarMass);
            return Math.Max(0, _pressure - e) * 0.028965 / (8.314462 * tk) + Math.Max(0, vapourDensity) + v.MistDensity;
        }

        /// <summary>
        /// [vapour] A puff's vapour and mist brought to balance at its temperature: where its vapour is more than saturates
        /// the air, the excess condenses and warms it with its latent heat; where less, its mist evaporates and cools it.
        /// </summary>
        private void Equilibrate(VapourParcel v, double rhoAir)
        {
            var pure = PureOf(v.Species);
            double vol = v.Volume, room = RoomVapour(v.Species) * vol;
            double water = room + v.Vapour + v.Mist;   // all of the species in it (kg)
            double heat = Math.Max(1e-12, rhoAir * 1006 * vol), latent = pure.LatentHeatAt(v.Temperature);
            double t0 = v.Temperature, mist0 = v.Mist;
            double Excess(double c) => (water - c) / vol - pure.VapourDensity(t0 + latent * (c - mist0) / heat);
            double lo = 0, hi = Math.Max(0, water);
            if (Excess(0) <= 0) hi = 0;
            else
                for (int i = 0; i < 40; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (Excess(mid) > 0) lo = mid;
                    else hi = mid;
                }

            double c = hi;
            // [faz-degisim-izleme] the vapour condensing into mist gives its latent heat to the puff, the mist evaporating takes it
            if (c > mist0) Phase(v.Species).MistFormed.Add(c - mist0, latent * (c - mist0));
            else Phase(v.Species).MistEvaporated.Add(mist0 - c, latent * (mist0 - c));
            v.Temperature = t0 + latent * (c - mist0) / heat;
            v.Mist = c;
            v.Vapour = water - c - room;
        }

        /// <summary>[vapour] Moves the puffs over a thermal step, lets them meet the parts and drips what condensed.</summary>
        private void StepVapour(double h)
        {
            _steamed.Clear();
            if (_steam.Count > 0) SendSteam(h);   // [buhar-hava]
            if (_vapour.Count == 0 && _condensate.Count == 0)
            {
                ShowVapour();
                return;
            }

            double rhoRoom = RobotTwin.CoreSim.Sdk.Atmosphere.Density(_ambient, _pressure, _humidity);
            var g = Scene.Gravity;
            for (int i = _vapour.Count - 1; i >= 0; i--)
            {
                var v = _vapour[i];
                v.Age += h;
                double vol = v.Volume;
                double own = RoomVapour(v.Species) + v.VapourDensity;
                double rho = ParcelDensity(v, own);
                var air = Scene.WindAt(v.Position);
                var w = v.Velocity - air;
                double speed = w.Length;
                // buoyancy (its added mass half the air it displaces) and the air's drag on a sphere (C_d 0.5)
                double inertia = rho + 0.5 * rhoRoom;
                var accel = g * ((rho - rhoRoom) / inertia) - w * (0.375 * 0.5 * rhoRoom * speed / (inertia * v.Radius));
                v.Velocity += accel * h;
                // it takes the room's air in as it moves (a thermal widens by about 0.2 of the way it goes) and as the room's
                // eddies stir it; the air it takes in is at the room's temperature and moves with the wind
                double dr = 0.2 * speed * h + RoomEddyDiffusivity / v.Radius * h;
                double r2 = v.Radius + dr, vol2 = 4.0 / 3 * Math.PI * r2 * r2 * r2, taken = vol2 - vol;
                v.Temperature = (v.Temperature * vol + _ambient * taken) / vol2;
                v.Velocity = (v.Velocity * vol + air * taken) / vol2;
                v.Radius = r2;
                v.Position += v.Velocity * h;
                Equilibrate(v, rhoRoom);
                MeetParts(v, h, rhoRoom);
                Equilibrate(v, rhoRoom);

                // gone: thinned to a hundredth of what saturates the room's air, its mist gone, or far away
                double tell = 0.01 * Math.Max(1e-3, PureOf(v.Species).VapourDensity(_ambient));
                bool thin = Math.Abs(v.VapourDensity) < tell && v.Mist < 1e-9 && Math.Abs(v.Temperature - _ambient) < 0.1;
                // [vapour] shut in under a lid it stays in the headspace's air, however thin (it holds that air's vapour)
                if ((thin && !ShutIn(v)) || v.Position.Z > 50 || v.Position.Z < -20 || v.Radius > 5) Dissolve(i);
            }

            SlideCondensate(h);
            DripCondensate();
            ShowVapour();
        }

        /// <summary>
        /// [vapour] A puff against the parts it touches: it slides along them (it cannot pass through a lid), and on a surface
        /// colder than its dew point its vapour condenses as the heat-mass analogy carries it there (h/(ρ·c_p·Le^⅔) over the
        /// face it covers), its latent heat into that part; its mist settles on it as well.
        /// </summary>
        private void MeetParts(VapourParcel v, double h, double rhoRoom)
        {
            var pure = PureOf(v.Species);
            double r = v.Radius;
            if (Scene.GroundEnabled)
            {
                double gz = Scene.GroundHeight(v.Position.X, v.Position.Y);
                if (v.Position.Z < gz + 0.5 * r)
                {
                    v.Position = new Vec3(v.Position.X, v.Position.Y, gz + 0.5 * r);
                    if (v.Velocity.Z < 0) v.Velocity = new Vec3(v.Velocity.X, v.Velocity.Y, 0);
                }
            }

            foreach (var b in Scene.Bodies)
            {
                if (!b.Collides) continue;
                var shape = b.EffectiveShape;
                if (shape == null || !shape.HasSolid) continue;
                if (shape.Kind != ShapeKind.Mesh && (v.Position - b.Position).Length > shape.BoundingRadius + r) continue;
                var local = b.Orientation.InverseRotate(v.Position - b.Position);
                if (!b.SignedDistanceSolid(shape, local, r, out double d, out var nl) || d >= r) continue;
                var n = b.Orientation.Rotate(nl);
                var surfacePoint = v.Position - n * d;
                var wall = b.FaceVelocity(surfacePoint);
                _steamed.Add(b);
                if (d < 0.5 * r)
                {
                    v.Position += n * (0.5 * r - d);
                    double into = (v.Velocity - wall).Dot(n);
                    if (into < 0) v.Velocity -= n * into;
                }

                _thermalByBody.TryGetValue(b, out var node);
                double ts = node != null ? TempAt(node, b, surfacePoint) : _ambient;   // [e-render-fizik] where it touches
                double area = Math.PI * Math.Max(0, r * r - Math.Max(0, d) * Math.Max(0, d));
                // its vapour at the surface's temperature, as the same partial pressure (what condenses is decided by pressure)
                double vol = v.Volume, own = SamePressure(RoomVapour(v.Species) + v.VapourDensity, v.Temperature, ts), saturated = pure.VapourDensity(ts);
                double slip = (v.Velocity - wall).Length;
                double hc = Math.Max(4, 10.45 - slip + 10 * Math.Sqrt(slip));
                // the warm puff heats the part it touches as the room's air would at its temperature (and is cooled by it)
                if (node != null)
                {
                    // (at most half the way to the part's temperature in a step: a small puff on a big plate)
                    double q = hc * area * (v.Temperature - ts) * h, most = 0.5 * rhoRoom * 1006 * vol * Math.Abs(v.Temperature - ts);
                    q = Math.Max(-most, Math.Min(most, q));
                    DepositHeat(node, b, surfacePoint, q);
                    Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, q, "yoğuşma");
                    v.Temperature -= q / Math.Max(1e-12, rhoRoom * 1006 * vol);
                }

                double kg = 0;
                if (own > saturated)
                {
                    double alpha = (0.0241 + 7.6e-5 * ts) / (rhoRoom * 1006);
                    double hm = hc / (rhoRoom * 1006 * Math.Pow(alpha / pure.VapourDiffusivity, 2.0 / 3));
                    kg = Math.Min(hm * area * (own - saturated) * h, SamePressure(own - saturated, ts, v.Temperature) * vol);
                    v.Vapour -= kg;
                    Phase(v.Species).CondensedOnParts.Add(kg, pure.LatentHeatAt(ts) * kg);   // [faz-degisim-izleme]
                    if (node != null)
                    {
                        DepositHeat(node, b, surfacePoint, pure.LatentHeatAt(ts) * kg);
                        Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, pure.LatentHeatAt(ts) * kg, "yoğuşma");
                    }
                }

                // its droplets settle (10 µm: 3 mm/s) and are carried onto what it moves against
                double mist = Math.Min(v.Mist, v.MistDensity * (0.003 + Math.Max(0, -(v.Velocity - wall).Dot(n))) * area * h);
                v.Mist -= mist;
                if (kg + mist > 0) Condense(b, surfacePoint, n, kg + mist, ts, v.Source, v.Species);
            }
        }

        /// <summary>[vapour] A condensate's capillary length √(σ/(ρ·g)) (m): water's 2.7 mm.</summary>
        private static double CapillaryLength(LiquidKind kind) => Math.Sqrt(kind.SurfaceTension / (kind.Density * 9.81));

        /// <summary>
        /// [vapour] Condensate gathering on a part, by spots as far apart as the drops a film hanging under a surface breaks into
        /// (the Rayleigh–Taylor wavelength 2π·√2·l_c: water's 24 mm).
        /// </summary>
        private void Condense(SceneBody b, Vec3 point, Vec3 normal, double kg, double tempC, LiquidItem? into, string species, bool fromRoom = false, bool frozen = false)
        {
            double cell = CondensateCell(into, PureOf(species));
            var local = b.Orientation.InverseRotate(point - b.Position);
            long key = CellKey(local, cell);
            if (!_condensate.TryGetValue((b, key, species), out var spot))
            {
                _condensate[(b, key, species)] = spot = new CondensateSpot { Body = b, Local = local, NormalLocal = b.Orientation.InverseRotate(normal), Into = into, Species = species, Temperature = tempC };
                WireWetting();   // [f-islak-surtunme] a wet surface's contacts are lubricated
            }

            spot.Into ??= into;
            if (frozen) spot.Ice += kg;   // [f-kiragi] frost: straight from the vapour to ice
            else spot.Kg += kg;
            spot.Temperature = tempC;
            if (fromRoom)
            {
                DewCondensed += kg;   // the room's own moisture: not any liquid's vapour
                return;
            }

            _vapourTotals.TryGetValue(species, out var t);
            _vapourTotals[species] = (t.Mixed, t.Condensed + kg);
        }

        /// <summary>
        /// [vapour] The room's own moisture on a part. Colder than the room air's dew point, the part gathers it (dew: a cold
        /// can sweats) by the heat-mass analogy over its surface in the air, h_m = h/(ρ·c_p·Le^⅔) with the same h that cools
        /// it, spread over that surface (not where it rests on something), and takes its latent heat. Warmer than the dew
        /// point of what is on it, its condensate dries back into the room the same way over the area it wets and cools it
        /// (not where steam touched it this step: the air there is the steam's). Returns the latent heat's power into the
        /// part (W; negative while it dries).
        /// </summary>
        private double RoomDew(ThermalNode n, double hc, double area, double h)
        {
            if (n.Inner || !(area > 0) || !(h > 0) || n.Solids.Count == 0) return 0;
            double ts = n.T, rhoAir = RobotTwin.CoreSim.Sdk.Atmosphere.Density(_ambient, _pressure, _humidity);
            double alpha = (0.0241 + 7.6e-5 * ts) / (rhoAir * 1006);
            double Hm(LiquidKind kind) => hc / (rhoAir * 1006 * Math.Pow(alpha / kind.VapourDiffusivity, 2.0 / 3));
            var water = LiquidKind.Water;
            double heat = _condensate.Count > 0 ? FreezeOrMelt(n, h) : 0;   // [f-kiragi]
            // [f-kiragi] below 0 °C the room's moisture comes out as frost, against ice's vapour pressure, with the heat of
            // sublimation (the vapour's latent heat and the ice's)
            bool icy = ts < 0;
            double room = SamePressure(RoomVapour("water"), _ambient, ts), saturated = icy ? IceVapourDensity(ts) : water.VapourDensity(ts);   // at the part's temperature
            double latent = water.LatentHeatAt(ts) + (icy ? FusionHeat : 0);
            if (room > saturated)
            {
                double kg = DepositDew(n, Hm(water) * area * (room - saturated) * h, ts, icy);
                (icy ? Phase("water").Frost : Phase("water").Dew).Add(kg, latent * kg);   // [faz-degisim-izleme]
                return heat + latent * kg / h;
            }

            if (_condensate.Count == 0) return heat;
            foreach (var s in _condensate.Values)
            {
                if (!(s.Kg > 0) || !n.Solids.Contains(s.Body) || _steamed.Contains(s.Body)) continue;
                var pure = PureOf(s.Species);
                double over = pure.VapourDensity(ts) - SamePressure(RoomVapour(s.Species), _ambient, ts);
                if (!(over > 0)) continue;
                // over the area it wets: its drop's, or, while it is still dew's fine droplets, its cell as far as a 10 µm
                // film of it would reach (a single cap of its mass dried a sweating can's dew thirty times too slowly)
                double width = 2 * Math.Pow(3 * s.Kg / (2 * Math.PI * pure.Density), 1.0 / 3), cell = CondensateCell(s.Into, pure);
                double wetted = Math.Min(cell * cell, Math.Max(Math.PI * width * width / 4, s.Kg / (pure.Density * 1e-5)));
                double kg = Math.Min(s.Kg, Hm(pure) * wetted * over * h);
                s.Kg -= kg;
                Dry(s.Species, kg);
                Phase(s.Species).Dried.Add(kg, pure.LatentHeatAt(ts) * kg);   // [faz-degisim-izleme]
                heat -= pure.LatentHeatAt(ts) * kg / h;
            }

            // [f-kiragi] frost sublimes into air drier than ice's saturation, over its cell
            if (icy && room < saturated)
                foreach (var s in _condensate.Values)
                {
                    if (!(s.Ice > 0) || !n.Solids.Contains(s.Body) || _steamed.Contains(s.Body)) continue;
                    double cell = CondensateCell(s.Into, water);
                    double kg = Math.Min(s.Ice, Hm(water) * cell * cell * (saturated - room) * h);
                    s.Ice -= kg;
                    Dry("water", kg);
                    Phase("water").Sublimated.Add(kg, latent * kg);   // [faz-degisim-izleme]
                    heat -= latent * kg / h;
                }

            return heat;
        }

        /// <summary>[f-kiragi] Water's latent heat of fusion (J/kg).</summary>
        internal const double FusionHeat = 333.55e3;

        /// <summary>[f-kiragi] Fresh frost's density (kg/m³) and conductivity (W/m·K): a loose layer of crystals, 100–300 and 0.05–0.3.</summary>
        internal const double FrostDensity = 150, FrostConductivity = 0.1;

        /// <summary>
        /// [f-kiragi] Water vapour's density over ice at a temperature (kg/m³), from Buck's (1996) pressure over ice,
        /// e = 611.15·exp((23.036 − T/333.7)·T/(279.82 + T)) Pa: at −10 °C 260 Pa, under water's 287.
        /// </summary>
        internal static double IceVapourDensity(double tempC)
        {
            double e = 611.15 * Math.Exp((23.036 - tempC / 333.7) * tempC / (279.82 + tempC));
            return e * 0.018015 / (8.314462 * (tempC + 273.15));
        }

        /// <summary>
        /// [f-kiragi] Below 0 °C a part's water freezes on it, above it its frost melts and runs as water, each as far as the
        /// part's heat over or under 0 °C goes (a frosted part stays at 0 °C while it thaws). Returns the heat's power into
        /// the part (W: the ice's latent heat given up as it freezes, taken as it melts).
        /// </summary>
        private double FreezeOrMelt(ThermalNode n, double h)
        {
            double ts = n.T;
            if (ts == 0 || !(n.Capacity > 0)) return 0;
            double have = 0;
            foreach (var s in _condensate.Values)
                if (n.Solids.Contains(s.Body) && PureOf(s.Species) == LiquidKind.Water) have += ts > 0 ? s.Ice : s.Kg;
            if (!(have > 0)) return 0;
            double turn = Math.Min(have, n.Capacity * Math.Abs(ts) / FusionHeat), share = turn / have;
            (ts > 0 ? Phase("water").Melted : Phase("water").Frozen).Add(turn, FusionHeat * turn);   // [faz-degisim-izleme]
            foreach (var s in _condensate.Values)
            {
                if (!n.Solids.Contains(s.Body) || PureOf(s.Species) != LiquidKind.Water) continue;
                if (ts > 0)
                {
                    double m = s.Ice * share;
                    s.Ice -= m;
                    s.Kg += m;
                }
                else
                {
                    double m = s.Kg * share;
                    s.Kg -= m;
                    s.Ice += m;
                }
            }

            return (ts > 0 ? -1 : 1) * FusionHeat * turn / h;
        }

        /// <summary>
        /// [f-kiragi] The frost on a part as a resistance to its surface's heat (m²·K/W): its layer's thickness over the dry
        /// surface, at fresh frost's density, over its conductivity. 0 with none.
        /// </summary>
        private double FrostResistance(ThermalNode n, double dryArea)
        {
            if (_condensate.Count == 0 || !(dryArea > 0)) return 0;
            double ice = 0;
            foreach (var s in _condensate.Values)
                if (s.Ice > 0 && n.Solids.Contains(s.Body)) ice += s.Ice;
            return ice / (FrostDensity * dryArea) / FrostConductivity;
        }

        /// <summary>
        /// [vapour] Dew of <paramref name="kg"/> spread over a part's surface in the air: its sample points (a drop spacing
        /// apart) not resting on another part or the ground. Returns what it laid (0 when nothing of it is in the air).
        /// </summary>
        private double DepositDew(ThermalNode n, double kg, double tempC, bool frozen = false)
        {
            if (!(kg > 0)) return 0;
            var water = LiquidKind.Water;
            double cell = CondensateCell(null, water);
            LiquidItem? into = null;
            foreach (var l in _liquids)
                if (l.Body.Kind == water)
                {
                    into = l;
                    break;
                }

            var at = new List<(SceneBody Body, Vec3 Point, Vec3 Normal)>();
            foreach (var b in n.Solids)
                foreach (var (local, nl) in SurfaceSamples(b, cell))
                {
                    var p = b.Position + b.Orientation.Rotate(local);
                    var normal = b.Orientation.Rotate(nl);
                    if (!Covered(n, p, normal)) at.Add((b, p, normal));
                }

            if (at.Count == 0) return 0;
            // only over the surface in the air: what rests on the floor or another part gathers none (the whole surface's
            // rate laid it on the faces in the air: a block on the floor gathered 6/5 of the analogy's)
            kg *= AirShare(n);
            double share = kg / at.Count;
            foreach (var (b, p, nw) in at) Condense(b, p, nw, share, tempC, into, "water", fromRoom: true, frozen: frozen);
            return kg;
        }

        private readonly Dictionary<ThermalNode, (double Time, double Share)> _airShares = new Dictionary<ThermalNode, (double, double)>();

        /// <summary>
        /// [vapour] The share of a part's surface in the air (not resting on the floor or another part), by area: rays at it
        /// from its box's six sides, 8 × 8 a side, each hit counted as covered or not (a cube on the floor: 5/6). Kept a
        /// quarter of a second.
        /// </summary>
        private double AirShare(ThermalNode n)
        {
            if (_airShares.TryGetValue(n, out var kept) && Scene.Time - kept.Time < 0.25) return kept.Share;
            int hits = 0, open = 0;
            var one = new SceneBody[1];
            foreach (var b in n.Solids)
            {
                var shape = b.EffectiveShape;
                if (shape == null || !shape.HasSolid) continue;
                double r = Math.Max(1e-4, shape.BoundingRadius);
                one[0] = b;
                const int k = 8;
                for (int axis = 0; axis < 3; axis++)
                    for (int sign = -1; sign <= 1; sign += 2)
                        for (int i = 0; i < k; i++)
                            for (int j = 0; j < k; j++)
                            {
                                double u = -r + (i + 0.5) * 2 * r / k, v = -r + (j + 0.5) * 2 * r / k, w = sign * (r + 1e-3);
                                var local = axis == 0 ? new Vec3(w, u, v) : axis == 1 ? new Vec3(u, w, v) : new Vec3(u, v, w);
                                var inward = axis == 0 ? new Vec3(-sign, 0, 0) : axis == 1 ? new Vec3(0, -sign, 0) : new Vec3(0, 0, -sign);
                                var from = b.Position + b.Orientation.Rotate(local);
                                if (!Scene.RaycastAmong(from, b.Orientation.Rotate(inward), 2 * r + 2e-3, out var hit, one, ground: false)) continue;
                                hits++;
                                if (!Covered(n, hit.Point, hit.Normal)) open++;
                            }
            }

            double share = hits > 0 ? open / (double)hits : 1;
            _airShares[n] = (Scene.Time, share);
            return share;
        }

        /// <summary>
        /// [vapour] Whether a point of a part's surface rests on another part or the ground (no air there): touching it, and
        /// facing it (a side face's lowest row, touching the floor at its edge, is in the air).
        /// </summary>
        private bool Covered(ThermalNode n, Vec3 at, Vec3 normal)
        {
            if (Scene.GroundEnabled && at.Z < Scene.GroundHeight(at.X, at.Y) + 1e-3 && normal.Dot(Scene.GroundNormal(at.X, at.Y)) < -0.5) return true;
            foreach (var o in Scene.Bodies)
            {
                if (!o.Collides || n.Solids.Contains(o)) continue;
                var shape = o.EffectiveShape;
                if (shape == null || !shape.HasSolid) continue;
                if (shape.Kind != ShapeKind.Mesh && (at - o.Position).Length > shape.BoundingRadius + 2e-3) continue;
                if (o.SignedDistanceSolid(shape, o.Orientation.InverseRotate(at - o.Position), 2e-3, out double d, out var on) && d < 1e-3
                    && normal.Dot(o.Orientation.Rotate(on)) < -0.5) return true;
            }

            return false;
        }

        /// <summary>
        /// [vapour] Points over a part's surface a drop spacing apart, in its own frame, with their normals: the faces of a
        /// cube round it, a spacing apart, brought onto its solid (once per part).
        /// </summary>
        private List<(Vec3 Local, Vec3 Normal)> SurfaceSamples(SceneBody b, double cell)
        {
            if (_surfaceSamples.TryGetValue(b, out var list)) return list;
            list = new List<(Vec3, Vec3)>();
            var shape = b.EffectiveShape;
            if (shape != null && shape.HasSolid)
            {
                double r = Math.Max(1e-4, shape.BoundingRadius);
                int k = Math.Max(1, (int)Math.Ceiling(2 * r / cell));
                double step = 2 * r / k;
                var seen = new HashSet<long>();
                for (int axis = 0; axis < 3; axis++)
                    for (int sign = -1; sign <= 1; sign += 2)
                        for (int i = 0; i < k; i++)
                            for (int j = 0; j < k; j++)
                            {
                                double u = -r + (i + 0.5) * step, v = -r + (j + 0.5) * step, w = sign * (r + cell);
                                var p = axis == 0 ? new Vec3(w, u, v) : axis == 1 ? new Vec3(u, w, v) : new Vec3(u, v, w);
                                if (!b.SignedDistanceSolid(shape, p, 4 * r + 2 * cell, out double d, out var nl) || !(d > 0)) continue;
                                var s = p - nl * d;
                                if (seen.Add(CellKey(s, cell))) list.Add((s, nl));
                            }
            }

            _surfaceSamples[b] = list;
            return list;
        }

        /// <summary>
        /// [vapour] The liquid a condensate falls as when it came from no liquid's steam (the room's dew): the world's own of its
        /// kind, else one made for it then, its water (a drop off a cold can falls as water with no water in the world).
        /// </summary>
        private LiquidItem LiquidFor(string species, double tempC)
        {
            var pure = PureOf(species);
            foreach (var l in _liquids)
                if (l.Body.Kind == pure)
                    return l;
            var o = new WorldObject { Id = "condensate-" + pure.Id, Name = "Yoğuşan " + pure.Name.ToLowerInvariant(), Shape = "box" };
            o.Parameters["liquid"] = pure.Id;
            double spacing = _liquids.Where(l => l.Body.Kind.Vapour == pure.Vapour).Select(l => l.Body.Spacing).DefaultIfEmpty(0.0025).First();   // [sivi-karismaz] what it came off, if it did: it falls back into it
            var body = new LiquidBody(o.Id, pure, spacing)
            {
                Iterations = Liquid.Iterations,
                MaxStep = Liquid.MaxStep,
                Cores = Liquid.Cores,
                SleepEnabled = Liquid.Sleep,
                CompressionTolerance = Liquid.CompressionTolerance,
                DivergenceFree = Liquid.DivergenceFree   // [sivi-yuzey-modeli]
            };
            var item = new LiquidItem(o, body) { T = tempC };
            _liquids.Add(item);
            WireWetting();   // [f-sikisma-filmi]
            return item;
        }

        /// <summary>
        /// [f-islak-surtunme] The film of condensate or dew on a body round a point: its liquid's viscosity and the film's
        /// thickness (its spot's mass over its cell, 1 µm at least to count); null when the body is dry there.
        /// </summary>
        private (double Viscosity, double Spacing)? FilmOn(SceneBody body, Vec3 at)
        {
            if (_condensate.Count == 0) return null;
            var local = body.Orientation.InverseRotate(at - body.Position);
            foreach (var spot in _condensate.Values)
            {
                if (!ReferenceEquals(spot.Body, body) || !(spot.Kg > 0 || spot.Ice > 0)) continue;
                var kind = PureOf(spot.Species);
                double cell = CondensateCell(spot.Into, kind);
                if ((spot.Local - local).LengthSquared > cell * cell) continue;
                double thick = (spot.Kg / kind.Density + spot.Ice / FrostDensity) / (cell * cell);   // [f-kiragi] frost too
                if (thick >= 1e-6) return (kind.KinematicViscosity * kind.Density, thick);
            }

            return null;
        }

        /// <summary>[vapour] The spacing of a condensate's spots (m): its drops' Rayleigh–Taylor wavelength, a particle at least.</summary>
        private static double CondensateCell(LiquidItem? into, LiquidKind pure) => Math.Max(into?.Body.Spacing ?? 0, 2 * Math.PI * Math.Sqrt(2) * CapillaryLength(pure));

        private static long CellKey(Vec3 local, double cell)
        {
            long ix = (long)Math.Floor(local.X / cell), iy = (long)Math.Floor(local.Y / cell), iz = (long)Math.Floor(local.Z / cell);
            return LiquidBody.CellKey(ix, iy, iz);   // one key per cell (the XOR hash merged a lid's mirrored spots)
        }

        /// <summary>
        /// [vapour] Condensate on a slope runs down it. A spot's drop holds by its contact line until its weight along the
        /// surface overcomes it (Furmidge: m·g·sin α = σ·w·(cos θ_r − cos θ_a), θ its liquid's contact angle on the part's
        /// material ±10° of hysteresis, w its width as a hemispherical cap's): water on steel moves at 7 mg on a wall, and
        /// under a lid tilted 12° or more it runs before it is heavy enough to fall (75 mg). Past it, it slides as fast as the
        /// wedge of liquid at its contact
        /// line lets it (Cox–Voinov: 3μU·ln(w/2λ)/θ per length of it, front and back, λ a nanometre), following the part's
        /// surface round its edges; it takes up the condensate in its way and gathers where it can go no lower: a sloped lid
        /// drips off its low edge, a glass's wall runs back into the water.
        /// </summary>
        private void SlideCondensate(double h)
        {
            if (_condensate.Count == 0) return;
            List<((SceneBody Body, long Key, string Species) From, long To)>? moved = null;
            foreach (var kv in _condensate)
            {
                var s = kv.Value;
                var b = s.Body;
                var shape = b.EffectiveShape;
                if (s.AtPool || !(s.Kg > 0) || s.Ice > 0 || shape == null || !shape.HasSolid) continue;   // [f-kiragi] frost holds it
                var pure = PureOf(s.Species);
                var gl = b.Orientation.InverseRotate(Scene.Gravity);
                var gt = gl - s.NormalLocal * gl.Dot(s.NormalLocal);   // gravity along the surface: g·sin α
                double gs = gt.Length;
                if (gs < 1e-3) continue;   // level: it hangs (or lies) where it is
                double theta = LiquidBody.ContactAngle(b.Material, pure) * Math.PI / 180;
                double hold = LiquidBody.ContactHold(b.Material, pure);
                double rho = pure.Density, mu = pure.ViscosityAt(s.Temperature);
                double width = 2 * Math.Pow(3 * s.Kg / (2 * Math.PI * rho), 1.0 / 3);
                double push = s.Kg * gs - pure.SurfaceTension * width * hold;
                if (push <= 0) continue;
                double speed = Math.Min(1.0, push * Math.Max(0.2, theta) / (6 * mu * width * Math.Log(Math.Max(10, 0.5 * width / 1e-9))));
                var to = s.Local + gt * (speed * h / gs);
                // back onto the part's surface: round an edge it ran past
                double cell = CondensateCell(s.Into, pure);
                if (!b.SignedDistanceSolid(shape, to, cell, out double d, out var nl)) continue;
                s.Local = to - nl * d;
                s.NormalLocal = nl;
                // into its pool: a glass's wall running down into the water
                if (s.Into is { } into)
                {
                    var body = into.Body;
                    var at = b.Position + b.Orientation.Rotate(s.Local + nl * body.Radius);
                    double near = 1.5 * body.Spacing, near2 = near * near;
                    for (int i = 0; i < body.Count && !s.AtPool; i++) s.AtPool = (body.Position(i) - at).LengthSquared < near2;
                }

                long key = CellKey(s.Local, cell);
                if (key != kv.Key.Item2) (moved ??= new List<((SceneBody, long, string), long)>()).Add((kv.Key, key));
            }

            if (moved == null) return;
            foreach (var (from, to) in moved)
            {
                if (!_condensate.TryGetValue(from, out var s)) continue;
                _condensate.Remove(from);
                if (_condensate.TryGetValue((from.Body, to, from.Species), out var there))
                {
                    // it takes up the condensate in its way
                    double kg = there.Kg + s.Kg;
                    if (kg > 0) there.Temperature = (there.Temperature * there.Kg + s.Temperature * s.Kg) / kg;
                    there.Kg = kg;
                    there.Ice += s.Ice;   // [f-kiragi]
                    there.AtPool |= s.AtPool;
                    if (s.Kg > there.Kg - s.Kg)
                    {
                        there.Local = s.Local;
                        there.NormalLocal = s.NormalLocal;
                    }
                }
                else _condensate[(from.Body, to, from.Species)] = s;
            }
        }

        /// <summary>
        /// [vapour] A spot that has gathered a drop's mass becomes a drop of its liquid's particles there, just off the surface,
        /// moving with it: it hangs, runs and drips as the liquid does, and joins its liquid's heat at its own temperature. A
        /// drop leaves a surface at Tate's mass, 2π·l_c·σ·0.6/g (water's 75 mg; ethanol's 15), or as one particle when the
        /// liquid's particles are heavier than that. One that ran down into its pool joins it a particle at a time.
        /// </summary>
        private void DripCondensate()
        {
            List<(SceneBody, long, string)>? empty = null;
            foreach (var kv in _condensate)
            {
                var s = kv.Value;
                var pure = PureOf(s.Species);
                double tate = 2 * Math.PI * CapillaryLength(pure) * pure.SurfaceTension * 0.6 / 9.81;
                if (s.Into == null && !(s.Kg >= tate))
                {
                    if (s.Kg <= 0 && !(s.Ice > 0)) (empty ??= new List<(SceneBody, long, string)>()).Add(kv.Key);   // [f-kiragi] frost stays
                    continue;
                }

                var body = (s.Into ??= LiquidFor(s.Species, s.Temperature)).Body;
                double m = body.Mass;
                if (!(m > 0)) continue;
                double drop = s.AtPool ? m : Math.Max(m, tate);
                while (s.Kg >= drop)
                {
                    int count = Math.Max(1, (int)Math.Floor(drop / m));
                    var n = s.Body.Orientation.Rotate(s.NormalLocal);
                    var at = s.Body.Position + s.Body.Orientation.Rotate(s.Local) + n * (1.05 * body.Radius);
                    var moving = s.Body.Goes ? s.Body.PointVelocity(at) : Vec3.Zero;
                    // a small cluster growing away from the surface, a spacing apart
                    var t1 = Math.Abs(n.Z) < 0.9 ? n.Cross(Vec3.UnitZ) : n.Cross(Vec3.UnitX);
                    t1 /= Math.Max(1e-12, t1.Length);
                    var t2 = n.Cross(t1);
                    int side = (int)Math.Ceiling(Math.Pow(count, 1.0 / 3) - 1e-9);
                    var points = new List<Vec3>(count);
                    for (int k = 0; k < count; k++)
                    {
                        int a = k % side, c = k / side % side, e = k / (side * side);
                        points.Add(at + (t1 * (a - (side - 1) / 2.0) + t2 * (c - (side - 1) / 2.0) + n * e) * body.Spacing);
                    }

                    double before = body.TotalMass, added = count * m;
                    body.Add(points, moving);
                    if (!double.IsNaN(s.Into.T) && before + added > 0) s.Into.T = (s.Into.T * before + s.Temperature * added) / (before + added);
                    // [cf-enerji-defteri] it brings its own warmth, c·(T_drop − T_room), and its heat capacity now: the heat step
                    // counted it at the mixed temperature (a 75 mg drop off a 60 °C lid into 90 °C water was 9 J short)
                    double cp = body.Kind.SpecificHeat;
                    s.Into.Capacity += added * cp;
                    Energy.Book(EnergyAccount.Vapour, EnergyAccount.Thermal, added * cp * (s.Temperature - _ambient), "damla");
                    s.Into.Condensed += added;
                    s.Kg -= added;
                }

                if (s.Kg <= 0 && !(s.Ice > 0)) (empty ??= new List<(SceneBody, long, string)>()).Add(kv.Key);   // [f-kiragi] frost stays
            }

            if (empty != null)
                foreach (var k in empty) _condensate.Remove(k);
        }
    }
}
