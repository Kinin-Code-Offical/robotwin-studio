using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    public sealed partial class FbdProgram
    {
        // the drawn block's size and the room about it (PlcPlot and the editor draw them so)
        private const double BlockWidth = 150, BlockHead = 36, PinHeight = 18, GapX = 60, GapY = 20;

        private static double HeightOf(FbdBlock b) => BlockHead + PinHeight * Math.Max(1, KindOf(b.Kind) is { } k ? Math.Max(k.Inputs.Count, k.Outputs.Count) : 1);

        /// <summary>
        /// [plc-api] A place for the blocks that have none: right of what they are fed by, level with it, moved down until nothing
        /// lies there. The blocks not named keep theirs. A network of which none has a place is laid out in columns, each block in
        /// the one before what it feeds: a link that passes a column runs over the blocks there.
        /// </summary>
        public static void Arrange(FbdNetwork net, IReadOnlyCollection<FbdBlock> without)
        {
            var left = new HashSet<FbdBlock>(without);
            var placed = net.Blocks.Where(b => !left.Contains(b)).ToList();
            IEnumerable<FbdBlock> order = (Order(net) ?? net.Blocks).ToList();
            var sources = net.Links.ToLookup(l => l.To, l => net.Block(l.From));
            Dictionary<FbdBlock, int>? column = null;
            if (placed.Count == 0)
            {
                var until = new Dictionary<FbdBlock, int>();   // how many blocks stand between it and the end of what it feeds
                foreach (var b in Enumerable.Reverse(order))
                    until[b] = net.Links.Where(l => l.From == b.Id).Select(l => net.Block(l.To) is { } to && until.TryGetValue(to, out int n) ? n + 1 : 1).DefaultIfEmpty(0).Max();
                int most = until.Count > 0 ? until.Values.Max() : 0;
                column = until.ToDictionary(x => x.Key, x => most - x.Value);
                // a column's blocks as high as what feeds them, what begins there last; read a column at a time, when the ones before it have their places
                order = order.GroupBy(b => column[b]).OrderBy(g => g.Key).SelectMany(g => g.OrderBy(b => sources[b.Id].Select(s => s?.Y ?? 0).DefaultIfEmpty(double.MaxValue).Min()));
            }

            foreach (var b in order)
            {
                if (!left.Contains(b)) continue;
                var from = sources[b.Id].Where(s => s != null && !left.Contains(s)).Select(s => s!).ToList();
                b.X = column != null ? column[b] * (BlockWidth + GapX) : from.Count > 0 ? from.Max(s => s.X) + BlockWidth + GapX : placed.Count > 0 ? placed.Min(s => s.X) : 0;
                b.Y = from.Count > 0 ? from.Min(s => s.Y) : 0;
                for (FbdBlock? on; (on = placed.FirstOrDefault(s => Math.Abs(s.X - b.X) < BlockWidth + GapX / 2 && s.Y < b.Y + HeightOf(b) + GapY && b.Y < s.Y + HeightOf(s) + GapY)) != null;)
                    b.Y = on.Y + HeightOf(on) + GapY;
                left.Remove(b);
                placed.Add(b);
            }
        }
    }
}
