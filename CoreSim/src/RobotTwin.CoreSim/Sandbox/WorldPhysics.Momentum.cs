using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[enerji-momentum] The bodies' momentum books: what they hold, what each source gave them, what was not booked.</summary>
    public sealed class MomentumBalance
    {
        /// <summary>What the moving bodies held at the start and hold now: Σ m·v (N·s) and their angular momentum about the world's origin (N·m·s).</summary>
        public Vec3 StartLinear { get; set; }
        public Vec3 NowLinear { get; set; }
        public Vec3 StartAngular { get; set; }
        public Vec3 NowAngular { get; set; }

        /// <summary>Each source's linear and angular impulse to the bodies since the start.</summary>
        public List<(MomentumSource Source, Vec3 Linear, Vec3 Angular)> Sources { get; } = new List<(MomentumSource, Vec3, Vec3)>();

        /// <summary>The change no source booked: Δ(what they hold) − Σ sources. Near zero when every coupling books what it gives.</summary>
        public Vec3 UnaccountedLinear { get; set; }
        public Vec3 UnaccountedAngular { get; set; }

        /// <summary>
        /// The Outside source by its sites (the liquid's push, the cables' pull, the gas, the fields, the magnets…): each
        /// site's linear and angular impulse. What Outside holds beyond their sum came from no named site (a script's force).
        /// </summary>
        public List<(string Site, Vec3 Linear, Vec3 Angular)> OutsideSites { get; } = new List<(string, Vec3, Vec3)>();

        /// <summary>The scale an unbooked change is read against: Σ |each source's impulse| (N·s).</summary>
        public double TotalLinear { get; set; }
        public double TotalAngular { get; set; }

        /// <summary>[enerji-momentum] The other side of the couplings: each liquid's own momentum and mass books.</summary>
        public List<MediumBooks> Media { get; } = new List<MediumBooks>();

        /// <summary>
        /// [enerji-momentum] Each gas vessel's (a rocket motor, a water rocket, a tank) mass: what it weighed at the start and
        /// weighs now, what went out of its nozzle (gas, water, burnt propellant's products) and what none explains (kg).
        /// </summary>
        public List<(string ObjectId, string Name, double StartMass, double NowMass, double Expelled, double Unaccounted)> Vessels { get; } =
            new List<(string, string, double, double, double, double)>();

        /// <summary>[enerji-momentum] The other side of the cables: each wire's own momentum books.</summary>
        public List<CableBooks> Cables { get; } = new List<CableBooks>();
    }

    /// <summary>
    /// [enerji-momentum] A cable's wire's own books since the world's first step (N·s): what its free particles held and hold,
    /// what each source gave them, what none explains (the solver's own error), and the third law at each plug: what the
    /// wire took from the plug plus what the plug's part took from the wire.
    /// </summary>
    public sealed class CableBooks
    {
        public string CableId { get; set; } = string.Empty;
        public Vec3 StartLinear { get; set; }
        public Vec3 NowLinear { get; set; }
        public CableRope.Books Book { get; set; } = new CableRope.Books();
        public Vec3 Unaccounted { get; set; }
        /// <summary>The scale it is read against: Σ |each source's impulse| (N·s).</summary>
        public double Total { get; set; }
    }

    /// <summary>
    /// [enerji-momentum] A liquid's own books since the world's first step: what it held and holds (N·s, kg), what each
    /// source gave it, and what none explains. Its push on the moving parts is the bodies' "sıvı itişi" with the sign turned.
    /// </summary>
    public sealed class MediumBooks
    {
        public string Name { get; set; } = string.Empty;
        public string ObjectId { get; set; } = string.Empty;
        public Vec3 StartLinear { get; set; }
        public Vec3 NowLinear { get; set; }
        /// <summary>Gravity; the walls of moving parts, of fixed ones, the ground; the air; pushes from outside; the momentum the particles that came and went carried.</summary>
        public Vec3 Gravity { get; set; }
        public Vec3 Moving { get; set; }
        public Vec3 Fixed { get; set; }
        public Vec3 Ground { get; set; }
        public Vec3 Air { get; set; }
        public Vec3 Pushed { get; set; }
        public Vec3 Carried { get; set; }
        /// <summary>[sivi-karismaz] The other liquids it touches: over all of them nothing.</summary>
        public Vec3 Others { get; set; }
        /// <summary>Δ(what it holds) − Σ the above: the solver's own error.</summary>
        public Vec3 Unaccounted { get; set; }
        /// <summary>The scale it is read against: Σ |each source's impulse| (N·s).</summary>
        public double Total { get; set; }
        /// <summary>Mass at the start and now, come in, taken by pumps, boiled away, fallen off the world (kg).</summary>
        public double StartMass { get; set; }
        public double NowMass { get; set; }
        public double Added { get; set; }
        public double Taken { get; set; }
        public double Evaporated { get; set; }
        public double Fallen { get; set; }
        /// <summary>[e-toprak] Soaked into the ground (kg).</summary>
        public double Soaked { get; set; }
        /// <summary>Now − (start + come − taken − boiled − fallen − soaked) (kg).</summary>
        public double UnaccountedMass { get; set; }

        /// <summary>
        /// [enerji-momentum] Its vapour (kg): made (boiled and evaporated off its surface), of that not yet taken off it as
        /// whole particles, waiting to become a puff, and where it is now: in the air, as mist, a film on parts, dripped back
        /// into it (among its <see cref="Added"/>). <see cref="MixedIntoRoom"/>, <see cref="Dried"/> (off parts into the room) and <see cref="Dew"/> (the room's own moisture
        /// come out on parts) are its species': all the water's here, whichever glass it came from.
        /// </summary>
        public double VapourMade { get; set; }
        public double VapourPending { get; set; }
        public double VapourWaiting { get; set; }
        public double VapourInAir { get; set; }
        public double Mist { get; set; }
        public double Film { get; set; }
        public double Dripped { get; set; }
        public double MixedIntoRoom { get; set; }
        public double Dried { get; set; }
        public double Dew { get; set; }

        /// <summary>
        /// The whole of its species now less what there was and what came from outside and left: (now − pending) + air + mist +
        /// film + mixed + dried + waiting − (start + added − dripped − taken − fallen) − dew (kg), over all liquids of the species.
        /// </summary>
        public double UnaccountedWater { get; set; }
    }

    public sealed partial class WorldPhysics
    {
        private (Vec3 Linear, Vec3 Angular)? _momentumStart;
        private readonly Dictionary<string, double> _vesselStart = new Dictionary<string, double>(StringComparer.Ordinal);

        private readonly Dictionary<string, (Vec3 Linear, double Mass)> _mediaStart = new Dictionary<string, (Vec3, double)>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vec3> _cableStart = new Dictionary<string, Vec3>(StringComparer.Ordinal);
        private readonly Dictionary<string, (Vec3 Linear, Vec3 Angular)> _momentumSites = new Dictionary<string, (Vec3, Vec3)>(StringComparer.Ordinal);

        /// <summary>A site's push on a body over the step it acted in (its force and torque held through the step).</summary>
        private void BookMomentum(string site, SceneBody b, Vec3 force, Vec3 torque)
        {
            if (!b.IsStatic && !Scene.IsAsleep(b))
            {
                var l = force * Step;
                _momentumSites.TryGetValue(site, out var s);
                _momentumSites[site] = (s.Linear + l, s.Angular + b.Position.Cross(l) + torque * Step);
            }
        }

        /// <summary>
        /// [enerji-momentum] The bodies' momentum books since the world's first step: the gravity, the ground (floor, fixed
        /// parts, joints to the world), the air, the wheels, the propellers, forces from outside the scene (liquids, cables,
        /// gas, fields, scripts) and damping, each with its linear and angular impulse; what the bodies hold; and what no
        /// source booked (a velocity set from outside the solver, a coupling that is not equal and opposite).
        /// </summary>
        public MomentumBalance MomentumBalance()
        {
            var now = Scene.BodiesMomentum();
            var start = _momentumStart ?? now;
            var r = new MomentumBalance { StartLinear = start.Linear, StartAngular = start.Angular, NowLinear = now.Linear, NowAngular = now.Angular };
            Vec3 sumL = Vec3.Zero, sumA = Vec3.Zero;
            foreach (MomentumSource s in Enum.GetValues(typeof(MomentumSource)))
            {
                var l = Scene.MomentumFrom(s);
                var a = Scene.AngularMomentumFrom(s);
                r.Sources.Add((s, l, a));
                sumL += l;
                sumA += a;
                r.TotalLinear += l.Length;
                r.TotalAngular += a.Length;
            }

            foreach (var (site, (l, a)) in _momentumSites) r.OutsideSites.Add((site, l, a));
            var ofSpecies = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var liquid in _liquids)
            {
                var body = liquid.Body;
                var b = body.Book;
                var p = body.Momentum();
                _mediaStart.TryGetValue(liquid.Object.Id, out var s0);
                var m = new MediumBooks
                {
                    Name = liquid.Object.Name, ObjectId = liquid.Object.Id, StartLinear = s0.Linear, NowLinear = p,
                    Gravity = b.Gravity, Moving = b.Moving, Fixed = b.Fixed, Ground = b.Ground, Air = b.Air, Pushed = b.Pushed, Carried = b.Carried, Others = b.Others,
                    StartMass = s0.Mass, NowMass = body.TotalMass, Added = b.Added, Taken = b.Taken, Evaporated = b.Evaporated, Fallen = b.Fallen, Soaked = b.Soaked
                };
                m.Unaccounted = p - s0.Linear - b.Impulses;
                m.Total = b.Gravity.Length + b.Moving.Length + b.Fixed.Length + b.Ground.Length + b.Air.Length + b.Pushed.Length + b.Carried.Length + b.Others.Length;
                m.UnaccountedMass = m.NowMass - (m.StartMass + m.Added - m.Taken - m.Evaporated - m.Fallen - m.Soaked);
                var (air, mist, condensed) = VapourFrom(liquid);
                m.VapourMade = liquid.Boiled + liquid.Evaporated;
                m.VapourPending = liquid.BoilPending;
                m.VapourWaiting = VapourPendingOf(liquid);
                m.VapourInAir = air;
                m.Mist = mist;
                m.Dripped = liquid.Condensed;
                m.Film = condensed - liquid.Condensed;
                m.UnaccountedWater = m.NowMass - m.VapourPending + m.VapourWaiting - (m.StartMass + m.Added - m.Dripped - m.Taken - m.Fallen - m.Soaked);
                if (body.Kind.Vapour is { } species)
                {
                    if (!ofSpecies.TryGetValue(species, out double all))
                    {
                        var (inAir, asMist, mixed, _) = VapourOf(species);
                        all = inAir + asMist + mixed + DriedOf(species) - (species == "water" ? DewCondensed : 0);
                        foreach (var spot in _condensate.Values)
                            if (string.Equals(spot.Species, species, StringComparison.OrdinalIgnoreCase)) all += spot.Kg + spot.Ice;
                    }

                    ofSpecies[species] = all + m.UnaccountedWater;
                    (m.MixedIntoRoom, m.Dried, m.Dew) = (VapourOf(species).Mixed, DriedOf(species), species == "water" ? DewCondensed : 0);
                }

                r.Media.Add(m);
            }

            foreach (var m in r.Media)
                if (_liquids.Find(l => l.Object.Id == m.ObjectId)?.Body.Kind.Vapour is { } species) m.UnaccountedWater = ofSpecies[species];
            foreach (var c in _cables)
            {
                var b = c.Rope.Book;
                var p = c.Rope.Momentum;
                _cableStart.TryGetValue(c.Cable.Id, out var p0);
                var sum = b.Gravity + b.Damping + b.Air + b.Load + b.Ground + b.Bodies + b.Fixed + b.Held + b.PlugA + b.PlugB + b.Carried;
                r.Cables.Add(new CableBooks
                {
                    CableId = c.Cable.Id, StartLinear = p0, NowLinear = p, Book = b, Unaccounted = p - p0 - sum,
                    Total = b.Gravity.Length + b.Damping.Length + b.Air.Length + b.Load.Length + b.Ground.Length + b.Bodies.Length + b.Fixed.Length
                            + b.Held.Length + b.PlugA.Length + b.PlugB.Length + b.Carried.Length
                });
            }

            foreach (var v in _vessels)
            {
                var o = v.Item.Object;
                double startMass = _vesselStart.TryGetValue(o.Id, out var m0) ? m0 : v.Item.Body.Mass, nowMass = v.Item.Body.Mass;
                r.Vessels.Add((o.Id, o.Name, startMass, nowMass, v.Expelled, nowMass - (startMass - v.Expelled)));
            }

            r.UnaccountedLinear = now.Linear - start.Linear - sumL;
            r.UnaccountedAngular = now.Angular - start.Angular - sumA;
            return r;
        }

        /// <summary>Opens the momentum books on what the bodies hold before the first step.</summary>
        private void StartMomentum()
        {
            if (_momentumStart != null) return;
            _momentumStart = Scene.BodiesMomentum();
            Scene.ResetMomentum();
            _momentumSites.Clear();
            _mediaStart.Clear();
            _vesselStart.Clear();
            foreach (var v in _vessels)
            {
                v.Expelled = 0;
                _vesselStart[v.Item.Object.Id] = v.Item.Body.Mass;
            }

            foreach (var liquid in _liquids)
            {
                liquid.Body.ResetBooks();
                _mediaStart[liquid.Object.Id] = (liquid.Body.Momentum(), liquid.Body.TotalMass);
            }

            _cableStart.Clear();
            foreach (var c in _cables)
            {
                c.Rope.ResetBooks();
                _cableStart[c.Cable.Id] = c.Rope.Momentum;
            }
        }
    }
}
