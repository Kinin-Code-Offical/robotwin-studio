using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [zayif-besleme] How much of its current a part still takes or gives as its supply dies: none at <c>dead</c> volts and below
    /// (turned round as well), all of it from <c>whole</c> on, smoothly between. A part that let go at a threshold and took hold again
    /// switched back and forth for good where its own current pulls the supply under it, at the shortest steps there are; one that
    /// fades has a place to stand. While a step is being solved the share follows the supply by bounded strides, halved each time it
    /// turns back: a current strong enough to pull the supply round has the solution leap over the slope and back without end.
    /// </summary>
    internal struct SupplyShare
    {
        private double _stride;
        private bool _looked;

        /// <summary>0 … 1.</summary>
        public double Share { get; private set; }

        /// <summary>Its rise by the supply (1/V) at <see cref="At"/>; the straight line through there is what a step is solved with.</summary>
        public double Slope { get; private set; }

        /// <summary>The supply (V) it is told for, between dead and whole.</summary>
        public double At { get; private set; }

        /// <summary>A new step is solved.</summary>
        public void BeginStep() => _stride = 0.0;

        /// <summary>The share at a supply (V); by strides when a step is being solved.</summary>
        public void Look(double supply, double dead, double whole, StampContext? solving = null)
        {
            double to = Math.Max(dead, Math.Min(whole, supply));
            if (solving != null && _looked && to != At)
            {
                double by = to - At;
                if (by * _stride < 0.0) _stride *= -0.5;
                else if (_stride == 0.0) _stride = Math.Sign(by) * 0.5 * (whole - dead);
                if (Math.Abs(by) > Math.Abs(_stride))
                {
                    to = At + _stride;
                    solving.LimitingApplied = true;
                }
            }

            double u = (to - dead) / (whole - dead);
            (Share, Slope, At, _looked) = (u * u * (3.0 - 2.0 * u), 6.0 * u * (1.0 - u) / (whole - dead), to, true);
        }
    }
}
