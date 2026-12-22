using System;
using System.Collections.Generic;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [k4-k5] Undo and redo for an editor window that keeps one document (a sketch, a footprint, a part being made): a copy
    /// of the document after each change, changes that come close together (a drag, typing in a box) settled into one step,
    /// at most 200 steps back. <see cref="Dirty"/> says whether the document differs from where it was opened or last saved,
    /// for the "close without saving?" question (Shell/SnapshotUndo.Window.cs: the keys and the question).
    /// </summary>
    public sealed class SnapshotUndo<T> where T : class
    {
        private const int Limit = 200;

        /// <summary>Changes closer together than this are one step.</summary>
        public const long SettleMs = 350;

        private readonly Func<T> _copy;
        private readonly Action<T> _restore;
        private readonly Func<long> _clock;
        private readonly List<(T State, int Id)> _undo = new List<(T, int)>();
        private readonly List<(T State, int Id)> _redo = new List<(T, int)>();
        private (T State, int Id) _now;
        private T? _latest;
        private long _lastChange;
        private int _next = 1;
        private int _saved;
        private bool _pending;

        /// <param name="copy">A deep copy of the document as it is now.</param>
        /// <param name="restore">Puts a copy's content back into the document (copying it again: the history keeps its own).</param>
        /// <param name="clock">Milliseconds (a test's own clock; the machine's by default).</param>
        public SnapshotUndo(Func<T> copy, Action<T> restore, Func<long>? clock = null)
        {
            _copy = copy;
            _restore = restore;
            _clock = clock ?? (() => Environment.TickCount64);
            _now = (copy(), 0);
        }

        /// <summary>The undo or redo stacks changed (to enable buttons).</summary>
        public event Action? StateChanged;

        public bool CanUndo => _pending || _undo.Count > 0;
        public bool CanRedo => !_pending && _redo.Count > 0;

        /// <summary>The document differs from where it was opened or last saved.</summary>
        public bool Dirty => _pending || _now.Id != _saved;

        /// <summary>The document just changed; a change soon after joins the same step.</summary>
        public void Changed()
        {
            long now = _clock();
            if (_pending && now - _lastChange > SettleMs) Flush();
            _pending = true;
            _latest = _copy();
            _lastChange = now;
            StateChanged?.Invoke();
        }

        /// <summary>[malzeme-sor] Another document took its place: it starts unchanged, with nothing to undo.</summary>
        public void Reset()
        {
            _undo.Clear();
            _redo.Clear();
            _pending = false;
            _latest = null;
            _now = (_copy(), _next++);
            _saved = _now.Id;
            StateChanged?.Invoke();
        }

        /// <summary>The document as it is now is the saved one.</summary>
        public void MarkSaved()
        {
            Flush();
            _saved = _now.Id;
            StateChanged?.Invoke();
        }

        public bool Undo()
        {
            Flush();
            if (_undo.Count == 0) return false;
            _redo.Add(_now);
            _now = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            _restore(_now.State);
            StateChanged?.Invoke();
            return true;
        }

        public bool Redo()
        {
            Flush();
            if (_redo.Count == 0) return false;
            _undo.Add(_now);
            _now = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            _restore(_now.State);
            StateChanged?.Invoke();
            return true;
        }

        private void Flush()
        {
            if (!_pending || _latest == null) return;
            _pending = false;
            _undo.Add(_now);
            if (_undo.Count > Limit) _undo.RemoveAt(0);
            _now = (_latest, _next++);
            _latest = null;
            _redo.Clear();
        }
    }
}
