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
            ValidationRecord.Gather("aero.plate-model", iStar, 2, (Pitch: Math.Max(-r.MinPitch, r.MaxPitch) * 180 / Math.PI, Turns: Math.Abs(r.Turned) / (2 * Math.PI)), v =>   // [d21-1b]
                ValidationRecord.Cells("aero.plate-model", ValidationRecord.Cell.Of("çırpınır / takla atar", "flutters / tumbles"),
                    ValidationRecord.Text("±{0}° / 4 s'de {1} tur", "±{0}° / {1} turns in 4 s", ValidationRecord.Num(v[0].Pitch, "0"), ValidationRecord.Num(v[1].Turns, "0")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—")));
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
            {
                // [d21-1b] the validation page's rows
                (string, string) N(double x) => ValidationRecord.Num(x, "0.0");
                (string, string) P(double x) => ValidationRecord.Num(x, "+0");
                if (!tumbles)
                    ValidationRecord.Cells("aero.plate-flutter", ValidationRecord.Text("{0} / {1} cm/s, {2} rad/s", "{0} / {1} cm/s, {2} rad/s", N(vx * 100), N(-vy * 100), N(w)),
                        ValidationRecord.Text("{0} / {1} cm/s, {2} rad/s", "{0} / {1} cm/s, {2} rad/s", N(r.Vx * 100), N(-r.Vy * 100), N(r.W)), ValidationRecord.Cell.Of("—"),
                        ValidationRecord.Text("{0} % / {1} %, {2} %", "{0} % / {1} %, {2} %", P((r.Vx / vx - 1) * 100), P((r.Vy / vy - 1) * 100), P((r.W / w - 1) * 100)));
                else
                    ValidationRecord.Cells("aero.plate-tumble", ValidationRecord.Text("{0} cm/s, {1} rad/s", "{0} cm/s, {1} rad/s", N(vx * 100), N(w)),
                        ValidationRecord.Text(Math.Abs(r.Turned) > 8 * Math.PI ? "takla; {0} cm/s, {1} rad/s" : "takla atmaz; {0} cm/s, {1} rad/s", Math.Abs(r.Turned) > 8 * Math.PI ? "tumbles; {0} cm/s, {1} rad/s" : "no tumbling; {0} cm/s, {1} rad/s", N(r.Vx * 100), N(r.W)),
                        ValidationRecord.Cell.Of("—"), ValidationRecord.Text("{0} %, {1} %", "{0} %, {1} %", P((r.Vx / vx - 1) * 100), P((r.W / w - 1) * 100)));
            }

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
            Assert.Single(p.Scene.Sheets);   // it bends: a lattice of pieces flying as one sheet
            var body = p.SheetFrameOf(sheet.Id)!;
            var pieces = p.Scene.Sheets[0].Pieces;
            var start = body.Position;
            double landed = double.NaN, maxTilt = 0, maxSide = 0, maxDown = 0, blow = 0;
            var log = new System.Text.StringBuilder();
            for (int i = 1; i <= 6000; i++)
            {
                p.Advance(1e-3, null);
                p.SheetFrameOf(sheet.Id);   // its mean frame now
                blow = Math.Max(blow, pieces.Sum(x => x.PeakImpactForce));
                var up = body.Orientation.Rotate(new Vec3(0, 0, 1));
                maxTilt = Math.Max(maxTilt, Math.Acos(Math.Min(1, Math.Abs(up.Z))) * 180 / Math.PI);
                maxSide = Math.Max(maxSide, new Vec3(body.Velocity.X, body.Velocity.Y, 0).Length);
                maxDown = Math.Max(maxDown, -body.Velocity.Z);
                if (i % 100 == 0) log.Append($" {i / 1000.0:F1}s z{body.Position.Z:F2} x{body.Position.X - start.X:F2} y{body.Position.Y - start.Y:F2} tilt{Math.Acos(Math.Min(1, Math.Abs(up.Z))) * 180 / Math.PI:F0};");
                if (double.IsNaN(landed) && body.Position.Z < start.Z - 1.45) landed = i * 1e-3;
            }

            double travel = new Vec3(body.Position.X - start.X, body.Position.Y - start.Y, 0).Length;
            double terminal = Math.Sqrt(2 * body.Mass * 9.81 / (1.2 * PlateAero.BroadsideDrag(0.297 / 0.210) * 0.297 * 0.210));
            _out.WriteLine($"landed after {landed:F2} s (broadside terminal {terminal:F2} m/s: {1.5 / terminal:F2} s), {travel:F2} m away; tilt up to {maxTilt:F0}°, sideways up to {maxSide:F2} m/s, down up to {maxDown:F2} m/s; largest blow {blow / (body.Mass * 9.81):F1} weights");
            _out.WriteLine(log.ToString());
            Assert.True(maxTilt > 12, "the air rocks it past the 8° it was let go at");
            Assert.True(blow < 15 * body.Mass * 9.81, "it lands on its air and bends: no blow reported");
            ValidationRecord.Cells("aero.a4", ValidationRecord.Text("≥ {0} s", "≥ {0} s", ValidationRecord.Num(1.5 / terminal, "0.00")),   // [d21-1b]
                ValidationRecord.Text("{0} s; {1}°'ye kadar sallanır", "{0} s; rocks by up to {1}°", ValidationRecord.Num(landed, "0.00"), ValidationRecord.Num(maxTilt, "0")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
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

        /// <summary>The paper-drop template's sheet, made rigid, let go at height <paramref name="z"/> (its middle) and the given tilt.</summary>
        private static (RobotTwin.CoreSim.Sandbox.WorldPhysics P, SceneBody Body, PlateAero Plate) Sheet(double z, double pitch, double roll)
        {
            var w = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("kagit-dusurme", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
            var sheet = w.Objects.Single();
            sheet.Parameters.Remove(RobotTwin.CoreSim.Sandbox.WorldPhysics.FlexKey);
            sheet.Pose = new RobotTwin.CoreSim.Sandbox.WorldPose { X = sheet.Pose.X, Y = sheet.Pose.Y, Z = z, Pitch = pitch, Roll = roll };
            var p = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            return (p, p.Scene.FindBody(sheet.Id)!, p.PlateOf(sheet.Id)!);
        }

        /// <summary>∫φ over an a × b face, ∇²φ = −1 and φ = 0 on its edges: 64ab/π⁶·Σ 1/(m²n²(m²/a² + n²/b²)) over odd m, n.</summary>
        private static double FilmIntegral(double a, double b)
        {
            double sum = 0;
            for (int m = 1; m < 400; m += 2)
                for (int n = 1; n < 400; n += 2)
                    sum += 1.0 / ((double)m * m * n * n * (m * m / (a * a) + n * n / (b * b)));
            return 64 * a * b / Math.Pow(Math.PI, 6) * sum;
        }

        /// <summary>
        /// [d20-1] A sheet falling flat lands on the air it squeezes out from under it: the rigid floor stopped it within a
        /// step (an impact of 153 times its weight in the paper drop's report); its cushion now pushes a few times its weight at
        /// most, and over its last half millimetre it sinks as Stefan's thin film lets it, W·h³/(12μ·∫φ), ∫φ the rectangle's
        /// own series (0.565 of an endless strip's a·b³/12 for A4).
        /// </summary>
        [Fact]
        public void AFlatSheetLandsOnTheAirItSqueezesOut()
        {
            var (p, body, plate) = Sheet(0.4, 0, 0);
            double weight = body.Mass * 9.81, rho = p.Scene.AirDensity, mu = rho * 1.5e-5;
            double integral = FilmIntegral(0.297, 0.210), peak = 0, landed = double.NaN, sink = double.NaN, stefan = double.NaN, before = 0;
            for (int i = 1; i <= 3000; i++)
            {
                p.Advance(1e-3, null);
                peak = Math.Max(peak, plate.Last.Cushion.Length);
                if (double.IsNaN(landed) && body.Position.Z < 0.01) { landed = i * 1e-3; before = -body.Velocity.Z; }
                double gap = plate.Last.Gap;
                if (double.IsNaN(sink) && gap < 5e-4)
                {
                    double h = gap + plate.Waviness;
                    sink = -body.Velocity.Z;
                    stefan = weight * h * h * h / (12 * mu * integral);
                }
            }

            _out.WriteLine($"∫φ {integral:E4} m⁴ (the face's {plate.FilmIntegral:E4}), {12 * integral / (0.297 * Math.Pow(0.210, 3)):F3} of a strip's");
            _out.WriteLine($"1 cm above the floor after {landed:F3} s at {before * 1000:F0} mm/s; cushion up to {peak:F3} N ({peak / weight:F1} weights)");
            _out.WriteLine($"half a millimetre up it sinks at {sink * 1000:F3} mm/s, Stefan's {stefan * 1000:F3} mm/s; impact {body.PeakImpactForce:F3} N; z {body.Position.Z * 1000:F2} mm");
            Assert.InRange(plate.FilmIntegral / integral, 0.98, 1.02);   // the film's grid, 24 cells along its longer side
            Assert.InRange(sink / stefan, 0.95, 1.05);
            Assert.InRange(peak / weight, 2, 15);
            Assert.True(before < 0.6, "the cushion has slowed it before its last centimetre");
            Assert.True(body.PeakImpactForce < 15 * weight, "no blow reported");
            Assert.InRange(body.Position.Z, 0, 1e-3);
            Assert.True(body.Velocity.Length < 1e-3, "it lies on the floor");
        }

        /// <summary>
        /// [d20-1] A sheet let go flat just above the floor while sliding skates on its air: the film carries its weight while
        /// the air sheared under it, μ·u/h, barely slows it, so it glides far further than without air, where the floor's
        /// friction stops it within a hand's width.
        /// </summary>
        [Fact]
        public void ASheetSkatesOnItsAirCushion()
        {
            double Slide(bool air, out double speed)
            {
                var (p, body, _) = Sheet(0.003, 0, 0);
                if (!air) p.Scene.AirDensity = 0;
                body.Velocity = new Vec3(1, 0, 0);
                double x0 = body.Position.X;
                speed = double.NaN;
                for (int i = 1; i <= 4000; i++)
                {
                    p.Advance(1e-3, null);
                    if (i == 300) speed = body.Velocity.X;
                }

                Assert.True(body.Velocity.Length < 0.01, "it comes to rest");
                return body.Position.X - x0;
            }

            double skated = Slide(true, out double after), rubbed = Slide(false, out _);
            _out.WriteLine($"on its air it slides {skated:F2} m (1 m/s → {after:F2} m/s after 0.3 s); without air {rubbed:F2} m");
            Assert.True(after > 0.85, "the film holds it off the floor and barely slows it");
            Assert.True(rubbed < 0.2, "without air the floor's friction stops it");
            Assert.True(skated > 3 * rubbed, "it skates");
        }
        /// <summary>
        /// [d20-1] Tipped 10°, the sheet rocks to 58° and meets the floor with a corner while its middle is 13 cm up. Rigid, it
        /// stopped there within a step, 210 times its weight; as paper it bends there (its pieces' blows judged against the
        /// whole sheet's weight), the blow a tenth of that, and it lies flat on the floor after.
        /// </summary>
        [Fact]
        public void AFlexibleSheetGivesWayWhereItsCornerMeetsTheFloor()
        {
            double Blow(bool flexible, out double flatBy)
            {
                var w = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build("kagit-dusurme", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
                var sheet = w.Objects.Single();
                sheet.Pose.Pitch = 10;
                if (!flexible) sheet.Parameters.Remove(RobotTwin.CoreSim.Sandbox.WorldPhysics.FlexKey);
                var p = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
                var bodies = p.Scene.Bodies.Where(b => ReferenceEquals(b.Tag, sheet) || b.Id == sheet.Id).ToList();
                double blow = 0;
                flatBy = double.NaN;
                for (int i = 1; i <= 4500; i++)
                {
                    p.Advance(1e-3, null);
                    blow = Math.Max(blow, bodies.Sum(b => b.PeakImpactForce));
                    var pose = p.PoseOf(sheet.Id)!.Value;
                    if (double.IsNaN(flatBy) && pose.Position.Z < 0.002 && pose.Orientation.Rotate(Vec3.UnitZ).Z > 0.999) flatBy = i * 1e-3;
                }

                return blow / (sheet.MassKg!.Value * 9.81);
            }

            double rigid = Blow(false, out _), paper = Blow(true, out double flat);
            _out.WriteLine($"largest blow: rigid {rigid:F0} weights, bending {paper:F1} weights; flat on the floor by {flat:F2} s");
            Assert.True(rigid > 100, "a rigid sheet's corner stops at once");
            Assert.True(paper < rigid / 5, "paper bends where its corner meets the floor");
            Assert.InRange(flat, 1.6, 4.0);   // (how it slides out its last air is chaos: 2.2 to 3.2 s for a ten-thousandth of a degree)
        }
    }
}
