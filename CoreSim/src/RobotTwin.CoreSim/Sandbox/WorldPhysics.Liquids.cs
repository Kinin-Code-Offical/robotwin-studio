using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>[liquid] A liquid object and its particles.</summary>
        public sealed class LiquidItem
        {
            public LiquidItem(WorldObject o, LiquidBody body)
            {
                Object = o;
                Body = body;
                Alone = new[] { this };
            }

            public WorldObject Object { get; }
            public LiquidBody Body { get; }

            /// <summary>[sivi-iki-boy] The liquid of which this is what came into another one, at that one's spacing; null when it was placed.</summary>
            internal LiquidItem? Of { get; set; }

            /// <summary>It by itself, as a step takes those that touch nobody.</summary>
            internal LiquidItem[] Alone { get; }

            // [shared] its heat: one temperature for the whole liquid (it mixes), its heat capacity, the conductance of its free
            // surface to the air, the parts it wets with their conductance, and its temperature at the start of the thermal step
            internal double T = double.NaN, T0, Capacity, GAir;

            // [sivi-karismaz] the liquids it lies against, with their conductance
            internal readonly List<(LiquidItem With, double G)> Meets = new List<(LiquidItem, double)>();

            // [shared] boiling: the power going into vapour at the last sweep (W), what has boiled but is not yet a whole
            // particle (kg), and whether it is boiling now (reported once each time it starts)
            internal double BoilPower, BoilPending;
            internal bool Boiling;

            /// <summary>[shared] How much of it has boiled away (kg).</summary>
            public double Boiled { get; internal set; }

            // [shared] evaporation: its free surface (m²), what evaporates off it (kg/s) and the heat that takes (W), and its
            // boiling point at the room's pressure (°C)
            internal double Surface, Evaporation, EvaporationHeat, BoilingPoint = 100;

            /// <summary>[vapour] How far down an open vessel its surface lies (m): the air column to its rim; 0 in the open.</summary>
            public double Column { get; internal set; }

            /// <summary>[shared] How much of it has evaporated off its surface (kg), below its boiling point too.</summary>
            public double Evaporated { get; internal set; }

            /// <summary>[shared] The vapour leaving it now, evaporated and boiled (kg/s).</summary>
            public double VapourRate { get; internal set; }

            /// <summary>[shared] Its boiling point at the room's pressure (°C).</summary>
            public double BoilingTemperature => BoilingPoint;

            /// <summary>[vapour] What of its vapour condensed on a part and dripped back into it as particles (kg).</summary>
            public double Condensed { get; internal set; }

            /// <summary>[shared] The liquid's temperature (°C).</summary>
            public double Temperature => T;
        }

        private readonly List<LiquidItem> _liquids = new List<LiquidItem>();

        public IReadOnlyList<LiquidItem> Liquids => _liquids;

        /// <summary>
        /// [render] How the liquids press on an object's surface now, cell by cell: place and outward normal (world), pressure
        /// (Pa) and the cell's area (m²), every liquid's on every solid of the object together.
        /// </summary>
        public List<(Vec3 Position, Vec3 Normal, double Pressure, double Area)> LiquidPressureOn(string objectId)
        {
            var list = new List<(Vec3, Vec3, double, double)>();
            if (!_items.TryGetValue(objectId, out var it)) return list;
            foreach (var l in _liquids)
                foreach (var b in SolidsOf(it))
                    list.AddRange(l.Body.PressureOn(b));
            return list;
        }

        /// <summary>[render] Every object the liquids press on now, with its cells (as <see cref="LiquidPressureOn"/>), for the recording.</summary>
        public List<(string ObjectId, Vec3 Position, Vec3 Normal, double Pressure, double Area)> LiquidPressures()
        {
            var list = new List<(string, Vec3, Vec3, double, double)>();
            foreach (var l in _liquids)
                foreach (var b in l.Body.PressedBodies)
                {
                    if (!_thermalByBody.TryGetValue(b, out var node)) continue;
                    foreach (var c in l.Body.PressureOn(b)) list.Add((node.Item.Object.Id, c.Position, c.Normal, c.Pressure, c.Area));
                }

            return list;
        }

        /// <summary>[liquid] How finely liquids are solved.</summary>
        public sealed class LiquidQuality
        {
            /// <summary>Particles per liquid whose spacing is not set (more = finer surface and flow).</summary>
            public int Particles { get; set; } = 3000;

            /// <summary>Pressure iterations per substep (more = less compression).</summary>
            public int Iterations { get; set; } = 4;

            /// <summary>Longest liquid (sub)step (s): 3 ms live while the liquid is quiet (<see cref="LiquidBody.SuggestedStep"/>), a render's preset gives its own.</summary>
            public double MaxStep { get; set; } = 3e-3;

            /// <summary>[sivi-hiz] <see cref="LiquidBody.Cores"/>.</summary>
            public int Cores { get; set; }

            /// <summary>Liquid at rest stops being stepped until something moves.</summary>
            public bool Sleep { get; set; } = true;

            /// <summary>Iterate the pressure until no particle is compressed by more than this (0 = a fixed number of iterations).</summary>
            public double CompressionTolerance { get; set; }

            /// <summary>[sivi-yuzey-modeli] The pressure solved at the velocity level (DFSPH, <see cref="LiquidBody.DivergenceFree"/>); off: the position-based solver.</summary>
            public bool DivergenceFree { get; set; }

            /// <summary>The live view: interactive.</summary>
            public static LiquidQuality Live => new LiquidQuality();

            /// <summary>[oto-incelik] How many times smaller than a fifth of the liquid's radius the cells of the air over it are while it steams.</summary>
            public double AirCells { get; set; } = 1;
        }

        public LiquidQuality Liquid { get; set; } = new LiquidQuality();

        /// <summary>[sivi-ince-aralik] The most particles a liquid is made of, however fine they are asked: a litre at 1 mm.</summary>
        private const double MostParticles = 1e6;

        /// <summary>Particles a liquid is made of when its spacing is not set (more = finer surface, slower).</summary>
        public int LiquidParticles { get => Liquid.Particles; set => Liquid.Particles = value; }

        /// <summary>
        /// [liquid] A body with a "liquid" parameter (water, oil, honey …, see <see cref="LiquidKind"/>) is not a rigid part:
        /// its box or cylinder is the volume the liquid fills when the world starts, less whatever solid stands in it.
        /// </summary>
        public static bool IsLiquid(WorldObject o) =>
            o.Kind == WorldObjectKind.Body && o.Parameters.TryGetValue("liquid", out var v) && !string.IsNullOrWhiteSpace(v);

        /// <summary>[tube] Wall thickness of a hollow cylinder (m), 0 = solid.</summary>
        public static double TubeWall(WorldObject o) => Param(o, "tube.wall", 0);

        /// <summary>[tube] Thickness of a hollow cylinder's closed bottom (m), 0 = open at both ends.</summary>
        public static double TubeBottom(WorldObject o) => Param(o, "tube.bottom", 0);

        /// <summary>Volume (m³) a liquid object starts with: its box or upright cylinder.</summary>
        public static double LiquidVolume(WorldObject o) =>
            o.Shape is "cylinder" or "cylinder-z" ? Math.PI / 4 * o.SizeX * o.SizeY * o.SizeZ : o.SizeX * o.SizeY * o.SizeZ;

        private void BuildLiquids(WorldDocument world, Func<WorldObject, WorldBodyGeometry> geometry)
        {
            if (Liquid.Particles <= 0) return;   // a scene built only to lay cables out
            var spacings = LiquidSpacings(world, LiquidParticles);
            var all = world.Objects.Where(o => IsLiquid(o) && LiquidVolume(o) > 0 && !(StartsEmpty(o) && Param(o, "liquid.flow", 0) > 0)).ToList();
            foreach (var o in world.Objects)
            {
                if (!IsLiquid(o)) continue;
                var kind = LiquidKind.Find(o.Parameters["liquid"]);
                double volume = LiquidVolume(o);
                if (!(volume > 0)) continue;   // none, or not a number
                double spacing = spacings[o.Id];
                // [sivi-karismaz] where two are drawn over each other the smaller is there, and the larger has that much less
                var over = all.Where(b => b != o && MayMeet(o, b) && (LiquidVolume(b) < volume || LiquidVolume(b) == volume && all.IndexOf(b) < all.IndexOf(o))).ToList();
                int taken = 0, drawn = 0;
                var liquid = new LiquidBody(o.Id, kind, spacing);
                // The volume from the object's own size (its origin is the bottom centre, as for every primitive body),
                // never from a drawn model: the liquid must start exactly where it was placed.
                var centre = new Vec3(0, 0, o.SizeZ / 2);
                var half = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2);
                bool round = o.Shape is "cylinder" or "cylinder-z";
                var q = o.Pose.Orientation;
                var origin = o.Pose.Position + q.Rotate(centre);
                // World box around the (possibly turned) volume.
                double ex = 0, ey = 0, ez = 0;
                foreach (var axis in new[] { new Vec3(half.X, 0, 0), new Vec3(0, half.Y, 0), new Vec3(0, 0, half.Z) })
                {
                    var w = q.Rotate(axis);
                    ex += Math.Abs(w.X);
                    ey += Math.Abs(w.Y);
                    ez += Math.Abs(w.Z);
                }

                var lo = origin - new Vec3(ex, ey, ez);
                var hi = origin + new Vec3(ex, ey, ez);
                // Every lattice cell whose centre lies in the liquid's volume is a particle, so particles × spacing³ is the
                // real volume (the cells against a wall included); only centres inside a solid are left out.
                double clear = 0;
                double up = Math.Abs(q.Rotate(Vec3.UnitZ).Z) > 0.999 ? o.SizeZ / Math.Max(1, Math.Round(o.SizeZ / spacing)) : spacing;   // [sivi-karismaz] whole layers at another's spacing too
                var points = LiquidBody.Lattice(lo, hi, spacing, p =>
                {
                    var l = q.InverseRotate(p - origin);
                    if (Math.Abs(l.Z) > half.Z) return false;
                    if (round)
                    {
                        double rx = l.X / Math.Max(half.X, 1e-9), ry = l.Y / Math.Max(half.Y, 1e-9);
                        if (rx * rx + ry * ry > 1) return false;
                    }
                    else if (Math.Abs(l.X) > half.X || Math.Abs(l.Y) > half.Y) return false;

                    drawn++;
                    foreach (var b in over)
                        if (InLiquid(b, p))
                        {
                            taken++;
                            return false;
                        }

                    // Not inside a solid (the glass it was poured into, a stone lying in it).
                    if (Scene.GroundEnabled && p.Z < Scene.GroundHeight(p.X, p.Y)) return false;
                    foreach (var b in Scene.Bodies)
                    {
                        if (!b.Collides || IsPropDisc(b)) continue;   // [d20-16] a propeller's disc is water's to fill
                        var shape = b.WireShape;   // [acik-kabuk-sivi] an open model's surface: its hollow can be filled
                        if (shape == null || !shape.HasSolid) continue;
                        if (shape.Kind != ShapeKind.Mesh && (p - b.Position).Length > shape.BoundingRadius + clear) continue;
                        var local = b.Orientation.InverseRotate(p - b.Position);
                        if (b.SignedDistanceSolid(shape, local, 1e-9, out double d, out _) && d < clear) return false;
                    }

                    return true;
                }, up);
                if (!StartsEmpty(o) || !(Param(o, "liquid.flow", 0) > 0)) liquid.Add(points);   // [fir-sivi] a source may start with none
                liquid.Iterations = Liquid.Iterations;
                liquid.MaxStep = Liquid.MaxStep;
                liquid.Cores = Liquid.Cores;
                liquid.SleepEnabled = Liquid.Sleep;
                liquid.CompressionTolerance = Liquid.CompressionTolerance;
                liquid.DivergenceFree = Liquid.DivergenceFree;   // [sivi-yuzey-modeli]
                if (o.Parameters.TryGetValue("liquid.iterations", out var its) && int.TryParse(its, out int iv)) liquid.Iterations = Math.Max(1, Math.Min(20, iv));
                // [shared] the volume placed is the liquid at its starting temperature: the mass that fills it at that density,
                // held to it (built at 20 °C's and warmed at the first thermal step, 99.5 °C water swelled 4 % at once and threw
                // what was falling into it out of the glass)
                liquid.DensityFactor = kind.DensityAt(Param(o, "temperature", world.Environment.AmbientC)) / kind.Density;
                liquid.SetTotalMass(liquid.RestDensity * volume * (drawn > 0 ? 1 - (double)taken / drawn : 1));
                _liquids.Add(new LiquidItem(o, liquid));
            }

            // at rest, at the real density, before the world starts: those that touch, together
            foreach (var them in Touching(0))
                if (them.Length == 1) them[0].Body.Settle(Scene);
                else SolverOf(them).SettleMembers(Scene);

            if (_liquids.Count > 0) WireWetting();
            WireMedium();   // [d20-16]
        }

        /// <summary>
        /// [f-sikisma-filmi] [f-islak-surtunme] With liquids or condensate, the scene's contacts ask where they are wet: where a
        /// liquid reaches between the two (Mechanics/LiquidBody.Gap.cs), or on a film of condensate or dew on either body.
        /// </summary>
        private void WireWetting()
        {
            if (Scene.Wetting != null) return;
            Scene.Wetting = (at, reach, a, b) =>
            {
                foreach (var it in _liquids)
                    if (it.Body.Wets(Scene, at, a, b)) return new WetFilm(it.Body.DynamicViscosity, it.Body.Spacing, it.Body.RestDensity, it.Body.Squeezed);
                return FilmOn(a, at) ?? (b != null ? FilmOn(b, at) : null);
            };
        }

        private readonly List<(SceneBody B, Vec3 X, Quat Q)> _stood = new List<(SceneBody, Vec3, Quat)>();   // where the bodies stand while a liquid steps against where they are going

        private readonly LiquidPushes _floatPushes = new LiquidPushes();   // [yuzen-titreme]
        private readonly List<LiquidBody> _pushing = new List<LiquidBody>();

        private void StepLiquids(double dt)
        {
            if (_liquids.Count == 0) return;
            if (_liquidSources.Count > 0) EmitLiquids(dt);   // [fir-sivi]
            MeetSizes(dt);   // [sivi-iki-boy]
            // [liquid] The liquid is stepped before the bodies, against where they are going (their poses moved on by their
            // speeds over the step), and its push acts on them in that same step. Stepped after them, its push came a step
            // late: a steel stone squeezing the water under it against the floor of its glass was pushed by that squeeze while
            // it was already springing back, and leapt from the floor faster than off the dry glass.
            // [sivi-adim] A quiet liquid's step is several of the bodies' long. It goes ahead of them by the whole of it and
            // pushes them all that time, so they get what it gave: put off until as much time had gone by, one long step's push
            // was given again on each of the next ones.
            bool any = false;
            foreach (var l in _liquids) any |= l.Body.Ahead <= 0;
            if (any)
            {
                var saved = _stood;
                saved.Clear();
                foreach (var b in Scene.Bodies)
                    if (b.Goes) saved.Add((b, b.Position, b.Orientation));   // [hareketli-yuz]
                double at = 0;
                foreach (var them in Touching(dt))
                {
                    double most = 0, least = double.MaxValue;
                    foreach (var l in them) (most, least) = (Math.Max(most, l.Body.Ahead), Math.Min(least, l.Body.Ahead));
                    if (least > 0) continue;
                    var solver = them.Length > 1 && most <= 0 ? SolverOf(them) : null;   // [sivi-karismaz]
                    double step = most > 0 ? most : Math.Max(dt, Math.Floor((solver ?? them[0].Body).SuggestedStep / dt + 1e-9) * dt);
                    if (step > dt && most <= 0 && (solver ?? them[0].Body).Landing(Scene, step)) step = dt;   // [inis-adimi]
                    if (step != at) GoOn(saved, at = step);
                    if (solver != null) solver.StepMembers(Scene, step);
                    else
                        foreach (var l in them)
                            if (l.Body.Ahead <= 0) l.Body.Step(Scene, step);   // those that come together begin at the same time: it goes as far as the others are
                }

                foreach (var (b, x, q) in saved)
                {
                    b.Position = x;
                    b.Orientation = q;
                }
            }

            // the liquids' push acts on every physics step, between their own steps too
            _pushing.Clear();
            foreach (var l in _liquids) _pushing.Add(l.Body);
            _floatPushes.Apply(_pushing, Scene, dt);
        }

        /// <summary>Puts the bodies where they are going to be, by their speeds.</summary>
        private static void GoOn(List<(SceneBody B, Vec3 X, Quat Q)> from, double dt)
        {
            foreach (var (b, x, q) in from)
            {
                b.Position = x + b.Velocity * dt;
                var w = b.AngularVelocity;
                double angle = w.Length * dt;
                b.Orientation = angle > 1e-12 ? (Quat.FromAxisAngle(w / w.Length, angle) * q).Normalized() : q;
            }
        }
    }
}
