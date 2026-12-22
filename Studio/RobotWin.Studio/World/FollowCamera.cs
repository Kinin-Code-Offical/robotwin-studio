using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.World
{
    /// <summary>[kamera-takip] How a camera follows a part.</summary>
    public enum FollowMode
    {
        /// <summary>Goes with the part, turned as it is.</summary>
        Place,

        /// <summary>Goes with the part and turns with the way it goes.</summary>
        Behind,

        /// <summary>Stands where it is and looks at the part.</summary>
        Look
    }

    /// <summary>
    /// [kamera-takip] The motion a following camera takes from its part. The place is tracked with its speed: at a steady
    /// speed the camera has no lag at all, whatever the frame rate, and a knock is taken in over about 0.15 s instead of
    /// shaking the picture. Time is the drawn world's own; a camera moved onto another part gets there by the wall clock.
    /// </summary>
    public sealed class FollowCamera
    {
        private const double PlaceRate = 7;   // 1/s: a double pole here, a knock is taken in over about 0.15 s
        private const double TurnRate = 5;
        private const double CourseTime = 0.7;   // s: how fast the camera comes round behind the way the part goes
        private const double CourseSpeed = 0.15;   // m/s: slower than this a part has no way it goes

        private bool _set;
        private Vec3 _last, _place, _speed, _carry;
        private Quat _turned = Quat.Identity;
        private double _heading, _yaw, _yawSpeed, _yawCarry, _travel;
        private bool _wayKnown;

        /// <summary>The tracked place: where the camera looks.</summary>
        public Vec3 Place => _place + _carry;

        /// <summary>The tracked heading (rad about the vertical), and what is left of the turn onto it.</summary>
        public double Yaw => _yaw + _yawCarry;

        public bool IsSet => _set;

        /// <summary>Lets go: the next step begins on its part.</summary>
        public void Clear() => _set = false;

        /// <summary>
        /// Begins on a part. From where the camera was (<paramref name="from"/>, <paramref name="fromYaw"/>) it glides
        /// there; without them it is there at once. <paramref name="heading"/>: which way the part faces.
        /// </summary>
        public void Begin(Vec3 place, Quat turned, double heading, Vec3? from = null, double? fromYaw = null)
        {
            _set = true;
            (_last, _place, _turned) = (place, place, turned);
            _speed = Vec3.Zero;
            (_heading, _yaw, _yawSpeed, _travel, _wayKnown) = (heading, heading, 0, 0, false);
            _carry = from is { } f ? f - place : Vec3.Zero;
            _yawCarry = fromYaw is { } y ? Wrap(y - heading) : 0;
        }

        /// <summary>
        /// The part's new place and orientation after <paramref name="dt"/> of the drawn world's time and
        /// <paramref name="wall"/> of the clock's. <paramref name="reach"/>: how far off the part the camera may be (m).
        /// </summary>
        public void Step(Vec3 place, Quat turned, double dt, double wall, double reach)
        {
            if (!_set)
            {
                Begin(place, turned, HeadingOf(turned));
                return;
            }

            if (wall > 0)
            {
                double left = Math.Exp(-wall / 0.12);
                _carry *= left;
                _yawCarry *= left;
            }

            // the part's own turn about the vertical, a rolling wheel's spin left out
            var turn = turned * _turned.Conjugate;
            double twist = 2 * Math.Atan2(turn.Z, turn.W);
            _turned = turned;
            double was = _heading;
            _heading += Wrap(twist);

            if (!(dt > 0))
            {
                // the world stands still: a part put elsewhere takes the camera with it
                _place += place - _last;
                _last = place;
                _yaw += _heading - was;
                return;
            }

            var moved = place - _last;
            double along = Math.Sqrt(moved.X * moved.X + moved.Y * moved.Y);
            if (along / dt > CourseSpeed)
            {
                double off = Wrap(Math.Atan2(moved.Y, moved.X) - _heading);
                if (!_wayKnown)
                {
                    // the way it first goes is forward, whichever side of the part is called its front: known once the camera has come round behind it
                    _travel += along;
                    if (_travel > 0.3 && Math.Abs(off) < 0.5) _wayKnown = true;
                }
                else if (Math.Abs(off) > 2 * Math.PI / 3)
                {
                    off = Wrap(off + Math.PI);   // it goes backwards: the camera stays behind it
                }
                else if (Math.Abs(off) > Math.PI / 3)
                {
                    off = 0;   // it goes sideways (a mecanum car): it still faces where it did
                }

                _heading += off * (1 - Math.Exp(-dt / CourseTime));
            }

            // Tracked with its speed: e, the way still to go, and q, the speed still to gain, over a frame in which the part
            // moves evenly: e' = q − 2we, q' = −w²e, solved exactly, so the camera is the same at 30 and 144 frames a second.
            var u = moved / dt;
            double w = PlaceRate, t = dt, d = Math.Exp(-w * t);
            Vec3 e = _last - _place, q = u - _speed;
            var e1 = d * ((1 - w * t) * e + t * q);
            var q1 = d * (-w * w * t * e + (1 + w * t) * q);
            if (e1.Length > reach)
            {
                e1 *= reach / e1.Length;   // a rocket: never left behind
                q1 = Vec3.Zero;
            }

            _place = place - e1;
            _speed = u - q1;
            _last = place;

            double wy = TurnRate, dy = Math.Exp(-wy * t), uy = (_heading - was) / dt, ey = was - _yaw, qy = uy - _yawSpeed;
            double ey1 = dy * ((1 - wy * t) * ey + t * qy), qy1 = dy * (-wy * wy * t * ey + (1 + wy * t) * qy);
            _yaw = _heading - ey1;
            _yawSpeed = uy - qy1;
        }

        /// <summary>Which way a part faces: its own +X along the ground, or 0 when that stands upright.</summary>
        public static double HeadingOf(Quat turned)
        {
            var x = turned.Rotate(Vec3.UnitX);
            return x.X * x.X + x.Y * x.Y > 0.05 ? Math.Atan2(x.Y, x.X) : 0;
        }

        /// <summary>An angle brought between −π and π.</summary>
        public static double Wrap(double a)
        {
            a = Math.IEEERemainder(a, 2 * Math.PI);
            return double.IsFinite(a) ? a : 0;
        }
    }
}
