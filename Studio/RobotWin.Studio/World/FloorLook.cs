using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [surface] The world's floor as a picture: one metre of its material (Sandbox/FloorPattern.cs, which the realistic
    /// render draws too), with faint 10 cm lines left on it for placing things. A world without a floor material keeps the
    /// dark editing grid.
    /// </summary>
    internal static class FloorLook
    {
        private const int N = FloorPattern.Size;
        private static readonly Dictionary<string, BitmapSource> Tiles = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);

        /// <summary>[sonsuz-taban] Whether the material's look is laid in rows (boards, tiles, a plate's pattern): it is not mixed with itself turned.</summary>
        public static bool Laid(string? material) => FloorPattern.Name(material) is { } m && FloorPattern.Laid(m);

        /// <summary>
        /// One metre of the floor for <paramref name="material"/> (canonical or alias), or null for the editing grid. Without
        /// <paramref name="lines"/> it is the material alone (the GPU renderer draws the grid itself, Render/GroundSheet.cs).
        /// </summary>
        public static BitmapSource? Tile(string? material, bool lines = true)
        {
            if (FloorPattern.Name(material) is not { } m) return null;
            string key = lines ? m : m + "·";
            lock (Tiles)
            {
                if (Tiles.TryGetValue(key, out var cached)) return cached;
            }

            var metre = FloorPattern.Metre(m);
            var px = new byte[N * N * 4];
            System.Threading.Tasks.Parallel.For(0, N, y =>
            {
                for (int x = 0; x < N; x++)
                {
                    int o = (y * N + x) * 4, f = (y * N + x) * 3;
                    var c = Color.FromRgb(metre[f], metre[f + 1], metre[f + 2]);
                    // 10 cm lines for placing things: a slight darkening, a pixel wide.
                    if (lines && (x % 100 == 0 || y % 100 == 0 || x == N - 1 || y == N - 1)) c = SurfaceLook.Shade(c, 0.82);
                    px[o] = c.B;
                    px[o + 1] = c.G;
                    px[o + 2] = c.R;
                    px[o + 3] = 255;
                }
            });

            var bmp = BitmapSource.Create(N, N, 96, 96, PixelFormats.Bgra32, null, px, N * 4);
            bmp.Freeze();
            lock (Tiles) Tiles[key] = bmp;
            return bmp;
        }
    }
}
