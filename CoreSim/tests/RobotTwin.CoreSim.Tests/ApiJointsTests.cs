using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[eklem-api] A world's joints set, read as they run, and driven through the API; each setting against its closed form.</summary>
    public sealed class ApiJointsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiJointsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(p.Replace('\'', '"')) }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + " " + p + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "world.edit", "{'ops':[" + string.Join(",", ops) + "]}");

        private static JsonNode Joint(ApiSession s, string id = "J") => Ok(s, "world.joints", "{'joint':'" + id + "'}")[0]!;

        private static JsonNode Told(ApiSession s, string id = "J") => Ok(s, "world.describe")["joints"]!.AsArray().Single(j => (string?)j!["name"] == id || (string)j!["id"]! == id)!;

        private static void Run(ApiSession s, double seconds) => Ok(s, "sim.step", FormattableString.Invariant($"{{'dt':0.001,'steps':{Math.Round(seconds * 1000)}}}"));

        private static double Length(JsonNode v) => Math.Sqrt(v.AsArray().Sum(x => (double)x! * (double)x!));

        private static string Box(string name, string size, string at, double grams, bool held = false) =>
            FormattableString.Invariant($"{{'op':'add_body','shape':'box','name':'{name}','size':{size},'position':{at},'mass_g':{grams},'fixed':{(held ? "true" : "false")}}}");

        private const string Still = "{'op':'air','drag':false,'buoyancy':false}";

        /// <summary>A held post and a 200 × 20 × 20 mm, 300 g arm reaching along x from the joint at [0, 0, 1], joined about or along an axis.</summary>
        private static ApiSession Arm(string joint, double gravity = 9.81)
        {
            var s = new ApiSession();
            Ok(s, "world.load", FormattableString.Invariant($"{{'example':'empty','world':true,'environment':{{'gravity':{gravity}}}}}"));
            Edit(s, Still, Box("Post", "[0.04,0.04,0.04]", "[0,0,0.98]", 100, true), Box("Arm", "[0.2,0.02,0.02]", "[0.1,0,0.99]", 300),
                "{'op':'join','a':'Arm','b':'Post','name':'J','anchor':[0,0,1]," + joint + "}");
            return s;
        }

        private const double Mass = 0.3, G = 9.81, Reach = 0.1;

        private static readonly double About = Mass * (0.2 * 0.2 + 0.02 * 0.02) / 12 + Mass * Reach * Reach;   // the arm's inertia about the joint, any axis across it

        /// <summary>A torsion spring swings the arm with its own period, and with a damper it dies away as it should.</summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(0.15)]
        public void ASprungHingeSwingsAsItsFormula(double ratio)
        {
            const double k = 2;
            double w = Math.Sqrt(k / About), c = 2 * ratio * Math.Sqrt(k * About);
            using var s = Arm(FormattableString.Invariant($"'kind':'hinge','axis':[0,0,1],'spring':{{'stiffness':{k},'rest':10,'damping':{c}}}"), 0);
            Assert.Equal(10, (double)Told(s)["spring"]!["rest"]!);
            double worst = 0, wd = w * Math.Sqrt(1 - ratio * ratio);
            for (int i = 1; i <= 40; i++)
            {
                Run(s, 0.02);
                double t = 0.02 * i, want = 10 - 10 * Math.Exp(-ratio * w * t) * (Math.Cos(wd * t) + ratio / Math.Sqrt(1 - ratio * ratio) * Math.Sin(wd * t));
                worst = Math.Max(worst, Math.Abs((double)Joint(s)["angle_deg"]! - want));
            }

            _out.WriteLine($"damping ratio {ratio}: period {2 * Math.PI / w:F4} s, worst departure {worst:F4}° of a 10° swing over {0.8 * w / (2 * Math.PI):F1} swings");
            Assert.InRange(worst, 0, 0.15);
        }

        /// <summary>A weight on a sprung slide comes to rest mg/k down; the joint says where it is and what it carries.</summary>
        [Fact]
        public void AWeightSinksOnItsSpring()
        {
            using var s = Arm("'kind':'slider','axis':[0,0,1],'spring':{'stiffness':500,'damping':20}");
            Run(s, 2);
            var j = Joint(s);
            Assert.InRange((double)j["position_m"]!, -Mass * G / 500 - 1e-5, -Mass * G / 500 + 1e-5);
            Assert.InRange((double)j["speed_m_s"]!, -1e-5, 1e-5);
            Assert.False((bool)j["broken"]!);
        }

        /// <summary>A joint parts at the force or the torque it is given, and holds just under it.</summary>
        [Theory]
        [InlineData("break_force", Mass * G, "")]
        [InlineData("break_torque", Mass * G * (Reach - 0.01), "")]          // about where the two meet: the middle of the 20 mm the post takes of the arm
        [InlineData("break_torque", Mass * G * Reach, ",'anchor':[0,0,1]")]   // about the point it is given
        public void AJointPartsAtItsLimit(string what, double load, string at)
        {
            foreach (var (share, parts) in new[] { (0.9, true), (1.1, false) })
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{'example':'empty','world':true}");
                Edit(s, Still, Box("Post", "[0.04,0.04,0.04]", "[0,0,0.98]", 100, true), Box("Arm", "[0.2,0.02,0.02]", "[0.1,0,0.99]", 300),
                    FormattableString.Invariant($"{{'op':'join','a':'Arm','b':'Post','name':'J','{what}':{load * share}{at}}}"));
                Run(s, 0.5);
                var j = Joint(s);
                Assert.Equal(parts, (bool)j["broken"]!);
                Assert.Equal(parts, Ok(s, "events.poll").AsArray().Any(e => (string?)e!["code"] == "joint_broken"));
                if (!parts) Assert.InRange((double)j["force_n"]!, Mass * G * 0.999, Mass * G * 1.001);
                Edit(s, "{'op':'joint','joint':'J','" + what + "':null}");   // unbreakable again
                Run(s, 0.5);
                Assert.False((bool)Joint(s)["broken"]!);
                Assert.Null(Told(s)[what]);
            }
        }

        /// <summary>A position motor goes where it is told no faster than it may, and cannot lift what is too heavy for it; a speed motor turns at its speed.</summary>
        [Fact]
        public void AMotorDoesWhatItIsTold()
        {
            using var s = Arm("'kind':'hinge','axis':[0,-1,0],'lower':-90,'upper':90,'motor':{'mode':'position','target':60,'max_force':2,'max_speed':90}");
            Run(s, 0.3);
            Assert.InRange((double)Joint(s)["angle_deg"]!, 25, 27.5);   // 90°/s from the start
            Run(s, 1);
            var j = Joint(s);
            Assert.InRange((double)j["angle_deg"]!, 59.9, 60.01);
            Assert.InRange(Math.Abs((double)j["motor"]!["torque_nm"]!), 0.99 * Mass * G * Reach / 2, 1.01 * Mass * G * Reach / 2);   // cos 60°

            // another target while it runs, by itself and as an action of a step; a start again goes back to the world's own
            Ok(s, "joint.target", "{'joint':'J','value':-30}");
            Assert.NotNull(Call(s, "sim.step", "{'dt':0.001,'steps':1,'actions':[{'method':'joint.target','params':{'joint':'J','value':70}},{'method':'joint.target','params':{'joint':'none','value':1}}]}")["error"]);   // refused: it goes on to where it was sent
            Run(s, 1.5);
            Assert.InRange((double)Joint(s)["angle_deg"]!, -30.1, -29.9);
            Ok(s, "sim.step", "{'dt':0.001,'steps':1000,'actions':[{'method':'joint.target','params':{'joint':'J','value':20}}]}");
            Assert.InRange((double)Joint(s)["angle_deg"]!, 19.9, 20.1);
            string at = (string)Ok(s, "sim.checkpoint")["id"]!;
            Ok(s, "joint.target", "{'joint':'J','value':80}");
            Run(s, 1);
            Assert.InRange((double)Joint(s)["angle_deg"]!, 79.9, 80.1);
            Ok(s, "sim.checkpoint_restore", "{'id':'" + at + "'}");
            Run(s, 1);
            Assert.InRange((double)Joint(s)["angle_deg"]!, 19.9, 20.1);   // it was sent to 20 there
            Assert.Equal(60, (double)Told(s)["motor"]!["target"]!);
            Ok(s, "world.reset");
            Run(s, 1.3);
            Assert.InRange((double)Joint(s)["angle_deg"]!, 59.9, 60.01);

            Edit(s, "{'op':'joint','joint':'J','motor':{'max_force':0.2}}");   // the arm needs 0.294 N·m
            for (int i = 1; i <= 20; i++)
            {
                Run(s, 0.05);
                j = Joint(s);
                double fell = -(double)j["angle_deg"]! * Math.PI / 180, rises = (double)j["speed_deg_s"]! * Math.PI / 180;
                Assert.InRange(fell, 0, 1.47);   // it falls until the motor has taken the fall's energy: 0.294 sin a = 0.2 a
                double moving = 0.5 * About * rises * rises, left = Mass * G * Reach * Math.Sin(fell) - 0.2 * fell;
                if (i < 10) Assert.InRange(moving, left - 0.0002, left + 0.0002);
                else Assert.InRange(rises, 0, Math.PI / 2 + 1e-4);   // and lifts it back no faster than it may
            }

            Edit(s, "{'op':'joint','joint':'J','lower':null,'upper':null,'motor':{'mode':'speed','target':180,'max_force':5}}");
            Run(s, 1);
            j = Joint(s);
            Assert.InRange((double)j["speed_deg_s"]!, 179.9, 180.1);
            Assert.InRange((double)j["angle_deg"]!, 178, 180.5);
            Edit(s, "{'op':'joint','joint':'J','motor':null}");
            Assert.Null(Told(s)["motor"]);
            Assert.Contains("no motor", (string)Call(s, "joint.target", "{'joint':'J','value':5}")["error"]!["message"]!);
        }

        /// <summary>A swinging arm stops at its limit; a wheel's bearing slows it by mu * load * bore / 2.</summary>
        [Fact]
        public void LimitsStopAndBearingsSlow()
        {
            using var s = Arm("'kind':'hinge','axis':[0,-1,0],'lower':-35");
            Run(s, 3);
            Assert.InRange((double)Joint(s)["angle_deg"]!, -35.5, -34.5);

            using var w = new ApiSession();
            Ok(w, "world.load", "{'example':'empty','world':true}");
            Edit(w, Still, Box("Post", "[0.04,0.04,0.04]", "[0,0,1.1]", 100, true), Box("Wheel", "[0.1,0.1,0.02]", "[0,0,1]", 500),
                "{'op':'join','a':'Wheel','b':'Post','name':'J','kind':'hinge','axis':[0,0,1],'anchor':[0,0,1.05],'bearing':{'kind':'bronze','bore_mm':10,'fit':'H7/g6'}}");
            Ok(w, "object.set_pose", "{'id':'Wheel','position':[0,0,1],'angular_velocity':[0,0,20]}");
            Assert.Equal(0, Length(Ok(w, "object.get_pose", "{'id':'Post'}")["angular_velocity"]!));   // it stands
            Run(w, 0.5);
            double inertia = 0.5 * (0.1 * 0.1 + 0.1 * 0.1) / 12, slows = 0.08 * 0.5 * G * 0.005 / inertia;   // the bearing's spec: mu 0.08
            double speed = (double)Joint(w)["speed_deg_s"]! * Math.PI / 180;
            _out.WriteLine($"after 0.5 s {speed:F3} rad/s, formula {20 - 0.5 * slows:F3}");
            Assert.InRange(speed, 20 - 0.5 * slows * 1.02, 20 - 0.5 * slows * 0.98);
            Assert.Equal("H7/g6", (string)Told(w)["bearing"]!["fit"]!);
        }

        /// <summary>One joint follows another as a linkage would; a joint taken out lets go of what followed it, and takes its gear along.</summary>
        [Fact]
        public void AFollowerFollows()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','world':true,'environment':{'gravity':0}}");
            Edit(s, Still, Box("Post", "[0.4,0.04,0.04]", "[0,0,1]", 100, true), Box("Left", "[0.02,0.1,0.02]", "[-0.15,0.1,1]", 50), Box("Right", "[0.02,0.1,0.02]", "[0.15,0.1,1]", 50),
                "{'op':'join','a':'Left','b':'Post','name':'L','kind':'hinge','axis':[0,0,1],'anchor':[-0.15,0.04,1],'motor':{'target':30}}",
                "{'op':'join','a':'Right','b':'Post','name':'R','kind':'hinge','axis':[0,0,1],'anchor':[0.15,0.04,1],'follows':{'joint':'L','factor':-1,'offset':5}}",
                "{'op':'couple','joint_a':'L','joint_b':'R'}");
            string left = (string)Told(s, "L")["id"]!;
            Assert.Equal(left, (string)Told(s, "R")["follows"]!["joint"]!);
            Assert.Equal(5, (double)Told(s, "R")["follows"]!["offset"]!, 12);
            Edit(s, "{'op':'uncouple','coupling':'couple1'}");   // the gear would turn it another way
            Run(s, 1);
            Assert.InRange((double)Joint(s, "L")["angle_deg"]!, 29.9, 30.1);
            Assert.InRange((double)Joint(s, "R")["angle_deg"]!, -25.1, -24.9);
            Assert.Contains("send that one", (string)Call(s, "joint.target", "{'joint':'R','value':5}")["error"]!["message"]!);

            string slip = (string)Call(s, "world.edit", "{'ops':[{'op':'joint','joint':'L','follows':{'joint':'R'}}]}")["error"]!["message"]!;
            Assert.Contains("chase each other", slip);
            Edit(s, "{'op':'couple','joint_a':'L','joint_b':'R'}", "{'op':'unjoin','joint':'L'}");
            var doc = ((WorldRunner)s.Runner!).World;
            Assert.Null(doc.Couplings);
            Assert.Null(doc.Joints.Single().MimicOf);
            Assert.Equal("position", (string)Told(s, "R")["motor"]!["mode"]!);
            Ok(s, "world.undo");
            Assert.Equal(left, (string)Told(s, "R")["follows"]!["joint"]!);
        }

        /// <summary>A character joint swings no further than its cone; a configurable one's drive holds a weight mg/k under its place.</summary>
        [Fact]
        public void SixAxesHoldTheirs()
        {
            using var s = Arm("'kind':'character','axis':[1,0,0],'swing_axis':[0,1,0],'swing_deg':[25,10]");
            Run(s, 3);
            var j = Joint(s);
            _out.WriteLine(j.ToJsonString());
            double swing = Math.Max(Math.Abs((double)j["swing_deg"]![0]!), Math.Abs((double)j["swing_deg"]![1]!));
            Assert.InRange(swing, 24, 26);
            Assert.Equal(-20, (double)Told(s)["lower"]!);
            Assert.Equal(70, (double)Told(s)["upper"]!);

            using var c = Arm("'kind':'configurable','axis':[0,0,1],'slide':['free','locked','locked'],'turn':['locked','locked','locked'],'slide_drive':{'stiffness':400,'damping':15,'target':[0.02,0,0]}");
            Run(c, 3);
            j = Joint(c);
            Assert.InRange((double)j["offset_m"]![0]!, 0.02 - Mass * G / 400 - 2e-5, 0.02 - Mass * G / 400 + 2e-5);
            Edit(c, "{'op':'joint','joint':'J','slide':['limited','locked','locked'],'slide_limit':0.004,'slide_drive':null}");
            Run(c, 1);
            Assert.InRange((double)Joint(c)["offset_m"]![0]!, -0.0045, -0.0035);
        }

        /// <summary>The API's joint is the very joint written by hand.</summary>
        [Fact]
        public void EditsMakeTheJointThatIsWrittenByHand()
        {
            using var s = Arm("'kind':'hinge','axis':[0,-2,0],'lower':-40,'upper':85,'break_force':90,'break_torque':12,'friction':0.01,'collide':true,"
                + "'motor':{'mode':'position','target':15,'max_force':3,'max_speed':200},'spring':{'stiffness':0.3,'rest':5,'damping':0.002},'bearing':{'kind':'plastic','bore_mm':6,'fit':'H7/f7'}");
            var made = ((WorldRunner)s.Runner!).World.Joints.Single();
            var hand = new WorldJoint
            {
                Id = made.Id, Name = "J", Kind = WorldJointKind.Hinge, ObjectA = made.ObjectA, ObjectB = made.ObjectB, AnchorZ = 1, AxisY = -1, AxisZ = 0, Lower = -40, Upper = 85,
                BreakForce = 90, BreakTorque = 12, Friction = 0.01, CollideConnected = true, Drive = "position", DriveTarget = 15, DriveForce = 3, DriveSpeed = 200,
                SpringStiffness = 0.3, SpringRest = 5, SpringDamping = 0.002, Bearing = "plastic", BearingBore = 6, Fit = "H7/f7"
            };
            Assert.Equal(JsonSerializer.Serialize(hand), JsonSerializer.Serialize(made));

            using var f = Arm("'kind':'fixed','fastening':'vida-somun','tightening_torque':0.8".Replace("'kind':'fixed',", "'kind':'hinge'},{'op':'unjoin','joint':'J'},{'op':'join','a':'Arm','b':'Post','name':'J',"));
            made = ((WorldRunner)f.Runner!).World.Joints.Single();
            Assert.Equal(("vida-somun", 0.8, WorldJointKind.Fixed), (made.Fastening, made.TighteningTorque, made.Kind));
            Edit(f, "{'op':'joint','joint':'J','fastening':'epoksi'}");
            made = ((WorldRunner)f.Runner!).World.Joints.Single();
            Assert.Equal(("epoksi", 0.0), (made.Fastening, made.TighteningTorque));
        }

        /// <summary>What world.describe tells of a joint, given back, changes nothing: every joint of every ready world.</summary>
        [Fact]
        public void WhatIsReadCanBeWritten()
        {
            int joints = 0;
            foreach (string ready in WorldCatalog.Names)
            {
                var doc = WorldCatalog.Build(ready, PartLibrary.Default);
                if (doc == null) continue;
                foreach (var j in doc.Joints)
                {
                    string before = JsonSerializer.Serialize(j);
                    var op = JointSettings.Read(j);
                    foreach (string name in new[] { "id", "kind", "child", "parent", "parent_port" }) op.Remove(name);
                    op["joint"] = j.Id;
                    ApiSession.EditJoint(doc, op);
                    Assert.Equal(before, JsonSerializer.Serialize(j));
                    joints++;
                }
            }

            _out.WriteLine(joints + " joints");
            Assert.True(joints > 100);
        }

        /// <summary>A setting the joint does not have, or one that cannot be, is refused by its name and the world stays as it was.</summary>
        [Fact]
        public void WhatDoesNotFitIsRefused()
        {
            using var s = Arm("'kind':'hinge','axis':[0,-1,0],'lower':-40,'upper':40,'motor':{'target':10}");
            Edit(s, Box("Lid", "[0.1,0.1,0.01]", "[0.5,0,1]", 80), "{'op':'join','a':'Lid','b':'Post','name':'F'}",
                Box("Car", "[0.1,0.1,0.01]", "[-0.5,0,1]", 80), "{'op':'join','a':'Car','b':'Post','name':'S','kind':'slider','axis':[1,0,0]}");
            string before = ((WorldRunner)s.Runner!).World.ToJson();
            foreach (var (joint, setting, param, says) in new[]
            {
                ("F", "'motor':{'target':5}", "motor", "hinge or a slider"), ("F", "'lower':5", "lower", "no limits"), ("F", "'axis':[1,0,0]", "axis", "no axis"),
                ("F", "'tightening_torque':1", "tightening_torque", "vida-somun"), ("J", "'fastening':'epoksi'", "fastening", "fixed joint"),
                ("J", "'lower':50", "lower", "from 50 up to 40"), ("J", "'upper':5", "upper", "outside the joint's limits"), ("J", "'motor':{'target':90}", "target", "outside the joint's limits"),
                ("J", "'motor':{'mode':'torque'}", "mode", "position | speed"), ("J", "'motor':{'mode':'speed','max_speed':5}", "max_speed", "position motor"),
                ("J", "'motor':{'force':5}", "force", "motor"), ("J", "'motor':5", "motor", "null to take it off"), ("J", "'spring':{'rest':5}", "spring", "stiffness"),
                ("J", "'bearing':{'kind':'rail'}", null, "rail"), ("J", "'bearing':{'kind':'ball','fit':'H7/g6'}", "fit", "plain bearing"), ("J", "'bearing':{'kind':'pin','fit':'H7'}", "fit", ""),
                ("S", "'bearing':{'kind':'rail','bore_mm':5}", "bore_mm", "no bore"), ("J", "'follows':{'joint':'J'}", "joint", "itself"), ("J", "'follows':{'joint':'F'}", "joint", "fixed"),
                ("J", "'swing_deg':[5,5]", "swing_deg", "character"), ("J", "'slide':['free','free','free']", "slide", "configurable"), ("J", "'break_force':-1", "break_force", ""),
                ("J", "'axis':[0,0,0]", "axis", "direction"), ("J", "'kind':'slider'", "kind", ""), ("X", "'lower':0", null, "X"),
            })
            {
                var e = Call(s, "world.edit", "{'ops':[{'op':'joint','joint':'" + joint + "'," + setting + "}]}")["error"];
                Assert.True(e != null, setting + " was taken");
                _out.WriteLine(setting + " → " + (string)e!["message"]!);
                Assert.Contains(says, (string)e["message"]!);
                if (param != null) Assert.Contains(param, e.ToJsonString());
            }

            Assert.Equal(before, ((WorldRunner)s.Runner!).World.ToJson());
            // built outside its limits it is pushed in as the run begins: taken, and said
            var warned = Edit(s, "{'op':'joint','joint':'J','motor':null,'lower':10}")["warnings"]!.ToJsonString();
            Assert.Contains("10", warned);
            Run(s, 0.5);
            Assert.InRange((double)Joint(s)["angle_deg"]!, 9, 41);
        }
    }
}
