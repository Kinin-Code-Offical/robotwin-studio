namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [cift-anahtar] Two indices as one number, for tables of edges and pairs. Packed side by side they make a poor key: .NET folds a long's halves
    /// together, so (a, a + 1) gives the same few values all over a mesh whose neighbours have neighbouring numbers. On an imported part of 194 thousand
    /// triangles 52 thousand edges stood in one bucket, and listing its edges once took 22 seconds. The packed number is multiplied by an odd constant
    /// here, which spreads it and can be undone; a table's order does not change by it, since a Dictionary keeps the order things were put in.
    /// </summary>
    public static class PairKeys
    {
        private const ulong Spread = 0x9E3779B97F4A7C15UL, Back = 0xF1DE83E19937733DUL;   // (each other's inverse modulo 2^64)

        /// <summary>The key of a pair whose order counts (a → b).</summary>
        public static long Way(int a, int b) => unchecked((long)(((ulong)(uint)a << 32 | (uint)b) * Spread));

        /// <summary>The key of a pair whose order does not count; <see cref="Of"/> gives the smaller first.</summary>
        public static long Edge(int a, int b) => a < b ? Way(a, b) : Way(b, a);

        /// <summary>
        /// [cift-ozet] For tables keyed by a pair packed plainly, (long)a &lt;&lt; 32 | b, where the key is read back or sorted and so
        /// must stay as it is: the same spreading for its hash. A long's own hash is its two halves xor-ed, a ^ b, and a mesh's
        /// edges join corners numbered close together: they pile into a few buckets, and the table works by the square of its size.
        /// </summary>
        public static readonly System.Collections.Generic.IEqualityComparer<long> Packed = new PackedKeys();

        private sealed class PackedKeys : System.Collections.Generic.IEqualityComparer<long>
        {
            public bool Equals(long a, long b) => a == b;

            public int GetHashCode(long key) => unchecked((int)(((ulong)key * Spread) >> 32));
        }

        /// <summary>The pair a key was made of.</summary>
        public static (int A, int B) Of(long key)
        {
            ulong packed = unchecked((ulong)key * Back);
            return ((int)(packed >> 32), unchecked((int)(uint)packed));
        }
    }
}
