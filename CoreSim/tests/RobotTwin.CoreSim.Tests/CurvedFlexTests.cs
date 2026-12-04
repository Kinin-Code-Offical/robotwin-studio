using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [shell] Curved flexible bodies: a beam along an arc (an arch, a ring's segment, a hook) and a cylindrical panel, their
    /// curve held by their joints' rest turns, against curved-beam theory (the unit-load method over the same centreline).
    /// </summary>
    public class CurvedFlexTests
    {
        private readonly ITestOutputHelper _out;

        public CurvedFlexTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        /// <summary>A steel strip along x, thin in z, clamped at its −x end, curving up (+z) along a quarter circle of radius r.</summary>
        private static (WorldDocument World, WorldObject Strip) Strip(double r, double width, double thickness, int segments)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            double length = Math.PI / 2 * r;
            var strip = w.AddBody("box", length, width, thickness, new WorldPose { Z = 0.5 }, "steel");
            strip.MassKg = StructuralMaterial.For("steel").Density * length * width * thickness;
            strip.IsStatic = true;
            strip.Parameters[WorldPhysics.FlexKey] = "true";
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = segments.ToString(System.Globalization.CultureInfo.InvariantCulture);
            strip.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            strip.Parameters[WorldPhysics.FlexRadiusKey] = r.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (w, strip);
        }

        /// <summary>
        /// The unit-load method over the centreline the physics lays out (straight from the clamp to the root piece's centre,
        /// then the arc): its tip's sag (z) and its move along x under its own weight w (N/m), for a bending stiffness ei.
        /// </summary>
        private static (double Down, double Along) Theory(double length, double straight, double r, double w, double ei)
        {
            const int n = 20000;
            var x = new double[n + 1];
            var z = new double[n + 1];
            for (int k = 0; k <= n; k++)
            {
                double s = length * k / n;
                if (s <= straight)
                {
                    x[k] = s;
                    z[k] = 0;
                }
                else
                {
                    double a = (s - straight) / r;
                    x[k] = straight + r * Math.Sin(a);
                    z[k] = r * (1 - Math.Cos(a));
                }
            }

            // the weight's moment beyond each section: M(s) = w·∫ₛᴸ (x(t) − x(s)) dt, from the tip inward
            double ds = length / n, beyondMass = 0, beyondX = 0, down = 0, along = 0;
            var m = new double[n + 1];
            for (int k = n; k >= 0; k--)
            {
                m[k] = w * (beyondX - x[k] * beyondMass);
                if (k > 0)
                {
                    beyondMass += ds;
                    beyondX += ds * (x[k] + x[k - 1]) / 2;
                }
            }

            for (int k = 0; k <= n; k++)
            {
                double weight = k == 0 || k == n ? 0.5 : 1;
                down += weight * m[k] * (x[n] - x[k]) * ds;    // a unit load down at the tip
                along += weight * m[k] * (z[n] - z[k]) * ds;   // a unit load along x at the tip
            }

            return (down / ei, along / ei);
        }

        /// <summary>
        /// A quarter-circle steel strip (radius 200 mm, 20 × 1 mm) clamped horizontally at its foot, curving up, under its own
        /// weight: its tip sags and leans forward as the unit-load method says over the same centreline (within 5 %), where a
        /// straight strip of the same length would sag far more. Its curve is held at rest: at build its tip is where the arc
        /// puts it.
        /// </summary>
        [Fact]
        public void AQuarterCircleStripSagsAsCurvedBeamTheorySays()
        {
            const double r = 0.2, b = 0.02, h = 0.001;
            const int segments = 24;
            var (w, strip) = Strip(r, b, h, segments);
            var p = WorldPhysics.Build(w, Geometry, null);
            var rest = p.FlexTip(strip.Id)!.Value;
            double length = Math.PI / 2 * r, straight = length / segments / 4;   // the root piece is a half piece: its centre a quarter piece out
            var foot = new Vec3(-length / 2, 0, 0.5 + h / 2);
            double swept = (length - straight) / r;   // the arc runs from the root piece's centre to the tip
            var arcTip = foot + new Vec3(straight + r * Math.Sin(swept), 0, r * (1 - Math.Cos(swept)));
            _out.WriteLine($"at rest the tip is {(rest - arcTip).Length * 1e6:F1} µm from the arc's end ({arcTip.X * 1e3:F2}, {arcTip.Z * 1e3:F2} mm)");
            Assert.True((rest - arcTip).Length < 1e-4, "it is built along its arc");

            var tips = new List<Vec3>();
            for (int i = 1; i <= 3000; i++)
            {
                p.Advance(1e-3, null);
                if (i > 2500) tips.Add(p.FlexTip(strip.Id)!.Value);
            }

            var steel = StructuralMaterial.For("steel");
            double ei = steel.E * steel.ModulusFactor(p.TemperatureOf(strip.Id)) * b * h * h * h / 12, weight = steel.Density * b * h * 9.81;
            var (down, along) = Theory(length, straight, r, weight, ei);
            double sag = rest.Z - tips.Average(t => t.Z), forward = tips.Average(t => t.X) - rest.X;
            double straightSag = weight * Math.Pow(length, 4) / (8 * ei);
            _out.WriteLine($"tip sag {sag * 1e3:F3} mm (theory {down * 1e3:F3}), tip forward {forward * 1e3:F3} mm (theory {along * 1e3:F3}); a straight strip would sag {straightSag * 1e3:F2} mm");
            ValidationRecord.Row("flex.arc-sag", down * 1e3, sag * 1e3, "mm", 3, 1);   // [d21-1b]
            ValidationRecord.Row("flex.arc-forward", along * 1e3, forward * 1e3, "mm", 3, 1);
            Assert.InRange(sag, 0.95 * down, 1.05 * down);
            Assert.InRange(forward, 0.95 * along, 1.05 * along);   // its weight leans the arc forward, as a unit load along +x shows
        }

        /// <summary>
        /// A quarter-cylinder steel panel (radius 200 mm, 200 mm wide, 1 mm) clamped along its foot, curving up, under its own
        /// weight: its free edge moves as the curved strip's theory says, between a beam's stiffness (E·I) and a wide plate's
        /// (D·b, ν's 9 % more), as a flat panel's sag does.
        /// </summary>
        [Fact]
        public void AQuarterCylinderPanelSagsBetweenTheStripAndThePlate()
        {
            const double r = 0.2, b = 0.2, h = 0.001;
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            double length = Math.PI / 2 * r;
            var steel = StructuralMaterial.For("steel");
            var panel = w.AddBody("plate", length, b, h, new WorldPose { Z = 0.5 }, "steel");
            panel.MassKg = steel.Density * length * b * h;
            panel.IsStatic = true;
            panel.Parameters[WorldPhysics.FlexKey] = "true";
            panel.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            panel.Parameters[WorldPhysics.FlexRadiusKey] = r.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var p = WorldPhysics.Build(w, Geometry, null);
            var plate = WorldPhysics.FlexPlateFor(panel, WorldPhysics.FlexSize(panel));
            Assert.NotNull(plate);
            var readings = new List<double>();
            for (int i = 1; i <= 2000; i++)
            {
                p.Advance(1e-3, null);
                if (i > 1500) readings.Add(p.FlexStateOf(panel.Id)!.Value.TipDeflection);
            }

            double ei = steel.E * steel.ModulusFactor(p.TemperatureOf(panel.Id)) * b * h * h * h / 12, weight = steel.Density * b * h * 9.81;
            double straight = plate!.LengthsU[0] / 2;
            var (down, along) = Theory(length, straight, r, weight, ei);
            double beam = Math.Sqrt(down * down + along * along), wide = beam * (1 - steel.Nu * steel.Nu), moved = readings.Average();
            _out.WriteLine($"{plate.Nu + 1} × {plate.Nv + 1} cells: free edge moved {moved * 1e3:F3} mm; strip theory {beam * 1e3:F3} mm (E·I), wide plate {wide * 1e3:F3} mm (D·b)");
            ValidationRecord.Row("flex.panel", wide * 1e3, moved * 1e3, "mm", 3, 1);   // [d21-1b] against the wide plate's D·b
            Assert.InRange(moved, 0.9 * wide, 1.1 * beam);
        }

        /// <summary>A curved body's rest layout, as the app draws it stopped, is where the physics builds its pieces.</summary>
        [Fact]
        public void TheAppDrawsACurvedBodyWhereThePhysicsBuildsIt()
        {
            var (w, strip) = Strip(0.15, 0.02, 0.002, 12);
            var panel = w.AddBody("plate", 0.3, 0.2, 0.001, new WorldPose { X = 1, Z = 0.3 }, "ALÜMİNYUM");
            panel.Parameters[WorldPhysics.FlexKey] = "true";
            panel.Parameters[WorldPhysics.FlexRadiusKey] = "-0.25";
            var p = WorldPhysics.Build(w, Geometry, null);
            foreach (var o in new[] { strip, panel })
            {
                var drawn = WorldPhysics.FlexRestPieces(o)!;
                var built = p.FlexPiecesLocal(o.Id)!;
                Assert.Equal(built.Count, drawn.Count);
                double worst = 0, turned = 0;
                for (int i = 0; i < drawn.Count; i++)
                {
                    worst = Math.Max(worst, (drawn[i].Position - built[i].Position).Length);
                    var d = drawn[i].Orientation.Conjugate * built[i].Orientation;
                    turned = Math.Max(turned, 2 * Math.Acos(Math.Min(1, Math.Abs(d.W))));
                }

                _out.WriteLine($"{o.Name}: {drawn.Count} pieces, drawn within {worst * 1e9:F1} nm and {turned * 1e6:F2} µrad of where they are built");
                Assert.True(worst < 1e-9 && turned < 1e-6);
                Assert.Equal(WorldPhysics.FlexRadius(o), WorldPhysics.FlexCurve(o)!.Value.Radius, 12);   // the bend its pieces are drawn with
            }
        }
    }
}
