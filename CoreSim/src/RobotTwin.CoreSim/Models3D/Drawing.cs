using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Models3D.Shapes
{
    /// <summary>What a shape on a picture is filled with.</summary>
    public sealed class SolidColorBrush
    {
        public SolidColorBrush(Color color) => Color = color;

        public Color Color { get; }
    }

    public static class Brushes
    {
        public static readonly SolidColorBrush Black = new SolidColorBrush(Colors.Black);
        public static readonly SolidColorBrush Gray = new SolidColorBrush(Colors.Gray);
    }

    public enum PenLineCap
    {
        Flat,
        Round
    }

    public enum PenLineJoin
    {
        Miter,
        Round
    }

    /// <summary>What a line on a picture is drawn with.</summary>
    public sealed class Pen
    {
        public Pen(SolidColorBrush brush, double thickness) => (Brush, Thickness) = (brush, thickness);

        public SolidColorBrush Brush { get; }
        public double Thickness { get; }
        public PenLineCap StartLineCap { get; set; }
        public PenLineCap EndLineCap { get; set; }
        public PenLineJoin LineJoin { get; set; }
    }

    /// <summary>A placement on a picture: rows are where the axes go, the last one where the origin goes.</summary>
    public class MatrixTransform
    {
        public MatrixTransform(double m11, double m12, double m21, double m22, double x, double y) => (M11, M12, M21, M22, X, Y) = (m11, m12, m21, m22, x, y);

        public double M11 { get; }
        public double M12 { get; }
        public double M21 { get; }
        public double M22 { get; }
        public double X { get; }
        public double Y { get; }
    }

    public sealed class TranslateTransform : MatrixTransform
    {
        public TranslateTransform(double x, double y) : base(1, 0, 0, 1, x, y)
        {
        }
    }

    public sealed class ScaleTransform : MatrixTransform
    {
        public ScaleTransform(double x, double y) : base(x, 0, 0, y, 0, 0)
        {
        }

        public ScaleTransform(double x, double y, double centreX, double centreY) : base(x, 0, 0, y, centreX - x * centreX, centreY - y * centreY)
        {
        }
    }

    public sealed class RotateTransform : MatrixTransform
    {
        public RotateTransform(double degrees) : base(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180), -Math.Sin(degrees * Math.PI / 180), Math.Cos(degrees * Math.PI / 180), 0, 0)
        {
        }
    }

    /// <summary>A line of straight pieces.</summary>
    public sealed class StreamGeometry
    {
        public List<Point> Points { get; } = new List<Point>();
        public bool Closed { get; private set; }

        public Context Open() => new Context(this);

        public sealed class Context : IDisposable
        {
            private readonly StreamGeometry _of;

            internal Context(StreamGeometry of) => _of = of;

            public void BeginFigure(Point start, bool isFilled, bool isClosed)
            {
                if (_of.Points.Count > 0) throw new InvalidOperationException("One figure a line.");
                _of.Points.Add(start);
                _of.Closed = isClosed;
            }

            public void LineTo(Point point, bool isStroked, bool isSmoothJoin) => _of.Points.Add(point);

            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// A line of text on a picture. How wide it comes depends on the letters' shapes: the app measures with the ones it draws
    /// with (<see cref="Measure"/>), a run without a window with its own.
    /// </summary>
    public sealed class FormattedText
    {
        /// <summary>The width (its last spaces included) and the height of a text of a size.</summary>
        public static Func<FormattedText, (double Width, double Full, double Height)>? Measure { get; set; }

        public FormattedText(string text, double size, SolidColorBrush brush, bool bold, string font = "Segoe UI")
        {
            (Text, Size, Brush, Bold, Font) = (text, size, brush, bold, font);
            (Width, WidthIncludingTrailingWhitespace, Height) = (Measure ?? Letters.Measure)(this);
        }

        public string Text { get; }
        public double Size { get; }
        public SolidColorBrush Brush { get; }
        public bool Bold { get; }
        public string Font { get; }
        public double Width { get; }
        public double WidthIncludingTrailingWhitespace { get; }
        public double Height { get; }
    }

    /// <summary>
    /// [model-cekirdek] A part's printed face (a label, a board's mask and silkscreen, a battery's wrap) as what is drawn on it,
    /// in order. The app paints it with its own letters, a run without a window with the core's (<see cref="PicturePainter"/>).
    /// </summary>
    public sealed class ModelPicture
    {
        public ModelPicture(int width, int height, IReadOnlyList<PictureMark> marks) => (Width, Height, Marks) = (width, height, marks);

        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<PictureMark> Marks { get; }
    }

    public enum PictureShape
    {
        Rectangle,
        Ellipse,
        Line,
        Path,
        Text,
        Push,
        Pop
    }

    /// <summary>One thing drawn on a picture, or a placement begun or ended.</summary>
    public sealed class PictureMark
    {
        public PictureShape Shape { get; init; }
        public SolidColorBrush? Fill { get; init; }
        public Pen? Pen { get; init; }

        /// <summary>A rectangle's place and size with its corners' radii, an ellipse's centre and radii.</summary>
        public Rect Rect { get; init; }

        public double RadiusX { get; init; }
        public double RadiusY { get; init; }
        public Point From { get; init; }
        public Point To { get; init; }
        public StreamGeometry? Path { get; init; }
        public FormattedText? Text { get; init; }
        public MatrixTransform? Placement { get; init; }
    }

    /// <summary>Writes down what a generator draws on a picture.</summary>
    public sealed class DrawingContext
    {
        private readonly List<PictureMark> _marks = new List<PictureMark>();

        public IReadOnlyList<PictureMark> Marks => _marks;

        public void DrawRectangle(SolidColorBrush? fill, Pen? pen, Rect rect) => DrawRoundedRectangle(fill, pen, rect, 0, 0);

        public void DrawRoundedRectangle(SolidColorBrush? fill, Pen? pen, Rect rect, double radiusX, double radiusY) =>
            _marks.Add(new PictureMark { Shape = PictureShape.Rectangle, Fill = fill, Pen = pen, Rect = rect, RadiusX = radiusX, RadiusY = radiusY });

        public void DrawEllipse(SolidColorBrush? fill, Pen? pen, Point centre, double radiusX, double radiusY) =>
            _marks.Add(new PictureMark { Shape = PictureShape.Ellipse, Fill = fill, Pen = pen, From = centre, RadiusX = radiusX, RadiusY = radiusY });

        public void DrawLine(Pen pen, Point from, Point to) => _marks.Add(new PictureMark { Shape = PictureShape.Line, Pen = pen, From = from, To = to });

        public void DrawGeometry(SolidColorBrush? fill, Pen? pen, StreamGeometry path) => _marks.Add(new PictureMark { Shape = PictureShape.Path, Fill = fill, Pen = pen, Path = path });

        public void DrawText(FormattedText text, Point at) => _marks.Add(new PictureMark { Shape = PictureShape.Text, Text = text, From = at });

        public void PushTransform(MatrixTransform placement) => _marks.Add(new PictureMark { Shape = PictureShape.Push, Placement = placement });

        public void Pop() => _marks.Add(new PictureMark { Shape = PictureShape.Pop });
    }

    /// <summary>How a face of a part takes the light.</summary>
    public sealed class Material
    {
        /// <summary>Its colour (the light it throws back every way), its alpha how much of what is behind it hides.</summary>
        public Color Colour { get; init; } = Colors.Gray;

        /// <summary>What is printed on it, in the place of its colour.</summary>
        public ModelPicture? Picture { get; init; }

        /// <summary>How strong its highlight is (0..1) and how narrow.</summary>
        public double Shine { get; init; }

        public double Tightness { get; init; } = 40;

        /// <summary>What it sends out itself.</summary>
        public Color Glow { get; init; } = Colors.Black;

        public bool Metal { get; init; }

        /// <summary>What is behind shows through it: drawn last.</summary>
        public bool Clear { get; init; }
    }
}
