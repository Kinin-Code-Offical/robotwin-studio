using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [kirilma-kart] A node taken in two while the circuit runs: a board breaks, and the copper of a net is in two pieces from then on.
    /// The devices on one of them go to a node of their own, at the voltage the net was at; every other voltage, current and device
    /// goes on as it was.
    /// </summary>
    public sealed partial class AnalogSimulator
    {
        /// <summary>
        /// Each cut takes <c>Devices</c> (and what their set-up added) off <c>Node</c> onto a new node of that name; the new nodes in
        /// the cuts' order. Node 0 can be cut too: the piece has no reference then and floats.
        /// </summary>
        public int[] Separate(IReadOnlyList<(int Node, string Name, IReadOnlyCollection<AnalogDevice> Devices)> cuts)
        {
            if (cuts == null) throw new ArgumentNullException(nameof(cuts));
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            int before = _nodeCount, size = _size;
            var made = new int[cuts.Count];
            for (int c = 0; c < cuts.Count; c++)
            {
                var (node, name, devices) = cuts[c];
                string free = name;
                for (int k = 2; _circuit.TryGetNode(free, out _); k++) free = name + "#" + k;
                made[c] = _circuit.Node(free);
                var taken = new HashSet<AnalogDevice>(devices);
                for (int i = 0; i < _devices.Length; i++)
                {
                    int root = i;
                    while (_family[root] >= 0 && !taken.Contains(_devices[root])) root = _family[root];
                    if (taken.Contains(_devices[root])) _devices[i].MoveTo(node, made[c]);
                }
            }

            int more = _circuit.NodeCount - before;
            if (more == 0) return made;
            SettleDamped();

            // the new nodes after the old ones, the branches after them all
            double[] Grown(double[] was)
            {
                var now = new double[size + more];
                Array.Copy(was, 0, now, 0, before);
                for (int c = 0; c < cuts.Count; c++) now[made[c] - 1] = cuts[c].Node > 0 ? now[cuts[c].Node - 1] : 0;
                Array.Copy(was, before, now, before + more, size - before);
                return now;
            }

            _nodeCount = before + more;
            _size = size + more;
            _x = Grown(_x);
            _xNew = Grown(_xNew);
            _xPrev = Grown(_xPrev);
            _xPrev2 = Grown(_xPrev2);
            Array.Resize(ref _rejectedBy, _size);
            Array.Resize(ref _slowedBy, _size);
            LayOutEdges();
            foreach (var device in _devices)
                if (device.BranchBase >= 0) device.BranchBase += more;

            Array.Resize(ref _netSlots, _nodeCount + 1);
            for (int n = before + 1; n <= _nodeCount; n++) _netSlots[n] = _signals.Slot("NET:" + _circuit.NodeNames[n]);
            _mna.Resize(_size);
            var pace = _parts == null ? _whole : _parts.OrderBy(p => p.HNext).First();   // joined into one, it goes on at its slowest part's pace
            var whole = new Part
            {
                Unknowns = Enumerable.Range(0, _size).ToArray(),
                NodeCount = _nodeCount,
                Devices = _devices,
                Mna = _mna,
                Scratch = new double[_size],
                HasNonlinear = _whole.HasNonlinear,
                Stamp = _stamp,
                Accept = _accept,
                Stats = Statistics,
                Events = _events,
                HNext = Options.RestartStep,
                FloatingReported = true   // a piece with no reference is what a break leaves: no warning
            };
            whole.CopyPace(pace);
            whole.Time = Time;
            whole.Restart(Options);
            _whole = whole;
            _floatingReported = true;
            StartRecording();   // [split] the parts are found again: a cut may have made two of one
            return made;
        }
    }
}
