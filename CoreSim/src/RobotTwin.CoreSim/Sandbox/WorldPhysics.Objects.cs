using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-ortak-nesne] The world's objects as shared physical records (<see cref="PhysicalObject"/>), made once the heat
    /// network is built: each one's temperature its node's, its structural material its node's. Read, never copied.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, PhysicalObject> _objects = new Dictionary<string, PhysicalObject>(StringComparer.OrdinalIgnoreCase);

        private void BuildObjects()
        {
            _objects.Clear();
            foreach (var it in _items.Values)
            {
                string id = it.Object.Id;
                _objects[id] = new PhysicalObject(it.Object, it.Body, () => _thermal.TryGetValue(id, out var n) ? n.T : _ambient,
                    () => _thermal.TryGetValue(id, out var n) ? n.Material : null);
            }
        }

        /// <summary>[hf-ortak-nesne] A world object's shared physical record; null for one the physics does not hold.</summary>
        public PhysicalObject? ObjectOf(string objectId) => _objects.TryGetValue(objectId, out var o) ? o : null;

        /// <summary>[hf-ortak-nesne] Every object's shared physical record.</summary>
        public IReadOnlyCollection<PhysicalObject> PhysicalObjects => _objects.Values;
    }
}
