using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tasan-defter] What a step booked is taken off the books when it is taken back (Mechanics/PhysicsScene.Parting.cs). Where speeds ran away in it, to no number or so far that the sum of
    /// them and of what was there has lost what was there, that takes nothing back: the parts stood where they had, and the ground had pushed them with "not a number" for good. The books are
    /// laid anew then: what was in them as the step began, and what those did in it that are not taken back.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private readonly Vec3[] _momLinearFrom = new Vec3[MomentumKinds], _momAngularFrom = new Vec3[MomentumKinds];
        private readonly Dictionary<string, double> _pairWorkFrom = new Dictionary<string, double>();
        private (double Air, double Prop, double Wheel, double Damping, double Surface, double Heat) _worksFrom;
        private Vec3 _spinsFrom;

        private void KeepBooksFrom()
        {
            FoldGround();
            Array.Copy(_momLinear, _momLinearFrom, MomentumKinds);
            Array.Copy(_momAngular, _momAngularFrom, MomentumKinds);
            _worksFrom = (_airWork, _propWork, _wheelWork, _dampingWork, _surfaceWork, ContactHeatTotal);
            _spinsFrom = DriveSpins();
            _pairWorkFrom.Clear();
            foreach (var (site, work) in _pairWork) _pairWorkFrom[site] = work;
        }

        private static bool RunsAway(SceneBody b) => !(b.Velocity.LengthSquared < 1e10 && b.AngularVelocity.LengthSquared < 1e12);

        private void LayBooksAnew(HashSet<SceneBody> back, HashSet<SceneBody> warmed)
        {
            FoldGround();
            Array.Copy(_momLinearFrom, _momLinear, MomentumKinds);
            Array.Copy(_momAngularFrom, _momAngular, MomentumKinds);
            (_airWork, _propWork, _wheelWork, _dampingWork, _surfaceWork, ContactHeatTotal) = _worksFrom;
            _pairWork.Clear();
            foreach (var (site, work) in _pairWorkFrom) _pairWork[site] = work;

            Vec3 linear = Vec3.Zero, angular = DriveSpins() - _spinsFrom;   // (what those that stay had more of as the step ended: of the ground, but for what others gave)
            foreach (var b in Bodies)
            {
                if (b.IsStatic || back.Contains(b)) continue;
                var w = b.StepWork;
                (_airWork, _propWork, _wheelWork, _dampingWork, _surfaceWork) = (_airWork + w.Air, _propWork + w.Prop, _wheelWork + w.Wheel, _dampingWork + w.Damping, _surfaceWork + w.Surface);
                if (b.PairMore.Site is { } site && b.PairMore.Work != 0) BookPairWork(site, b.PairMore.Work);
                for (int g = 0; g < SceneBody.Givers.Length; g++)
                {
                    Vec3 gave = b.StepGiven[2 * g], turned = b.StepGiven[2 * g + 1];
                    _momLinear[(int)SceneBody.Givers[g]] += gave;
                    _momAngular[(int)SceneBody.Givers[g]] += turned;
                    (linear, angular) = (linear - gave, angular - turned);
                }

                if (b.Sheet != null) continue;
                var (p, l) = Own(b, b.Mass, b.Inertia);
                var now = (b.Position, b.Orientation, b.Velocity, b.AngularVelocity);
                (b.Position, b.Orientation, b.Velocity, b.AngularVelocity) = (b.StepFrom.Position, b.StepFrom.Orientation, b.StepFromVelocity, b.StepFrom.Spin);
                var (p0, l0) = Own(b, b.Mass, b.Inertia);
                (b.Position, b.Orientation, b.Velocity, b.AngularVelocity) = now;
                (linear, angular) = (linear + p - p0, angular + l - l0);
            }

            foreach (var o in Holds)
            {
                if (back.Contains(o.Body)) continue;
                var push = o.Angular ? Vec3.Zero : o.Direction * o.StepImpulse;
                _momLinear[(int)MomentumSource.Outside] += push;
                _momAngular[(int)MomentumSource.Outside] += o.StepTwist;
                (linear, angular) = (linear - push, angular - o.StepTwist);
            }

            _momLinear[(int)MomentumSource.Ground] += linear;
            _momAngular[(int)MomentumSource.Ground] += angular;

            foreach (var (_, _, heat) in _stepHeats) ContactHeatTotal += heat;
            foreach (var still in warmed)
            {
                still.ContactHeat = still.StepFrom.Heat;
                if (still.ContactHeatCells is { } cells && still.StepFromHeatCells?.Length == cells.Length) Array.Copy(still.StepFromHeatCells, cells, cells.Length);
            }

            foreach (var (still, _, heat, cell) in _stillHeats)
            {
                if (!warmed.Contains(still)) continue;
                still.ContactHeat += heat;
                if (still.ContactHeatCells is { } cells && cell >= 0 && cell < cells.Length) cells[cell] += heat;
            }
        }
    }
}
