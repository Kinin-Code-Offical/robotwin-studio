using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Points and turns as the keys of a table: a flat face's points share a coordinate, and the default for a struct hashed by the first number alone.</summary>
    public class VectorKeyTests
    {
        [Fact]
        public void PointsOnAFlatFaceAreToldApart()
        {
            var grid = Enumerable.Range(0, 4096).Select(i => (I: i % 64, J: i / 64)).ToArray();
            void Apart<T>(Func<(int I, int J), T> of) where T : struct, IEquatable<T>
            {
                var all = grid.Select(of).ToArray();
                int hashes = all.Select(v => v.GetHashCode()).Distinct().Count(), buckets = all.Select(v => (v.GetHashCode() & 0x7FFFFFFF) % 4099).Distinct().Count();
                Assert.True(hashes > 4090, $"{typeof(T).Name}: {hashes} hashes for 4096 values");
                Assert.InRange(buckets, 2300, 4096);   // (random ones fill 63 %)
                var table = new Dictionary<T, int>();
                for (int i = 0; i < all.Length; i++) table[all[i]] = i;
                Assert.Equal(4096, table.Count);
                for (int i = 0; i < all.Length; i++) Assert.Equal(i, table[of(grid[i])]);
            }

            Apart(g => new Vec3(0.003, g.I * 1e-3, g.J * 1e-3));
            Apart(g => new Vec3(g.I * 1e-3, 0, g.J * 1e-3));
            Apart(g => new Vec2(g.I * 1e-3, g.J * 1e-3));
            Apart(g => new Quat(1, 0, g.I * 1e-3, g.J * 1e-3));
        }

        [Fact]
        public void EqualIsAsItWas()
        {
            Assert.Equal(new Vec3(0.0, 1, 2), new Vec3(-0.0, 1, 2));
            Assert.Equal(new Vec3(0.0, 1, 2).GetHashCode(), new Vec3(-0.0, 1, 2).GetHashCode());
            Assert.Equal(new Vec3(double.NaN, 1, 2), new Vec3(double.NaN, 1, 2));
            Assert.NotEqual(new Vec3(1, 2, 3), new Vec3(1, 2, 3.0000000001));
            Assert.NotEqual(new Quat(1, 0, 0, 0), new Quat(-1, 0, 0, 0));   // the same turn, not the same numbers
            Assert.False(new Vec3(1, 2, 3).Equals((object)new Vec2(1, 2)));
            Assert.True(((object)new Vec2(1, 2)).Equals(new Vec2(1, 2)));
        }
    }
}
