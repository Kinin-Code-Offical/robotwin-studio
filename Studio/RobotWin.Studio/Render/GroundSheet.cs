using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [sonsuz-taban] The ground: a level plane drawn from under the eye to the horizon, whatever the floor's size. Set on
    /// the model that stands for the floor (WPF alone draws that model's quad); the GPU renderer draws this in its place:
    /// the floor's material inside its bounds (everywhere when it is endless), the editing grid's lines at the step that
    /// suits the distance, and the colour behind the scene where the plane meets the horizon. Never changed once set.
    /// </summary>
    internal sealed class GroundSheet
    {
        public static readonly DependencyProperty SheetProperty =
            DependencyProperty.RegisterAttached("Sheet", typeof(GroundSheet), typeof(GroundSheet), new PropertyMetadata(null));

        public static GroundSheet? GetSheet(DependencyObject o) => (GroundSheet?)o.GetValue(SheetProperty);

        public static void SetSheet(DependencyObject o, GroundSheet? value) => o.SetValue(SheetProperty, value);

        /// <summary>The plane's height (m).</summary>
        public double Z { get; init; }

        /// <summary>The floor's middle and half its size (m); an endless floor has no edge.</summary>
        public double CenterX { get; init; }

        public double CenterY { get; init; }
        public double HalfX { get; init; }
        public double HalfY { get; init; }
        public bool Endless { get; init; }

        /// <summary>The fine lines' spacing (m; every tenth is a bold one), where they start, their turn (°), how strongly they show (0–1).</summary>
        public double StepX { get; init; } = 0.01;

        public double StepY { get; init; } = 0.01;
        public double OriginX { get; init; }
        public double OriginY { get; init; }
        public double AngleDeg { get; init; }
        public double GridOpacity { get; init; }

        /// <summary>The bare floor's colour, and its lines'.</summary>
        public Color Floor { get; init; } = Color.FromRgb(0x15, 0x15, 0x18);

        public Color Fine { get; init; } = Color.FromRgb(0x1F, 0x1F, 0x24);
        public Color Bold { get; init; } = Color.FromRgb(0x2E, 0x2E, 0x35);

        /// <summary>The floor's material as a picture that repeats every <see cref="PictureSize"/> metres, or null: the bare floor.</summary>
        public BitmapSource? Picture { get; init; }

        public double PictureSize { get; init; } = 1;

        /// <summary>Where the picture's upper left corner lies (m): it runs along +x, and down along −y.</summary>
        public double PictureX { get; init; }

        public double PictureY { get; init; }

        /// <summary>The picture mixed with itself, turned and larger, so its repeat does not show (not for boards or tiles, laid in rows).</summary>
        public bool Varied { get; init; }

        /// <summary>The picture's brightness (1: as it is).</summary>
        public double Tone { get; init; } = 1;

        /// <summary>How far under the horizon (as a slope: the eye's height over the distance) the ground begins to fade into what is behind it.</summary>
        public double Haze { get; init; } = 0.012;

        public double Roughness { get; init; } = 0.8;
        public double Metallic { get; init; }
    }
}
