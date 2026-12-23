using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [u13] A design's undo and redo with what each step did: a copy of the circuit before the change, and the change's own
    /// words ("R3 yerleştirildi", "2 öğe silindi") once it is made, so Undo can say "Geri alındı: R3 yerleştirildi" and its
    /// button what it will undo. At most <see cref="Limit"/> steps back, each packed: a filled board is megabytes of text.
    /// </summary>
    public sealed class ChangeHistory
    {
        public const int Limit = 200;

        private readonly Stack<(PackedText State, string? Label)> _undo = new Stack<(PackedText, string?)>();
        private readonly Stack<(PackedText State, string? Label)> _redo = new Stack<(PackedText, string?)>();
        private bool _open;

        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        /// <summary>What Undo would take back, in the change's words; null when the step has none (or there is none).</summary>
        public string? UndoLabel => _undo.Count > 0 ? _undo.Peek().Label : null;

        /// <summary>What Redo would make again.</summary>
        public string? RedoLabel => _redo.Count > 0 ? _redo.Peek().Label : null;

        /// <summary>The labels of the steps Undo would take back, newest first.</summary>
        public IReadOnlyList<string?> UndoLabels => _undo.Select(x => x.Label).ToList();

        /// <summary>A change begins: the design as it was before it.</summary>
        public void Begin(string before)
        {
            _undo.Push((new PackedText(before), null));
            _open = true;
            if (_undo.Count > Limit)
            {
                var keep = _undo.Take(Limit).Reverse().ToList();
                _undo.Clear();
                foreach (var x in keep) _undo.Push(x);
            }

            _redo.Clear();
        }

        /// <summary>The change was made: its words go with its step (the first words it was given, not a later status).</summary>
        public void Commit(string? label)
        {
            if (!_open || _undo.Count == 0) return;
            _open = false;
            if (string.IsNullOrWhiteSpace(label)) return;
            var top = _undo.Pop();
            _undo.Push((top.State, label!.Trim()));
        }

        /// <summary>Nothing changed after all: the step taken at Begin goes. Gives the design it held.</summary>
        public string? Cancel()
        {
            _open = false;
            return _undo.Count > 0 ? _undo.Pop().State.Text : null;
        }

        /// <summary>What the kept steps take in memory (bytes).</summary>
        public long Bytes => _undo.Concat(_redo).Sum(x => x.State.Bytes);

        /// <summary>Waits until every step is packed (each in its turn beside the application; here if it has not begun).</summary>
        internal void WaitPacked()
        {
            foreach (var step in _undo.Concat(_redo)) step.State.Packing.Wait();
        }

        /// <summary>Undo: the design to put back and the words of what is undone; null when there is nothing to undo.</summary>
        public (string State, string? Label)? Undo(string now)
        {
            _open = false;
            if (_undo.Count == 0) return null;
            var step = _undo.Pop();
            _redo.Push((new PackedText(now), step.Label));
            return (step.State.Text, step.Label);
        }

        public (string State, string? Label)? Redo(string now)
        {
            _open = false;
            if (_redo.Count == 0) return null;
            var step = _redo.Pop();
            _undo.Push((new PackedText(now), step.Label));
            return (step.State.Text, step.Label);
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            _open = false;
        }
    }
}
