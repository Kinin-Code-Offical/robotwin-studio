using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [zayif-besleme] How much of its current a part still takes or gives as its supply dies: none at <c>dead</c> volts and below
    /// (turned round as well), all of it from <c>whole</c> on, smoothly between. A part that let go at a threshold and took hold again
    /// switched back and forth for good where its own current pulls the supply under it, at the shortest steps there are; one that
    /// fades has a place to stand. While a step is being solved the share follows the supply by bounded strides, halved each time it
    /// turns back: a current strong enough to pull the supply round has the solution leap over the slope and back without end.
    /// [besleme-payi] Over time it follows the supply by <see cref="Follows"/>.
    /// </summary>
    internal struct SupplyShare
    {
        /// <summary>
        /// How long (s) a part takes to come up with its supply, and to fall silent after it: its bias currents have their nodes to charge.
        /// No sheet gives the figure at a supply this low; a microsecond is an assumption. Followed at once, the loop from the share through
        /// the supply and back was as steep in the shortest step as in the longest, and beside another part that switches there were
        /// steps no length of which could be solved.
        /// </summary>
        internal const double Follows = 1e-6;

        /// <summary>
        /// The first step is taken for a circuit that has stood so all along; where none stands so, and only so short a part of it can be
        /// solved, the supply has just come and the share rises from nought.
        /// </summary>
        private const double Fresh = 1e-3;

        private double _stride, _pace, _was;
        private bool _looked, _told;   // _told: of a step taken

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

            if (solving != null) _pace = solving.IsDc ? 1.0 : solving.Length / (solving.Length + Follows);
            double u = (to - dead) / (whole - dead), aim = u * u * (3.0 - 2.0 * u);
            double pace = (_told ? Math.Abs(aim - _was) > 1e-6 : _pace < Fresh) ? _pace : 1.0;
            Share = pace == 1.0 ? aim : _was + pace * (aim - _was);
            (Slope, At, _looked) = (pace * 6.0 * u * (1.0 - u) / (whole - dead), to, true);
            if (solving == null) (_was, _told) = (Share, true);
        }
    }
}
