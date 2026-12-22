using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kose-sirasi] A face's outline runs in the same order whatever the last bits of its corners: the corner across the
    /// middle from the first lies at π, where atan2 gives +π or −π by its rounding, and the outline began or ended with it.
    /// The corners are a rubber block's bottom as two orders of the same world had it, a step after heat grew it (they differ
    /// only in their last bits); the rim crossings the face kept, and with them whether a cylinder under it lay flat or
    /// tipped over, followed the outline's first corner.
    /// </summary>
    public class FaceOutlineTests
    {
        private static Vec3[] Corners(double x0, double x1, double y0, double y1, double bottom, double top) => new[]
        {
            new Vec3(x0, y0, bottom), new Vec3(x0, y0, top), new Vec3(x0, y1, bottom), new Vec3(x0, y1, top),
            new Vec3(x1, y0, bottom), new Vec3(x1, y0, top), new Vec3(x1, y1, bottom), new Vec3(x1, y1, top),
        };

        [Fact]
        public void AFacesOutlineRunsInOneOrderWhateverItsLastBits()
        {
            var one = Corners(-0.009984562656709417, 0.020614157099437203, -0.021276555409823986, 0.021328398617177637, 0.013932505186836714, 0.032964344177157545);
            var two = Corners(-0.009984562656709465, 0.02061415709943725, -0.021276555409824056, 0.021328398617177707, 0.013932505186836683, 0.03296434417715757);
            var down = new Vec3(0, 0, -1);
            Span<Vec3> a = stackalloc Vec3[48], b = stackalloc Vec3[48];
            int na = PhysicsScene.Outline(one, one.Length, down, -one[0].Z, a, acrossLast: true);
            int nb = PhysicsScene.Outline(two, two.Length, down, -two[0].Z, b, acrossLast: true);
            Assert.Equal(4, na);
            Assert.Equal(4, nb);
            for (int i = 0; i < na; i++)
            {
                // the same corner of the block at each place: within a micrometre, in the same order
                Assert.True((a[i] - b[i]).Length < 1e-6, $"corner {i}: ({a[i].X:R}, {a[i].Y:R}) against ({b[i].X:R}, {b[i].Y:R})");
            }

            // the corner across the middle from the first ends it, as on any other face
            var across = new Vec3(one[6].X, one[6].Y, one[6].Z);
            Assert.True((a[na - 1] - across).Length < 1e-12, "the corner across from the first ends the outline");
        }
    }
}
