using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [adim-enerji] A stepper whose shaft a mechanism turns. A rotor held by its windings swings near 200 Hz, and circuit and mechanism
    /// speak once in a millisecond. Given an angle and a speed for that long, the model carried the rotor on in a straight line and then
    /// jumped to where it really was, and the mechanism had the pull of a moment ago: the windings never paid for the jumps, the
    /// ringing after each step was gone (half of what the bearings turn to heat at 200 steps a second), and a motor started at 1500
    /// steps a second that starts at 1200. Here the mechanism is given the currents and finds the magnets' pull at its own angle
    /// (<see cref="ShaftMagnets"/>), and between its words the rotor swings in the circuit's own steps, with the inertia and the load
    /// the mechanism has shown: that is what the windings' back-EMF comes from. What they gave less or more than the shaft took, the
    /// next steps settle.
    /// </summary>
    public sealed partial class StepperMotor
    {
        /// <summary>The mechanism solves the shaft a step at a time (<see cref="Hand"/>, <see cref="Follow"/>), and between its words the rotor swings here.</summary>
        public bool Swings { get; set; }

        private ShaftMagnets _run = new ShaftMagnets(), _given = new ShaftMagnets(), _gone = new ShaftMagnets();   // the currents since the last hand-over; those handed over; those before
        private double _gave, _squares;              // J the windings gave the shaft since then, A²·s
        private double _stretch;                     // s the currents handed over last are of
        private bool _alone;                         // the mechanism's step is past what the circuit has run
        private double _endAngle, _endSpeed;         // where the rotor was at that stretch's end
        private double _shaftAngle, _shaftSpeed;     // where the shaft was at the mechanism's last word
        private double _took, _owed, _settles;       // J the shaft had taken by then, and has yet to get of what the windings gave; Ω that settle it

        // What the shaft drives, read off its answers (Feel): the drag (N·m·s) and the sums of the readings.
        private double _drag, _feltGain, _feltNet, _feltMean, _nn, _nm, _mm, _ng, _mg;
        private int _feltSide;

        private double Drags => ViscousFriction + (Swings ? _drag : 0);

        /// <summary>The currents the circuit has run since the last hand-over, for the mechanism's next step.</summary>
        public ShaftMagnets Hand()
        {
            _alone = !(_run.Length > 0) && !(_given.Into < _stretch * (1 - 1e-6));
            if (_run.Length > 0)
            {
                (_run, _given, _gone) = (_gone, _run, _given);
                _stretch = _given.Length;
                _run.Clear();
                _gone.Before = null;
                _given.Before = _gone;
                // A tenth of what is owed in every stretch like the last one, as a resistance more or less: it takes i²·R whichever way the rotor swings.
                _owed += _gave;
                _settles = _squares > 0 ? Math.Max(-0.5 * Resistance, Math.Min(0.5 * Resistance, -0.1 * _owed / _squares)) : 0;
                _gave = _squares = 0;
                _endAngle = Angle;
                _endSpeed = _w;
            }

            (_given.Teeth, _given.Constant, _given.Detent) = (RotorTeeth, TorqueConstant, DetentTorque);
            return _given;
        }

        /// <summary>
        /// Where that step of <paramref name="seconds"/> took the shaft (rad, rad/s) under the magnets' mean <paramref name="pull"/> (N·m), all the <paramref name="work"/> it has taken so far (J),
        /// and how far <paramref name="ahead"/> of it the circuit is (s). The rotor moves by as much as it had it wrong; what it has
        /// run on meanwhile, the mechanism stepping beside the circuit, stays.
        /// </summary>
        public void Follow(double angle, double speed, double pull, double seconds, double work, double ahead)
        {
            double wave = 4 * RotorTeeth, behind = Math.Max(0, ahead - _run.Length);
            _owed -= work - _took + DetentTorque / wave * (Math.Cos(wave * _shaftAngle) - Math.Cos(wave * angle));   // (the magnets give back what they take)
            _took = work;
            if (_unplugged) _feltSide = 0;
            else Feel(pull, speed, seconds);
            _shaftAngle = angle;
            _shaftSpeed = speed;
            _given.Into += seconds;
            if (Math.Abs(speed) > 1e-6)
            {
                // the bodies' speed is the one half a substep ago
                double pushes = _given.Pull(angle, _given.Into, 1e-6) - Drags * speed - LoadTorque - Math.Sign(speed) * CoulombFriction;
                speed += 0.5 * _given.Wide * pushes / TotalInertia;
            }

            if (!_alone && behind > seconds * (1 - 1e-6)) return;   // it has more steps to take in that stretch

            double aside = angle + speed * behind - _endAngle, off = speed - _endSpeed, heavier = 0;
            if (_unplugged) LoadTorque = _drag = _owed = _settles = 0;
            else if (!_alone)
            {
                double most = 4 * (TorqueConstant * Math.Sqrt(_ia * _ia + _ib * _ib) + DetentTorque + CoulombFriction), was = LoadTorque;
                LoadTorque = Math.Max(-most, Math.Min(most, was - TotalInertia * off / _stretch));
                heavier = LoadTorque - was;
            }

            if (_run.Length > 0)
            {
                // [adim-yan] What it had wrong then, and the load it did not know of, over what the circuit has run since: the same stretch
                // swung once from where the rotor was thought to be and once from where it was. (On one spring for the whole stretch the
                // correction of a rotor out of step, which passes a tooth in less than that, was as good as thrown dice.)
                (_run.Teeth, _run.Constant, _run.Detent) = (RotorTeeth, TorqueConstant, DetentTorque);
                var thought = SwungOver(_endAngle, _endSpeed, LoadTorque - heavier);
                var truly = SwungOver(_endAngle + aside, speed, LoadTorque);
                To(Angle + truly.Angle - thought.Angle, _w + truly.Speed - thought.Speed);
            }
            else To(angle + speed * behind, speed);

            Torque = TorqueConstant * (-_ia * _sin + _ib * _cos);
            double left = Torque + DetentAt(Angle) - Drags * _w - LoadTorque;
            _wDot = _w == 0 && Math.Abs(left) <= CoulombFriction ? 0 : (left - Math.Sign(_w == 0 ? left : _w) * CoulombFriction) / TotalInertia;
        }

        /// <summary>Where the currents of the circuit's last stretch take a rotor that begins it at that angle and speed, against that load.</summary>
        private (double Angle, double Speed) SwungOver(double angle, double speed, double load)
        {
            const int Steps = 64;
            double h = _run.Length / Steps, inertia = TotalInertia, drag = Drags, dry = CoulombFriction * h / inertia;
            for (int i = 0; i < Steps; i++)
            {
                angle += 0.5 * h * speed;
                speed = (speed + h * (_run.Pull(angle, i * h, h) - load) / inertia) / (1 + h * drag / inertia);
                speed = Math.Abs(speed) <= dry ? 0 : speed - Math.Sign(speed) * dry;
                angle += 0.5 * h * speed;
            }

            return (angle, speed);
        }

        /// <summary>
        /// The inertia the shaft drives and what drags on it, from how its speed answered: between two steps that slide the same way the
        /// weight and the dry friction are the same, and the speed's gains differ by what the pulls do over the inertia, less what the
        /// speeds do times the drag over it. (Asked the other way round, for the pulls from the gains, a shaft that is held told nothing.)
        /// </summary>
        private void Feel(double pull, double speed, double seconds)
        {
            int side = Math.Abs(speed) < 1e-6 && Math.Abs(_shaftSpeed) < 1e-6 ? 2 : speed * _shaftSpeed > 0 ? Math.Sign(speed) : 0;
            double gain = (speed - _shaftSpeed) / seconds, mean = 0.5 * (speed + _shaftSpeed), net = pull - ViscousFriction * mean;
            double tells = 0.05 * TorqueConstant, n = net - _feltNet, m = mean - _feltMean, g = gain - _feltGain;   // (a twentieth of an ampere)
            if (side != 0 && side == _feltSide && Math.Abs(n) > tells)
            {
                _nn = Fades * _nn + n * n;
                _nm = Fades * _nm - n * m;
                _mm = Fades * _mm + m * m;
                _ng = Fades * _ng + n * g;
                _mg = Fades * _mg - m * g;
                // (what it was taken for so far counts as one small reading: it stays where the shaft has told nothing)
                double had = 1 / TotalInertia, p = tells * tells, q = Told * Told, a = _nn + p, d = _mm + q, e = _ng + p * had, f = _mg + q * _drag * had, whole = a * d - _nm * _nm;
                double ease = (e * d - _nm * f) / whole, drags = (a * f - _nm * e) / whole;
                double inertia = Math.Max(0.3 * Inertia, Math.Min(1e4 * Inertia, ease > 0 ? 1 / ease : double.PositiveInfinity));
                LoadInertia = inertia - Inertia;
                _drag = Math.Max(0, Math.Min(0.5 * inertia / seconds, drags * inertia));
            }

            (_feltSide, _feltGain, _feltNet, _feltMean) = (side, gain, net, mean);
        }

        private const double Fades = 0.95, Told = 10;   // a step; rad/s

        /// <summary>One of the circuit's steps, from the currents, speed and torque it began with to what they are now.</summary>
        private void Swung(double ia, double ib, double speed, double torque, double seconds)
        {
            _run.Add(0.5 * (ia + _ia), 0.5 * (ib + _ib), seconds);
            double squares = 0.5 * (ia * ia + ib * ib + _ia * _ia + _ib * _ib) * seconds;
            _squares += squares;
            _gave += 0.5 * (torque * speed + Torque * _w) * seconds + _settles * squares;
        }

        private void ForgetShaft()
        {
            if (Swings) LoadTorque = LoadInertia = 0;
            _run.Clear();
            _given.Clear();
            _gone.Clear();
            _gave = _squares = _stretch = _endAngle = _endSpeed = _shaftAngle = _shaftSpeed = _took = _owed = _settles = 0;
            _drag = _feltGain = _feltNet = _feltMean = _nn = _nm = _mm = _ng = _mg = 0;
            _feltSide = 0;
            _alone = false;
        }
    }
}
