using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tasiyan-geri] A blow that breaks or bends a part comes again on what is left: the step is taken back. On a cart moved by hand they are put
    /// back where they stood on the cart, so what breaks on it goes on as on one that stands (Galileo).
    /// </summary>
    public class BreakOnACartTests
    {
        private readonly ITestOutputHelper _out;

        public BreakOnACartTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Held(WorldDocument w, double x, double y, double z, double px, double pz)
        {
            var o = w.AddBody("box", x, y, z, new WorldPose { X = px, Z = pz }, "ÇELİK");
            o.Parameters[WorldPhysics.KinematicKey] = "1";
            return o;
        }

        /// <summary>Where the watched thing is on the cart at the end, and how much broke and bent.</summary>
        private (Vec3 At, int Breaks, double Bent) Run(string what, double speed)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            const double top = 1.05;
            var plate = Held(w, 0.8, 0.4, 0.05, 0, 1);
            WorldObject watched;
            if (what == "glass")
                watched = w.AddBody("box", 0.2, 0.02, 0.01, new WorldPose { Z = top + 0.5, Pitch = 12 }, "CAM");
            else
            {
                var block = Held(w, 0.05, 0.05, 0.1, -0.1, top);
                var strip = w.AddBody("box", 0.15, 0.02, 0.003, new WorldPose { Z = top + 0.1 }, "PLA");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = strip.Id, ObjectB = block.Id, AnchorX = -0.075, AnchorZ = top + 0.1 });
                watched = w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { X = 0.06, Z = top + 0.4 }, "ÇELİK");
            }

            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies)
            {
                b.LinearDrag = b.AngularDrag = 0;
                b.Velocity += new Vec3(speed, 0, 0);
            }

            var cart = p.Scene.Bodies.First(b => b.Tag == plate);
            var body = p.Scene.Bodies.First(b => b.Tag == watched);
            if (what != "glass") body.Velocity += new Vec3(0, 0, -3);   // (falling alone it brings the strip to its yield and no further)
            for (int i = 0; i < 0.45 / p.Step; i++) p.Advance(p.Step, null);
            var at = body.Position - cart.Position;
            double bent = p.Bends.Sum(b => b.Angle) * 180 / Math.PI;
            _out.WriteLine($"{what} at {speed} m/s: ({at.X * 1e3:F3}, {at.Y * 1e3:F3}, {at.Z * 1e3:F3}) mm on the cart, {p.Breaks.Count} breaks, bent {bent:F2} degrees");
            return (at, p.Breaks.Count, bent);
        }

        [Theory]
        [InlineData("glass", 1, 0.05)]
        [InlineData("strip", 1, 0.05)]
        [InlineData("glass", 12, 8)]   // (as far as their contacts are made at that speed: 2 cm apart, by the speed of each and not between them)
        [InlineData("strip", 12, 4)]
        public void WhatBreaksOnACartGoesOnAsOnOneStanding(string what, double speed, double within)
        {
            var still = Run(what, 0);
            var goes = Run(what, speed);
            Assert.True(still.Breaks > 0 || still.Bent > 1, "nothing broke or bent");
            Assert.Equal(still.Breaks, goes.Breaks);
            Assert.InRange(goes.Bent, still.Bent - 0.2, still.Bent + 0.2);
            Assert.InRange((goes.At - still.At).Length, 0, within * 1e-3);   // (put back in the world alone, 1 mm behind at 1 m/s, 14 and 92 at 12)
        }
    }
}
