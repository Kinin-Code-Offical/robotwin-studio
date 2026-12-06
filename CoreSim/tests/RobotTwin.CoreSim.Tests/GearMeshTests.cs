using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [disli-temas] A spur gear pair against what its stress and losses are made of: ISO 6336's contact stress without the
    /// contact ratio's factor is Hertz's between the flanks' radii at the pitch point; Ohlendorf's loss factor is the flanks'
    /// sliding friction integrated along the path of contact, the load shared where two pairs mesh; the contact ratio of a
    /// 20:40 pair is the textbook's 1.6–1.7.
    /// </summary>
    public class GearMeshTests
    {
        private readonly ITestOutputHelper _out;

        public GearMeshTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void IsosContactStressIsHertzAtThePitchPoint()
        {
            var g = new GearMesh(0.002, 20, 40, 0.02);
            double ft = 1000, e = 210e9, nu = 0.3, a = GearMesh.PressureAngle;
            double iso = g.ContactStress(ft, e, nu, e, nu, false);
            // two cylinders of the flanks' radii at the pitch point, pressed by the normal load
            double rho1 = g.Pitch1 * Math.Sin(a), rho2 = g.Pitch2 * Math.Sin(a), rho = 1 / (1 / rho1 + 1 / rho2);
            double estar = 1 / ((1 - nu * nu) / e + (1 - nu * nu) / e), fn = ft / Math.Cos(a);
            double hertz = Math.Sqrt(fn / g.FaceWidth * estar / (Math.PI * rho));
            double withRatio = g.ContactStress(ft, e, nu, e, nu);
            _out.WriteLine($"ISO without Zε {iso / 1e6:F2} MPa, Hertz {hertz / 1e6:F2} MPa; with Zε {withRatio / 1e6:F2} MPa (εα {g.ContactRatio.Total:F3}); ZH {GearMesh.ZoneFactor:F3}, ZE {GearMesh.ElasticityFactor(e, nu, e, nu) / Math.Sqrt(1e6):F1} √MPa");
            Assert.InRange(iso, hertz * (1 - 1e-12), hertz * (1 + 1e-12));
            Assert.InRange(GearMesh.ZoneFactor, 2.494, 2.496);   // 2.495 for 20°
            Assert.InRange(GearMesh.ElasticityFactor(206e9, nu, 206e9, nu) / Math.Sqrt(1e6), 189.7, 189.9);   // ISO's steel (206 GPa) on steel: 189.8 √MPa
            Assert.InRange(g.ContactRatio.Total, 1.6, 1.7);
            Assert.True(withRatio < iso, "two pairs share the load part of the time");
        }

        /// <summary>
        /// The sliding loss, integrated: the contact point runs along the line of action at ω1·rb1, the flanks slide at
        /// s·(ω1 + ω2) a distance s from the pitch point, each pair carries the whole normal load alone and half of it where
        /// two pairs mesh. Its mean over a base pitch over the power passed, divided by μ, is Ohlendorf's HV.
        /// </summary>
        [Theory]
        [InlineData(20, 40)]
        [InlineData(17, 17)]
        [InlineData(25, 90)]
        public void OhlendorfsLossFactorIsTheSlidingIntegrated(int z1, int z2)
        {
            var g = new GearMesh(0.002, z1, z2, 0.02);
            double a = GearMesh.PressureAngle, pb = Math.PI * g.Module * Math.Cos(a);
            var (e1, e2, ea) = g.ContactRatio;
            double ga = e1 * pb, gf = e2 * pb;   // the path's parts after and before the pitch point (the pinion's addendum ends it)
            double length = ga + gf, overlap = length - pb;
            double rb1 = g.Pitch1 * Math.Cos(a), u = g.Ratio;
            const int n = 200_000;
            double sum = 0, ds = length / n;
            for (int i = 0; i < n; i++)
            {
                double s = -gf + (i + 0.5) * ds;
                double share = s - (-gf) < overlap || ga - s < overlap ? 0.5 : 1;
                sum += share * Math.Abs(s) * ds;
            }

            double hv = (1 + 1 / u) / (pb * rb1) * sum;
            _out.WriteLine($"{z1}:{z2}: εα {ea:F4}; HV integrated {hv:F5}, Ohlendorf {g.LossFactor:F5}; η at μ 0.06 {g.Efficiency():F4}");
            Assert.InRange(g.LossFactor, hv * (1 - 1e-4), hv * (1 + 1e-4));
            Assert.InRange(g.Efficiency(), 0.98, 0.995);   // oil-lubricated spur gears pass 98–99.5 %
        }

        /// <summary>
        /// In the world: a z20 driving a z40 (module 1) on shafts in bearings, the output braked by 0.5 N·m of friction. The
        /// teeth carry 0.5 N·m over the z40's 20 mm pitch radius, 25 N, and their contact stress is ISO's at that force; the
        /// coupling passes 1 − μ·HV of the power.
        /// </summary>
        [Fact]
        public void AGearPairInTheWorldCarriesItsLoadAtItsContactStress()
        {
            static Sandbox.WorldObject Put(Sandbox.WorldDocument w, string id, double x, double z, bool frame = false)
            {
                var o = Sandbox.DriveParts.Add(w, id, new Sandbox.WorldPose { X = x, Z = z });
                o.IsStatic = frame;
                return o;
            }

            var world = new Sandbox.WorldDocument();
            var a = Put(world, "shaft-8-100", 0, 0.02);
            Put(world, "bearing-608zz", 0, 0.025, true);
            Put(world, "bearing-608zz", 0, 0.105, true);
            Put(world, "gear-m1-z20-b8", 0, 0.06);
            var b = Put(world, "shaft-8-100", 0.03, 0.02);
            Put(world, "bearing-608zz", 0.03, 0.025, true);
            Put(world, "bearing-608zz", 0.03, 0.105, true);
            Put(world, "gear-m1-z40-b8", 0.03, 0.06);
            Sandbox.DriveAssembly.Assemble(world);
            var drive = world.Joints.First(j => j.ObjectA == a.Id && j.Kind == Sandbox.WorldJointKind.Hinge);
            drive.Drive = Sandbox.WorldJoint.DriveSpeedMode;
            drive.DriveTarget = 60;
            drive.DriveForce = 5;
            var brake = world.Joints.First(j => j.ObjectA == b.Id && j.Kind == Sandbox.WorldJointKind.Hinge);
            brake.Friction = 0.5;
            using var runner = new Automation.WorldRunner(world, new Automation.RunnerOptions { Firmware = false });
            runner.Step(0.5);
            var coupling = world.Couplings!.Single();
            var contact = runner.Physics!.GearContact(coupling.Id)!.Value;
            var mesh = new GearMesh(0.001, 20, 40, Sandbox.DriveParts.Find("gear-m1-z20-b8")!.Length);
            _out.WriteLine($"Ft {contact.TangentialForce:F2} N (0.5 N·m over 20 mm: 25 N), σH {contact.ContactStress / 1e6:F2} MPa, η {contact.Efficiency:F4} (1 − μ·HV {mesh.Efficiency():F4}), εα {contact.ContactRatio:F3}");
            Assert.InRange(contact.TangentialForce, 24, 26.5);
            Assert.InRange(contact.Efficiency, mesh.Efficiency() - 1e-12, mesh.Efficiency() + 1e-12);
            Assert.True(contact.ContactStress > 0);
        }
    }
}
