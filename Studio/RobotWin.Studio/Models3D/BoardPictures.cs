using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Pcb;

namespace RobotWin.Studio.Models3D
{
    /// <summary>
    /// [bigscene] A board's surface pictures (the copper side's and the underside's), made once per design: every copy of
    /// one board in a world shares them. Each copy used to draw its own at 20 px/mm, about 25 MB for a 100 × 80 mm board,
    /// so 25 copies of a two-board world held 1.7 GB. Kept while something still uses them.
    /// </summary>
    internal static class BoardPictures
    {
        private static readonly Dictionary<string, WeakReference<BitmapSource>> Made = new Dictionary<string, WeakReference<BitmapSource>>();

        public static BitmapSource Get(BoardDocument board, string side, Func<BoardDocument, BitmapSource> draw)
        {
            string key = side + ":" + board.ContentKey();
            lock (Made)
            {
                if (Made.TryGetValue(key, out var held) && held.TryGetTarget(out var picture)) return picture;
            }

            var made = draw(board);
            if (made.CanFreeze && !made.IsFrozen) made.Freeze();   // shared across copies and threads
            lock (Made)
            {
                if (Made.Count > 256)
                    foreach (var dead in Made.Where(kv => !kv.Value.TryGetTarget(out _)).Select(kv => kv.Key).ToList()) Made.Remove(dead);
                Made[key] = new WeakReference<BitmapSource>(made);
            }

            return made;
        }
    }
}
