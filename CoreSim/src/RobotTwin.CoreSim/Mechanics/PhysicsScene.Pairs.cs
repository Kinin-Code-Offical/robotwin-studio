using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [surtunme-ayrinti] A world's own contact pairs: their static and kinetic friction and Stribeck curve, over the
    /// material table's (<see cref="Materials.Pair(int, int)"/>) for that pair only.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private readonly Dictionary<(int, int), ContactProperties> _pairs = new Dictionary<(int, int), ContactProperties>();

        /// <summary>Sets a pair of materials' contact (both ways).</summary>
        public void SetPair(string a, string b, ContactProperties props)
        {
            int ia = Materials.IndexOf(a), ib = Materials.IndexOf(b);
            _pairs[(ia, ib)] = props;
            _pairs[(ib, ia)] = props;
        }

        public void ClearPairs() => _pairs.Clear();

        /// <summary>A pair's contact: the world's own, else the material table's.</summary>
        public ContactProperties PairOf(int a, int b) => _pairs.Count > 0 && _pairs.TryGetValue((a, b), out var p) ? p : Materials.Pair(a, b);
    }
}
