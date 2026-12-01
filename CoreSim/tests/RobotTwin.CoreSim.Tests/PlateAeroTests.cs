using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-1] A thin plate falling free in a fluid (Mechanics/PlateAero.cs) against Andersen, Pesavento and Wang (J. Fluid
    /// Mech. 541, 2005): their quasi-steady model with its own coefficients flutters at I* = 1.1 and tumbles at I* = 1.4
    /// (2005b, figure 3); with the coefficients fitted to their experiment the aluminium plates falling in water flutter and
    /// tumble at the measured mean speeds (2005a, table 1).
    /// </summary>
    public class PlateAeroTests
    {
        private readonly ITestOutputHelper _out;

        public PlateAeroTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>A plate falling in a fluid of density ρ, chord along x, span along y, released at θ₀ to the horizontal.</summary>
        private static (PhysicsScene Scene, SceneBody Body, PlateAero Plate) Drop(double chord, double thickness, double span, double rhoFluid, double mass, double pitchInertia, double theta0)
        {
            var scene = new PhysicsScene { AirDensity = rhoFluid, GroundEnabled = false };
            var body = new SceneBody("plate")
            {
                Shape = CollisionShape.Box(new Vec3(chord, span, thickness)),
                Mass = mass,
                Inertia = new Vec3(mass * (span * span + thickness * thickness) / 12, pitchInertia, mass * (span * span + chord * chord) / 12),
                Position = new Vec3(0, 0, 10),
                Orientation = Quat.FromAxisAngle(new Vec3(0, 1, 0), -theta0)
            };
            var plate = new PlateAero(2, chord, span, thickness);
            body.Plate = plate;
            scene.AddBody(body);
            return (scene, body, plate);
        }

        /// <summary>Mean horizontal speed, mean vertical speed and mean |ω| over [from, to] s, and how far it turned (rad).</summary>
        private static (double Vx, double Vy, double W, double Turned, double MinPitch, double MaxPitch) Fly(PhysicsScene scene, SceneBody body, double dt, double from, double to)
        {
            double sx = 0, sy = 0, sw = 0, turned = 0, min = double.MaxValue, max = double.MinValue;
            int n = 0;
            for (double t = 0; t < to; t += dt)
            {
                scene.Step(dt);
                if (t < from) continue;
                sx += Math.Abs(body.Velocity.X);
                sy += body.Velocity.Z;
                sw += Math.Abs(body.AngularVelocity.Y);
                turned += body.AngularVelocity.Y * dt;
                var x = body.Orientation.Rotate(new Vec3(1, 0, 0));
                double pitch = Math.Atan2(x.Z, x.X);
                min = Math.Min(min, pitch);
                max = Math.Max(max, pitch);
                n++;
            }

            return (sx / n, sy / n, sw / n, turned, min, max);
        }

        /// <summary>
        /// The 2005b model itself, as its card of elliptical section (m = π·ρs·a·b, I = m·(a² + b²)/4, the fluid π·a·b·span it
        /// displaces) in the limit of an endless strip, with its coefficients C_T 1.2, C_R π, A 1.4, B 1.0, μ₁ = μ₂ = 0.2:
        /// it flutters at I* = ρs·b/(ρf·a) = 1.1 and tumbles at 1.4, as its figure 3 shows (the transition at 1.219).
        /// </summary>
        [Theory]
        [InlineData(1.1, false)]
        [InlineData(1.4, true)]
        public void ThePublishedModelFluttersAndTumblesAsItsPaperShows(double iStar, bool tumbles)
        {
            const double a = 0.005, b = a / 20, span = 1.0, rhoF = 1000;
            double rhoS = iStar * rhoF * a / b;
            double mass = Math.PI * rhoS * a * b * span, pitch = mass * (a * a + b * b) / 4;
            var (scene, body, plate) = Drop(2 * a, 2 * b, span, rhoF, mass, pitch, 0.3);
            plate.FiniteSpan = false;
            plate.LiftTranslation = 1.2;
            plate.LiftRotation = Math.PI;
            plate.DragEdge = 1.4 - 1.0;
            plate.DragBroadside = 1.4 + 1.0;
            plate.Mu1 = plate.Mu2 = 0.2;
            plate.Volume = Math.PI * a * b * span;
            double u = Math.Sqrt((rhoS / rhoF - 1) * 9.81 * b);   // the paper's velocity scale
            var r = Fly(scene, body, 2e-4, 2, 6);
            _out.WriteLine($"I* {iStar}: U {u:F3} m/s; mean |vx| {r.Vx / u:F3} U, vy {r.Vy / u:F3} U, |ω| {r.W * a / u:F3} U/a; turned {r.Turned / (2 * Math.PI):F2} turns, pitch {r.MinPitch * 180 / Math.PI:F0}…{r.MaxPitch * 180 / Math.PI:F0}°");
            if (tumbles) Assert.True(Math.Abs(r.Turned) > 4 * Math.PI, "it tumbles: turn after turn");
            else
            {
                Assert.True(Math.Abs(r.Turned) < Math.PI, "it flutters: it rocks to and fro and never turns over");
                Assert.True(r.MaxPitch - r.MinPitch > 0.5, "and rocks widely");
            }
        }

        /// <summary>
        /// Aluminium plates 19 cm long falling in water (2005a, table 1), released as the experiment did: 0.81 mm thick and 14
        /// times as wide, released 15° from flat, flutters at a mean 19.8 cm/s sideways, 9.0 cm/s down and |ω| 6.8 rad/s; 8
        /// times as wide, released at 60°, tumbles at 15.9 cm/s sideways, 11.5 cm/s down and 14.5 rad/s. The fluttering plate
        /// is within 12 % on its speeds (21.1 cm/s sideways, 8.0 down) and turns a third faster (9.2 rad/s): its damping torque
        /// is the face's pressure alone. The tumbling plate tumbles, 12.1 cm/s sideways and 26 rad/s; how fast it sinks is
        /// not the measured 11.5 cm/s (4.1): near the transition the model has more than one tumbling motion, and which it
        /// keeps hangs on its rotational lift (with that lift 6 % lower it sank at 10.3 cm/s). Released at 15° it rocks and
        /// turns over at times.
        /// </summary>
        [Theory]
        [InlineData(14, 15, false, 0.198, -0.090, 6.8)]
        [InlineData(8, 60, true, 0.159, -0.115, 14.5)]
        public void AluminiumPlatesInWaterFlutterAndTumbleAsMeasured(double widthOverThickness, double releaseDeg, bool tumbles, double vx, double vy, double w)
        {
            const double h = 0.00081, span = 0.19, rhoS = 2700, rhoF = 997;
            double chord = h * widthOverThickness, mass = rhoS * chord * h * span;
            var (scene, body, _) = Drop(chord, h, span, rhoF, mass, mass * (chord * chord + h * h) / 12, releaseDeg * Math.PI / 180);
            var r = Fly(scene, body, 2e-4, 3, 10);
            _out.WriteLine($"β 1/{widthOverThickness}: mean |vx| {r.Vx * 100:F1} cm/s (measured {vx * 100:F1}), vy {r.Vy * 100:F1} cm/s ({vy * 100:F1}), |ω| {r.W:F1} rad/s ({w:F1}); turned {r.Turned / (2 * Math.PI):F2} turns, pitch {r.MinPitch * 180 / Math.PI:F0}…{r.MaxPitch * 180 / Math.PI:F0}°");
            if (tumbles) Assert.True(Math.Abs(r.Turned) > 8 * Math.PI, "it tumbles: turn after turn");
            else Assert.True(Math.Abs(r.Turned) < Math.PI && r.MaxPitch - r.MinPitch > 1, "it flutters: it rocks widely and never turns over");
            if (tumbles)
            {
                Assert.InRange(r.Vx, 0.7 * vx, 1.3 * vx);
                Assert.InRange(r.W, w, 2 * w);
                Assert.True(r.Vy < 0, "and sinks");
            }
            else
            {
                Assert.InRange(r.Vx, 0.8 * vx, 1.2 * vx);
                Assert.InRange(r.Vy, 1.2 * vy, 0.8 * vy);
                Assert.InRange(r.W, 0.8 * w, 1.6 * w);
            }
        }
    

        /// <summary>
        /// [d20-1] The A4 sheet of the "kagit-dusurme" world (80 g/m², let go 1.5 m above the floor tipped 8° and 4°) takes the
        /// falling-plate model: the air rocks it well past how it was let go, it comes down slower than a sheet falling flat at
        /// its terminal speed (√(2mg/(ρ·C_D·A)), C_D 1.19 for its aspect ratio: 1.05 m/s, 1.43 s), and once down it lies on the
        /// floor: it neither sinks into it nor creeps, its whole weight on it (the air it carries only while it flies).
        /// </summary>
        [Fact]
        public void AnA4SheetFallsRockingAndLiesOnTheFloor()
        {
            var w = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("kagit-dusurme", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
            var sheet = w.Objects.Single();
            var p = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            var plate = p.PlateOf(sheet.Id);
            Assert.NotNull(plate);
            var body = p.Scene.FindBody(sheet.Id)!;
            var start = body.Position;
            double landed = double.NaN, maxTilt = 0, maxSide = 0, maxDown = 0;
            var log = new System.Text.StringBuilder();
            for (int i = 1; i <= 6000; i++)
            {
                p.Advance(1e-3, null);
                var up = body.Orientation.Rotate(new Vec3(0, 0, 1));
                maxTilt = Math.Max(maxTilt, Math.Acos(Math.Min(1, Math.Abs(up.Z))) * 180 / Math.PI);
                maxSide = Math.Max(maxSide, new Vec3(body.Velocity.X, body.Velocity.Y, 0).Length);
                maxDown = Math.Max(maxDown, -body.Velocity.Z);
                if (i % 100 == 0) log.Append($" {i / 1000.0:F1}s z{body.Position.Z:F2} x{body.Position.X - start.X:F2} y{body.Position.Y - start.Y:F2} tilt{Math.Acos(Math.Min(1, Math.Abs(up.Z))) * 180 / Math.PI:F0};");
                if (double.IsNaN(landed) && body.Position.Z < start.Z - 1.45) landed = i * 1e-3;
            }

            double travel = new Vec3(body.Position.X - start.X, body.Position.Y - start.Y, 0).Length;
            double terminal = Math.Sqrt(2 * body.Mass * 9.81 / (1.2 * PlateAero.BroadsideDrag(0.297 / 0.210) * 0.297 * 0.210));
            _out.WriteLine($"landed after {landed:F2} s (broadside terminal {terminal:F2} m/s: {1.5 / terminal:F2} s), {travel:F2} m away; tilt up to {maxTilt:F0}°, sideways up to {maxSide:F2} m/s, down up to {maxDown:F2} m/s");
            _out.WriteLine(log.ToString());
            Assert.True(maxTilt > 12, "the air rocks it past the 8° it was let go at");
            Assert.InRange(landed, 1.5 / terminal, 3.0);
            Assert.True(body.Velocity.Length < 0.01 && body.AngularVelocity.Length < 0.1, "it lies still on the floor");
            Assert.InRange(body.Position.Z, -0.002, 0.003);
        }

        /// <summary>
        /// [d20-1] A render of the paper drop records the sheet's air channel by channel: while it falls its drag carries
        /// about its weight (it falls near its terminal speed) at a steep angle of attack (it falls nearly flat), and once it lies
        /// on the floor the air does nothing.
        /// </summary>
        [Fact]
        public void ARenderRecordsTheSheetsAir()
        {
            var w = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("kagit-dusurme", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
            var sheet = w.Objects.Single();
            Assert.True(RobotTwin.CoreSim.Sandbox.WorldPhysics.IsFreePlate(w, sheet));
            var s = new RobotTwin.CoreSim.Analysis.AnalysisSettings
            {
                Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 2.5, OutputRate = 100,
                Accuracy = RobotTwin.CoreSim.Analysis.AccuracyPreset.Fast, Firmware = false
            };
            var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, s);
            var drag = r.Channels.Find("aero/" + sheet.Id + "/plate-drag")!;
            var alpha = r.Channels.Find("aero/" + sheet.Id + "/plate-alpha")!;
            var z = r.Channels.Find("pose/" + sheet.Id + "/pz")!;
            foreach (var key in new[] { "lift", "torque", "circulation" }) Assert.NotNull(r.Channels.Find("aero/" + sheet.Id + "/plate-" + key));
            double weight = sheet.MassKg!.Value * 9.81, peak = 0, steep = 0;
            int falling = 0, last = drag.Count - 1;
            for (int i = 0; i < drag.Count; i++)
            {
                if (r.Channels.Time(i) < 0.8 || z[i] < 0.2) continue;   // past its first fall, before it lands
                peak = Math.Max(peak, drag[i]);
                steep += alpha[i];
                falling++;
            }

            steep /= Math.Max(1, falling);
            _out.WriteLine($"falling: peak drag {peak * 1000:F1} mN (weight {weight * 1000:F1} mN), mean angle of attack {steep:F0}°; at the end drag {drag[last] * 1000:F2} mN, z {z[last] * 1000:F1} mm");
            Assert.True(falling > 20);
            Assert.InRange(peak, 0.7 * weight, 1.5 * weight);
            Assert.True(steep > 60, "it falls nearly flat, the air coming at its face");
            Assert.True(drag[last] < 0.01 * weight, "lying on the floor, the air does nothing");
        }
    }
}
