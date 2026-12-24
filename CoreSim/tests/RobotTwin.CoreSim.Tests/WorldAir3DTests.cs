using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d3-8] Parts in their own 3D air, both ways (Sandbox/WorldPhysics.Air3D.cs). A cube held in a wind is pushed by
    /// ½ρv²·Cd·A (Cd 1.05, Hoerner); a light cube falling face-down in still air is slowed by the air it pushes until its
    /// drag holds its weight, at the terminal speed that drag gives; a clamped rubber strip in an updraft is lifted by the
    /// air's force on each of its pieces, by what beam theory gives for that force.
    /// </summary>
    [Collection("Lbm3D")]   // [per-takim] the flow solvers one after another, each with the whole work team, beside the other tests
    public class WorldAir3DTests
    {
        private readonly ITestOutputHelper _out;

        public WorldAir3DTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        [Fact]
        public void AStillCubeInAWindIsPushedDownwind()
        {
            var w = new WorldDocument();
            w.Environment.WindZ = 3;
            var cube = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose { Z = 2 }, "PLA");
            cube.IsStatic = true;
            cube.Parameters[WorldPhysics.Air3DKey] = "1";
            cube.Parameters[WorldPhysics.Air3DSpeedKey] = "5";
            var p = WorldPhysics.Build(w, Geometry, null);
            double fz = 0;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);
                if (i >= 200) fz += p.AirForce(cube.Id)!.Value.Force.Z / 200;
            }

            var air = p.AirForce(cube.Id)!.Value;
            double rho = p.Scene.AirDensity > 0 ? p.Scene.AirDensity : 1.204, expect = 0.5 * rho * 9 * 1.05 * 0.06 * 0.06;
            _out.WriteLine($"wind 3 m/s up: mean air force {fz:0.0000} N up (½ρv²·Cd·A {expect:0.0000} N), {air.Steps} steps, {air.Cells} cells");
            ValidationRecord.Cells("air3d.wind", new ValidationRecord.Cell(expect, "0.0000", "N"), new ValidationRecord.Cell(fz, "0.0000", "N"),   // [d21-1b]
                new ValidationRecord.Cell((fz / expect - 1) * 100, "+0.0", "", true));
            Assert.InRange(fz / expect, 0.7, 1.3);
        }

        /// <summary>
        /// [hava-cerceve] A cube going through still air is pushed as one standing in the same wind, on coarse cells and on fine ones: its box goes
        /// with it and solves the air as it meets it. (With its walls crossing the cells it took 0.82 of the wind's push on 10 cells, half on 16.)
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Theory]
        [InlineData(96)]
        [InlineData(160)]
        public void GoingThroughTheAirIsStandingInTheWind(int cells)
        {
            double Push(bool goes)
            {
                var w = new WorldDocument();
                w.Environment.Gravity = 0;
                var o = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose { Z = 1 }, "ÇELİK");
                o.MassKg = 2;
                o.Parameters[WorldPhysics.Air3DKey] = "1";
                o.Parameters[WorldPhysics.Air3DCellsKey] = cells.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (goes) o.Parameters["launch"] = "3";
                else
                {
                    o.IsStatic = true;
                    w.Environment.WindX = -3;
                }

                var p = WorldPhysics.Build(w, Geometry, null);
                double f = 0;
                for (int i = 0; i < 160; i++)
                {
                    p.Advance(1e-3, null);
                    if (i >= 80) f -= p.AirForce(o.Id)!.Value.Force.X / 80;
                }

                return f;
            }

            double stands = Push(false), goes = Push(true);
            _out.WriteLine($"{cells} cells: standing in the wind {stands * 1000:F2} mN, going through still air {goes * 1000:F2} mN");
            if (cells == 160)
                ValidationRecord.Cells("air3d.moving", new ValidationRecord.Cell(stands * 1000, "0.0", "mN"), new ValidationRecord.Cell(goes * 1000, "0.0", "mN"),
                    new ValidationRecord.Cell((goes / stands - 1) * 100, "+0", "", true));
            Assert.InRange(goes / stands, 0.94, 1.06);
        }

        /// <summary>[hava-kutusu] A world that sets one of the two keeps the part's cells: one that asked for 40 cells has the box of four it had.</summary>
        [Theory]
        [InlineData(null, null, 10, 128)]
        [InlineData("4", null, 4, 51)]
        [InlineData(null, "40", 4, 40)]
        [InlineData(null, "300", 10, 300)]
        [InlineData("2", "48", 2, 48)]
        public void TheBoxAndItsCellsGoTogether(string? box, string? cells, double across, int along)
        {
            var p = new System.Collections.Generic.Dictionary<string, string>();
            if (box != null) p[WorldPhysics.Air3DBoxKey] = box;
            if (cells != null) p[WorldPhysics.Air3DCellsKey] = cells;
            Assert.Equal((across, along), WorldPhysics.Air3DSizes(p));
        }

        /// <summary>
        /// [hava-kutusu] A ball in the wind, in the box as it comes: a box of four of its sizes left the air too little room, and it took two thirds more than it
        /// does (Cd 0.47 at that Reynolds number). Boxes in one another give it room; what is left is the cells' size.
        /// </summary>
        [Trait("Speed", "Slow")]
        [Fact]
        public void ABallInTheWindHasRoomRoundIt()
        {
            var w = new WorldDocument();
            w.Environment.WindX = 5;
            var ball = w.AddBody("sphere", 0.1, 0.1, 0.1, new WorldPose { Z = 2 }, "PLA");
            ball.IsStatic = true;
            ball.Parameters[WorldPhysics.Air3DKey] = "1";
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-0.05, -0.05, 0), Max = new Vec3(0.05, 0.05, 0.1), MassKg = 0.05, Shape = "sphere" }, null);
            var push = Vec3.Zero;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);
                if (i >= 160) push += p.AirForce(ball.Id)!.Value.Force / 240;
            }

            double by = 0.5 * p.Scene.AirDensity * 25 * Math.PI * 0.05 * 0.05, side = Math.Sqrt(push.Y * push.Y + push.Z * push.Z);
            _out.WriteLine($"drag {push.X * 1000:0.0} mN, Cd {push.X / by:0.000} (0.47), sideways {side / by:0.000}");
            ValidationRecord.Cells("air3d.ball", new ValidationRecord.Cell(0.47 * by * 1000, "0.0", "mN"), new ValidationRecord.Cell(push.X * 1000, "0.0", "mN"),
                new ValidationRecord.Cell((push.X / by / 0.47 - 1) * 100, "+0", "", true));
            Assert.InRange(push.X / by, 0.4, 0.66);
        }

        [Fact]
        public void ALightCubeFallsAtTheTerminalSpeedItsDragGives()
        {
            const double a = 0.06, m = 0.002, cd = 1.05;
            var w = new WorldDocument();
            var cube = w.AddBody("box", a, a, a, new WorldPose { Z = 6 }, "PLA");
            cube.MassKg = m;
            cube.Parameters["rb.lockrot"] = "xyz";   // face-down all the way: a tumbling cube's drag is another
            cube.Parameters[WorldPhysics.Air3DKey] = "1";
            cube.Parameters[WorldPhysics.Air3DSpeedKey] = "5";
            var p = WorldPhysics.Build(w, Geometry, null);
            double vz = 0, fz = 0;
            for (int i = 0; i < 1200; i++)
            {
                p.Advance(1e-3, null);
                vz = p.Scene.Bodies[0].Velocity.Z;
                if (i >= 1000) fz += p.AirForce(cube.Id)!.Value.Force.Z / 200;
            }

            var body = p.Scene.Bodies[0];
            double rho = p.Scene.AirDensity > 0 ? p.Scene.AirDensity : 1.204;
            double terminal = Math.Sqrt(2 * m * 9.81 / (rho * cd * a * a));
            var air = p.AirForce(cube.Id);
            _out.WriteLine($"after 1.2 s: falling {-body.Velocity.Z:0.000} m/s (terminal from Cd 1.05: {terminal:0.000} m/s, {100 * (-body.Velocity.Z / terminal - 1):+0.0;-0.0} %), mean air force {fz:0.0000} N (weight {m * 9.81:0.0000} N), {air?.Steps} air steps, {air?.Cells} cells");
            Assert.True(air is { Steps: > 1000 });
            ValidationRecord.Cells("air3d.fall", new ValidationRecord.Cell(terminal, "0.000", "m/s"), new ValidationRecord.Cell(-vz, "0.000", "m/s"),   // [d21-1b]
                new ValidationRecord.Cell((-vz / terminal - 1) * 100, "+0.0", "", true));
            ValidationRecord.Cells("air3d.fall-force", new ValidationRecord.Cell(m * 9.81, "0.0000", "N"), new ValidationRecord.Cell(fz, "0.0000", "N"),
                new ValidationRecord.Cell((fz / (m * 9.81) - 1) * 100, "+0", "", true));
            Assert.InRange(-vz / terminal, 0.90, 1.20);   // a coarse cube drags up to a fifth too little: it falls up to a tenth too fast
            Assert.InRange(fz / (m * 9.81), 0.8, 1.2);   // at terminal speed the air holds its weight
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void AnUpdraftLiftsAClampedRubberStripAsBeamTheorySays()
        {
            const double L = 0.2, B = 0.04, H = 0.012;
            var rubber = StructuralMaterial.For("KAUÇUK");
            double ei = rubber.E * B * H * H * H / 12;
            (double Tip, double Lift) Run(bool updraft)
            {
                var w = new WorldDocument();
                if (updraft) w.Environment.WindZ = 10;
                var strip = w.AddBody("box", L, B, H, new WorldPose { Z = 1 }, "KAUÇUK");
                strip.MassKg = rubber.Density * L * B * H;
                strip.IsStatic = true;   // clamped at its −x end
                strip.Parameters[WorldPhysics.FlexKey] = "true";
                strip.Parameters[WorldPhysics.FlexDampingKey] = "0.2";
                strip.Parameters[WorldPhysics.Air3DKey] = "1";
                strip.Parameters[WorldPhysics.Air3DBoxKey] = "2";
                strip.Parameters[WorldPhysics.Air3DCellsKey] = "48";
                strip.Parameters[WorldPhysics.Air3DSpeedKey] = "12";
                var p = WorldPhysics.Build(w, Geometry, null);
                double z0 = p.FlexTip(strip.Id)!.Value.Z;
                for (int i = 0; i < 800; i++) p.Advance(1e-3, null);
                var af = p.AirForce(strip.Id);
                return (p.FlexTip(strip.Id)!.Value.Z - z0, af?.Force.Z ?? 0);
            }

            var still = Run(false);
            var wind = Run(true);
            double rise = wind.Tip - still.Tip, beam = wind.Lift / L * Math.Pow(L, 4) / (8 * ei);
            _out.WriteLine($"tip in still air {1000 * still.Tip:0.00} mm, in a 10 m/s updraft {1000 * wind.Tip:0.00} mm: lifted {1000 * rise:0.00} mm by {wind.Lift:0.000} N of air (uniform load on the cantilever: {1000 * beam:0.00} mm)");
            Assert.True(wind.Lift > 0.1, "the updraft does not push the strip");
            Assert.True(rise > 0, "the updraft does not lift the strip");
            ValidationRecord.Cells("air3d.strip", new ValidationRecord.Cell(beam * 1000, "0.00", "mm"), new ValidationRecord.Cell(rise * 1000, "0.00", "mm"),   // [d21-1b]
                new ValidationRecord.Cell((rise / beam - 1) * 100, "+0.0", "", true));
            Assert.InRange(rise / beam, 0.6, 1.4);   // the load is not uniform: the clamp shelters its root, the tip's edges catch more
        }
    }
}
