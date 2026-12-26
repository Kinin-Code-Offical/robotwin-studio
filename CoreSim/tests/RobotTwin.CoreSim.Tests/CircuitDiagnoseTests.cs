using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ariza-api] circuit.diagnose: the app's fault finding through the API, of a draft, a running circuit and a world, in
    /// English. The library's fuse was explained as a resistor that had been too small.
    /// </summary>
    public class CircuitDiagnoseTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitDiagnoseTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private JsonObject[] Found(ApiSession s, string p = "{}")
        {
            var r = Ok(s, "circuit.diagnose", p);
            var all = r["findings"]!.AsArray().Select(x => x!.AsObject()).ToArray();
            foreach (var f in all) _out.WriteLine((string)r["of"]! + " " + f.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            foreach (string text in all.SelectMany(f => new[] { "title", "detail", "suggestion" }.Select(k => (string)f[k]!)))
                Assert.DoesNotMatch("[çğışöüÇĞİŞÖÜ]", text);
            return all;
        }

        private static bool Has(JsonObject f, string code, string part) => (string)f["code"]! == code && f["parts"]!.AsArray().Any(x => (string)x! == part);

        /// <summary>The draft is judged by its drawing; the run by what its parts bore, the largest since it began.</summary>
        [Fact]
        public void ADraftAndItsRun()
        {
            using var s = new ApiSession();
            Assert.Equal(ApiException.NotLoaded, (int)Call(s, "circuit.diagnose")["error"]!["code"]!);
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':12}},{'op':'add_part','part':'ground','ref':'G1'},"
                + "{'op':'add_part','part':'led','ref':'D1'},{'op':'add_part','part':'fuse','ref':'F1','params':{'rating':0.5}},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':6,'power':50}},"
                + "{'op':'add_part','part':'resistor','ref':'R2','params':{'resistance':330}},{'op':'add_part','part':'switch','ref':'S1'},"
                + "{'op':'connect','a':'V1.-','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'D1.A'},{'op':'connect','a':'D1.K','b':'G1.GND'},"
                + "{'op':'connect','a':'V1.+','b':'F1.A'},{'op':'connect','a':'F1.B','b':'S1.A'},{'op':'connect','a':'S1.B','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},"
                + "{'op':'connect','a':'V1.+','b':'R2.A'},{'op':'connect','a':'R2.B','b':'G1.GND'}]}");
            var draft = Found(s);
            var led = Assert.Single(draft, f => Has(f, "LED_NO_RESISTOR", "D1"));
            Assert.Equal("error", (string)led["severity"]!);
            Assert.DoesNotContain(draft, f => Has(f, "OVER_RATING", "R2"));   // nothing runs: no loads yet

            Ok(s, "circuit.run", "{'firmware':false}");
            Ok(s, "sim.step", "{'dt':0.3}");
            var run = Found(s);
            Assert.Single(run, f => Has(f, "FAILED", "D1"));
            var warm = Assert.Single(run, f => Has(f, "OVER_RATING", "R2"));   // 12 V across 330 ohm: 0.44 W in a quarter-watt part
            Assert.InRange((double)warm["margin_percent"]!, -90, -60);
            var r2 = Ok(s, "circuit.part", "{'ref':'R2'}")["devices"]![0]!["ratings"]![0]!;
            Assert.Equal(("W", 0.25), ((string)r2["unit"]!, (double)r2["rating"]!));
            Assert.InRange((double)r2["used"]!, 1.6, 1.9);

            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':2}");
            var fuse = Assert.Single(Found(s, "{'ref':'F1','severity':'error'}"));
            Assert.Equal("FAILED", (string)fuse["code"]!);
            Assert.Contains("The fuse melted", (string)fuse["detail"]!);   // it was told that a resistor turns its power to heat
            Assert.Contains("replace the fuse", (string)fuse["suggestion"]!);
            Assert.Equal(new[] { "D1", "F1" }, Ok(s, "circuit.repair")["repaired"]!.AsArray().Select(x => (string)x!).OrderBy(x => x).ToArray());
            Assert.Empty(Found(s, "{'ref':'F1'}"));   // a new one: what the old one bore is not its own
            Assert.Equal("draft", (string)Ok(s, "circuit.diagnose", "{'of':'draft'}")["of"]!);
            Assert.Equal("unknown_part", (string)Call(s, "circuit.diagnose", "{'ref':'R77'}")["error"]!["data"]!["reason"]!);
        }

        /// <summary>
        /// A load that comes and goes heats by its mean and breaks down at its peak, whatever its rhythm: looked at once in ten
        /// milliseconds, a wave of 1 kHz was seen at the same place of its period every time.
        /// </summary>
        [Theory]
        [InlineData(100)]
        [InlineData(490)]
        [InlineData(1000)]
        [InlineData(1130)]
        public void APulsedLoadIsJudgedByItsMeanAndItsPeak(int hertz)
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'signal-generator','ref':'V1','params':{'shape':'square','frequency':" + hertz + ",'amplitude':10,'duty':0.5}},"
                + "{'op':'add_part','part':'ground','ref':'G1'},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':100,'power':0.333}},"
                + "{'op':'add_part','part':'capacitor','ref':'C1','params':{'capacitance':1e-9,'voltage':8}},"
                + "{'op':'connect','a':'V1.-','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},"
                + "{'op':'connect','a':'V1.+','b':'C1.A'},{'op':'connect','a':'C1.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            foreach (int _ in Enumerable.Range(0, 8))
            {
                Ok(s, "sim.step", "{'dt':0.0537}");
                Assert.DoesNotContain(Found(s, "{'ref':'R1'}"), f => (string)f["code"]! == "OVER_RATING");   // 6.67 V behind the generator's 50 ohm: 0.44 W for half the time in a part of 0.33 W
            }

            var power = Ok(s, "circuit.part", "{'ref':'R1'}")["devices"]![0]!["ratings"]![0]!;
            Assert.InRange((double)power["used"]!, 0.62, 0.71);
            Assert.InRange((double)power["peak_used"]!, 0.64, 0.75);
            var held = Assert.Single(Found(s, "{'ref':'C1'}"));   // 6.67 V of its 8 V, at every top of the wave
            Assert.Equal("OVER_RATING", (string)held["code"]!);
            Assert.InRange((double)held["margin_percent"]!, 15, 19);
        }

        /// <summary>
        /// [surekli-yuk] What a fuse, a resistor, a pack and a driver bear "for as long as one likes" is held against what lasts a
        /// second: a motor runs up in a tenth of one, and every world with a motor was told its battery and its driver were
        /// overloaded. A pack has the rate it is sold with ([pil-c]).
        /// </summary>
        [Fact]
        public void AContinuousRatingIsForALoadThatLasts()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            // 8.4 V over 1.5 ohm: 5.5 A out of a pack good for 4 A, through a resistor good for 30 W
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'bat-2s-lipo','ref':'BT1','params':{'capacity':0.8,'crate':5}},{'op':'add_part','part':'ground','ref':'G1'},"
                + "{'op':'add_part','part':'switch','ref':'S1'},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':1.46,'power':30}},"
                + "{'op':'connect','a':'BT1.-','b':'G1.GND'},{'op':'connect','a':'BT1.+','b':'S1.A'},{'op':'connect','a':'S1.B','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            JsonObject Rating(string part, string quantity) =>
                Ok(s, "circuit.part", "{'ref':'" + part + "'}")["devices"]![0]!["ratings"]!.AsArray().Select(x => x!.AsObject()).Single(x => (string)x["quantity"]! == quantity);
            void Press(double seconds)
            {
                Ok(s, "control.set", "{'id':'S1','value':true}");
                Ok(s, "sim.step", FormattableString.Invariant($"{{'dt':{seconds}}}"));
                Ok(s, "control.set", "{'id':'S1','value':false}");
                Ok(s, "sim.step", "{'dt':1.1}");
            }

            Ok(s, "sim.step", "{'dt':1}");
            Press(0.2);
            Assert.DoesNotContain(Found(s), f => Has(f, "OVER_RATING", "BT1") || Has(f, "OVER_RATING", "R1"));
            var pack = Rating("BT1", "Discharge current");
            Assert.Equal(4.0, (double)pack["rating"]!, 6);
            Assert.InRange((double)pack["peak_used"]!, 1.3, 1.45);
            Assert.InRange((double)pack["lasting_used"]!, 0.25, 0.30);

            Press(1.2);
            Assert.Single(Found(s, "{'ref':'BT1','severity':'error'}"), f => Has(f, "OVER_RATING", "BT1"));
            Assert.Single(Found(s, "{'ref':'R1','severity':'error'}"), f => Has(f, "OVER_RATING", "R1"));
            Assert.InRange((double)Rating("BT1", "Discharge current")["lasting_used"]!, 1.3, 1.45);
        }

        /// <summary>
        /// [kontak-siniri] Contacts are sold for a current: 50 mA through a tactile button, 10 A through a relay. An ampere that a button
        /// carried, and 12 A through a relay, went by without a word. The relay's own coil is 71 mA: too much for the button as well.
        /// </summary>
        [Fact]
        public void AContactIsHeldAgainstTheCurrentItIsSoldFor()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':5}},{'op':'add_part','part':'dc-source','ref':'V2','params':{'voltage':12}},"
                + "{'op':'add_part','part':'ground','ref':'G1'},{'op':'add_part','part':'button','ref':'S1'},{'op':'add_part','part':'button','ref':'S2','params':{'icontact':0.1}},"
                + "{'op':'add_part','part':'button','ref':'S3'},{'op':'add_part','part':'relay-srd-05','ref':'K1'},"
                + "{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':5,'power':50}},{'op':'add_part','part':'resistor','ref':'R2','params':{'resistance':1000}},"
                + "{'op':'add_part','part':'resistor','ref':'RL','params':{'resistance':0.95,'power':500}},"
                + "{'op':'connect','a':'V1.-','b':'G1.GND'},{'op':'connect','a':'V2.-','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'S1.A'},{'op':'connect','a':'V1.+','b':'S2.A'},{'op':'connect','a':'V1.+','b':'S3.A'},"
                + "{'op':'connect','a':'S1.B','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},{'op':'connect','a':'S2.B','b':'K1.COIL1'},{'op':'connect','a':'K1.COIL2','b':'G1.GND'},"
                + "{'op':'connect','a':'S3.B','b':'R2.A'},{'op':'connect','a':'R2.B','b':'G1.GND'},{'op':'connect','a':'V2.+','b':'K1.COM'},{'op':'connect','a':'K1.NO','b':'RL.A'},{'op':'connect','a':'RL.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            foreach (string id in new[] { "S1", "S2", "S3" }) Ok(s, "control.set", "{'id':'" + id + "','value':true}");
            Ok(s, "sim.step", "{'dt':1.2}");
            var found = Found(s, "{'severity':'error'}").ToList();
            Assert.Contains("Contact current 9", (string)Assert.Single(found, f => Has(f, "OVER_RATING", "S1"))["detail"]!);
            var relay = Assert.Single(found, f => Has(f, "OVER_RATING", "K1"));
            Assert.Contains("rated 10 A", (string)relay["detail"]!);
            Assert.Contains("MOSFET", (string)relay["suggestion"]!);
            Assert.DoesNotContain(Found(s, "{'severity':'warning'}"), f => Has(f, "OVER_RATING", "S2") || Has(f, "OVER_RATING", "S3"));   // told good for 100 mA, and 5 mA
            var rated = Ok(s, "circuit.part", "{'ref':'K1'}")["devices"]!.AsArray().SelectMany(d => d!["ratings"]!.AsArray()).Single(r => (string)r!["quantity"]! == "Contact current")!;
            Assert.InRange((double)rated["lasting_used"]!, 1.05, 1.27);
        }

        /// <summary>
        /// [besleme-araligi] A part's supply is held against its sheet in a circuit, on a vehicle and in a world alike, by an event as it happens
        /// and by a finding: nine volts on an SG90 for 4.8 to 6 were told of in a world only, and by no finding at all.
        /// </summary>
        [Fact]
        public void APartsSupplyIsHeldAgainstItsSheetInEveryHost()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':9}},{'op':'add_part','part':'dc-source','ref':'V2','params':{'voltage':3.3}},"
                + "{'op':'add_part','part':'dc-source','ref':'V3','params':{'voltage':5}},{'op':'add_part','part':'ground','ref':'G1'},{'op':'add_part','part':'switch','ref':'S1'},"
                + "{'op':'add_part','part':'servo-sg90','ref':'M1'},{'op':'add_part','part':'servo-sg90','ref':'M2'},{'op':'add_part','part':'hc-sr04','ref':'U1'},{'op':'add_part','part':'hc-sr04','ref':'U2'},"
                + "{'op':'net','name':'GND','pins':['V1.-','V2.-','V3.-','G1.GND','M1.GND','M2.GND','U1.GND','U2.GND']},{'op':'connect','a':'V1.+','b':'M1.V+'},{'op':'connect','a':'V2.+','b':'U1.VCC'},"
                + "{'op':'connect','a':'V3.+','b':'M2.V+'},{'op':'connect','a':'V3.+','b':'S1.A'},{'op':'connect','a':'S1.B','b':'U2.VCC'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            Ok(s, "sim.step", "{'dt':0.2}");
            var found = Found(s).Where(f => ((string)f["code"]!).StartsWith("SUPPLY_", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, found.Length);   // the second servo is well fed, the second sonar switched off
            var high = Assert.Single(found, f => Has(f, "SUPPLY_HIGH", "M1"));
            Assert.Equal(("error", "M1: supply too high", "Its V+ pin was given 9.0 V; the part takes at most 6.0 V."), ((string)high["severity"]!, (string)high["title"]!, (string)high["detail"]!));
            Assert.Equal("Its VCC pin had at most 3.3 V; the part needs at least 4.5 V.", (string)Assert.Single(found, f => Has(f, "SUPPLY_LOW", "U1"))["detail"]!);
            Assert.Single(Ok(s, "events.poll").AsArray(), e => (string?)e!["code"] == EventCodes.SupplyHigh && (string?)e["source"] == "M1");

            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':0.1}");
            Assert.DoesNotContain(Found(s), f => Has(f, "SUPPLY_DIPS", "U2") || Has(f, "SUPPLY_LOW", "U2"));
            Ok(s, "control.set", "{'id':'S1','value':false}");
            Ok(s, "sim.step", "{'dt':0.1}");
            var dip = Assert.Single(Found(s), f => Has(f, "SUPPLY_DIPS", "U2"));
            Assert.Equal("warning", (string)dip["severity"]!);
            Assert.StartsWith("Its VCC pin fell below 4.5 V, to 0.", (string)dip["detail"]!);

            // [besleme-api] circuit.supplies has them all in the order they came up; looking twice tells the same
            string told = Ok(s, "circuit.supplies").ToJsonString();
            Assert.Equal(told, Ok(s, "circuit.supplies").ToJsonString());
            var rows = JsonNode.Parse(told)!["supplies"]!.AsArray().Select(x => x!.AsObject()).ToArray();
            Assert.Equal(new[] { "M1 high", "M2 ok", "U2 off", "U1 low" }, rows.Select(x => (string)x["ref"]! + " " + (string)x["state"]!));
            Assert.Equal((4.5, 6.0), ((double)rows[2]["min_v"]!, (double)rows[2]["max_v"]!));
            Assert.InRange((double)rows[2]["up_at_s"]!, 0.2, 0.21);
            Assert.Equal(1, (int)rows[2]["dips"]!);
            Assert.InRange((double)rows[2]["longest_dip_s"]!, 0.095, 0.1001);
            Assert.InRange((double)rows[2]["deepest_dip_v"]!, 0, 0.1);
            Assert.Null(rows[3]["up_at_s"]);
            Assert.Null(rows[1]["longest_dip_s"]);
            Assert.InRange((double)rows[0]["highest_v"]!, 8.9, 9.0001);
            Assert.Equal("U2", (string)Ok(s, "circuit.supplies", "{'ref':'u2'}")["supplies"]!.AsArray().Single()!["ref"]!);
            Assert.Equal(ApiException.NotFound, (int)Call(s, "circuit.supplies", "{'ref':'yok'}")["error"]!["code"]!);

            foreach (string host in new[] { "{'example':'obstacle-avoider'}", "{'example':'sonar','world':true}" })
            {
                Ok(s, "world.load", host);
                Ok(s, "sim.step", "{'dt':0.2}");
                Assert.Contains(Ok(s, "circuit.supplies")["supplies"]!.AsArray(), x => (string)x!["state"]! == "ok" && x["up_at_s"] != null);
                Assert.DoesNotContain(Found(s), f => ((string)f["code"]!).StartsWith("SUPPLY_", StringComparison.Ordinal));
            }
        }

        /// <summary>A vehicle's circuit is judged as a circuit of its own is; a run gone back to an earlier moment has that moment's loads.</summary>
        [Fact]
        public void AVehicleAndARunGoneBack()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'line-follower'}");
            var own = Found(s);
            Assert.Contains(own, f => Has(f, "DRIVER_STALL", "M1") && Has(f, "DRIVER_STALL", "U5"));   // a TT motor stalls at 1.5 A, a TB6612 bears 1.2 A

            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':12}},{'op':'add_part','part':'ground','ref':'G1'},"
                + "{'op':'add_part','part':'switch','ref':'S1'},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':330,'power':0.4}},"
                + "{'op':'connect','a':'V1.-','b':'G1.GND'},{'op':'connect','a':'V1.+','b':'S1.A'},{'op':'connect','a':'S1.B','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            Ok(s, "sim.step", "{'dt':0.2}");
            string at = (string)Ok(s, "sim.checkpoint")["id"]!;
            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':1.2}");
            Ok(s, "control.set", "{'id':'S1','value':false}");
            Ok(s, "sim.step", "{'dt':1.5}");
            Assert.Single(Found(s, "{'ref':'R1'}"), f => Has(f, "OVER_RATING", "R1"));   // its largest load since the run began
            var now = Ok(s, "circuit.part", "{'ref':'R1'}")["devices"]![0]!["ratings"]![0]!;
            Assert.InRange((double)now["used"]!, 0, 0.01);
            Assert.InRange((double)now["peak_used"]!, 1.05, 1.12);
            Ok(s, "sim.checkpoint_restore", "{'id':'" + at + "'}");
            Assert.DoesNotContain(Found(s), f => Has(f, "OVER_RATING", "R1"));
            Ok(s, "sim.step", "{'dt':0.1}");
            Assert.InRange((double)Ok(s, "circuit.part", "{'ref':'R1'}")["devices"]![0]!["ratings"]![0]!["peak_used"]!, 0, 0.01);
        }

        /// <summary>A relay worn through tells the current it broke.</summary>
        [Fact]
        public void ARelaysContactsTellWhatTheyBroke()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'dc-source','ref':'V2','params':{'voltage':5}},{'op':'add_part','part':'dc-source','ref':'V3','params':{'voltage':48}},"
                + "{'op':'add_part','part':'ground','ref':'G1'},{'op':'add_part','part':'button','ref':'S1'},{'op':'add_part','part':'relay-srd-05','ref':'K1'},"
                + "{'op':'add_part','part':'resistor','ref':'RL','params':{'resistance':9.6,'power':500}},"
                + "{'op':'connect','a':'V2.-','b':'G1.GND'},{'op':'connect','a':'V3.-','b':'G1.GND'},{'op':'connect','a':'V2.+','b':'S1.A'},{'op':'connect','a':'S1.B','b':'K1.COIL1'},"
                + "{'op':'connect','a':'K1.COIL2','b':'G1.GND'},{'op':'connect','a':'V3.+','b':'K1.COM'},{'op':'connect','a':'K1.NO','b':'RL.A'},{'op':'connect','a':'RL.B','b':'G1.GND'}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':0.05}");
            Ok(s, "control.set", "{'id':'S1','value':false}");
            Ok(s, "sim.step", "{'dt':2}");
            var gone = Assert.Single(Found(s, "{'ref':'K1','severity':'error'}"));
            string why = (string)gone["detail"]!;
            Assert.StartsWith("The contacts were worn away by their arcs. The contacts parted with up to ", why);
            Assert.Matches("up to (4\\.9|5)[0-9.]* A flowing", why);
            Assert.Contains("MOSFET", (string)gone["suggestion"]!);
        }

        /// <summary>A world's parts are judged through their cables: a battery here, an LED there, a thin wire over a battery.</summary>
        [Fact]
        public void AWorldThroughItsCables()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','world':true}");
            Ok(s, "world.edit", "{'ops':[{'op':'add_part','part':'bat-9v','name':'Pil','position':[0,0,0.02]},{'op':'add_part','part':'led','name':'Isik','position':[0.1,0,0.02]},"
                + "{'op':'add_part','part':'resistor','name':'Bos','position':[0.2,0,0.02]},"
                + "{'op':'connect','a':'Pil:+','b':'Isik:A'},{'op':'connect','a':'Pil:-','b':'Isik:K'}]}");
            var all = Found(s, "{'of':'run'}");
            string id = (string)Ok(s, "object.list")!.AsArray().First(o => (string)o!["name"]! == "Isik")!["id"]!;
            Assert.Single(all, f => Has(f, "LED_NO_RESISTOR", id));
            Assert.DoesNotContain(all, f => (string)f["code"]! is "OPEN_PIN" or "NO_GROUND");   // a part lying about is not wired wrong
            Ok(s, "sim.step", "{'dt':0.5}");
            Assert.Single(Found(s, "{'ref':'Isik'}"), f => Has(f, "FAILED", id));
        }
    }
}
