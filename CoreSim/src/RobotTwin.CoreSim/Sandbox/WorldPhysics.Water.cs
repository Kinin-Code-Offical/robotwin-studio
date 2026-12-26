using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [f-acik-su] Open water: a body with "water" set (water, seawater or any liquid of Fluids/Liquids) is not a part but a
    /// basin of that liquid over its box, its surface at the box's top: a pool, a lake, a stretch of sea, too large for
    /// particles. Its surface carries linear (Airy) waves, "water.wave" high (m, amplitude), "water.wavelength" long (m),
    /// travelling "water.wavedir" degrees from the box's own +x, with the dispersion ω² = g·k·tanh(k·d) of its depth, and a current
    /// ("water.current.x", "water.current.y", m/s, in its axes: a basin turned takes its waves and its current along). Every part in it takes Archimedes' buoyancy from the exactly clipped
    /// volume under the local surface (tilted to its slope), drag against the moving water (C_D·A by its shape, Schiller–
    /// Naumann in viscous flow), face-wise damping of its turning and added mass (Fluids/Hydrodynamics.cs). A hollow hull
    /// (a shell) displaces its whole outer box below the waterline until water comes over its rim; flooded, only its walls
    /// and floor do, and it sinks as a swamped boat does. What lies inside a dry hull (its load) takes no buoyancy of its
    /// own. Waves are not made by the bodies: a floating body's heave and roll lose no energy to radiated waves.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const string WaterKey = "water";

        private sealed class OpenWater
        {
            public WorldObject Object = null!;
            public WaterBody Body = null!;
        }

        private readonly List<OpenWater> _waters = new List<OpenWater>();
        private readonly Dictionary<string, HydroReadout> _hydro = new Dictionary<string, HydroReadout>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _flooded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HydroShape> _hulls = new Dictionary<string, HydroShape>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether an object is open water: its "water" parameter names a liquid (or is "true", water). A pressure vessel's
        /// "water" is the litres it holds (a water rocket's bottle): a number, not a basin; read as one, the bottle left the
        /// scene and the water rocket had no body.
        /// </summary>
        public static bool IsOpenWater(WorldObject o) =>
            o.Kind == WorldObjectKind.Body && o.Parameters.TryGetValue(WaterKey, out var v) && !string.IsNullOrWhiteSpace(v)
            && (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                || Fluids.Liquids.All.Any(l => string.Equals(l.Id, v, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Name, v, StringComparison.OrdinalIgnoreCase)));

        /// <summary>The world's open waters (their basins, surfaces and waves).</summary>
        public IEnumerable<WaterBody> Waters
        {
            get
            {
                foreach (var w in _waters) yield return w.Body;
            }
        }

        /// <summary>What open water did to an object in the last step (summed over its solids), or null when it is not in any.</summary>
        public HydroReadout? HydroOf(string objectId) => _hydro.TryGetValue(objectId, out var r) ? r : null;

        /// <summary>Whether a hollow hull has taken water over its rim.</summary>
        public bool IsFlooded(string objectId) => _flooded.Contains(objectId);

        /// <summary>
        /// The open water at a world point now: its liquid's density (kg/m³), viscosity (Pa·s) and the water's velocity
        /// there (current and wave orbit); null above its surface or outside every basin.
        /// </summary>
        public (double Density, double Viscosity, Vec3 Velocity)? WaterAt(Vec3 point)
        {
            foreach (var w in _waters)
            {
                var b = w.Body;
                if (!b.ContainsXY(point.X, point.Y) || point.Z < b.Min.Z) continue;
                if (point.Z > b.SurfaceAt(point.X, point.Y, Scene.Time)) continue;
                return (b.Liquid.Density, b.Liquid.Viscosity, b.VelocityAt(point, Scene.Time));
            }

            return null;
        }

        private void BuildWaters(IEnumerable<WorldObject> objects, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            foreach (var o in objects)
            {
                if (!IsOpenWater(o)) continue;
                var g = geometry(o);
                _waters.Add(new OpenWater { Object = o, Body = WaterOf(o, g.Min, g.Max, -Scene.Gravity.Z) });
            }
        }

        /// <summary>
        /// An open water as the physics has it: its box in its own axes, its surface level at the box's top. [su-donuk] The box was the
        /// one between two of its turned corners, along the world's axes: a pool 2 m by 1 m turned by 37° held its water in a box of
        /// 1 m by 2 m, and what floated at its ends fell in the dry.
        /// </summary>
        public static WaterBody WaterOf(WorldObject o, Vec3 min, Vec3 max, double gravity)
        {
            double low = o.Pose.ToWorld(min).Z, top = o.Pose.ToWorld(max).Z;
            if (low > top) (low, top) = (top, low);
            var body = new WaterBody
            {
                Id = o.Id,
                Liquid = Fluids.Liquids.Find(o.Parameters[WaterKey]),
                OriginX = o.Pose.X,
                OriginY = o.Pose.Y,
                YawDeg = o.Pose.Yaw,
                Min = new Vec3(min.X, min.Y, low),
                Max = new Vec3(max.X, max.Y, top),
                SurfaceZ = top,
                WaveAmplitude = Within(o, "water.wave", 0),
                WaveLength = Within(o, "water.wavelength", 2),
                WaveDirectionDeg = Param(o, "water.wavedir", 0),
                Current = new Vec3(Param(o, "water.current.x", 0), Param(o, "water.current.y", 0), 0),
                Gravity = gravity > 0 ? gravity : 9.81
            };
            ApplySea(body, k => o.Parameters.TryGetValue(k, out var v) ? v : null);   // [dalga-spektrum]
            return body;
        }

        /// <summary>
        /// [dalga-spektrum] An open water's irregular sea from its parameters: "water.sea" (jonswap, pm), "water.hs" (m),
        /// "water.tp" (s), "water.gamma" (3.3), "water.seadir" (°, else "water.wavedir"), "water.seawaves" (64),
        /// "water.seed" (1). The app's drawing of the water goes through <see cref="WaterOf"/> too, so both have the same sea.
        /// </summary>
        public static void ApplySea(WaterBody body, Func<string, string?> param)
        {
            double Num(string key, double fallback) =>
                param(key) is { } s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;
            string kind = (param("water.sea") ?? string.Empty).Trim().ToLowerInvariant();
            if (kind.Length == 0 || kind == "none") return;
            body.SetSea(kind, Num("water.hs", 0), Num("water.tp", 0), Num("water.gamma", 3.3), Num("water.seadir", Num("water.wavedir", 0)),
                (int)Math.Round(Num("water.seawaves", 64)), (int)Math.Round(Num("water.seed", 1)));
        }

        /// <summary>[f-acik-su] Open water on every part in it, before the bodies step: its push acts in this step.</summary>
        private void StepWaters(double dt)
        {
            _hydro.Clear();
            _took.Clear();
            if (_waters.Count == 0) return;
            double t = Scene.Time;
            // the dry hulls first: what lies inside one (its load, a battery on its floor) is in its air, not in the water
            var dry = new List<(Item Hull, Vec3 Centre, Quat Turn, Vec3 Half)>();
            foreach (var it in _items.Values)
                if (it.Body is { IsStatic: false } && IsShell(it.Object) && !_flooded.Contains(it.Object.Id))
                    dry.Add((it, HullCentre(it), it.Body.Orientation, new Vec3(it.Object.SizeX, it.Object.SizeY, it.Object.SizeZ) * 0.5));
            bool Inside(Item it)
            {
                foreach (var (hull, c, q, half) in dry)
                {
                    if (ReferenceEquals(hull, it)) continue;
                    var l = q.InverseRotate(it.Body.Position - c);
                    if (Math.Abs(l.X) < half.X && Math.Abs(l.Y) < half.Y && Math.Abs(l.Z) < half.Z) return true;
                }

                return false;
            }

            foreach (var it in _items.Values)
            {
                if (it.Body == null || it.Body.IsStatic || (dry.Count > 0 && Inside(it))) continue;
                foreach (var w in _waters)
                {
                    var water = w.Body;
                    var at = it.Body.Position;
                    if (!water.ContainsXY(at.X, at.Y) || at.Z > water.Max.Z + 1 || at.Z < water.Min.Z - 1) continue;
                    var sum = new HydroReadout();
                    if (IsShell(it.Object) && !_flooded.Contains(it.Object.Id) && Hull(it) is { } hull)
                    {
                        // a dry hollow hull: its outer box displaces water up to its rim
                        var centre = HullCentre(it);
                        if (RimUnder(it, centre, water, t)) _flooded.Add(it.Object.Id);   // water over its rim: it floods
                        else
                        {
                            Add(ref sum, Took(it.Body, HydroForces.Apply(it.Body, hull, water, t, dt, Scene.Gravity, centre, false)));
                            _hydro[it.Object.Id] = sum;
                            if (sum.SubmergedVolume > 0) Act(w.Object.Id, it.Object.Id, InteractionKind.Liquid, PhysicsOperator.Waters, (sum.Buoyancy + sum.Drag + sum.Waves).Length);
                            break;
                        }
                    }

                    foreach (var b in SolidsOf(it))
                    {
                        // [d20-16] a propeller's disc is an actuator disc to the water (its thrust and torque), not the solid its
                        // hub's stand-in shape is: it displaces no water
                        if (b.IsStatic || b.EffectiveShape is not { } shape || IsPropDisc(b)) continue;
                        Add(ref sum, Took(b, HydroForces.Apply(b, HydroShape.For(shape), water, t, dt, Scene.Gravity, null, false)));
                    }

                    // [bug] the first basin whose box (±1 m) held it ended the search even when the part was not in its water: a
                    // float in an upper pool sank whenever a lower pool came first in the world. Only a basin it is in ends it.
                    if (sum.SubmergedVolume > 0)
                    {
                        _hydro[it.Object.Id] = sum;
                        Act(w.Object.Id, it.Object.Id, InteractionKind.Liquid, PhysicsOperator.Waters, (sum.Buoyancy + sum.Drag + sum.Waves).Length);   // [cizge-eksik]
                        break;
                    }
                }
            }

            AddedMass();
        }

        private readonly Dictionary<SceneBody, (Vec3 Force, double Added)> _took = new Dictionary<SceneBody, (Vec3, double)>();

        private HydroReadout Took(SceneBody b, HydroReadout r)
        {
            var was = _took.TryGetValue(b, out var t) ? t : (Vec3.Zero, 0.0);
            _took[b] = (was.Item1 + r.Buoyancy + r.Drag + r.Waves, was.Item2 + r.AddedMass);
            return r;
        }

        /// <summary>
        /// The water each wet part carries, over the jointed assembly it is part of: (M + Σm_a)·a = M·g + ΣF_water for
        /// the assembly together, its share of the correction to each of its parts by their mass. One part alone would
        /// take its own weight and buoyancy as unbalanced (a hull's light floor holding its welded walls and load up), where
        /// only the assembly's balance.
        /// </summary>
        private void AddedMass()
        {
            if (_took.Count == 0) return;
            var parent = new Dictionary<SceneBody, SceneBody>();
            SceneBody Root(SceneBody b)
            {
                while (parent.TryGetValue(b, out var p) && !ReferenceEquals(p, b)) b = p;
                return b;
            }

            foreach (var j in Scene.Joints)
            {
                if (j.Broken || !j.Enabled || j.B == null || j.A.IsStatic || j.B.IsStatic) continue;
                if (!parent.ContainsKey(j.A)) parent[j.A] = j.A;
                if (!parent.ContainsKey(j.B)) parent[j.B] = j.B;
                var ra = Root(j.A);
                var rb = Root(j.B);
                if (!ReferenceEquals(ra, rb)) parent[ra] = rb;
            }

            var groups = new Dictionary<SceneBody, (double Mass, double Added, Vec3 Free, List<SceneBody> Bodies)>();
            void Into(SceneBody b)
            {
                var root = parent.ContainsKey(b) ? Root(b) : b;
                if (!groups.TryGetValue(root, out var g)) g = (0, 0, Vec3.Zero, new List<SceneBody>());
                var (force, added) = _took.TryGetValue(b, out var t) ? t : (Vec3.Zero, 0.0);
                g.Bodies.Add(b);
                groups[root] = (g.Mass + b.Mass, g.Added + added, g.Free + Scene.Gravity * b.Mass + force, g.Bodies);
            }

            var seen = new HashSet<SceneBody>(_took.Keys);
            foreach (var b in _took.Keys) Into(b);
            // the rest of each wet assembly: its dry parts' weight is the assembly's too
            foreach (var b in parent.Keys)
                if (!seen.Contains(b) && !b.IsStatic && groups.ContainsKey(Root(b))) Into(b);
            foreach (var g in groups.Values)
            {
                if (!(g.Added > 0) || !(g.Mass > 0)) continue;
                var extra = g.Free * (-g.Added / (g.Mass + g.Added));
                foreach (var b in g.Bodies) b.AddForce(extra * (b.Mass / g.Mass));
            }
        }

        private static void Add(ref HydroReadout sum, HydroReadout r)
        {
            sum.SubmergedVolume += r.SubmergedVolume;
            sum.Buoyancy += r.Buoyancy;
            sum.Waves += r.Waves;
            sum.Drag += r.Drag;
            sum.AddedMass += r.AddedMass;
            sum.Fraction = Math.Max(sum.Fraction, r.Fraction);
            sum.Depth = Math.Max(sum.Depth, r.Depth);
            sum.Reynolds = Math.Max(sum.Reynolds, r.Reynolds);
            if (r.SubmergedVolume > 0) sum.CenterOfBuoyancy = r.CenterOfBuoyancy;
        }

        /// <summary>A shell's outer box as a hull (its whole volume up to its rim).</summary>
        private HydroShape? Hull(Item it)
        {
            if (_hulls.TryGetValue(it.Object.Id, out var h)) return h;
            var o = it.Object;
            if (!(o.SizeX > 0 && o.SizeY > 0 && o.SizeZ > 0)) return null;
            h = HydroShape.For(CollisionShape.Box(new Vec3(o.SizeX, o.SizeY, o.SizeZ)));
            _hulls[o.Id] = h;
            return h;
        }

        /// <summary>A shell's outer box's centre (world).</summary>
        private static Vec3 HullCentre(Item it)
        {
            var o = it.Object;
            double t = Math.Min(WallOf(o), o.SizeZ / 2);
            var floor = it.Body;
            return floor.Position + floor.Orientation.Rotate(new Vec3(0, 0, o.SizeZ / 2 - t / 2));
        }

        /// <summary>
        /// Whether the water stands over a shell's rim anywhere along it. [su-donus] Against the water there: held against the water at the
        /// hull's middle, a boat lying along a wave's slope, its rim well over the water all round, was swamped.
        /// </summary>
        private static bool RimUnder(Item it, Vec3 centre, WaterBody water, double t)
        {
            const int Along = 4;
            var o = it.Object;
            var q = it.Body.Orientation;
            for (int side = 0; side < 4; side++)
                for (int i = 0; i < Along; i++)
                {
                    double s = 2.0 * i / Along - 1;   // round the rim, a side at a time, each from its corner on
                    var (x, y) = side == 0 ? (s, -1.0) : side == 1 ? (1.0, s) : side == 2 ? (-s, 1.0) : (-1.0, -s);
                    var at = centre + q.Rotate(new Vec3(x * o.SizeX / 2, y * o.SizeY / 2, o.SizeZ / 2));
                    if (at.Z < water.SurfaceAt(at.X, at.Y, t)) return true;
                }

            return false;
        }
    }
}
