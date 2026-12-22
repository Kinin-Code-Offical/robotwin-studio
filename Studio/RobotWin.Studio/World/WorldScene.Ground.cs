using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Render;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        // [sonsuz-taban] What the GPU renderer draws for the floor (Render/GroundSheet.cs): the material within the floor's
        // size, or everywhere when it is endless, and the editing grid to the horizon.

        /// <summary>The world's floor as a ground sheet: its size, its material's picture and the grid as it is set.</summary>
        private GroundSheet FloorSheet(WorldSpec? env, double w, double d)
        {
            bool endless = env?.Endless == true;
            var picture = FloorLook.Tile(env?.FloorMaterial, lines: false);
            string material = picture != null ? Materials.Canonical(env!.FloorMaterial!) : string.Empty;
            Color floor = Color.FromRgb(0x15, 0x15, 0x18), fine = Color.FromRgb(0x1F, 0x1F, 0x24), bold = Color.FromRgb(0x33, 0x33, 0x3C);
            if (endless && picture == null && env!.Sensing is { } sensing)
            {
                floor = MatColour(sensing);
                fine = SurfaceLook.Shade(floor, 0.92);
                bold = SurfaceLook.Shade(floor, 0.80);
            }

            return new GroundSheet
            {
                HalfX = w / 2, HalfY = d / 2, Endless = endless,
                StepX = DrawnStep(StepX), StepY = DrawnStep(StepY), OriginX = GridOrigin.X, OriginY = GridOrigin.Y, AngleDeg = GridAngle,
                GridOpacity = _gridShown ? _gridOpacity : 0,
                Floor = floor, Fine = fine, Bold = bold,
                Picture = picture, PictureX = -w / 2, PictureY = w - d / 2,
                Varied = picture != null && !FloorLook.Laid(material),
                Roughness = material switch { "ice" => 0.22, "tile" => 0.35, "steel" => 0.45, "aluminium" => 0.4, "wood" => 0.55, "asphalt" or "grass" or "carpet" or "sand" or "regolith" => 0.95, _ => 0.8 },
                Haze = endless && (picture != null || env!.Sensing != null) ? 0.03 : 0.012,
                Metallic = material is "steel" or "aluminium" ? 0.6 : 0
            };
        }

        private static readonly Dictionary<int, BitmapSource> LayerPictures = new Dictionary<int, BitmapSource>();

        /// <summary>A terrain layer's texture as a picture.</summary>
        private static BitmapSource LayerPicture(int layer)
        {
            lock (LayerPictures)
            {
                if (LayerPictures.TryGetValue(layer, out var made)) return made;
                var texels = TerrainTextures.Get(layer);
                int n = TerrainTextures.Size;
                var px = new byte[n * n * 4];
                for (int i = 0; i < n * n; i++)
                {
                    uint t = texels[i];
                    (px[4 * i], px[4 * i + 1], px[4 * i + 2], px[4 * i + 3]) = ((byte)t, (byte)(t >> 8), (byte)(t >> 16), 255);
                }

                var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, 4 * n);
                bmp.Freeze();
                return LayerPictures[layer] = bmp;
            }
        }
    }
}
