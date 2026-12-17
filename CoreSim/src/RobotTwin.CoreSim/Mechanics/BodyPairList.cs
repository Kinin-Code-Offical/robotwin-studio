using System;
using System.Collections;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [carpismaz-onbellek] Pairs of bodies, with a count of the list's changes: the scene keys its pairs by the bodies' places again
    /// only when the list, the bodies or the joints have changed (Mechanics/PhysicsScene.cs).
    /// </summary>
    public sealed class BodyPairList : IList<(SceneBody A, SceneBody B)>, IReadOnlyList<(SceneBody A, SceneBody B)>
    {
        private readonly List<(SceneBody A, SceneBody B)> _items = new List<(SceneBody A, SceneBody B)>();

        /// <summary>Goes up with every change.</summary>
        internal int Version { get; private set; }

        public int Count => _items.Count;

        public bool IsReadOnly => false;

        public (SceneBody A, SceneBody B) this[int index]
        {
            get => _items[index];
            set
            {
                _items[index] = value;
                Version++;
            }
        }

        public void Add((SceneBody A, SceneBody B) pair)
        {
            _items.Add(pair);
            Version++;
        }

        public void AddRange(IEnumerable<(SceneBody A, SceneBody B)> pairs)
        {
            _items.AddRange(pairs);
            Version++;
        }

        public void Clear()
        {
            _items.Clear();
            Version++;
        }

        public bool Contains((SceneBody A, SceneBody B) pair) => _items.Contains(pair);

        public void CopyTo((SceneBody A, SceneBody B)[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

        public int IndexOf((SceneBody A, SceneBody B) pair) => _items.IndexOf(pair);

        public void Insert(int index, (SceneBody A, SceneBody B) pair)
        {
            _items.Insert(index, pair);
            Version++;
        }

        public bool Remove((SceneBody A, SceneBody B) pair)
        {
            if (!_items.Remove(pair)) return false;
            Version++;
            return true;
        }

        public void RemoveAt(int index)
        {
            _items.RemoveAt(index);
            Version++;
        }

        public int RemoveAll(Predicate<(SceneBody A, SceneBody B)> match)
        {
            int removed = _items.RemoveAll(match);
            if (removed > 0) Version++;
            return removed;
        }

        public List<(SceneBody A, SceneBody B)>.Enumerator GetEnumerator() => _items.GetEnumerator();

        IEnumerator<(SceneBody A, SceneBody B)> IEnumerable<(SceneBody A, SceneBody B)>.GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }
}
