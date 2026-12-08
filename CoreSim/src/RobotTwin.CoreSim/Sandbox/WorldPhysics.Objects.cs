using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-ortak-nesne] The world's objects as shared physical records (<see cref="PhysicalObject"/>), made once the heat
    /// network is built: each one's temperature and phase its node's, its structural material its node's, its deformation its
    /// flexible solver's, its magnetisation its magnet's or winding's, its current its circuit devices'. Read, never copied.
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
                var item = it;
                IReadOnlyList<AnalogDevice> devices = _circuit?.ComponentRef(id) is { } r ? _circuit.Compiled.DevicesOf(r) : Array.Empty<AnalogDevice>();
                _objects[id] = new PhysicalObject(it.Object, it.Body, () => _thermal.TryGetValue(id, out var n) ? n.T : _ambient,
                    () => _thermal.TryGetValue(id, out var n) ? n.Material : null)
                {
                    PhaseOf = () => MaterialStateOf(id),
                    DeformationOf = () => FlexStateOf(id),
                    MagnetisationOf = () => _magnets?.FirstOrDefault(m => m.Item == item) is { } m ? Sheet(m) : 0,
                    DevicesOf = () => devices
                };
            }
        }

        /// <summary>[hf-ortak-nesne] A world object's shared physical record; null for one the physics does not hold.</summary>
        public PhysicalObject? ObjectOf(string objectId) => _objects.TryGetValue(objectId, out var o) ? o : null;

        /// <summary>[hf-ortak-nesne] Every object's shared physical record.</summary>
        public IReadOnlyCollection<PhysicalObject> PhysicalObjects => _objects.Values;
    }
}
