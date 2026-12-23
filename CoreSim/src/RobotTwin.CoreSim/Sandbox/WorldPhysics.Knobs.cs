using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [pot-mil] What of a part turns by hand: a potentiometer's shaft, a trimmer's screw, a joystick's lever. It stands where
        /// the part's value says, holds there by its own friction (the lever by its springs), stops at its ends and takes its
        /// wiper along, so an arm or a gear on it is read as a sensor of its angle is. It was a hub of ten grams that turned
        /// round and round, on a part of a gram and a half, and the part's value never knew.
        /// </summary>
        public sealed class KnobShaft
        {
            /// <summary>The panel pot's travel from stop to stop (°), and its torque (N·m; an RK09 is 280° ± 5°, 2 to 20 mN·m).</summary>
            public const double PotTravel = 280, PotTorque = 0.006;

            /// <summary>A 3296 trimmer's screw: 25 turns, at most 35 mN·m to start it.</summary>
            public const double ScrewTravel = 25 * 360, ScrewTorque = 0.02;

            /// <summary>A thumb stick's lever: 25° either way, about 10 mN·m on its springs at the stop.</summary>
            public const double StickTravel = 50, StickTorque = 0.010;

            private readonly Potentiometer? _pot;
            private readonly ControlledSource? _stick;
            private readonly double _travel, _torque;
            private double _start, _given, _read;

            private KnobShaft(Potentiometer? pot, ControlledSource? stick, double travel, double torque)
            {
                (_pot, _stick, _travel, _torque) = (pot, stick, travel * Math.PI / 180, torque);
                _start = _given = Value;
            }

            /// <summary>Whether a turning output of this name is one a hand turns.</summary>
            public static bool Is(string? port) => port is "knob" or "screw" or "stick";

            internal static KnobShaft? Of(string? port, AnalogDevice device) => port switch
            {
                "knob" when device is Potentiometer p => new KnobShaft(p, null, PotTravel, PotTorque),
                "screw" when device is Potentiometer p => new KnobShaft(p, null, ScrewTravel, ScrewTorque),
                "stick" when device is ControlledSource { Ratiometric: true } s => new KnobShaft(null, s, StickTravel, StickTorque),
                _ => null
            };

            /// <summary>The wiper's place, 0 to 1.</summary>
            private double Value
            {
                get => _pot?.Position ?? Math.Max(0, Math.Min(1, _stick!.Level));
                set
                {
                    if (_pot != null) _pot.Position = value;
                    else _stick!.Level = value;
                }
            }

            /// <summary>Before the bodies' step: its friction or springs, and its stops as far off as its value leaves them.</summary>
            internal void Hold(SceneJoint shaft)
            {
                // set by hand on the panel or by the API while it runs: the shaft stands there from now on, where it is
                if (Value != _given) _start = (_given = Value) + shaft.Angle / _travel;
                // clockwise, seen on its end, is up: against the axis that points out of the part
                shaft.Lower = -(1 - _start) * _travel;
                shaft.Upper = _start * _travel;
                shaft.Drive = JointDrive.None;
                shaft.MotorTorque = 0;
                if (_stick == null)
                {
                    shaft.Friction = _torque;
                    return;
                }

                shaft.SpringStiffness = _torque / (_travel / 2);
                shaft.SpringDamping = 2e-5;
                shaft.Friction = 0.02 * _torque;
            }

            /// <summary>After it: the wiper goes where the shaft went (not for the last bits of a solve that holds it).</summary>
            internal void Follow(SceneJoint shaft)
            {
                if (Math.Abs(shaft.Angle - _read) < 1e-6) return;
                _read = shaft.Angle;
                Value = Math.Max(0, Math.Min(1, _start - shaft.Angle / _travel));
                _given = Value;
            }
        }
    }
}
