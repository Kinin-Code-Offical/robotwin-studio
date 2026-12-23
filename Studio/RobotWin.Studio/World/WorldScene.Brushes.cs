using System;
using System.Windows.Input;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [fir-ortak] What the brushes share beyond their keys: their settings kept from one session to the next (the terrain
    /// brush's radius, strength and hardness, the track brush's width, the selection brush's size), and a pen's pressure:
    /// painting with a pen, the terrain brush works as hard as the pen is pressed (half pressure is its strength, a light
    /// touch a fifth of it, full pressure twice); a mouse paints at its strength.
    /// </summary>
    public sealed partial class WorldScene
    {
        /// <summary>The last pointer's pressure as a factor of the brush's strength (1 with a mouse).</summary>
        private double _penPressure = 1;

        private void LoadBrushes()
        {
            var s = AppSettings.Current;
            Brush.Radius = Clamp(s.BrushRadius, 0.02, 10, 0.3);
            Brush.Strength = Clamp(s.BrushStrength, 0.02, 1, 0.5);
            Brush.Hardness = Clamp(s.BrushHardness, 0, 1, 0.35);
            TapeWidth = Clamp(s.TapeWidth, 0.005, 0.1, 0.019);
            SelectBrushRadius = Clamp(s.SelectBrushPx, 8, 300, 40);
            WhileShown.AtTheEnd(this, SaveBrushes);
        }

        private static double Clamp(double v, double min, double max, double fallback) =>
            double.IsFinite(v) ? Math.Max(min, Math.Min(max, v)) : fallback;

        /// <summary>The brushes' settings into the app's settings (when it closes; a command-line run keeps none).</summary>
        public void SaveBrushes()
        {
            if (Unattended.Active || ReadOnly) return;   // a replay's scene has the brushes as they were when it opened
            var s = AppSettings.Current;
            if (s.BrushRadius == Brush.Radius && s.BrushStrength == Brush.Strength && s.BrushHardness == Brush.Hardness
                && s.TapeWidth == TapeWidth && s.SelectBrushPx == SelectBrushRadius) return;
            s.BrushRadius = Brush.Radius;
            s.BrushStrength = Brush.Strength;
            s.BrushHardness = Brush.Hardness;
            s.TapeWidth = TapeWidth;
            s.SelectBrushPx = SelectBrushRadius;
            s.Save();
        }

        /// <summary>A pen's pressure (0–1, WPF's 0.5 when it has none) as the brush's factor; 1 for a mouse.</summary>
        private void TakePressure(MouseEventArgs e)
        {
            if (e.StylusDevice == null)
            {
                _penPressure = 1;
                return;
            }

            var points = e.StylusDevice.GetStylusPoints(this);
            float p = points.Count > 0 ? points[points.Count - 1].PressureFactor : 0.5f;
            _penPressure = Math.Max(0.2, Math.Min(2, p * 2));
        }
    }
}
