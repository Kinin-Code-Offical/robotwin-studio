using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotWin.Studio.Editor;

namespace RobotWin.Studio.World
{
    /// <summary>A display's glass in the world's scene: an object's own, or that of a part on a designed board.</summary>
    internal sealed class LiveScreen
    {
        private readonly string _part, _style;
        private readonly DiffuseMaterial? _glass;   // a detailed model's glass: dark until a picture stands on it
        private readonly Brush? _dark;
        private readonly ImageBrush _shown;

        private IEngine? _run;
        private int _seen = -1;
        private WriteableBitmap? _picture;

        /// <summary>The glass of a part's detailed model; <paramref name="part"/>: its designator on the board, empty for an object's own.</summary>
        public LiveScreen(string part, Models3D.ComponentInstance model)
        {
            (_part, _style, _glass, _dark) = (part, model.ScreenStyle, model.Screen, model.Screen?.Brush);
            _shown = new ImageBrush { Stretch = Stretch.Fill };
        }

        /// <summary>A simple body's glass: a brush over it that is empty until a picture stands on it.</summary>
        public LiveScreen(ImageBrush glass, string style) => (_part, _style, _shown) = (string.Empty, style, glass);

        /// <summary>Shows what the display shows in <paramref name="run"/>, drawn again only when that changed.</summary>
        public void Show(IEngine run, string objectId)
        {
            if (!ReferenceEquals(run, _run)) (_run, _seen) = (run, -1);
            if (run.Circuit.DisplayOf(objectId, _part, _seen) is not { } frame) return;
            _seen = frame.Version;
            _picture = DisplayRenderer.Draw(frame, _style, _picture);
            _shown.ImageSource = _picture;
            if (_glass != null && _glass.Brush != _shown) _glass.Brush = _shown;
        }

        /// <summary>The run is over: the glass as it is without power.</summary>
        public void Dark()
        {
            (_run, _seen) = (null, -1);
            _shown.ImageSource = null;
            if (_glass != null) _glass.Brush = _dark;
        }
    }
}
