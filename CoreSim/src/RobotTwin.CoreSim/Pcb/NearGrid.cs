using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [drc-hiz] Boxes on a board in square cells: which of them reach into a given box, in their own order. Comparing every
    /// track, pad and stroke with every other took the square of the board's size; a board is wide and a clearance is not,
    /// so nearly all of those pairs were far apart. A look only passes by what cannot touch: the exact test stays the
    /// caller's, and the order is the list's, so the findings come out as they did.
    /// </summary>
    internal sealed class NearGrid
    {
        private const int Few = 12;   // so few are looked through one by one

        private readonly (double MinX, double MinY, double MaxX, double MaxY)[] _boxes;
        private readonly int[]? _start;   // where each cell's items begin in _items (one more at the end)
        private readonly int[] _items = Array.Empty<int>();
        private readonly int[] _seen;
        private readonly double _x0, _y0, _cell;
        private readonly int _nx, _ny;
        private readonly List<int> _found = new List<int>();
        private int _look;

        public NearGrid(int count, Func<int, (double MinX, double MinY, double MaxX, double MaxY)> boxOf)
        {
            _boxes = new (double, double, double, double)[count];
            _seen = new int[count];
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, wide = 0;
            bool finite = true;
            for (int i = 0; i < count; i++)
            {
                var b = _boxes[i] = boxOf(i);
                if (!(Math.Abs(b.MinX) < 1e9 && Math.Abs(b.MinY) < 1e9 && Math.Abs(b.MaxX) < 1e9 && Math.Abs(b.MaxY) < 1e9)) finite = false;
                minX = Math.Min(minX, b.MinX);
                minY = Math.Min(minY, b.MinY);
                maxX = Math.Max(maxX, b.MaxX);
                maxY = Math.Max(maxY, b.MaxY);
                wide += Math.Max(b.MaxX - b.MinX, b.MaxY - b.MinY);
            }

            if (count <= Few || !finite) return;
            double w = maxX - minX, h = maxY - minY;
            // about one cell for each item, and none smaller than an item is on average
            _cell = Math.Max(Math.Max(Math.Sqrt(w * h / count), wide / count), Math.Max(w, h) / count);
            if (!(_cell > 1e-9)) return;
            _x0 = minX;
            _y0 = minY;
            _nx = (int)(w / _cell) + 1;
            _ny = (int)(h / _cell) + 1;
            var start = new int[_nx * _ny + 1];
            void Each(int i, Action<int> cell)
            {
                var (x0, y0, x1, y1) = Cells(_boxes[i].MinX, _boxes[i].MinY, _boxes[i].MaxX, _boxes[i].MaxY);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++) cell(y * _nx + x);
            }

            for (int i = 0; i < count; i++) Each(i, c => start[c + 1]++);
            for (int c = 1; c < start.Length; c++) start[c] += start[c - 1];
            var items = new int[start[start.Length - 1]];
            var at = (int[])start.Clone();
            for (int i = 0; i < count; i++)
            {
                int item = i;
                Each(i, c => items[at[c]++] = item);
            }

            _items = items;
            _start = start;
        }

        /// <summary>The items after <paramref name="after"/> whose boxes meet this one, ascending. The list is the grid's own: it holds until the next look.</summary>
        public List<int> Near(double minX, double minY, double maxX, double maxY, int after = -1)
        {
            _found.Clear();
            if (_start == null)
            {
                for (int i = after + 1; i < _boxes.Length; i++)
                    if (Meets(i, minX, minY, maxX, maxY)) _found.Add(i);
                return _found;
            }

            _look++;
            var (x0, y0, x1, y1) = Cells(minX, minY, maxX, maxY);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int c = y * _nx + x;
                    for (int k = _start[c]; k < _start[c + 1]; k++)
                    {
                        int i = _items[k];
                        if (i <= after || _seen[i] == _look) continue;
                        _seen[i] = _look;
                        if (Meets(i, minX, minY, maxX, maxY)) _found.Add(i);
                    }
                }
            }

            _found.Sort();
            return _found;
        }

        /// <summary>Not "they are apart" rather than "they meet": a box that is no number is passed on, as it was before.</summary>
        private bool Meets(int i, double minX, double minY, double maxX, double maxY)
        {
            ref var b = ref _boxes[i];
            return !(b.MinX > maxX || b.MaxX < minX || b.MinY > maxY || b.MaxY < minY);
        }

        private (int X0, int Y0, int X1, int Y1) Cells(double minX, double minY, double maxX, double maxY) =>
            (Cell(minX - _x0, _nx), Cell(minY - _y0, _ny), Cell(maxX - _x0, _nx), Cell(maxY - _y0, _ny));

        private int Cell(double d, int n) => !(d > 0) ? 0 : d >= n * _cell ? n - 1 : Math.Min(n - 1, (int)(d / _cell));
    }
}
