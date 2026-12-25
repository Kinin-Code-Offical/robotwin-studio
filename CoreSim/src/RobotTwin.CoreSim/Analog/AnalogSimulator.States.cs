using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [durum-hata] What a step's error is held to, by what an unknown is (<see cref="AnalogOptions.ErrorOnStates"/>). The
    /// error of a step over time arises in what is integrated over it: a capacitor's voltage, a winding's current, a
    /// motor's current and speed. A node that nothing integrates is solved anew at every step from those and from the
    /// sources; it holds no error of its own. Held to the same tenth of a millivolt as a capacitor's node, the knee of a
    /// driver's output where its diode takes the motor's current over cost a fifth of a car's circuit steps; and a winding's
    /// current, which is integrated, was not watched at all, only the nodes round it.
    ///
    /// So each unknown is held to its own: what is integrated to the tolerance as it was (a branch to
    /// <see cref="AnalogOptions.ErrorAbsTolBranch"/>), a node that only follows to a wider absolute part
    /// (<see cref="AnalogOptions.ErrorAbsTolFollowing"/>). The following nodes stay watched: what is seen there is the
    /// waveform's shape, and it is also where a device's inner state shows that is added up after each step and acts back
    /// on the circuit (a fuse's wire heating towards its melting, a lamp's filament), which no unknown carries.
    ///
    /// Nobody tells the solver what a device integrates, so it is learned: a device that reads the step's length when it
    /// begins the step or stamps builds that step's own model of what it holds, on the unknowns it stamps; one that keeps it
    /// in its own unknowns says so (<see cref="AnalogDevice.IntegratesInBranches"/>). Learned in a part's first step over
    /// time; who reads the length is noted again in the step after every discontinuity, where a device changes what it does
    /// if it ever does, and a new reader has the part learned anew. A board's pin is found the same way (it places an edge
    /// inside the step), so the nodes a program reads are held as closely as before; an instrument says that it looks
    /// (<see cref="AnalogDevice.WatchesItsNodes"/>).
    /// </summary>
    public sealed partial class AnalogSimulator
    {
        private const byte Following = 0, Integrated = 1, Branch = 2;

        /// <summary>How many of its unknowns were found to be integrated (or looked at by an instrument), of how many (0 before the first step over time).</summary>
        public (int Integrated, int Unknowns) ErrorStates
        {
            get
            {
                int n = 0;
                foreach (var p in (IEnumerable<Part>?)_parts ?? new[] { _whole })
                {
                    if (p.Kinds == null) continue;
                    foreach (byte k in p.Kinds)
                        if (k != Following) n++;
                }

                return (n, _size);
            }
        }

        /// <summary>
        /// The unknowns found to be integrated, by name: a node's name, or a device's id with "#" and the number of its
        /// branch. And the devices found to integrate (or to look), by id.
        /// </summary>
        public (IReadOnlyList<string> Unknowns, IReadOnlyList<string> Devices) ErrorStatesOn
        {
            get
            {
                var names = new List<string>();
                var devices = new List<string>();
                foreach (var p in (IEnumerable<Part>?)_parts ?? new[] { _whole })
                {
                    var u = p.Unknowns;
                    if (p.Checked != null && p.Kinds != null)
                    {
                        for (int c = 0; c < p.Checked.Length; c++)
                        {
                            if (p.Kinds[c] == Following) continue;
                            names.Add(UnknownName(u[p.Checked[c]]));
                        }
                    }

                    if (p.ReadsStep == null) continue;
                    for (int i = 0; i < p.Devices.Length && i < p.ReadsStep.Length; i++)
                        if (p.ReadsStep[i] || p.Devices[i].WatchesItsNodes) devices.Add(p.Devices[i].Id);
                }

                return (names, devices);
            }
        }

        // [adimi-tutan] how often each unknown's error had a step rejected, and how often it kept an accepted step from growing
        private int[] _rejectedBy = Array.Empty<int>(), _slowedBy = Array.Empty<int>();

        /// <summary>An unknown's name: its node's, or its device's id with "#" and the number of the branch.</summary>
        private string UnknownName(int unknown)
        {
            if (unknown < _nodeCount) return _circuit.NodeNames[unknown + 1];
            foreach (var d in _devices)
                if (d.BranchCount > 0 && unknown >= d.BranchBase && unknown < d.BranchBase + d.BranchCount) return d.Id + "#" + (unknown - d.BranchBase);
            return "#" + unknown;
        }

        /// <summary>
        /// [adimi-tutan] The unknowns that held the step most since the run began (or <see cref="ResetErrorHeldBy"/>): how
        /// many steps each one's error had rejected, and how many accepted steps it kept from growing. Where a circuit runs
        /// slowly this names the node or the current that sets its pace.
        /// </summary>
        public IReadOnlyList<(string Unknown, int Rejected, int Slowed)> ErrorHeldBy(int most = 5)
        {
            var list = new List<(string, int, int)>();
            var order = new List<int>();
            for (int i = 0; i < _rejectedBy.Length; i++)
                if (_rejectedBy[i] + _slowedBy[i] > 0) order.Add(i);
            order.Sort((a, b) =>
            {
                int byCount = (_rejectedBy[b] + _slowedBy[b]).CompareTo(_rejectedBy[a] + _slowedBy[a]);
                return byCount != 0 ? byCount : a.CompareTo(b);
            });
            for (int k = 0; k < order.Count && k < most; k++) list.Add((UnknownName(order[k]), _rejectedBy[order[k]], _slowedBy[order[k]]));
            return list;
        }

        /// <summary>[adimi-tutan] Starts <see cref="ErrorHeldBy"/> afresh.</summary>
        public void ResetErrorHeldBy()
        {
            Array.Clear(_rejectedBy, 0, _rejectedBy.Length);
            Array.Clear(_slowedBy, 0, _slowedBy.Length);
        }

        /// <summary>What was learned is forgotten: the parts learn anew at their next step over time.</summary>
        private void ForgetStates()
        {
            Relearn(_whole);
            if (_parts == null) return;
            foreach (var p in _parts) Relearn(p);
        }

        private static void Relearn(Part p)
        {
            p.Checked = null;
            p.Kinds = null;
            p.Learning = true;
        }

        /// <summary>The devices begin a step, each watched for reading its length.</summary>
        private void BeginWatched(Part p, StepInfo info, ref bool switched)
        {
            var devices = p.Devices;
            if (p.ReadsStep == null || p.ReadsStep.Length != devices.Length)
            {
                p.ReadsStep = new bool[devices.Length];
                Relearn(p);
            }

            p.Learning = p.Checked == null;
            p.Listed = false;
            var reads = p.ReadsStep;
            var seen = info.Watched(p.StepReads);
            for (int i = 0; i < devices.Length; i++)
            {
                p.StepReads.Dt = false;
                if (devices[i].ConsumeStatesChanged()) Relearn(p);
                devices[i].BeginStep(seen);
                if (devices[i].PendingDiscontinuity) switched = true;   // [edges] a level it was told to take at this step's start
                if (p.StepReads.Dt && !reads[i])
                {
                    reads[i] = true;
                    Relearn(p);
                }
            }
        }

        /// <summary>The devices stamp, each watched for reading the step's length; while learning, what each stamps is listed.</summary>
        private void StampWatched(Part p, StampContext stamp)
        {
            var devices = p.Devices;
            var reads = p.ReadsStep!;
            bool listing = p.Learning;
            if (listing && (p.Touched == null || p.Touched.Length != devices.Length))
            {
                p.Touched = new List<int>[devices.Length];
                for (int i = 0; i < devices.Length; i++) p.Touched[i] = new List<int>();
            }

            var mna = stamp.Mna;
            // [ilk-tur] who looks at the solution is noted here too: the step after a break may end at its first solve like any other
            if (p.ReadsIterate == null || p.ReadsIterate.Length != devices.Length)
            {
                p.ReadsIterate = new byte[devices.Length];
                p.Askable = null;
            }

            for (int i = 0; i < devices.Length; i++)
            {
                stamp.Moved = devices[i].Moved;
                stamp.IterateRead = false;
                stamp.Marking = !devices[i].TellsIfHeld;
                stamp.DtRead = false;
                if (listing)
                {
                    p.Touched![i].Clear();
                    mna.Log = p.Touched[i];
                }

                devices[i].Stamp(stamp);
                if (stamp.IterateRead && p.ReadsIterate[i] == 0)
                {
                    p.ReadsIterate[i] = 1;
                    p.Askable = null;
                }

                if (stamp.DtRead && !reads[i])
                {
                    reads[i] = true;
                    Relearn(p);
                }
            }

            mna.Log = null;
            stamp.Marking = false;
            if (listing) p.Listed = true;
        }

        /// <summary>A watched step has been accepted: with every device's stamps listed in it, each unknown's kind is set.</summary>
        private void EndWatched(Part p)
        {
            p.Watching = false;
            if (!p.Learning || !p.Listed || p.Touched == null) return;
            var devices = p.Devices;
            var reads = p.ReadsStep!;
            var mark = new bool[_size];
            for (int i = 0; i < devices.Length; i++)
            {
                var d = devices[i];
                if (!reads[i] && !d.WatchesItsNodes) continue;
                if (!d.IntegratesInBranches || d.WatchesItsNodes)
                {
                    foreach (int g in p.Touched[i])
                        if ((uint)g < (uint)_size) mark[g] = true;
                }

                if (!reads[i]) continue;
                for (int k = 0; k < d.BranchCount; k++)
                    if ((uint)(d.BranchBase + k) < (uint)_size && d.Integrates(k)) mark[d.BranchBase + k] = true;
            }

            // every node is watched, each by its kind; of the branches, the ones something integrates
            var alone = LonePins(p);
            var u = p.Unknowns;
            var watched = new List<int>();
            var kinds = new List<byte>();
            for (int j = 0; j < u.Length; j++)
            {
                bool node = j < p.NodeCount, held = mark[u[j]];
                if (!node && !held || alone != null && alone[u[j]]) continue;
                watched.Add(j);
                kinds.Add(!node ? Branch : held ? Integrated : Following);
            }

            p.Checked = watched.ToArray();
            p.Kinds = kinds.ToArray();
            p.Learning = false;
            p.Touched = null;
        }

        private HashSet<int>? _lookedAt;

        /// <summary>
        /// [bos-uc] The nodes something looks at between the circuit's steps without being a device on them (a probe's trace):
        /// a pin that is alone there still has a step end at each of its edges. Replaces the ones given before.
        /// </summary>
        public void LookAt(IEnumerable<int> nodes)
        {
            var now = new HashSet<int>(nodes ?? throw new ArgumentNullException(nameof(nodes)));
            if (_lookedAt == null ? now.Count == 0 : _lookedAt.SetEquals(now)) return;
            _lookedAt = now;
            foreach (var d in _devices)
                if (d is DigitalPin { Alone: true } pin && now.Contains(pin.NodeNow(pin.Pin))) pin.Alone = false;
            ForgetStates();
        }

        /// <summary>
        /// [bos-uc] The pins on no net that nothing else has stamped on (<see cref="DigitalPin.Alone"/>), and their nodes: a level
        /// that changes there inside a step is no error of the step. Null where there are none.
        /// </summary>
        private bool[]? LonePins(Part p)
        {
            var devices = p.Devices;
            int[]? stampers = null;   // per unknown: how many devices stamp on it
            bool[]? alone = null;
            foreach (var d in devices)
            {
                if (d is not DigitalPin { OnNoNet: true } pin) continue;
                if (stampers == null)
                {
                    stampers = new int[_size];
                    var last = new int[_size];
                    for (int i = 0; i < devices.Length; i++)
                    {
                        foreach (int g in p.Touched![i])
                        {
                            if ((uint)g >= (uint)_size || last[g] == i + 1) continue;
                            last[g] = i + 1;
                            stampers[g]++;
                        }
                    }
                }

                int node = pin.NodeNow(pin.Pin) - 1;
                pin.Alone = node >= 0 && stampers[node] == 1 && _lookedAt?.Contains(node + 1) != true;
                if (pin.Alone) (alone ??= new bool[_size])[node] = true;
            }

            return alone;
        }
    }
}
