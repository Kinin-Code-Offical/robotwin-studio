using System;
using System.Collections.Generic;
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
    /// [cizge-neden] The interaction graph is whole when nothing happens past it: a part of a ready world is pushed (3 cm/s), then warmed (40 K), and over the next second
    /// whatever changes by more than a micrometre or a ten-thousandth of a degree must be joined to it by the graph's edges, however many steps away. Heat shone from part
    /// to part, gears, ropes over wheels and slipstreams had no edge until a part changed here that nothing joined.
    /// </summary>
    public class InteractionCausalityTests
    {
        private const int PartsTried = 3;

        private readonly ITestOutputHelper _out;

        public InteractionCausalityTests(ITestOutputHelper output) => _out = output;

        private sealed class Links
        {
            private readonly Dictionary<string, string> _to = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public string Group(string a)
            {
                while (_to.TryGetValue(a, out var b)) a = b;
                return a;
            }

            public void Join(string a, string b)
            {
                if (a == InteractionGraph.World || b == InteractionGraph.World) return;   // the floor and the room move by nothing
                (a, b) = (Group(a), Group(b));
                if (a != b) _to[a] = b;
            }
        }

        private static WorldRunner Run(string world) => new WorldRunner(WorldCatalog.Build(world, PartLibrary.Default), new RunnerOptions { Firmware = false, CableRopes = true, Clock = 0 });

        private static Dictionary<string, (Vec3 At, double T)> Second(WorldRunner r, Links links)
        {
            var p = r.Physics!;
            for (int i = 0; i < 20; i++)
            {
                r.Step(0.05);
                foreach (var e in p.Graph().Edges) links.Join(e.A, e.B);
            }

            foreach (var c in p.InteractionChanges) links.Join(c.A, c.B);
            return r.World.Objects.ToDictionary(o => o.Id, o => (p.PoseOf(o.Id)?.Position ?? Vec3.Zero, p.TemperatureOf(o.Id)));
        }

        [Theory]
        [InlineData("sarkac")]
        [InlineData("surfaces")]
        [InlineData("sonar")]
        [InlineData("motor-wheel")]
        [InlineData("two-boards")]
        [InlineData("lake")]
        [InlineData("prop-stand")]
        [InlineData("factory-cell")]
        public void APartChangesNothingTheGraphDoesNotJoinItTo(string world)
        {
            Dictionary<string, (Vec3 At, double T)> still;
            var before = new Links();
            string[] parts;
            using (var r = Run(world))
            {
                still = Second(r, before);
                var pick = new Random(7);
                parts = r.World.Objects.Where(o => r.Physics!.BodiesOf(o.Id).Count > 0).OrderBy(_ => pick.Next()).Take(PartsTried).Select(o => o.Id).ToArray();
            }

            int tried = 0, touched = 0;
            foreach (string part in parts)
                foreach (bool warm in new[] { false, true })
                {
                    using var r = Run(world);
                    var p = r.Physics!;
                    var bodies = p.BodiesOf(part);
                    if (warm)
                    {
                        if (double.IsNaN(p.TemperatureOf(part))) continue;
                        p.SetTemperature(part, p.TemperatureOf(part) + 40);
                    }
                    else
                    {
                        if (bodies.All(b => b.IsStatic)) continue;
                        foreach (var b in bodies) b.Velocity += new Vec3(0.03, 0.02, 0.05);
                    }

                    var links = new Links();
                    var now = Second(r, links);
                    tried++;
                    foreach (var (id, (at, t)) in now)
                    {
                        var (was, wasT) = still[id];
                        double moved = (at - was).Length, warmed = double.IsNaN(t) ? 0 : Math.Abs(t - wasT);
                        if (moved < 1e-6 && warmed < 1e-4) continue;
                        touched++;
                        Assert.True(links.Group(id) == links.Group(part) || before.Group(id) == before.Group(part),
                            $"{(warm ? "warming" : "pushing")} {part} changed {id} ({moved * 1e3:G3} mm, {warmed:G3} K), and no edge leads there");
                    }
                }

            _out.WriteLine($"{world}: {tried} parts pushed or warmed, {touched} places changed, each joined to them");
            Assert.True(tried > 0 && touched > 0);
        }
    }
}
