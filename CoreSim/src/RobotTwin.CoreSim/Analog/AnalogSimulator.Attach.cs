using System;
using System.Linq;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [alet-api] An instrument put on a circuit that is running: a scope's probe, a multimeter's leads. It adds no unknown of its own
    /// (a conductance and a current between nodes there are), so the solution and its history stay as they stand; the circuit goes on
    /// as after any other sudden change. A circuit solved in parts takes it into the part of the node it is put on; where it reaches
    /// into a second one, the two are joined as they are for a switch that closes between them.
    /// </summary>
    public sealed partial class AnalogSimulator
    {
        /// <summary>Puts <paramref name="device"/> on the circuit, between two steps; <paramref name="node"/>: a node it touches.</summary>
        public void Attach(AnalogDevice device, int node)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            if (node < 0 || node > _nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            int nodes = _circuit.NodeCount, devices = _circuit.Devices.Count;
            _circuit.Add(device);
            device.Setup(_circuit);
            device.Pack();
            if (device.BranchCount > 0 || _circuit.NodeCount != nodes || _circuit.Devices.Count != devices + 1)
            {
                _circuit.Remove(device);
                throw new ArgumentException($"'{device.Id}' has unknowns of its own: it must be in the circuit before it is started.", nameof(device));
            }

            device.BranchBase = -1;
            device.Reset();
            _devices = _devices.Append(device).ToArray();
            _family = _family.Append(-1).ToArray();
            if (_parts != null) _devicePart = _devicePart.Append(node > 0 ? _owner[node - 1] : 0).ToArray();
            _recording?.DevicesChanged(-1);
            DevicesChanged();
        }

        /// <summary>Takes off a device <see cref="Attach"/> put on; false when it is not on the circuit.</summary>
        public bool Detach(AnalogDevice device)
        {
            int at = Array.IndexOf(_devices, device);
            if (at < 0) return false;
            if (device.BranchCount > 0 || _family[at] >= 0 || _family.Contains(at)) throw new ArgumentException($"'{device.Id}' is not an attached device.", nameof(device));
            _circuit.Remove(device);
            _devices = _devices.Where((_, i) => i != at).ToArray();
            _family = _family.Where((_, i) => i != at).Select(f => f > at ? f - 1 : f).ToArray();
            if (_parts != null) _devicePart = _devicePart.Where((_, i) => i != at).ToArray();
            _recording?.DevicesChanged(at);
            _signals.Clear();   // what it reported goes with it
            _signalKeys.Clear();
            for (int n = 1; n <= _nodeCount; n++) _netSlots[n] = _signals.Slot("NET:" + _circuit.NodeNames[n]);
            _unpublished = true;
            DevicesChanged();
            return true;
        }

        /// <summary>The parts made again for the devices there are now (what they keep per device is theirs alone), each going on from where it stands.</summary>
        private void DevicesChanged()
        {
            SettleDamped();
            var whole = new Part
            {
                Unknowns = _whole.Unknowns,
                NodeCount = _whole.NodeCount,
                Devices = _devices,
                Mna = _whole.Mna,
                Scratch = _whole.Scratch,
                HasNonlinear = _devices.Any(d => d.IsNonlinear),
                Stamp = _whole.Stamp,
                Accept = _whole.Accept,
                Stats = _whole.Stats,
                Events = _whole.Events,
                FloatingReported = _whole.FloatingReported
            };
            whole.CopyPace(_whole);
            whole.HCruise = _whole.HCruise;
            _whole = whole;
            if (_parts != null)
            {
                var old = _parts;
                _parts = BuildParts(_owner, _devicePart, old.Length);
                for (int i = 0; i < old.Length; i++)
                {
                    _parts[i].CopyPace(old[i]);
                    _parts[i].FloatingReported = old[i].FloatingReported;
                }
            }

            // [bos-uc] a board's pin that was alone may have a probe on it now, or be alone again: the next steps find out
            foreach (var d in _devices)
                if (d is Devices.DigitalPin pin) pin.Alone = false;
            AssignObservers();
            NotifyDiscontinuity();
        }
    }
}
