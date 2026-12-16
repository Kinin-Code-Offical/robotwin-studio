using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cift-anahtar] The pair keys of edge tables: undone to the pair they were made of, and spread however near the numbers stand.</summary>
    public class PairKeysTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(0, 1)]
        [InlineData(7, 3)]
        [InlineData(97092, 97093)]
        [InlineData(int.MaxValue, 12)]
        [InlineData(5, int.MaxValue)]
        [InlineData(-3, 4)]
        public void AKeyGivesItsPairBack(int a, int b)
        {
            Assert.Equal((a, b), PairKeys.Of(PairKeys.Way(a, b)));
            Assert.Equal(PairKeys.Edge(a, b), PairKeys.Edge(b, a));
            Assert.Equal((Math.Min(a, b), Math.Max(a, b)), PairKeys.Of(PairKeys.Edge(a, b)));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(97)]
        [InlineData(500)]
        public void NeighbouringNumbersDoNotShareABucket(int apart)
        {
            // (packed side by side, the hundred thousand pairs of neighbours fell on 17 values)
            var full = new Dictionary<int, int>();
            for (int i = 0; i < 100_000; i++)
            {
                int bucket = (int)((uint)PairKeys.Edge(i, i + apart).GetHashCode() % 130_363);
                full[bucket] = full.GetValueOrDefault(bucket) + 1;
            }

            Assert.True(full.Values.Max() <= 12, $"{full.Values.Max()} pairs in one bucket");
            Assert.True(full.Count > 60_000, $"{full.Count} buckets used");
        }

        [Fact]
        public void EveryEdgeOfAMeshIsFoundByItsKey()
        {
            var m = PrimitiveBuilder.Box(60, 40, 30);
            m = MeshSubdivided(m, 3);
            foreach (var (key, faces) in m.EdgeFaces())
            {
                var (a, b) = PolyMesh.EdgeOf(key);
                Assert.Equal(2, faces.Count);
                Assert.All(faces, f => Assert.Contains(a, m.Faces[f]));
                Assert.All(faces, f => Assert.Contains(b, m.Faces[f]));
            }
        }

        private static PolyMesh MeshSubdivided(PolyMesh m, int times)
        {
            for (int i = 0; i < times; i++) MeshEdit.Subdivide(m, null);
            return m;
        }
    }
}
