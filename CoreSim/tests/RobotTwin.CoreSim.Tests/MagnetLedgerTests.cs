using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-enerji-defteri] What the magnets give the bodies is what the bodies gain. The ledger booked a push's work over each
    /// substep's end velocity: a body set going from rest by a steady push was booked (k + 1)/k of what it gained in a step of
    /// k substeps; an outside tester's magnets read 81.0 mJ given for 64.8 mJ gained, 25 % over, pulling and pushing alike.
    /// Over the substep's mean velocity the books close.
    /// </summary>
    public class MagnetLedgerTests
    {
        private readonly ITestOutputHelper _out;

        public MagnetLedgerTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(90, 1)]     // unlike poles facing: pulled in
        [InlineData(-90, 1)]    // alike: pushed away
        [InlineData(90, 10)]    // pulled in at 4.2 m/s, just before the discs meet
        [InlineData(-90, 20)]
        public void WhatTheMagnetsGiveIsWhatTheBodyGains(double pitch, int steps)
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.4, 0.2, 0.02, new WorldPose { X = 0.05 }, "glass");
            plate.IsStatic = true;
            var held = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = 0, Z = 0.025, Pitch = 90 }, "steel");
            held.IsStatic = true;
            held.Parameters["magnet"] = "N42";
            // the free disc 20 mm on, centre to centre; turned round it faces the held one with the same pole
            double x = pitch > 0 ? 0.02 : 0.025;   // the disc's base: its +z face from there along its own axis
            var free = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = x, Z = 0.025, Pitch = pitch }, "steel");
            free.Parameters["magnet"] = "N42";
            free.MassKg = 0.00295;
            w.FrictionPairs = new System.Collections.Generic.List<FrictionPair> { new FrictionPair { A = "steel", B = "glass", StaticFriction = 0, KineticFriction = 0 } };
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.BodiesOf(free.Id).First();
            double ke0 = body.KineticEnergy;
            for (int i = 0; i < steps; i++) p.Advance(1e-3, null);
            double gained = body.KineticEnergy - ke0;
            double given = p.Energy.Sites.Where(s => s.Site == "mıknatıs").Sum(s => s.To == EnergyAccount.Mechanical ? s.Joules : -s.Joules);
            _out.WriteLine($"pitch {pitch}, {steps} step(s): the magnets gave {given * 1e6:F3} µJ, the disc gained {gained * 1e6:F3} µJ ({given / gained - 1:P2}); it moved {(body.Position.X - x) * 1000:F3} mm");
            Assert.True(gained > 0, "the disc set going");
            Assert.InRange(given / gained, 0.99, 1.01);
        }
    }
}
