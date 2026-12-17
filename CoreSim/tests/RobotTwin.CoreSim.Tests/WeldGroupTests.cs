using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kaynak-obek] A welded group lasts from step to step: made once while its welds stay, gathered from its parts only when
    /// something touched one of them, and its welds' loads those of the tree a search over every weld gave.
    /// </summary>
    public class WeldGroupTests
    {
        private readonly ITestOutputHelper _out;

        public WeldGroupTests(ITestOutputHelper output) => _out = output;

        private static SceneJoint Weld(PhysicsScene s, SceneBody parent, SceneBody child, Vec3 anchor)
        {
            var j = s.AddJoint(JointKind.Fixed, parent, child, anchor, Vec3.UnitZ);
            j.Weld = true;
            return j;
        }

        /// <summary>A spine with teeth welded along it, each tooth with a tip welded on: 1 + 2·teeth parts.</summary>
        private static (List<SceneBody> Parts, List<SceneJoint> ToothWelds, List<SceneJoint> TipWelds) Comb(PhysicsScene s, int teeth, double z)
        {
            var parts = new List<SceneBody>();
            var toothWelds = new List<SceneJoint>();
            var tipWelds = new List<SceneJoint>();
            double pitch = 0.03, length = pitch * teeth;
            var spine = s.AddBody(SceneBody.Box("spine", new Vec3(length, 0.04, 0.02), 2.0, new Vec3(0, 0, z + 0.01)));
            parts.Add(spine);
            for (int i = 0; i < teeth; i++)
            {
                double x = -length / 2 + pitch * (i + 0.5);
                var tooth = s.AddBody(SceneBody.Box($"tooth{i}", new Vec3(0.01, 0.01, 0.04), 0.02 + 0.001 * i, new Vec3(x, 0, z + 0.04)));
                var tip = s.AddBody(SceneBody.Box($"tip{i}", new Vec3(0.02, 0.01, 0.01), 0.005, new Vec3(x + 0.005, 0, z + 0.065)));
                toothWelds.Add(Weld(s, spine, tooth, new Vec3(x, 0, z + 0.02)));
                tipWelds.Add(Weld(s, tooth, tip, new Vec3(x, 0, z + 0.06)));
                parts.Add(tooth);
                parts.Add(tip);
            }

            return (parts, toothWelds, tipWelds);
        }

        private static (Vec3 P, Vec3 L) Momentum(List<SceneBody> parts)
        {
            Vec3 p = Vec3.Zero, l = Vec3.Zero;
            foreach (var b in parts)
            {
                p += b.Velocity * b.Mass;
                l += Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity + b.Position.Cross(b.Velocity * b.Mass);
            }

            return (p, l);
        }

        [Fact]
        public void AGroupNothingTouchesIsMadeOnceAndItsPartsStayWhereTheySitInIt()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var (parts, _, _) = Comb(s, 40, 1.0);
            var spin = new Vec3(2, 0.7, 5);
            var com = Vec3.Zero;
            double mass = 0;
            foreach (var b in parts)
            {
                com += b.Position * b.Mass;
                mass += b.Mass;
            }

            com /= mass;
            foreach (var b in parts)
            {
                b.AngularDrag = 0;
                b.AngularVelocity = spin;
                b.Velocity = new Vec3(0.3, -0.1, 0.2) + spin.Cross(b.Position - com);
            }

            var spine = parts[0];
            var far = parts[^1];
            var seat = spine.Orientation.InverseRotate(far.Position - spine.Position);
            var facing = spine.Orientation.Conjugate * far.Orientation;
            var (p0, l0) = Momentum(parts);
            for (int i = 0; i < 2000; i++) s.Step(1e-3);
            var (p1, l1) = Momentum(parts);
            double moved = (spine.Orientation.InverseRotate(far.Position - spine.Position) - seat).Length;
            var rel = spine.Orientation.Conjugate * far.Orientation;
            double turned = 2 * Math.Acos(Math.Min(1, Math.Abs((rel * facing.Conjugate).W)));
            _out.WriteLine($"{parts.Count} parts, 2000 steps: the groups made {s.WeldGroupings} time(s), gathered from their parts {s.WeldGatherings} time(s)");
            _out.WriteLine($"the far tip moved {moved:E2} m and turned {turned:E2} rad in the spine's frame; momentum off by {(p1 - p0).Length / p0.Length:E2}, angular by {(l1 - l0).Length / l0.Length:E2}");
            Assert.Equal(1, s.WeldGroupings);
            Assert.Equal(1, s.WeldGatherings);
            Assert.True(moved < 1e-12, "a part keeps its seat in the group to the last bits");
            Assert.True(turned < 1e-7, "and its facing");
            Assert.True((p1 - p0).Length < 1e-9 * p0.Length, "nothing pushes it: its momentum stays");
            Assert.True((l1 - l0).Length < 0.02 * l0.Length, "and (but for the gyroscopic step's damping) its angular momentum");
        }

        [Fact]
        public void WhatIsDoneToOnePartBetweenTwoStepsReachesTheGroup()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var (parts, _, _) = Comb(s, 10, 1.0);
            double mass = 0;
            foreach (var b in parts) mass += b.Mass;
            for (int i = 0; i < 20; i++) s.Step(1e-3);
            Assert.Equal(1, s.WeldGatherings);

            // a push on one tip: its velocity changed from outside
            var tip = parts[^1];
            var kick = new Vec3(0, 3, 0);
            tip.Velocity += kick;
            s.Step(1e-3);
            var (p, _) = Momentum(parts);
            _out.WriteLine($"after a {tip.Mass * kick.Length:E2} kg·m/s push on a tip the group carries {p.Length:E6} (gatherings {s.WeldGatherings})");
            Assert.Equal(2, s.WeldGatherings);
            Assert.True((p - kick * tip.Mass).Length < 1e-12, "the push is the group's momentum now");
            Assert.True(parts[0].AngularVelocity.Length > 1e-3, "and, off its centre, turns it");

            for (int i = 0; i < 20; i++) s.Step(1e-3);
            Assert.Equal(2, s.WeldGatherings);

            // a part grown heavier (a vessel filled): the group's mass and its centre follow
            var before = parts[0].Velocity;
            var (pBefore, _) = Momentum(parts);
            var brought = tip.Velocity * (3 * tip.Mass);   // what the mass it gained carries at the tip's velocity
            tip.Mass *= 4;
            s.Step(1e-3);
            Assert.Equal(3, s.WeldGatherings);
            var (p2, _) = Momentum(parts);
            Assert.True((p2 - pBefore - brought).Length < 1e-12, "the group's momentum is its parts', the heavier one's too");
            Assert.True((parts[0].Velocity - before).Length > 0, "the same momentum on a heavier group: another velocity");

            // a part moved by hand: it stays where it was put
            var spine = parts[0];
            var tooth = parts[1];
            var seat = spine.Orientation.InverseRotate(tooth.Position - spine.Position);
            tooth.Position += spine.Orientation.Rotate(new Vec3(0, 0.02, 0));
            s.Step(1e-3);
            Assert.Equal(4, s.WeldGatherings);
            for (int i = 0; i < 50; i++) s.Step(1e-3);
            var now = spine.Orientation.InverseRotate(tooth.Position - spine.Position);
            Assert.True((now - seat - new Vec3(0, 0.02, 0)).Length < 1e-9, "its new seat is kept");
            Assert.Equal(1, s.WeldGroupings);
        }

        [Fact]
        public void AWeldTakenOutOrPutInMakesTheGroupsAnew()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var (parts, toothWelds, _) = Comb(s, 6, 1.0);
            for (int i = 0; i < 5; i++) s.Step(1e-3);
            Assert.Equal(1, s.WeldGroupings);

            toothWelds[2].Enabled = false;   // a tooth and its tip let go: two groups
            parts[5].Velocity = new Vec3(0, 0, 1);
            parts[6].Velocity = new Vec3(0, 0, 1);
            for (int i = 0; i < 100; i++) s.Step(1e-3);
            Assert.Equal(2, s.WeldGroupings);
            Assert.True(parts[5].Position.Z - parts[0].Position.Z > 0.09, "the tooth let go flies off with its tip");
            Assert.True(Math.Abs((parts[6].Position - parts[5].Position).Length - 0.025495) < 1e-5, "which stays on it");

            var extra = s.AddBody(SceneBody.Box("extra", new Vec3(0.01, 0.01, 0.01), 0.01, new Vec3(0.3, 0, 1.0)));
            for (int i = 0; i < 5; i++) s.Step(1e-3);
            Assert.Equal(3, s.WeldGroupings);   // (a body more in the scene: the places are counted again)
            Weld(s, parts[0], extra, new Vec3(0.2, 0, 1.0));
            for (int i = 0; i < 5; i++) s.Step(1e-3);
            Assert.Equal(4, s.WeldGroupings);
            var gap = parts[0].Orientation.InverseRotate(extra.Position - parts[0].Position);
            for (int i = 0; i < 100; i++) s.Step(1e-3);
            Assert.True((parts[0].Orientation.InverseRotate(extra.Position - parts[0].Position) - gap).Length < 1e-12, "the part welded on rides with the spine");
            Assert.Equal(4, s.WeldGroupings);
        }

        [Fact]
        public void EveryWeldOfABigGroupCarriesWhatHangsBeyondIt()
        {
            // 201 parts resting on the ground on their spine: each tooth's weld carries the tooth and its tip, each tip's the tip
            var s = new PhysicsScene();
            var (parts, toothWelds, tipWelds) = Comb(s, 100, 0);
            // two welds closing loops (tooth to tooth): statically indeterminate, they share no load
            var loopA = Weld(s, parts[1], parts[3], (parts[1].Position + parts[3].Position) * 0.5);
            var loopB = Weld(s, parts[21], parts[23], (parts[21].Position + parts[23].Position) * 0.5);
            for (int i = 0; i < 1500; i++) s.Step(1e-3);
            double worstTooth = 0, worstTip = 0, worstMoment = 0;
            for (int i = 0; i < toothWelds.Count; i++)
            {
                SceneBody tooth = parts[1 + 2 * i], tip = parts[2 + 2 * i];
                double beyond = (tooth.Mass + tip.Mass) * 9.80665;
                worstTooth = Math.Max(worstTooth, Math.Abs(toothWelds[i].ReactionForce.Z / beyond - 1));
                worstTip = Math.Max(worstTip, Math.Abs(tipWelds[i].ReactionForce.Z / (tip.Mass * 9.80665) - 1));
                // the tip sits 5 mm off the tooth's axis: its weight's moment about the tooth's weld
                worstMoment = Math.Max(worstMoment, Math.Abs(Math.Abs(toothWelds[i].ReactionTorque.Y) / (tip.Mass * 9.80665 * 0.005) - 1));
            }

            _out.WriteLine($"{parts.Count} parts at rest: a tooth's weld off its load by at most {worstTooth:P2}, a tip's by {worstTip:P2}, the tip's moment by {worstMoment:P2}");
            _out.WriteLine($"the two welds closing loops carry {loopA.ReactionForce.Length:E2} and {loopB.ReactionForce.Length:E2} N; groups made {s.WeldGroupings}, gathered {s.WeldGatherings}");
            Assert.True(worstTooth < 0.02 && worstTip < 0.02, "each weld holds up what is beyond it");
            Assert.True(worstMoment < 0.05, "and its moment");
            Assert.True(loopA.ReactionForce.Length == 0 && loopB.ReactionForce.Length == 0, "a weld closing a loop is left out of the tree");
            Assert.Equal(1, s.WeldGroupings);
        }
    }
}
