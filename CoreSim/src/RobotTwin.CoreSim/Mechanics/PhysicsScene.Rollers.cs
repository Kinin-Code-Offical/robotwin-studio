using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>The free rollers round a wheel's rim (an omni or a mecanum wheel), about its own axle (its z).</summary>
    public readonly struct RimRollers
    {
        public RimRollers(double lean, double drag)
        {
            Lean = lean;
            Drag = drag;
        }

        /// <summary>
        /// Between the axle and the roller that touches the floor (rad): a right angle for an omni wheel, whose rollers lie along the rim; a mecanum
        /// wheel's 45° or, leaning the other way, 135°.
        /// </summary>
        public double Lean { get; }

        /// <summary>What a roller resists its own turning with, at the floor, of the load it bears: its bearing's friction and its rolling.</summary>
        public double Drag { get; }
    }

    /// <summary>
    /// [rulo-cekisi] A wheel with rollers holds the floor along the roller that touches it, with its contact's friction, and across it with no more than
    /// the roller's own bearing takes to turn. These are two frictions and not one cone: a roller that rolls has not slipped, and holds along itself
    /// as well as one that stands. (Taken for one cone, long along the roller and short across, a car that rolled sideways on them
    /// crept along them by 4 mm in a metre.) It was a force of its own beside the contact, μN at 1 cm/s of slip and less below: a braked
    /// mecanum car went down a slope of ten degrees at 3 mm/s, and one going sideways turned.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>Turns a contact's friction along the roller it is on, where one of its bodies has rollers there.</summary>
        private void AlongRoller(ref Contact c)
        {
            c.Drag = 0;
            var wheel = Bodies[c.A];
            double up = 1;
            if (wheel.Rollers is not { } rim)
            {
                if (c.B < 0 || Bodies[c.B].Rollers is not { } other) return;
                (wheel, rim, up) = (Bodies[c.B], other, -1);
            }

            var axle = wheel.Orientation.Rotate(Vec3.UnitZ);
            var n = c.N * up;   // towards the wheel
            var roll = axle.Cross(n);
            if (roll.LengthSquared < 0.25) return;   // on its side: its hub
            roll = roll.Normalized();
            c.T1 = roll * Math.Sin(rim.Lean) + n.Cross(roll) * Math.Cos(rim.Lean);
            c.T2 = c.N.Cross(c.T1);
            c.Drag = Math.Max(1e-9, rim.Drag);
        }

        /// <summary>A free roller's two frictions, against its load so far.</summary>
        private void RollerFriction(ref Contact c)
        {
            Vec3 a = c.RA + c.In, b = c.RB + c.In, dv = FrictionVelocity(in c);
            double load = c.TreadCount > 0 ? TreadLoad(in c) : c.Pn;
            double cross = Coupled(c.SA, c.T1, a.Cross(c.T1), c.SB, -c.T1, -b.Cross(c.T1), c.SA, c.T2, a.Cross(c.T2), c.SB, -c.T2, -b.Cross(c.T2));
            var (l1, l2) = InBox(1 / c.MassT1, cross, 1 / c.MassT2, c.Pt1, c.Pt2, dv.Dot(c.T1), dv.Dot(c.T2), c.Mu * load, c.Drag * load);
            double d1 = l1 - c.Pt1, d2 = l2 - c.Pt2;
            (c.Pt1, c.Pt2) = (l1, l2);
            if (d1 != 0 || d2 != 0) ApplyImpulse(c.SA, c.SB, a, b, c.T1 * d1 + c.T2 * d2);
        }

        /// <summary>
        /// What two rows push with, each within its own bound (<paramref name="most1"/>, <paramref name="most2"/>): their bodies give <paramref name="k1"/>,
        /// <paramref name="cross"/> and <paramref name="k2"/> to a push of one, and pushed as they are they go at (<paramref name="v1"/>, <paramref name="v2"/>).
        /// Each stops its own way or pushes all it can against it: the least of ½·p·K·p − (K·had − v)·p over the bounds.
        /// </summary>
        internal static (double, double) InBox(double k1, double cross, double k2, double had1, double had2, double v1, double v2, double most1, double most2)
        {
            if (double.IsInfinity(k1 + k2)) return (0, 0);   // (nothing that moves)
            double limit = Math.Sqrt(k1 * k2) * (1 - 1e-9);
            cross = Math.Max(-limit, Math.Min(limit, cross));
            double g1 = k1 * had1 + cross * had2 - v1, g2 = cross * had1 + k2 * had2 - v2, det = k1 * k2 - cross * cross;
            double p1 = (k2 * g1 - cross * g2) / det, p2 = (k1 * g2 - cross * g1) / det;
            if (Math.Abs(p1) <= most1 && Math.Abs(p2) <= most2) return (p1, p2);
            double least = double.PositiveInfinity;
            for (int side = 0; side < 4; side++)
            {
                double sign = (side & 1) == 0 ? 1 : -1, a, b;
                if (side < 2) (a, b) = (sign * most1, Math.Max(-most2, Math.Min(most2, (g2 - cross * sign * most1) / k2)));
                else (a, b) = (Math.Max(-most1, Math.Min(most1, (g1 - cross * sign * most2) / k1)), sign * most2);
                double worth = 0.5 * (k1 * a * a + k2 * b * b) + cross * a * b - g1 * a - g2 * b;
                if (worth < least) (least, p1, p2) = (worth, a, b);
            }

            return (p1, p2);
        }

        /// <summary>For its wheel's reading: what it bears and holds.</summary>
        private void NoteRoller(in Contact c)
        {
            var wheel = Bodies[c.A].Rollers != null ? Bodies[c.A] : Bodies[c.B];
            wheel.RollerLoad += c.Pn;
            wheel.RollerPull += ReferenceEquals(wheel, Bodies[c.A]) ? c.Pt1 : -c.Pt1;
        }
    }
}
