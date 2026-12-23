using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yanki-konisi] An HC-SR04 hears the nearest surface that faces it within its beam. Judged by closed forms: a wall's echo
    /// comes from the foot of its perpendicular, a pole of radius a gives √(a/(d + a)) of a wall's echo, a ball a/(d + a).
    /// The sensor looks along −X.
    /// </summary>
    public class SonarBeamTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static (Vec3 From, Vec3 To, double Range) Read(WorldPose at, Action<WorldDocument> build, double seconds = 0.02)
        {
            var w = new WorldDocument();
            var sonar = w.AddComponent(Lib, "hc-sr04", at);
            sonar.IsStatic = true;
            build(w);
            using var r = new WorldRunner(w);
            r.Step(seconds);
            return r.Physics!.SonarBeam(sonar.Id)!.Value;
        }

        private static readonly WorldPose Ahead = new WorldPose { Z = 1.5 };
        private static readonly Vec3 Eye = Read(Ahead, _ => { }).From;

        /// <summary>The farthest it hears what gives <paramref name="part"/> of a wall's echo, <paramref name="offDeg"/> off its axis.</summary>
        private static double Farthest(Func<double, double> part, double offDeg = 0)
        {
            const double loss = 1.32;   // dB/m at 40 kHz, 20 °C and half humidity (ISO 9613-1)
            double Echo(double d, double off) => Math.Pow(10, -(2 * loss * d + 12 * Math.Pow(off / 27.5, 2)) / 20) / (2 * d);
            double lo = 0.05, hi = 6;
            for (int k = 0; k < 50; k++)
            {
                double mid = (lo + hi) / 2;
                if (Echo(mid, offDeg) * part(mid) > Echo(4, 0)) lo = mid;
                else hi = mid;
            }

            return lo;
        }

        [Theory]
        [InlineData("wall", 0.0, 0)]
        [InlineData("wall", 0.0, 20)]
        [InlineData("wall", 0.0, 35)]
        [InlineData("pole", 0.02, 0)]
        [InlineData("pole", 0.1, 0)]
        [InlineData("ball", 0.05, 0)]
        [InlineData("ball", 0.3, 0)]
        public void WhatIsTooSmallOrLeansTooFarIsNotHeard(string what, double size, double leanDeg)
        {
            double a = size / 2;
            double far = Farthest(d => what == "pole" ? Math.Sqrt(a / (d + a)) : what == "ball" ? a / (d + a) : 1, leanDeg);
            double At(double d) => Read(Ahead, w =>
            {
                var turned = Quat.FromAxisAngle(Vec3.UnitZ, leanDeg * Math.PI / 180).Rotate(new Vec3(-(d + 0.01), 0, 0));
                var o = what switch
                {
                    "wall" => w.AddBody("box", 0.02, 20, 10, new WorldPose { X = Eye.X + turned.X, Y = Eye.Y + turned.Y, Z = Eye.Z - 5, Yaw = leanDeg }),
                    "pole" => w.AddBody("cylinder", size, size, 6, new WorldPose { X = Eye.X - d - a, Y = Eye.Y, Z = Eye.Z - 3 }),
                    _ => w.AddBody("sphere", size, size, size, new WorldPose { X = Eye.X - d - a, Y = Eye.Y, Z = Eye.Z - a })
                };
                o.IsStatic = true;
            }).Range;

            double near = 0.93 * far;
            Assert.Equal(near, At(near), 3);
            Assert.True(double.IsPositiveInfinity(At(1.08 * far)), what + ": heard past " + far + " m");
        }

        /// <summary>A leaning wall is read at the foot of its perpendicular, not along the axis (1 m ahead at 25°, 94 mm more).</summary>
        [Fact]
        public void ALeaningWallIsReadAtItsPerpendicular()
        {
            var rnd = new Random(1);
            for (int k = 0; k < 12; k++)
            {
                double d = 0.1 + 1.6 * rnd.NextDouble(), yaw = 50 * rnd.NextDouble() - 25, pitch = 30 * rnd.NextDouble() - 15;
                var turn = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitY, pitch * Math.PI / 180);
                var middle = Eye + turn.Rotate(new Vec3(-(d + 0.01), 0, 0));
                var foot = middle - turn.Rotate(new Vec3(0, 0, 1.3));   // a body stands on its foot
                var (from, to, range) = Read(Ahead, w => w.AddBody("box", 0.02, 3, 2.6, new WorldPose { X = foot.X, Y = foot.Y, Z = foot.Z, Yaw = yaw, Pitch = pitch }).IsStatic = true);
                Assert.True(Math.Abs(range - d) < 1e-4, d + " m at " + yaw + "°, " + pitch + "°: " + range);
                Assert.True((to - from - turn.Rotate(new Vec3(-d, 0, 0))).Length < 1e-3);
            }
        }

        [Fact]
        public void ThePoleBesideTheAxisIsHeardAndTheFloorAheadIsNot()
        {
            foreach (double off in new[] { 0.0, 5, 10, 15 })
            {
                double x = 0.5 * Math.Cos(off * Math.PI / 180), y = 0.5 * Math.Sin(off * Math.PI / 180);
                double r = Read(Ahead, w => w.AddBody("cylinder", 0.04, 0.04, 3, new WorldPose { X = Eye.X - x, Y = Eye.Y + y }).IsStatic = true).Range;
                Assert.Equal(0.48, r, 3);
            }

            // on a robot, 3 cm over a bare floor: the floor lies within the beam's width and sends its sound away
            Assert.True(double.IsPositiveInfinity(Read(new WorldPose { Z = 0.02 }, _ => { }).Range));
        }

        private static readonly WorldPose Down = new WorldPose { Z = 0.5, Pitch = -90 };

        /// <summary>Water is what a level sensor over a tank measures: its bottom was read through the water.</summary>
        [Fact]
        public void WaterAndClothSendTheSoundBack()
        {
            double z = Read(Down, _ => { }).From.Z;
            var pool = Read(Down, w =>
            {
                var o = w.AddBody("box", 1, 1, 0.2, new WorldPose());
                o.IsStatic = true;
                o.Parameters["water"] = "true";
            });
            Assert.Equal(z - 0.2, pool.Range, 4);

            const double wall = 0.003, bottom = 0.004, across = 0.12;
            double level = bottom + 0.11 * 0.11 * 0.06 / Math.Pow(across - 2 * wall, 2);   // what was poured in, in the glass's own bore
            var glass = Read(Down, w =>
            {
                var g = w.AddBody("cylinder", across, across, 0.1, new WorldPose());
                g.IsStatic = true;
                g.Parameters["tube.wall"] = "0.003";
                g.Parameters["tube.bottom"] = "0.004";
                w.AddBody("cylinder", 0.11, 0.11, 0.06, new WorldPose { Z = 0.0045 }).Parameters["liquid"] = "water";
            }, 0.3);
            Assert.InRange(z - glass.Range, level - 0.003, level + 0.003);   // half its particles' spacing

            var sheet = Read(Down, w => w.AddBody("box", 0.5, 0.5, 0.001, new WorldPose { Z = 0.3 }).Parameters["cloth"] = "true", 0.005);
            Assert.InRange(sheet.Range, z - 0.302, z - 0.298);
        }

        /// <summary>Between two looks round, what it hears is followed: a thing coming at it, then another passing in front.</summary>
        [Fact]
        public void WhatMovesIsFollowed()
        {
            var w = new WorldDocument();
            var sonar = w.AddComponent(Lib, "hc-sr04", Ahead);
            sonar.IsStatic = true;
            WorldObject Moving(double x, double y, string velocity)
            {
                var o = w.AddBody("box", 0.1, 0.4, 0.4, new WorldPose { X = Eye.X - x - 0.05, Y = Eye.Y + y, Z = Eye.Z - 0.2 });
                o.Parameters["rb.kinematic"] = "true";
                o.Parameters["rb.kinvel"] = velocity;
                return o;
            }

            Moving(1.0, 0, "0.5,0,0");
            Moving(0.3, 1.5, "0,-1,0");   // crosses 0.3 m ahead between 1.2 and 1.8 s
            using var r = new WorldRunner(w);
            r.Step(0.01);
            for (int k = 1; k <= 16; k++)
            {
                r.Step(0.1);
                double t = 0.01 + 0.1 * k, coming = 1.0 - 0.5 * t, aside = Math.Abs(1.5 - t);
                if (aside > 0.15 && aside < 0.6) continue;   // its edge is in the beam and is heard as it comes
                double want = aside < 0.6 ? Math.Min(0.3, coming) : coming;
                Assert.InRange(r.Physics!.SonarBeam(sonar.Id)!.Value.Range, want - 0.004, want + 0.004);   // it is asked every 5 ms: 2.5 mm of its way
            }
        }
    }
}
