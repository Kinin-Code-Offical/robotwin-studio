using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[vapour] What liquids evaporate rises into the room, shows as steam where it condenses, and drips off a cold lid.</summary>
    public class VapourTests
    {
        private readonly ITestOutputHelper _out;

        public VapourTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// A glass of a liquid at a temperature in a 20 °C room at 50 %, optionally under a 10 °C steel lid 5 mm over its rim
        /// (tilted about y by <paramref name="tilt"/>°, its +x end down, still 5 mm over the rim there).
        /// </summary>
        private static (WorldDocument World, WorldObject Liquid, WorldObject? Lid) Glass(string liquid, double tempC, bool lid, double spacing = 0, double tilt = 0, double height = 0.10)
        {
            var w = new WorldDocument();
            const double ro = 0.035, ri = ro - 0.0025 - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = F(tempC);
            var body = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.015, new WorldPose { Z = 0.0065 }, "PLA");
            body.Parameters["liquid"] = liquid;
            body.Parameters["temperature"] = F(tempC);
            if (spacing > 0) body.Parameters["liquid.spacing"] = F(spacing);
            WorldObject? cover = null;
            if (lid)
            {
                cover = w.AddBody("box", 0.12, 0.12, 0.002, new WorldPose { Z = height + 0.005 + ro * Math.Tan(tilt * Math.PI / 180), Pitch = tilt }, "steel");
                cover.IsStatic = true;
                cover.MassKg = 7850 * 0.12 * 0.12 * 0.002;
                cover.Parameters["temperature"] = "10";
            }

            w.Environment.AmbientC = 20;
            w.Sdk.Atmosphere.Humidity = 0.5;
            return (w, body, cover);
        }

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>
        /// [vapour] Hot water steams: the saturated air over a 95 °C glass rises, takes the room's air in and, cooled by it while
        /// still holding the vapour, condenses a mist the eye sees (its droplets' extinction), which evaporates again as it
        /// thins further up: its densest mist is the peak of the mixing line of the saturated air with the room's (10.1 g/m³).
        /// Every gram that evaporated is in the air, in the mist, mixed into the room or condensed.
        /// </summary>
        [Fact]
        public void HotWaterSteamsAndItsVapourIsAllAccountedFor()
        {
            var (w, liquid, _) = Glass("water", 95, false);
            var p = Build(w);
            var l = p.Liquids.Single();
            double densest = 0, opaque = 0, highest = 0;
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                foreach (var v in p.Vapour)
                {
                    opaque = Math.Max(opaque, v.Opacity);
                    highest = Math.Max(highest, v.Position.Z);
                }

                // [buhar-hava] the densest of the solved air's cells (a puff is the mean of a block of them)
                if (i % 50 == 0)
                    foreach (var box in p.Steam) densest = Math.Max(densest, box.Mist.Max());
            }

            var (air, mist, mixed, condensed) = p.VapourOf("water");
            double left = l.Evaporated + l.Boiled, accounted = air + mist + mixed + condensed;
            var near = p.Vapour.Where(v => v.Position.Z < 0.2).ToList();
            var far = p.Vapour.Where(v => v.Position.Z > 0.3).ToList();
            _out.WriteLine($"2 s: {left * 1e3:F3} g evaporated; in the air {air * 1e3:F3} g, mist {mist * 1e3:F3} g, mixed into the room {mixed * 1e3:F3} g, condensed {condensed * 1e3:F3} g; " +
                           $"{p.Vapour.Count} puffs, the densest mist {densest * 1e3:F1} g/m³ (opacity {opaque:F2}), highest {highest:F2} m; " +
                           $"mist below 20 cm {near.Sum(v => v.Mist) * 1e3:F3} g, above 30 cm {far.Sum(v => v.Mist) * 1e3:F3} g");
            Assert.True(left > 1e-5, "it evaporates");
            ValidationRecord.Row("vap.mist", 10.1, densest * 1e3, "g/m³", 1, 0);   // [d21-1b]
            ValidationRecord.Cells("vap.conserved", new ValidationRecord.Cell(left * 1e3, "0.000", "g"),
                ValidationRecord.Text("{0} g (henüz parsel olmayan 3 mm altı pay bekler)", "{0} g (what is under a 3 mm puff waits)", ValidationRecord.Num(accounted * 1e3, "0.000")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((accounted / left - 1) * 100, "+0", "", true));
            Assert.InRange(accounted, left * 0.98, left * 1.0 + 1e-7);   // what is not yet a puff (under 3 mm) waits for the next step
            // the peak of the mixing line of 95 °C saturated air with the room's (latent heat included): 10.1 g/m³ at a third steam
            Assert.InRange(densest, 0.85 * 10.1e-3, 1.05 * 10.1e-3);
            Assert.True(opaque > 0.05, "and it is visible");
            Assert.True(highest > 0.15, "the steam rises");
        }

        /// <summary>
        /// [vapour] Every gram of water under a lid is somewhere at every moment: in the glass (less what has evaporated but
        /// not yet left it as a particle), in the puffs as vapour or mist, on the lid as a film, dripped back into the glass,
        /// mixed into the room's air or dried off the lid into it, or waiting to become a puff. 60 °C water under a 10 °C lid
        /// for 6 s, its total kept to a millionth of a milligram.
        /// </summary>
        [Fact]
        public void WaterUnderALidIsAllAccountedForAtEveryStep()
        {
            var (w, _, _) = Glass("water", 60, true);
            var p = Build(w);
            var l = p.Liquids.Single();
            double Total(out string parts)
            {
                var (air, mist, condensed) = p.VapourFrom(l);
                double inGlass = l.Body.TotalMass - l.BoilPending, film = condensed - l.Condensed;
                var (_, _, mixed, _) = p.VapourOf("water");
                double pending = p.VapourPendingOf(l), dried = p.CondensateDried;
                parts = $"glass {inGlass * 1e3:F6} g, air {air * 1e6:F3} mg, mist {mist * 1e6:F3} mg, film {film * 1e6:F3} mg, dripped {l.Condensed * 1e6:F3} mg, mixed {mixed * 1e6:F3} mg, dried {dried * 1e6:F3} mg, pending {pending * 1e6:F3} mg";
                return inGlass + air + mist + film + mixed + dried + pending;
            }

            double start = Total(out string first), worst = 0;
            _out.WriteLine("start: " + first);
            for (int i = 1; i <= 6000; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 != 0) continue;
                double now = Total(out string parts);
                worst = Math.Max(worst, Math.Abs(now - start));
                if (i % 2000 == 0) _out.WriteLine($"{i / 1000.0:F0} s: {parts}; off by {(now - start) * 1e9:F3} µg");
            }

            _out.WriteLine($"evaporated {l.Evaporated * 1e6:F3} mg, condensed {p.VapourFrom(l).Condensed * 1e6:F3} mg; worst {worst * 1e9:F4} µg; dew {p.DewCondensed * 1e9:F3} µg");
            Assert.True(l.Evaporated > 1e-6, "it evaporates");   // 5.9 mg in 6 s: up the 85 mm of air to the lid
            Assert.True(p.VapourFrom(l).Condensed > 0, "and condenses on the lid");
            Assert.Equal(0, p.DewCondensed);   // the lid above the room's dew point: nothing but the glass's water
            ValidationRecord.Cells("vap.lid-total", ValidationRecord.Cell.Of("sabit", "constant"),   // [d21-1b]
                ValidationRecord.Text("{0} µg sapma", "{0} µg off", ValidationRecord.Num(worst * 1e9, "0.0000")), ValidationRecord.Cell.Of("0"), ValidationRecord.Cell.Of("0"));
            Assert.True(worst < 1e-12, "no water appears or vanishes");
        }

        /// <summary>
        /// [iki-yogusma] Ethanol steaming under a lid colder than the damp room's dew point: the lid gathers the room's water and
        /// the glass's ethanol, each its own. A spot took everything after its first drop for the same liquid, so 53 µg of
        /// ethanol was counted, dried and dripped as water.
        /// </summary>
        [Fact]
        public void EthanolCondensingAmongDewStaysEthanol()
        {
            var (w, _, _) = Glass("ethanol", 72, true, height: 0.026);
            w.Environment.AmbientC = 25;
            w.Sdk.Atmosphere.Humidity = 0.9;
            var p = Build(w);
            double worst = 0;
            for (int i = 1; i <= 2000; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 == 0) worst = Math.Max(worst, Math.Abs(p.MomentumBalance().Media.Single().UnaccountedWater));
            }

            double Film(string species) => p.Condensate.Where(c => c.Species == species).Sum(c => c.Kg);
            _out.WriteLine($"on the lid {Film("ethanol") * 1e6:F3} mg of ethanol, {Film("water") * 1e6:F3} mg of dew ({p.DewCondensed * 1e6:F3} gathered); ethanol unbooked {worst * 1e9:F4} µg at most");
            Assert.True(Film("ethanol") > 1e-8, "ethanol condenses");
            Assert.True(Film("water") > 1e-8, "and dew gathers");
            Assert.InRange(worst, 0, 1e-12);
        }

        /// <summary>
        /// [enerji-momentum] The momentum books' mass side carries the same water: 60 °C water under a 10 °C lid for 3 s, what
        /// it boiled and evaporated is in the air, the mist, the film, dripped back, mixed into the room or waiting, and the
        /// books close to a millionth of a milligram; its momentum books close too.
        /// </summary>
        [Fact]
        public void TheBooksCarryTheWaterThatSteamsOff()
        {
            var (w, _, _) = Glass("water", 60, true);
            var p = Build(w);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var m = p.MomentumBalance().Media.Single();
            _out.WriteLine($"{m.StartMass * 1e3:F4} → {m.NowMass * 1e3:F4} g; made {m.VapourMade * 1e6:F3} mg (pending {m.VapourPending * 1e6:F3}, waiting {m.VapourWaiting * 1e6:F3}), air {m.VapourInAir * 1e6:F3}, mist {m.Mist * 1e6:F3}, film {m.Film * 1e6:F3}, dripped {m.Dripped * 1e6:F3}, mixed {m.MixedIntoRoom * 1e6:F3}, dried {m.Dried * 1e6:F3} mg; " +
                           $"unbooked water {m.UnaccountedWater * 1e9:F4} µg, mass {m.UnaccountedMass * 1e9:F4} µg; momentum unbooked {m.Unaccounted.Length * 1e6:F3} of {m.Total * 1e6:F1} µN·s");
            Assert.True(m.VapourMade > 1e-6, "it steams");
            Assert.InRange(Math.Abs(m.UnaccountedWater), 0, 1e-12);
            Assert.InRange(Math.Abs(m.UnaccountedMass), 0, 1e-12);
            Assert.InRange(m.Unaccounted.Length, 0, 1e-3 * m.Total);
        }

        /// <summary>
        /// [vapour] Through the API the steam's balance adds up (from an outside review: the air alone, 2048 of 2277 mg after
        /// 5 s of the steam template, left a tenth out): what the water gave off is in the air, in the mist, mixed into the
        /// room, condensed (on the lid now, dripped back or dried off it) or waiting to become a puff.
        /// </summary>
        [Fact]
        public void TheSteamsBalanceThroughTheApiAddsUp()
        {
            using var s = new RobotTwin.CoreSim.Automation.ApiSession();
            System.Text.Json.Nodes.JsonNode Call(string method, string json)
            {
                var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Call("world.load", "{\"example\":\"buhar-kapak\",\"firmware\":false}");
            Call("sim.step", "{\"dt\":0.01,\"steps\":150}");
            var b = Call("vapour.get", "{\"max\":0}")["balance"]!;
            _out.WriteLine(b.ToJsonString());
            double left = (double)b["left_kg"]!;
            Assert.True(left > 1e-4, "the boiling water gives off steam");
            Assert.True((double)b["condensed_kg"]! > 0, "some of it condensed on the lid");
            Assert.InRange((double)b["unaccounted_kg"]!, -1e-9 * Math.Max(1, left), 1e-9);
        }

        /// <summary>
        /// [vapour] A closed glass stops evaporating once the air over its water holds all it can: everything at 40 °C (the
        /// room, the glass, its water and its lid), the room's air at 50 %. Open, the water evaporates on into the room;
        /// under the lid it evaporates into the headspace's air (the walls round it and the lid over it, found by rays), whose
        /// vapour slows it until that air is saturated: what evaporated is what the headspace holds over the room's air,
        /// (ρ_sat(40 °C) − 0.5·ρ_sat(40 °C))·V, less what leaks out under the lid's edge. It fills as 1 − e^(−t/τ), τ what
        /// the headspace holds over the rate it started at: the vapour crosses the air column over the water (diffusion,
        /// quickened by the column's own convection) both in the open glass, to the rim, and under the lid, to the
        /// headspace's middle; both evaporated as from a bare surface before, the open one some five times faster than now.
        /// </summary>
        [Fact]
        public void AClosedGlassStopsEvaporatingWhenItsHeadspaceIsSaturated()
        {
            (double Evaporated, double Rate, WorldPhysics.Headspace? Space, double Held, double Start) Run(bool lid)
            {
                var (w, _, cover) = Glass("water", 40, lid, spacing: 0.004);
                w.Environment.AmbientC = 40;
                if (cover != null) cover.Parameters["temperature"] = "40";
                var p = Build(w);
                var l = p.Liquids.Single();
                double at26 = 0, at1 = 0;
                for (int i = 0; i < 30000; i++)
                {
                    p.Advance(1e-3, null);
                    if (i == 999) at1 = l.Evaporated;
                    if (i == 25999) at26 = l.Evaporated;
                }

                var hs = p.HeadspaceOf(l);
                double held = hs != null ? p.Vapour.Where(v => hs.Holds(v.Position)).Sum(v => v.Vapour) : 0;
                return (l.Evaporated, (l.Evaporated - at26) / 4, hs, held, at1);
            }

            var open = Run(false);
            var closed = Run(true);
            double excess = LiquidKind.Water.VapourDensity(40) * (1 - 0.5);
            double capacity = excess * closed.Space!.Volume;
            _out.WriteLine($"open: {open.Evaporated * 1e6:F2} mg in 30 s, {open.Rate * 1e9:F1} µg/s at the end (headspace: {(open.Space == null ? "none" : "?")}); " +
                           $"closed: {closed.Evaporated * 1e6:F2} mg, {closed.Rate * 1e9:F1} µg/s at the end; headspace {closed.Space.Volume * 1e6:F1} cm³ (r {closed.Space.Radius * 1000:F1} mm, {(closed.Space.Top - closed.Space.Bottom) * 1000:F1} mm high), " +
                           $"holds {closed.Held * 1e6:F2} mg of the {capacity * 1e6:F2} mg it can over the room's air");
            double tau = capacity / closed.Start, filled = 1 - Math.Exp(-30 / tau);
            _out.WriteLine($"closed: started at {closed.Start * 1e9:F1} µg/s, τ {tau:F1} s, 30 s fills {filled * 100:F0} % of it; it holds {closed.Held / capacity * 100:F0} %");
            Assert.Null(open.Space);
            Assert.InRange(closed.Space.Radius, 0.028, 0.036);   // the glass's bore
            ValidationRecord.Cells("vap.headspace", ValidationRecord.Text("26–400 µg/s; {0}", "26–400 µg/s; {0}", ValidationRecord.Pct(filled * 100, "0")),   // [d21-1b]
                ValidationRecord.Text("{0} µg/s; {1} ({2} / {3} mg)", "{0} µg/s; {1} ({2} / {3} mg)", ValidationRecord.Num(open.Rate * 1e9, "0.0"), ValidationRecord.Pct(closed.Held / capacity * 100, "0"),
                    ValidationRecord.Num(closed.Held * 1e6, "0.00"), ValidationRecord.Num(capacity * 1e6, "0.00")),
                ValidationRecord.Text("—; {0}", "—; {0}", ValidationRecord.Pct((closed.Held / capacity - filled) * 100, "+0")), ValidationRecord.Cell.Of("—"));
            Assert.InRange(closed.Held / capacity, 0.7 * filled, 1.15 * filled);   // it fills as 1 − e^(−t/τ) (some leaks under the lid's edge)
            Assert.True(closed.Evaporated < 1.3 * capacity, "no more evaporated than it holds (with what leaked under the lid's edge)");
            Assert.True(closed.Rate < 1.3 * (1 - closed.Held / capacity) * closed.Start, "evaporation slows as the headspace fills");
            Assert.True(closed.Rate < open.Rate, "the lid slows it below the open glass's");
        }

        /// <summary>
        /// [vapour] Under a cold lid the steam condenses: the lid takes its latent heat (it warms far more than a lid over cold
        /// water) and the film, gathered into drops of Tate's mass (75 mg for water) a Rayleigh–Taylor wavelength apart, drips
        /// back into the glass as the water's own particles (the first after about 8 s). The water is boiling (a 900 °C
        /// steel block in it).
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void SteamCondensesOnAColdLidAndDripsBack()
        {
            double Run(double water, double seconds, out double condensed, out double dripped, out double latent, out int above, out double first)
            {
                var (w, liquid, lid) = Glass("water", water, true);
                if (water > 90)
                {
                    var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.0065 + 0.016 }, "steel");
                    block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
                    block.Parameters["temperature"] = "900";   // [e-render-fizik] a 600 °C one dripped in two runs of six a billionth of a kelvin apart
                }

                var p = Build(w);
                var l = p.Liquids.Single();
                above = 0;
                double at3 = double.NaN;
                condensed = latent = 0;
                first = double.NaN;
                for (int i = 0; i < (int)(seconds * 1000); i++)
                {
                    p.Advance(1e-3, null);
                    // [e-render-fizik] until its first drop has fallen back (after its hanging drops were seen)
                    if (i > 3000 && l.Condensed > 0 && above > 0)
                    {
                        first = i * 1e-3;
                        break;
                    }

                    if (i % 50 == 0)
                        for (int k = 0; k < l.Body.Count; k++)
                            if (l.Body.Position(k).Z > 0.09) above++;
                    if (i == 2999)
                    {
                        at3 = p.HeatFieldOf(lid!.Id)?.Mean() ?? p.TemperatureOf(lid.Id);   // [e-render-fizik] its heat: where the steam met it is hotter
                        condensed = p.VapourFrom(l).Condensed;
                        latent = condensed * LiquidKind.Water.LatentHeatAt(15);
                    }
                }

                dripped = l.Condensed;
                return at3;
            }

            double hot = Run(99.5, 20, out double condensed, out double dripped, out double latent, out int above, out double first);
            double cold = Run(20, 3, out double c0, out _, out _, out _, out _);
            double capacity = 7850 * 0.12 * 0.12 * 0.002 * RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel").SpecificHeat;
            _out.WriteLine($"3 s: the lid over boiling water {hot:F2} °C, over 20 °C water {cold:F2} °C; condensed {condensed * 1e3:F2} g (latent {latent:F1} J = {latent / capacity:F2} K of the lid); " +
                           $"the first drop back at {first:F1} s ({dripped * 1e3:F2} g); particles over the glass's rim (hanging) {above} sightings");
            Assert.True(condensed > 2e-5, "the steam condenses on the lid");
            // [H14] its puffs leave the pool's surface and meet the lid: 0.18 g in 3 s. A splash under the lid's rim, taken for
            // the water's surface, sent every puff over the lid (0.04 g, and nothing dripped), as a billionth of a kelvin did.
            Assert.True(condensed > 1e-4, "the steam rises from the water's surface into the lid");
            Assert.True(c0 < 1e-6, "and over cold water nothing does");
            ValidationRecord.Cells("vap.lid-latent", new ValidationRecord.Cell(latent / capacity, "0.00", "K"), new ValidationRecord.Cell(hot - cold, "0.00", "K"), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.True(hot - cold > 0.8 * latent / capacity, "the lid takes the latent heat");
            Assert.True(dripped > 0, "the film drips back as the water's particles");
            Assert.True(above > 0, "drops hang under the lid before they fall");
        }

        /// <summary>
        /// [vapour] Under a sloping lid the condensate runs down: a drop holds by its contact line until its weight along the
        /// lid overcomes it (Furmidge; water on steel under a 25° lid at some 27 mg, before it is heavy enough to fall), then
        /// slides, taking up the drops in its way, and gathers at the low edge, which it drips off. A 900 °C steel block boils
        /// the water; the glass's wall over it, cool, fogs and takes some of the steam on its way up. The steam condenses over
        /// the glass and up the lid from it, as warm steam does under a slope; a drop too heavy for its contact line to hold runs
        /// to the edge, and what stays elsewhere is drops too small yet to run (a share of what condensed that only says how far
        /// the steam spread). Every drip is off the low edge: past ~27 mg a drop cannot stay on the slope, and only there can it reach Tate's 75 mg. (Where
        /// the heaviest drop was at a sample is no measure: a merged drop sliding past is caught anywhere along the lid, and a
        /// billionth of a kelvin moves it from 60 to 22 mm; Linux's last bits did.)
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void CondensateRunsDownASlopingLidAndDripsOffItsLowEdge()
        {
            const double tilt = 25;
            var (w, _, lid) = Glass("water", 99.5, true, tilt: tilt);
            // [e-render-fizik] a 900 °C block: the glass's wall over the water is cool now (its own cells, not the warm glass
            // as a whole), the rising steam fogs it and cools against it, and a 600 °C block that soon cools in the boiling
            // water sent too little up to the lid to gather a drop's mass (72 mg in 25 s)
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.0065 + 0.016 }, "steel");
            block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
            block.Parameters["temperature"] = "900";
            var p = Build(w);
            var l = p.Liquids.Single();
            var centre = lid!.Pose.Position;
            var down = new Vec3(Math.Cos(tilt * Math.PI / 180), 0, -Math.Sin(tilt * Math.PI / 180));   // along the lid, to its low edge
            double Along(Vec3 at) => (at - centre).Dot(down);
            double heaviest = 0, heaviestAt = double.NaN, onLid = 0, atEdge = 0, seconds = 0;
            for (int i = 1; i <= 25000; i++)
            {
                p.Advance(1e-3, null);
                seconds = i * 1e-3;
                if (i >= 8000 && l.Condensed > 0) break;   // [e-render-fizik] until it has dripped off
                if (i % 500 != 0) continue;
                foreach (var c in p.Condensate)
                    if (c.Kg > heaviest)
                    {
                        heaviest = c.Kg;
                        heaviestAt = Along(c.Position);
                    }
            }

            // what its contact line holds: m·g·sin α = σ·w·(cos θ_r − cos θ_a), w = 2·(3m/2πρ)^⅓
            var water = LiquidKind.Water;
            double hold = LiquidBody.ContactHold("steel", water);
            double held = Math.Pow(water.SurfaceTension * 2 * Math.Pow(3 / (2 * Math.PI * water.Density), 1.0 / 3) * hold / (9.81 * Math.Sin(tilt * Math.PI / 180)), 1.5);
            // the heaviest away from the edge; one on its way there may be over it: a second to get there
            double Heaviest() => p.Condensate.Where(c => c.Position.Z > lid.Pose.Z - 0.05 * Math.Sin(tilt * Math.PI / 180) && Along(c.Position) < 0.05).Select(c => c.Kg).DefaultIfEmpty(0).Max();
            for (int i = 0; i < 1000 && Heaviest() > 1.05 * held; i++) p.Advance(1e-3, null);
            double stays = Heaviest();
            foreach (var c in p.Condensate)
            {
                onLid += c.Kg;
                if (Along(c.Position) > 0.05) atEdge += c.Kg;
            }

            // what condensed on the lid (the glass's wall fogs too) and how much of it ran to the edge or off it
            double condensed = p.VapourFrom(l).Condensed, onIt = p.CondensateByObject().TryGetValue(lid.Id, out double kg) ? kg : 0;
            double ran = (atEdge + l.Condensed) / Math.Max(1e-12, onIt + l.Condensed);
            _out.WriteLine($"{seconds:F1} s under a {tilt}° lid: condensed {condensed * 1e3:F2} g; dripped off {l.Condensed * 1e3:F2} g, at its low edge (50–60 mm down it) {atEdge * 1e3:F2} g, " +
                           $"elsewhere on it {(onIt - atEdge) * 1e3:F2} g, on the glass's wall {(onLid - onIt) * 1e3:F2} g (the glass's rim {35 / Math.Cos(tilt * Math.PI / 180):F0} mm down it): {ran:P0} ran down; the heaviest drop {heaviest * 1e6:F0} mg at {heaviestAt * 1e3:F1} mm");
            Assert.True(condensed > 1e-4, "the steam condenses under the lid");
            Assert.True(l.Condensed > 0, "and drips off it");
            _out.WriteLine($"a drop holds up to {held * 1e6:F1} mg there; the heaviest away from the edge {stays * 1e6:F1} mg");
            ValidationRecord.Cells("vap.sloped-lid", ValidationRecord.Cell.Of($"≤ {held * 1e6:0} mg"), ValidationRecord.Cell.Of($"{stays * 1e6:0} mg; %{ran * 100:0}", $"{stays * 1e6:0} mg; {ran * 100:0} %"), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.InRange(held, 24e-6, 28e-6);
            Assert.True(stays < 1.05 * held, $"what its contact line does not hold has run to the edge ({stays * 1e6:F1} mg stays)");
            Assert.True(ran > 0.35, "and that is a good part of it");
        }

        /// <summary>A 60 mm steel block resting on the floor at a temperature, in a 25 °C room at a humidity.</summary>
        private static (WorldPhysics Physics, WorldObject Block) ColdBlock(double humidity, double tempC)
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose(), "steel");
            block.IsStatic = true;
            block.MassKg = 7850 * 0.06 * 0.06 * 0.06;
            block.Parameters["temperature"] = F(tempC);
            w.Environment.AmbientC = 25;
            w.Sdk.Atmosphere.Humidity = humidity;
            return (Build(w), block);
        }

        /// <summary>
        /// [vapour] Dew from the room's own moisture: a 5 °C steel block in a 25 °C room at 60 % (dew point 16.7 °C) gathers
        /// it with no liquid in the world, by the heat-mass analogy over its surface in the air, and takes its latent heat:
        /// it warms faster than its twin in a dry room by just that heat. Nothing gathers under it, where it rests on the
        /// floor; a block above the dew point gathers none.
        /// </summary>
        [Fact]
        public void AColdBlockGathersTheRoomsDewAndItsLatentHeat()
        {
            var (humid, block) = ColdBlock(0.6, 5);
            var (dry, _) = ColdBlock(0, 5);
            var (warm, _) = ColdBlock(0.6, 20);
            for (int i = 0; i < 10000; i++)
            {
                humid.Advance(1e-3, null);
                dry.Advance(1e-3, null);
                warm.Advance(1e-3, null);
            }

            var steel = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel");
            double capacity = block.MassKg!.Value * steel.SpecificHeat;
            double th = humid.TemperatureOf(block.Id), td = dry.TemperatureOf(block.Id);
            double latent = humid.DewCondensed * LiquidKind.Water.LatentHeatAt(0.5 * (5 + th)), extra = (th - td) * capacity;
            var drops = humid.Condensate;
            _out.WriteLine($"10 s: dew {humid.DewCondensed * 1e6:F1} mg in {drops.Count} spots ({drops.Sum(d => d.Kg) * 1e6:F1} mg on it), latent {latent:F2} J; " +
                           $"the block {th:F3} °C, its dry twin {td:F3} °C: {extra:F2} J more; the lowest spot's normal z {drops.Min(d => d.Normal.Z):F2}; at 20 °C {warm.DewCondensed * 1e6:F2} mg");
            Assert.True(humid.DewCondensed > 1e-6, "the cold block gathers the room's moisture");
            Assert.Equal(0, dry.DewCondensed);
            Assert.Equal(0, warm.DewCondensed);   // above the room's dew point
            ValidationRecord.Cells("vap.dew-latent", ValidationRecord.Cell.Of("eşit", "equal"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} J", "{0} / {1} J", ValidationRecord.Num(latent, "0.00"), ValidationRecord.Num(extra, "0.00")),
                new ValidationRecord.Cell(extra - latent, "+0.00", "J"), new ValidationRecord.Cell((extra / latent - 1) * 100, "+0.0", "", true));
            Assert.InRange(extra, 0.9 * latent, 1.1 * latent);   // and takes its latent heat
            Assert.InRange(drops.Sum(d => d.Kg), 0.999 * humid.DewCondensed, 1.001 * humid.DewCondensed);
            Assert.True(drops.All(d => d.Normal.Z > -0.5), "none under it, where it rests on the floor");
            Assert.Empty(humid.Liquids);   // it has not fallen yet
        }

        /// <summary>
        /// [vapour] Dew starts at the dew point (from an outside review): a block a third of a kelvin under the room air's dew
        /// point gathers it, one a third over does not. The model's dew point (where water's saturation pressure at the block
        /// is the room air's vapour pressure) is the Magnus formula's (Sonntag: a = 17.62, b = 243.12 °C) to a few hundredths
        /// of a kelvin at 25 °C and 60 %, 16.69 °C (compared as densities at the two temperatures it came out 16.25 °C); and
        /// the dew's first rate is the heat–mass analogy's, h/(ρ·c_p·Le^⅔) times the vapour densities' difference at the
        /// block's temperature, over its surface in the air (not the face it rests on: it gathered 6/5 of it), with the h that
        /// cools it.
        /// </summary>
        [Fact]
        public void DewStartsAtTheDewPointAndGathersAsTheAnalogyGives()
        {
            const double room = 25, rh = 0.6;
            double gamma = Math.Log(rh) + 17.62 * room / (243.12 + room);
            double magnus = 243.12 * gamma / (17.62 - gamma);
            // the model's: where the saturation pressure is the room air's vapour pressure (densities at one temperature)
            double target = rh * LiquidKind.Water.VapourDensity(room), lo = 0, hi = room;
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (LiquidKind.Water.VapourDensity(mid) < WorldPhysics.SamePressure(target, room, mid)) lo = mid;
                else hi = mid;
            }

            double model = (lo + hi) / 2;
            var (below, _) = ColdBlock(rh, model - 0.3);
            var (above, _) = ColdBlock(rh, model + 0.3);
            var (cold, block) = ColdBlock(rh, 5);
            for (int i = 0; i < 200; i++)
            {
                below.Advance(1e-3, null);
                above.Advance(1e-3, null);
                cold.Advance(1e-3, null);
            }

            // the analogy over its five faces in the air (not the one on the floor), with the still air's h over the 60 mm block
            // (Churchill and Chu at its temperature)
            const double side = 0.06;
            double ts = cold.TemperatureOf(block.Id), hc = ConvectionReference.StillAir(side, ts, room, rh, ConvectionReference.CubeAtRest);
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(room, 101325, rh);
            double alpha = (0.0241 + 7.6e-5 * ts) / (rho * 1006);
            double hm = hc / (rho * 1006 * Math.Pow(alpha / LiquidKind.Water.VapourDiffusivity, 2.0 / 3));
            double rate = hm * 5 * side * side * (WorldPhysics.SamePressure(target, room, ts) - LiquidKind.Water.VapourDensity(ts));
            double measured = cold.DewCondensed / 0.2;
            _out.WriteLine($"dew point: model {model:F3} °C, Magnus {magnus:F3} °C; 0.3 K under it {below.DewCondensed * 1e9:F2} µg, over it {above.DewCondensed * 1e9:F2} µg; " +
                           $"a 5 °C block gathers {measured * 1e6:F3} mg/s, the analogy {rate * 1e6:F3} mg/s ({(measured / rate - 1) * 100:F1} %)");
            ValidationRecord.Cells("vap.dew-point", new ValidationRecord.Cell(magnus, "0.000", "°C"), new ValidationRecord.Cell(model, "0.000", "°C"),   // [d21-1b]
                new ValidationRecord.Cell(model - magnus, "+0.000", "K"), ValidationRecord.Cell.Of("—"));
            ValidationRecord.Row("vap.dew-rate", rate * 1e6, measured * 1e6, "mg/s", 3, 0);
            Assert.InRange(model - magnus, -0.05, 0.05);
            Assert.True(below.DewCondensed > 0, "under the dew point it gathers dew");
            Assert.Equal(0, above.DewCondensed);
            Assert.InRange(measured / rate, 0.95, 1.05);
        }

        /// <summary>
        /// [vapour] Dew runs and falls: on a 5 °C steel plate standing in a 35 °C room at 90 % its drops grow until they run
        /// down (Furmidge), gather at its bottom edge and fall at Tate's mass. With no water in the world they fall as water
        /// made for them, which lands on the floor.
        /// </summary>
        [Fact]
        public void DewRunsDownAColdPlateAndFallsAsWater()
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.2, 0.01, 0.2, new WorldPose { Z = 0.1 }, "steel");
            plate.IsStatic = true;
            plate.MassKg = 7850 * 0.2 * 0.01 * 0.2;
            plate.Parameters["temperature"] = "5";
            w.Environment.AmbientC = 35;
            w.Sdk.Atmosphere.Humidity = 0.9;
            var p = Build(w);
            double first = double.NaN, floor = double.NaN;
            WorldPhysics.LiquidItem? made = null;
            double lowest = double.NaN;
            // A drop of Tate's mass (75 mg for l_c) can hang from the plate's 10 mm bottom edge (one of 5 mm contact radius
            // needs ~140 mg): the next one there takes both down. Run until water reaches the floor (or 10 minutes; still air
            // over the 200 mm plate is ~5 W/m²K, and its dew comes at half the rate the old fixed 10.45 W/m²K gave).
            for (int i = 1; i <= 600000 && double.IsNaN(floor); i++)
            {
                p.Advance(1e-3, null);
                if (double.IsNaN(first) && p.Liquids.Count > 0) first = i * 1e-3;
                if (i % 500 != 0 || (made = p.Liquids.SingleOrDefault()) == null) continue;
                var m = made;
                lowest = Enumerable.Range(0, m.Body.Count).Min(k => m.Body.Position(k).Z);
                if (lowest < 0.05) floor = i * 1e-3;
            }

            _out.WriteLine($"dew {p.DewCondensed * 1e3:F2} g, on the plate {p.Condensate.Sum(d => d.Kg) * 1e3:F2} g (the heaviest {p.Condensate.Max(d => d.Kg) * 1e6:F0} mg, lowest at {p.Condensate.Min(d => d.Position.Z) * 1e3:F0} mm, the plate's bottom edge at 100); " +
                           $"the first drop left the plate at {first:F1} s, water reached the floor at {floor:F1} s; fallen {made?.Condensed * 1e3 ?? 0:F2} g as '{made?.Object.Name}', its lowest particle at {lowest * 1e3:F0} mm");
            Assert.NotNull(made);
            Assert.True(made!.Condensed > 0, "drops fall");
            Assert.True(lowest < 0.05, "onto the floor");
        }

        /// <summary>
        /// [vapour] Dew dries off a part warmed above the dew point: it evaporates into the room over the area it wets and the
        /// latent heat it takes cools the part; every gram dried is gone from it.
        /// </summary>
        [Fact]
        public void DewDriesOffAPartWarmedAboveTheDewPoint()
        {
            var (p, block) = ColdBlock(0.6, 5);
            for (int i = 0; i < 10000; i++) p.Advance(1e-3, null);
            double before = p.Condensate.Sum(d => d.Kg);
            p.SetTemperature(block.Id, 40);
            for (int i = 0; i < 5000; i++) p.Advance(1e-3, null);
            double after = p.Condensate.Sum(d => d.Kg);
            _out.WriteLine($"dew {before * 1e6:F2} mg at 5 °C; warmed to 40 °C, 5 s later {after * 1e6:F2} mg (dried {p.CondensateDried * 1e6:F2} mg)");
            double tauShare = (1 - Math.Exp(-5.0 / 64)) * 100, dried = p.CondensateDried / before * 100;   // [d21-1b]
            ValidationRecord.Cells("vap.dew-dries", ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct(tauShare, "0.0")), ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct(dried, "0.0")),
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct(dried - tauShare, "+0.0")), ValidationRecord.Cell.Of("—"));
            Assert.True(p.CondensateDried > 0.05 * before, "it dries (a 10 µm film of dew at 40 °C under still air's ~4.6 W/m²K has a time constant of ~64 s: 7.5 % in 5 s)");
            Assert.InRange(after, before - p.CondensateDried - 1e-12, before - p.CondensateDried + 1e-12);
        }

        /// <summary>
        /// [vapour] The steam template: the hot stone boils the water, the steam shows as mist over the glass, condenses under the
        /// lid (which warms) and drips back; the water stays at its boiling point while the stone is hot.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TheSteamTemplateBoilsSteamsAndDrips()
        {
            var w = WorldExamples.SteamLid(PartLibrary.Default);
            var p = Build(w);
            var l = p.Liquids.Single();
            var lid = w.Objects.First(o => o.Name.StartsWith("Kapak (", StringComparison.Ordinal));
            var stone = w.Objects.First(o => o.Name.StartsWith("Kızgın", StringComparison.Ordinal));
            double opaque = 0, hottest = 0;
            for (int i = 0; i < 15000; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 == 0)
                {
                    foreach (var v in p.Vapour) opaque = Math.Max(opaque, v.Opacity);
                    if (!double.IsNaN(l.Temperature)) hottest = Math.Max(hottest, l.Temperature);
                }
            }

            var vapour = p.VapourFrom(l);
            _out.WriteLine($"15 s: stone {p.TemperatureOf(stone.Id):F0} °C, water at most {hottest:F2} °C, boiled {l.Boiled * 1e3:F2} g, evaporated {l.Evaporated * 1e3:F2} g; " +
                           $"{p.Vapour.Count} puffs, the most opaque {opaque:F2}; condensed {vapour.Condensed * 1e3:F2} g, dripped back {l.Condensed * 1e3:F2} g; lid {p.TemperatureOf(lid.Id):F1} °C");
            Assert.InRange(hottest, 99.9, 100.0 + 1e-9);
            Assert.True(l.Boiled > 5e-4, "the stone boils it");
            Assert.True(opaque > 0.1, "the steam shows");
            Assert.True(l.Condensed > 0, "and drips back from the lid");
            Assert.True(p.TemperatureOf(lid.Id) > 21, "the lid takes its latent heat");
        }

        /// <summary>
        /// [buhar-hava] Steam under a lid that covers most of its glass goes out where the lid leaves it open and rises: none of it
        /// is in the glass's wall or past it below the rim, none in the lid; it climbs half a metre in 3 s; the air is nowhere
        /// hotter than the boiling water but for the hot stone's own; every gram is booked. (Each puff stuck at the glass's mouth
        /// before, two hundred of them inside each other.) Solving the air costs the world's own core next to nothing.
        /// </summary>
        [Fact]
        public void SteamGoesOutRoundTheLidAndRises()
        {
            var w = WorldExamples.SteamLid(PartLibrary.Default);
            var p = Build(w);
            var l = p.Liquids.Single();
            var lid = w.Objects.First(o => o.Name.StartsWith("Kapak (", StringComparison.Ordinal));
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var air = p.Steam.Single();
            const double rim = 0.112, inner = 0.0325;
            double under = lid.Pose.Z, over = lid.Pose.Z + lid.SizeZ, through = 0, past = 0, top = 0, open = 0, hottest = 0, total = 0;
            var volume = RobotTwin.CoreSim.Analysis.SteamVolume.Of(air, new Vec3(0.3, -0.4, 0.8))!;
            for (int k = 0, c = 0; k < volume.Nz; k++)
                for (int j = 0; j < volume.Ny; j++)
                    for (int i = 0; i < volume.Nx; i++, c++)
                    {
                        double x = volume.X[i], y = volume.Y[j], z = volume.Z[k], r = Math.Sqrt(x * x + y * y), e = volume.Extinction[c];
                        total += e;
                        if (e > 0.1) top = Math.Max(top, z);
                        if (z < rim - 0.015 && r > inner) past += e;   // (what comes out sideways under the lid swirls a centimetre down outside)
                        if (z > under && z < over && Math.Abs(x - lid.Pose.X) < lid.SizeX / 2 && Math.Abs(y) < lid.SizeY / 2) through += e;
                    }

            for (int k = 0, c = 0; k < air.Nz; k++)
                for (int j = 0; j < air.Ny; j++)
                    for (int i = 0; i < air.Nx; i++, c++)
                    {
                        if (air.FacesZ[k] > rim - 0.02) hottest = Math.Max(hottest, air.Temperature[c]);
                        // what goes up past the lid's height
                        if (air.FacesZ[k] < over && air.FacesZ[k + 1] >= over)
                            open += air.Velocity[3 * c + 2] * (air.Vapour[c] + air.Mist[c]) * (air.FacesX[i + 1] - air.FacesX[i]) * (air.FacesY[j + 1] - air.FacesY[j]);
                    }

            var v = p.VapourOf("water");
            double left = l.Evaporated + l.Boiled, booked = v.InAir + v.Mist + v.Mixed + v.Condensed + p.VapourPendingOf(l);
            var cost = p.SteamCost;
            _out.WriteLine($"3 s: {air.Nx}×{air.Ny}×{air.Nz} cells; boiling {l.VapourRate * 1e3:F2} g/s, {open * 1e3:F2} g/s goes up past the lid; the steam shows up to {top * 1000:F0} mm; of it {past / total:P2} past the glass's bore, 15 mm and more below its rim, {through / total:P2} in the lid; hottest {hottest:F1} °C; " +
                           $"condensed {v.Condensed * 1e3:F2} g; books off by {(left - booked) * 1e9:F4} µg; the air cost the world's core {cost.World / 3:F3} s and its own {cost.Air / 3:F2} s a simulated second");
            Assert.Equal(0, p.SteamRestarts);
            // no puff of it is left on its own in the box: one whose middle was in the water or a wall stuck there, and showed through it
            Assert.DoesNotContain(p.Vapour.Skip(p.SolvedVapour), q => air.CellAt(q.Position) >= 0);
            Assert.True(top > 0.5, "it rises");
            Assert.InRange(open / l.VapourRate, 0.3, 1.0);   // the rest condenses under the lid
            Assert.Equal(0, past);
            Assert.True(through < 0.002 * total, "nothing in the lid");
            Assert.InRange(hottest, 90, 115);
            Assert.InRange(Math.Abs(left - booked), 0, 1e-12);
        }

        /// <summary>
        /// [buhar-hacim] The eddies a picture draws within the cells carry the mist about and lose none of it: over the plume its
        /// mean extinction is the cells' own, and it is as uneven as they make it; the light that comes through a cloud is what
        /// Beer and Lambert give.
        /// </summary>
        [Fact]
        public void ThePicturesEddiesKeepTheMist()
        {
            var even = new System.Collections.Generic.List<RobotTwin.CoreSim.Analysis.SteamFrame.Puff>();
            for (int i = 0; i < 12; i++) even.Add(new RobotTwin.CoreSim.Analysis.SteamFrame.Puff(new Vec3(0, 0, 0.1 + 0.04 * i), 0.08, 4e-3, 0.01, 30));
            var volume = RobotTwin.CoreSim.Analysis.SteamVolume.Of(RobotTwin.CoreSim.Analysis.SteamFrame.FromPuffs(even, 20, 1.3)!, Vec3.UnitZ)!;
            double cells = 0, drawn = 0, square = 0, flat = 0;
            int n = 0;
            for (int k = 0, c = 0; k < volume.Nz; k++)
                for (int j = 0; j < volume.Ny; j++)
                    for (int i = 0; i < volume.Nx; i++, c++)
                    {
                        double e = volume.Read(new Vec3(volume.X[i], volume.Y[j], volume.Z[k]), out _, out _);
                        cells += volume.Extinction[c];
                        drawn += e;
                        if (volume.Extinction[c] < 0.5 * volume.Densest) continue;
                        square += Math.Pow(e / volume.Extinction[c], 2);
                        flat += e / volume.Extinction[c];
                        n++;
                    }

            double spread = Math.Sqrt(square / n - flat / n * (flat / n));
            // down through it: the sun's share at its foot
            int mi = volume.Nx / 2, mj = volume.Ny / 2;
            double depth = 0;
            for (int k = 0; k < volume.Nz - 1; k++) depth += 0.5 * (volume.Extinction[mi + volume.Nx * (mj + volume.Ny * k)] + volume.Extinction[mi + volume.Nx * (mj + volume.Ny * (k + 1))]) * (volume.Z[k + 1] - volume.Z[k]);
            double foot = volume.Sun[mi + volume.Nx * mj];
            _out.WriteLine($"mean extinction drawn {drawn / cells:F3} of the cells', its spread {spread:F2}; the sun's share at its foot {foot:F4}, exp(−{depth:F2}) = {Math.Exp(-depth):F4}");
            Assert.InRange(drawn / cells, 0.93, 1.07);
            Assert.InRange(spread, 0.2, 1.0);
            Assert.InRange(foot, 0.98 * Math.Exp(-depth), 1.02 * Math.Exp(-depth));
        }

        /// <summary>
        /// [vapour] A saved render keeps its steam: the recorded puffs (place, size, liquid, vapour, mist, temperature) and
        /// the condensate on the lid (place, normal, mass, liquid) come back from the file as they were, so a render opened
        /// again replays the steam, its density view and the drops running on the parts.
        /// </summary>
        [Fact]
        public void ASavedRenderKeepsItsSteam()
        {
            var (w, _, _) = Glass("water", 99.5, true);
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.0065 + 0.016 }, "steel");
            block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
            block.Parameters["temperature"] = "600";
            var p = Build(w);
            var track = new RobotTwin.CoreSim.Analysis.VapourTrack();
            for (int i = 1; i <= 1200; i++)
            {
                p.Advance(1e-3, null);
                if (i % 200 == 0) track.Add(i * 1e-3, p);
            }

            Assert.True(track.Frames.Last().Length > 0, "there is steam to keep");
            Assert.True(track.Drops.Last().Length > 0, "and condensate on the lid");
            var r = new RobotTwin.CoreSim.Analysis.AnalysisResult { Vapour = track };
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-vapour-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = RobotTwin.CoreSim.Analysis.AnalysisResult.Load(path).Vapour;
                Assert.NotNull(back);
                Assert.Equal(track.Times, back!.Times);
                for (int f = 0; f < track.Frames.Count; f++)
                {
                    Assert.Equal(track.Frames[f].Length, back.Frames[f].Length);
                    for (int k = 0; k < track.Frames[f].Length; k++)
                    {
                        var a = track.Frames[f][k];
                        var b = back.Frames[f][k];
                        Assert.Equal(a.Species, b.Species);
                        Assert.Equal(a.Radius, b.Radius);
                        Assert.Equal(a.VapourDensity, b.VapourDensity);
                        Assert.Equal(a.MistDensity, b.MistDensity);
                        Assert.Equal(a.Temperature, b.Temperature);
                        Assert.True((a.Position - b.Position).Length < 1e-6);
                    }
                }

                for (int f = 0; f < track.Drops.Count; f++)
                {
                    Assert.Equal(track.Drops[f].Length, back.Drops[f].Length);
                    for (int k = 0; k < track.Drops[f].Length; k++)
                    {
                        var a = track.Drops[f][k];
                        var b = back.Drops[f][k];
                        Assert.Equal(a.Species, b.Species);
                        Assert.Equal(a.Kg, b.Kg);
                        Assert.True((a.Position - b.Position).Length < 1e-6 && (a.Normal - b.Normal).Length < 1e-6);
                    }
                }

                // [buhar-hacim] and the solved air: its cells within what a byte keeps of them
                Assert.Equal(track.Frames.Count, back.Steam.Count);
                Assert.Equal(track.Solved, back.Solved);
                Assert.Single(track.Steam.Last());
                for (int f = 0; f < track.Steam.Count; f++)
                {
                    Assert.Equal(track.Steam[f].Length, back.Steam[f].Length);
                    for (int k = 0; k < track.Steam[f].Length; k++)
                    {
                        var (a, b) = (track.Steam[f][k].View(), back.Steam[f][k].View());
                        Assert.Equal(a.Mist, b.Mist);
                        Assert.Equal(a.Velocity, b.Velocity);
                        Assert.Equal(a.FacesZ, b.FacesZ);
                        Assert.Equal(a.Shut, b.Shut);
                    }
                }

                var (kept, now) = (back.Steam.Last()[0].View(), p.Steam.Single());
                double peak = now.Mist.Max(), off = 0;
                for (int k = 0, c = 0; k < kept.Nz; k++)
                    for (int j = 0; j < kept.Ny; j++)
                        for (int i = 0; i < kept.Nx; i++, c++)
                        {
                            int at = now.CellAt(new Vec3(0.5 * (kept.FacesX[i] + kept.FacesX[i + 1]), 0.5 * (kept.FacesY[j] + kept.FacesY[j + 1]), 0.5 * (kept.FacesZ[k] + kept.FacesZ[k + 1])));
                            off = Math.Max(off, Math.Abs(kept.Mist[c] - now.Mist[at]));
                        }

                _out.WriteLine($"the solved air's last frame {track.Steam.Last()[0].Size / 1024.0:F0} KB of {now.Mist.Length} cells; its mist within {off / peak:P2} of the densest");
                Assert.True(off < 0.01 * peak, "a byte keeps the mist within a hundredth of its densest");
                Assert.Equal(1, back.FrameAt(0.45));
                Assert.Equal(-1, back.FrameAt(0.1));
                _out.WriteLine($"{track.Frames.Count} frames, {track.Frames.Sum(f => f.Length)} puffs and {track.Drops.Sum(f => f.Length)} drops of condensate ({track.Drops.Last().Sum(d => d.Kg) * 1e6:F1} mg at the end, the widest {track.Drops.Last().Max(d => d.Width) * 1e3:F1} mm) saved and read back");
            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// [vapour] Ethanol's vapour is heavier than air (46 g/mol to 29): over a 20 °C dish of it, it spills over the rim and
        /// stays low, while water's from a 60 °C dish rises. (Down a tall glass the heavy vapour lies in the air column over
        /// the ethanol and only diffuses out: it would give no puff in the 1.5 s.)
        /// </summary>
        [Fact]
        public void EthanolVapourStaysLowAndWatersRises()
        {
            double MeanRise(string kind, double temp)
            {
                var (w, _, _) = Glass(kind, temp, false, height: 0.02);
                var p = Build(w);
                for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
                var puffs = p.Vapour.Where(v => v.Age > 0.5).ToList();
                double vz = puffs.Count > 0 ? puffs.Sum(v => v.Velocity.Z * v.Vapour) / puffs.Sum(v => v.Vapour) : double.NaN;   // of its vapour
                _out.WriteLine($"{kind} at {temp} °C: {puffs.Count} puffs older than 0.5 s, mean height {(puffs.Count > 0 ? puffs.Average(v => v.Position.Z) : double.NaN):F3} m, mean vertical speed {vz:F3} m/s");
                return vz;
            }

            double ethanol = MeanRise("ethanol", 20), water = MeanRise("water", 60);
            ValidationRecord.Cells("vap.buoyancy", ValidationRecord.Cell.Of("çöker / yükselir", "sinks / rises"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} m/s", "{0} / {1} m/s", ValidationRecord.Num(ethanol, "+0.000"), ValidationRecord.Num(water, "+0.000")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(ethanol < 0, "ethanol's vapour sinks");
            Assert.True(water > 0.02, "water's rises");
        }
    }
}
