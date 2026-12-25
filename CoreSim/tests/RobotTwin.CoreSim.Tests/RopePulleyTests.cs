using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-ip-makara] A rope over pulleys, no pulley relation written for it: Atwood's machine with the pulley's inertia, a
    /// fixed pulley without friction, the capstan holding and slipping, a block and tackle. An outside tester found Atwood's
    /// machine built without the ready-made relation did not give its acceleration.
    /// </summary>
    public class RopePulleyTests
    {
        private readonly ITestOutputHelper _out;

        public RopePulleyTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81, R = 0.05, Box = 0.04;

        /// <summary>
        /// [makara-kolu] A beam hinged at one end, a rope round a peg at its other: 2T = m·g/2. The rope pulled a part at its middle wherever the
        /// peg or the pulley sat on it, and took twice that.
        /// </summary>
        [Theory]
        [InlineData(0.01)]
        [InlineData(0)]   // through a hole
        public void ARopeRoundAPegAtABeamsTipBearsAQuarterOfIt(double radius)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var beam = s.AddBody(SceneBody.Box("beam", new Vec3(0.4, 0.02, 0.02), 1, new Vec3(0.2, 0, 1), "steel"));
            s.AddJoint(JointKind.Hinge, beam, null, new Vec3(0, 0, 1), Vec3.UnitY, "hinge");
            var rope = new SceneTether(null, new Vec3(0.4 - radius, 0, 1.5), null, new Vec3(0.4 + radius, 0, 1.5)) { Stiffness = 1e5, Damping = 1e2 };
            rope.Wraps.Add(new TetherWrap(beam, new Vec3(0.2, 0, 0), radius > 0 ? Vec3.UnitY : Vec3.Zero, radius, -1, 0));
            rope.Length = 1 + Math.PI * radius;
            s.Tethers.Add(rope);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            _out.WriteLine($"the rope pulls with {rope.Tension:F4} N ({G / 4:F4}), the tip at {beam.ToWorld(new Vec3(0.2, 0, 0)).Z:F5} m");
            Assert.InRange(rope.Tension, 0.995 * G / 4, 1.005 * G / 4);
            Assert.InRange(beam.ToWorld(new Vec3(0.2, 0, 0)).Z, 0.9995, 1.0005);
        }

        /// <summary>Two boxes hanging from a rope over a pulley of radius R at 1 m: the right one heavier.</summary>
        private static (PhysicsScene Scene, SceneBody Left, SceneBody Right, SceneBody Pulley, SceneTether Rope, TetherWrap Wrap) Atwood(
            double m1, double m2, double pulleyMass, bool bearing, double friction)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var pulley = SceneBody.Cylinder("pulley", R, 0.02, Math.Max(1e-3, pulleyMass), new Vec3(0, 0, 1), "steel");
            pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axis along y
            pulley.IsStatic = !bearing;
            s.AddBody(pulley);
            if (bearing) s.AddJoint(JointKind.Hinge, pulley, null, new Vec3(0, 0, 1), Vec3.UnitY, "bearing");
            var left = s.AddBody(SceneBody.Box("left", new Vec3(Box, Box, Box), m1, new Vec3(-R, 0, 0.5), "steel"));
            var right = s.AddBody(SceneBody.Box("right", new Vec3(Box, Box, Box), m2, new Vec3(R, 0, 0.5), "steel"));
            var rope = new SceneTether(left, new Vec3(0, 0, Box / 2), right, new Vec3(0, 0, Box / 2)) { Stiffness = 2e6, Damping = 2e3 };
            // over the top, from the left side to the right: counter-clockwise about the pulley's +y axis
            var wrap = new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), R, 1, friction);
            rope.Wraps.Add(wrap);
            rope.Length = 2 * (1 - 0.5 - Box / 2) + Math.PI * R;   // just taut
            s.Tethers.Add(rope);
            return (s, left, right, pulley, rope, wrap);
        }

        /// <summary>The right box's acceleration down (m/s²) from its fall over <paramref name="seconds"/>, from rest.</summary>
        private static double Fall(PhysicsScene s, SceneBody right, double seconds)
        {
            double z0 = right.Position.Z;
            int n = (int)Math.Round(seconds / 1e-3);
            for (int i = 0; i < n; i++) s.Step(1e-3);
            return 2 * (z0 - right.Position.Z) / (seconds * seconds);
        }

        [Fact]
        public void AtwoodsMachineOnABearingFeelsThePulleysInertia()
        {
            double m1 = 1, m2 = 1.5, mp = 1;
            var (s, _, right, pulley, rope, wrap) = Atwood(m1, m2, mp, true, double.PositiveInfinity);
            double a = Fall(s, right, 0.3);
            double inertia = 0.5 * mp * R * R, expected = (m2 - m1) * G / (m1 + m2 + inertia / (R * R));
            double spin = pulley.AngularVelocity.Dot(Vec3.UnitY), rim = spin * R, drop = -right.Velocity.Z;
            _out.WriteLine($"a {a:F4} m/s² (Atwood with the pulley's I/r²: {expected:F4}); the rim at {rim:F4} m/s, the box at {drop:F4} m/s; " +
                           $"pull {wrap.TensionA:F3} N on the light side, {wrap.TensionB:F3} N on the heavy; wrapped {wrap.Angle * 180 / Math.PI:F1}°");
            Assert.InRange(a / expected, 0.98, 1.02);
            Assert.InRange(rim / drop, 0.98, 1.02);   // no slip: the rim moves with the rope
            Assert.InRange(wrap.Angle, Math.PI - 0.05, Math.PI + 0.05);
            // the light side pulls m1·(g + a), the heavy m2·(g − a); the difference turns the pulley
            Assert.InRange(wrap.TensionA / (m1 * (G + expected)), 0.97, 1.03);
            Assert.InRange(wrap.TensionB / (m2 * (G - expected)), 0.97, 1.03);
        }

        [Fact]
        public void OverAFixedFrictionlessPulleyItSlidesAsTheTextbookMachine()
        {
            double m1 = 1, m2 = 1.5;
            var (s, _, right, pulley, _, _) = Atwood(m1, m2, 1, false, 0);
            double a = Fall(s, right, 0.3), expected = (m2 - m1) * G / (m1 + m2);
            _out.WriteLine($"a {a:F4} m/s² (frictionless: {expected:F4}); the pulley turns at {pulley.AngularVelocity.Length:E2} rad/s");
            Assert.InRange(a / expected, 0.98, 1.02);
        }

        [Theory]
        [InlineData(2.0, false)]   // 2 : 1 is under e^(0.3·π) = 2.566: friction holds it
        [InlineData(3.0, true)]    // 3 : 1 is over: it slips
        public void TheCapstanHoldsUpToEToTheMuTheta(double m2, bool slips)
        {
            const double mu = 0.3, m1 = 1;
            var (s, left, right, _, _, wrap) = Atwood(m1, m2, 1, false, mu);
            double a = Fall(s, right, 0.3), e = Math.Exp(mu * Math.PI);
            double expected = slips ? G * (m2 - e * m1) / (m2 + e * m1) : 0;
            _out.WriteLine($"{m2} : {m1} on μ {mu} over π (e^μθ {e:F3}): a {a:F4} m/s² (capstan: {expected:F4}); pulls {wrap.TensionA:F3} / {wrap.TensionB:F3} N");
            if (slips) Assert.InRange(a / expected, 0.97, 1.03);
            else Assert.InRange(Math.Abs(a), 0, 0.01);
        }

        [Theory]
        [InlineData(1.0)]   // half the moving pulley's weight: it hangs still
        [InlineData(1.5)]
        public void ABlockAndTackleHalvesThePull(double mb)
        {
            // end A fixed to the ceiling; down under a moving pulley (2 kg, the load), up over a fixed one, down to a weight
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            const double r = 0.1, mp = 2;
            var moving = SceneBody.Cylinder("moving", r, 0.02, mp, new Vec3(0, 0, 1), "steel");
            moving.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.AddBody(moving);
            var fixedPulley = SceneBody.Cylinder("fixed", r, 0.02, 1, new Vec3(2 * r, 0, 2), "steel");
            fixedPulley.Orientation = moving.Orientation;
            fixedPulley.IsStatic = true;
            s.AddBody(fixedPulley);
            var weight = s.AddBody(SceneBody.Box("weight", new Vec3(Box, Box, Box), mb, new Vec3(3 * r, 0, 1.5), "steel"));
            var rope = new SceneTether(null, new Vec3(-r, 0, 2), weight, new Vec3(0, 0, Box / 2)) { Stiffness = 2e6, Damping = 2e3 };
            var axis = moving.Orientation.InverseRotate(Vec3.UnitY);
            rope.Wraps.Add(new TetherWrap(moving, Vec3.Zero, axis, r, -1, 0));       // under it, clockwise about +y
            rope.Wraps.Add(new TetherWrap(fixedPulley, Vec3.Zero, axis, r, 1, 0));   // over it
            rope.Length = (2 - 1) + Math.PI * r + (2 - 1) + Math.PI * r + (2 - 1.5 - Box / 2);
            s.Tethers.Add(rope);
            double zb = weight.Position.Z, zl = moving.Position.Z;
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            double down = zb - weight.Position.Z, up = moving.Position.Z - zl, a = 2 * down / (0.3 * 0.3);
            // the weight falls twice as far as the load rises: a = g·(m_b − m_p/2) / (m_b + m_p/4)
            double expected = G * (mb - mp / 2) / (mb + mp / 4);
            _out.WriteLine($"weight {mb} kg: it fell {down * 1000:F2} mm, the load rose {up * 1000:F2} mm; a {a:F4} m/s² (block and tackle: {expected:F4})");
            if (expected == 0)
            {
                Assert.InRange(Math.Abs(down), 0, 0.5e-3);
                Assert.InRange(Math.Abs(up), 0, 0.5e-3);
            }
            else
            {
                Assert.InRange(a / expected, 0.97, 1.03);
                Assert.InRange(up / down, 0.48, 0.52);
            }
        }

        [Fact]
        public void AWorldsRopeOverAPulleyOnABearingIsAtwoodsMachine()
        {
            // the world's own rope (WorldRope) round a 1 kg pulley hinged to the world: its side, radius and length found
            var w = new WorldDocument();
            var pulley = w.AddBody("cylinder", 0.1, 0.1, 0.02, new WorldPose { Z = 1, Roll = 90 }, "ÇELİK");
            pulley.MassKg = 1;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = pulley.Id, Kind = WorldJointKind.Hinge, AxisY = 1, AxisZ = 0 });   // at its centre, about the world's y
            var left = w.AddBody("box", Box, Box, Box, new WorldPose { X = -R, Z = 0.4 }, "ÇELİK");
            left.MassKg = 1;
            var right = w.AddBody("box", Box, Box, Box, new WorldPose { X = R, Z = 0.4 }, "ÇELİK");
            right.MassKg = 1.5;
            w.Ropes = new System.Collections.Generic.List<WorldRope>
            {
                new WorldRope
                {
                    Id = "R1", A = new WorldRopeEnd { ObjectId = left.Id, Z = Box }, B = new WorldRopeEnd { ObjectId = right.Id, Z = Box }, Modulus = 2e11,
                    Wraps = { new WorldRopeWrap { ObjectId = pulley.Id, Z = 0.01 } }
                }
            };
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            double z0 = p.PoseOf(right.Id)!.Value.Position.Z;
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double a = 2 * (z0 - p.PoseOf(right.Id)!.Value.Position.Z) / (0.3 * 0.3), expected = 0.5 * G / (2.5 + 0.5);
            var wraps = p.RopeWraps("R1")!;
            _out.WriteLine($"world: a {a:F4} m/s² (Atwood with I/r²: {expected:F4}); wrapped {wraps[0].Angle * 180 / Math.PI:F1}°, pulls {wraps[0].TensionA:F2} / {wraps[0].TensionB:F2} N, {p.RopeWay("R1")!.Count} way points");
            Assert.InRange(a / expected, 0.97, 1.03);
            Assert.InRange(wraps[0].Angle, Math.PI - 0.1, Math.PI + 0.1);   // over the top, found by itself
        }

        [Fact]
        public void TheApiLaysARopeOverAFixedPulley()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string json)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}"))!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok("world.edit", "{\"ops\":[" +
                "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.1,0.1,0.02],\"position\":[0,0,1],\"rpy_deg\":[90,0,0],\"fixed\":true,\"name\":\"Makara\"}," +
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.04],\"position\":[-0.05,0,0.4],\"mass_g\":1000,\"name\":\"Hafif\"}," +
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.04],\"position\":[0.05,0,0.4],\"mass_g\":1500,\"name\":\"Ağır\"}," +
                "{\"op\":\"add_rope\",\"a\":{\"object\":\"Hafif\",\"at\":[0,0,0.04]},\"b\":{\"object\":\"Ağır\",\"at\":[0,0,0.04]}," +
                "\"wraps\":[{\"object\":\"Makara\",\"at\":[0,0,0.01],\"friction\":0}],\"modulus\":2e11}]}");
            double z0 = (double)Ok("object.get_pose", "{\"id\":\"Ağır\"}")["position"]![2]!;
            Ok("sim.step", "{\"dt\":0.001,\"steps\":300}");
            double z1 = (double)Ok("object.get_pose", "{\"id\":\"Ağır\"}")["position"]![2]!;
            double a = 2 * (z0 - z1) / (0.3 * 0.3), expected = 0.5 * G / 2.5;
            _out.WriteLine($"API: a {a:F4} m/s² (frictionless fixed pulley: {expected:F4})");
            Assert.InRange(a / expected, 0.97, 1.03);
        }

        /// <summary>
        /// [ip-tur] A rope laid round a fixed drum with a whole turn more, from the API: 1 kg against 0.15 kg at μ = 0.25. Over half a turn the capstan's
        /// e^(μπ) = 2.19 is too little and the load runs down at g·(1 − 0.15·2.19)/(1 + 0.15·2.19); with a turn more it is 10.6, and the load hangs.
        /// </summary>
        [Fact]
        public void ATurnMoreRoundTheDrumHoldsTheLoad()
        {
            double Fell(int turns)
            {
                using var s = new ApiSession();
                JsonNode Ok(string method, string json)
                {
                    var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json.Replace('\'', '"') + "}"))!;
                    Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                    return r["result"]!;
                }

                Ok("world.load", "{'example':'empty','firmware':false}");
                Ok("world.edit", "{'ops':[{'op':'add_body','shape':'cylinder','size':[0.1,0.1,0.02],'position':[0,0,1],'rpy_deg':[90,0,0],'fixed':true,'name':'Drum'}," +
                    "{'op':'add_body','shape':'box','size':[0.04,0.04,0.04],'position':[-0.05,0,0.4],'mass_g':150,'name':'Hand'}," +
                    "{'op':'add_body','shape':'box','size':[0.04,0.04,0.04],'position':[0.05,0,0.6],'mass_g':1000,'name':'Load'}," +
                    "{'op':'add_rope','a':{'object':'Hand','at':[0,0,0.04]},'b':{'object':'Load','at':[0,0,0.04]}," +
                    "'wraps':[{'object':'Drum','at':[0,0,0.01],'turns':" + turns + "}],'modulus':2e11}]}");
                double z0 = (double)Ok("object.get_pose", "{'id':'Load'}")["position"]![2]!;
                Ok("sim.step", "{'dt':0.001,'steps':300}");
                return z0 - (double)Ok("object.get_pose", "{'id':'Load'}")["position"]![2]!;
            }

            double hold = 0.15 * Math.Exp(0.25 * Math.PI), runs = 0.5 * G * (1 - hold) / (1 + hold) * 0.3 * 0.3;
            double half = Fell(0), more = Fell(1);
            _out.WriteLine($"half a turn: the load ran {half * 1000:F2} mm down (capstan {runs * 1000:F2}); a turn more: {more * 1000:F3} mm");
            Assert.InRange(half / runs, 0.97, 1.03);
            Assert.InRange(more, -1e-4, 1e-3);
        }
    }
}
