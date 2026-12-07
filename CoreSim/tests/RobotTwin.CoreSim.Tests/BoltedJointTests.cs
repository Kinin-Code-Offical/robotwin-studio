using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [on-yuk] An M3 8.8 screw and nut: VDI 2230's torque and preload, the screw's and the clamped part's limits, Shigley's
    /// stiffnesses, the preload's change with temperature, and a screwed joint in the world: printed parts crush under the
    /// nut long before the screw yields.
    /// </summary>
    public class BoltedJointTests
    {
        private readonly ITestOutputHelper _out;

        public BoltedJointTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheTorqueAndThePreloadAreVdi2230s()
        {
            var b = new BoltedJoint();
            double k = 0.16 * 0.5e-3 + 0.58 * 2.675e-3 * 0.12 + (4.6e-3 + 3.4e-3) / 4 * 0.12;
            Assert.Equal(1000 * k, b.TorqueFor(1000), 15);
            double d0 = (2.675e-3 + 2.387e-3) / 2, tor = 1.5 * 2.675e-3 / d0 * (0.5e-3 / (Math.PI * 2.675e-3) + 1.155 * 0.12);
            Assert.Equal(5.03e-6 * 0.9 * 640e6 / Math.Sqrt(1 + 3 * tor * tor), b.ScrewLimit, 6);
            _out.WriteLine($"M3 8.8, μ 0.12: F_M,zul {b.ScrewLimit:0} N at {b.TorqueFor(b.ScrewLimit):0.000} N·m; steel parts bear {b.BearingLimit:0} N");
            Assert.InRange(b.ScrewLimit, 2400, 2700);   // VDI 2230's tables give M3 8.8 about 2.3–2.6 kN at μ 0.12
            Assert.InRange(b.TorqueFor(b.ScrewLimit), 1.1, 1.4);   // and 1.1–1.3 N·m
            Assert.Equal(Math.Min(b.ScrewLimit, b.BearingLimit), b.PreloadFor(5), 9);   // past it the screw yields or the S235 under the nut does (its yield: VDI's limiting pressure is higher, this is the safe side)
        }

        [Fact]
        public void TheStiffnessesAreShigleysAndTheHeatMovesThePreload()
        {
            var steel = new BoltedJoint();
            double kb = 5.03e-6 * 205e9 / 6e-3, km = 0.5774 * Math.PI * 200e9 * 3e-3 / (2 * Math.Log(5 * (0.5774 * 6e-3 + 1.5e-3) / (0.5774 * 6e-3 + 7.5e-3)));
            Assert.Equal(kb, steel.ScrewStiffness, 3);
            Assert.Equal(km, steel.PartStiffness, 3);
            Assert.Equal(kb / (kb + km), steel.JointConstant, 12);
            Assert.InRange(steel.JointConstant, 0.1, 0.4);   // the parts are the stiffer spring
            Assert.Equal(1000 / (1 - steel.JointConstant), steel.SeparatingLoad(1000), 9);

            var pla = new BoltedJoint { PartModulus = 3.5e9, PartYield = 50e6, PartAlpha = 68e-6 };
            double change = pla.ThermalChange(30);
            Assert.Equal((68e-6 - 11.5e-6) * 30 * 6e-3 * pla.ScrewStiffness * pla.PartStiffness / (pla.ScrewStiffness + pla.PartStiffness), change, 9);
            _out.WriteLine($"PLA 6 mm: k_b {pla.ScrewStiffness / 1e6:0.0} N/µm, k_m {pla.PartStiffness / 1e6:0.00} N/µm, +30 K: {change:+0.0} N, the nut crushes it at {pla.BearingLimit:0} N");
            Assert.True(change > 0 && pla.ThermalChange(-30) < 0);   // the plastic grows more than the steel: warm tighter, cold looser
            Assert.Equal(50e6 * Math.PI / 4 * (4.6e-3 * 4.6e-3 - 3.4e-3 * 3.4e-3), pla.BearingLimit, 9);
        }

        [Fact]
        public void APrintedJointIsHeldAsFarAsItsPlasticBears()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string args = "{}")
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("circuit.new");
            Ok("assembly.open");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"plate\",\"size\":[0.1,0.1,0.004],\"name\":\"Alt\",\"material\":\"PLA\",\"fixed\":true},"
                             + "{\"op\":\"add_body\",\"shape\":\"plate\",\"size\":[0.05,0.05,0.003],\"name\":\"Üst\",\"material\":\"PLA\",\"position\":[0,0,0.0035]},"
                             + "{\"op\":\"join\",\"a\":\"Üst\",\"b\":\"Alt\",\"fastening\":\"vida-somun\"}]}");
            Ok("sim.step", "{\"dt\":0.01,\"steps\":10}");
            var bolt = Ok("world.life")["bolts"]![0]!;
            _out.WriteLine(bolt.ToJsonString());
            double crush = 50e6 * Math.PI / 4 * (4.6e-3 * 4.6e-3 - 3.4e-3 * 3.4e-3);
            Assert.Equal(2, (int)bolt["screws"]!);
            Assert.Equal(crush, (double)bolt["assembly_preload_n"]!, 3);
            Assert.Equal(crush * 2 * 0.2, (double)bolt["slip_n"]!, 3);

            var calc = Ok("assembly.bolt", "{\"grip_mm\":7,\"part_material\":\"PLA\",\"delta_t\":-40}");
            _out.WriteLine(calc.ToJsonString());
            Assert.True((double)calc["preload_n"]! < crush);   // 40 K colder: the plastic shrank from the screw
            Assert.True((double)calc["thermal_change_n"]! < 0);
        }

        /// <summary>
        /// [on-yuk] The force through a screwed joint split along and across its screws (VDI 2230): a shear slips it at μ·n·F_V as
        /// before; a pull along the screws does not slip it but takes (1 − Φ) of itself off their clamp, so the joint holds less
        /// shear, nothing once the pull reaches the separating load n·F_V/(1 − Φ), where it opens.
        /// </summary>
        [Fact]
        public void APullAlongTheScrewsOpensTheJointAndAShearAcrossThemSlipsIt()
        {
            var bolt = new BoltedJoint { Grip = 0.006, PartModulus = 3.5e9, PartYield = 50e6, PartAlpha = 68e-6 };
            var life = new BoltLife("J", "A", "B", bolt, 2, bolt.TorqueFor(300), 20, null!, null, Mechanics.Vec3.UnitZ);
            double fv = life.Preload, phi = bolt.JointConstant;
            Assert.InRange(fv, 299, 301);

            life.Add(20, new Mechanics.Vec3(50, 0, 0), Mechanics.Vec3.UnitZ);   // across the screws
            Assert.Equal((50.0, 0.0), (life.Shear, life.Axial));
            Assert.Equal(2 * bolt.FaceFriction * fv, life.HoldingShear, 9);
            Assert.Equal(life.SlipLoad, life.HoldingShear, 9);

            double pull = 1.5 * life.SlipLoad;   // along them: more than the old check (all of it shear) would have let slip
            life.Add(20, new Mechanics.Vec3(0, 0, pull), Mechanics.Vec3.UnitZ);
            Assert.Equal((0.0, pull), (life.Shear, life.Axial));
            Assert.True(life.Shear < life.HoldingShear, "a pull does not slip the joint");
            Assert.True(pull < life.SeparatingLoad, "nor open it yet");
            Assert.Equal(2 * bolt.FaceFriction * (fv - (1 - phi) * pull / 2), life.HoldingShear, 9);

            life.Add(20, new Mechanics.Vec3(0, 0, life.SeparatingLoad), Mechanics.Vec3.UnitZ);
            Assert.Equal(2 * fv / (1 - phi), life.Axial, 6);
            Assert.InRange(life.HoldingShear, 0, 1e-9);   // open: the faces hold nothing
            _out.WriteLine($"F_V {fv:0.0} N, Φ {phi:0.000}: slip load {life.SlipLoad:0.0} N, separating load {life.SeparatingLoad:0.0} N");
        }
    }
}
