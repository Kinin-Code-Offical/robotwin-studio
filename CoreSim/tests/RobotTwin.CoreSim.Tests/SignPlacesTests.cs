using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[isaret-yeri] The supply and ground signs of a ready circuit stand clear of its parts, of the net labels beside them and of one another.</summary>
    public class SignPlacesTests
    {
        private readonly ITestOutputHelper _out;

        public SignPlacesTests(ITestOutputHelper output) => _out = output;

        public static IEnumerable<object[]> Names() => CircuitExamples.Names.Concat(new[] { "line-follower", "obstacle-avoider", "quadcopter" }).Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(Names))]
        public void NoSignCoversAnything(string name)
        {
            var lib = PartLibrary.Default;
            var s = name switch
            {
                "line-follower" => VehicleTemplates.LineFollower(lib),
                "obstacle-avoider" => VehicleTemplates.ObstacleAvoider(lib),
                "quadcopter" => VehicleTemplates.MicroQuadcopter(lib),
                _ => CircuitExamples.Build(name, lib)!,
            };
            if (!CircuitExamples.Names.Contains(name)) SchematicTidy.Apply(s, lib);

            var drawn = new List<(string What, bool Sign, double X0, double Y0, double X1, double Y1)>();
            foreach (var p in s.Parts)
            {
                var def = lib.Get(p.PartId);
                if (def.Symbol == SymbolKind.Ground) drawn.Add((p.RefDes + " GND", true, p.Position.X - 1.3, p.Position.Y - 0.1, p.Position.X + 1.3, p.Position.Y + 0.9));
                else if (def.Symbol == SymbolKind.PowerRail) drawn.Add((p.RefDes + " " + p.Parameters.GetValueOrDefault("net"), true, p.Position.X - 0.9, p.Position.Y - 1.9, p.Position.X + 0.9, p.Position.Y + 0.2));
                else
                {
                    GridPoint a = p.Transform(-def.HalfWidth, -def.HalfHeight), b = p.Transform(def.HalfWidth, def.HalfHeight);
                    drawn.Add((p.RefDes, false, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
                }
            }

            foreach (var l in s.Labels)
            {
                // as wide as it is drawn at full size, away from the part whose pin it is on
                double wide = 1.2 + 0.45 * l.Name.Length;
                bool left = s.Parts.Any(p => lib.Get(p.PartId).Pins.Select(q => p.Transform(q.X, q.Y)).ToList() is var tips && tips.Any(t => Near(t, l.Position)) && tips.Max(t => t.X) > l.Position.X + 0.8);
                drawn.Add(("label " + l.Name, false, l.Position.X - (left ? wide : 0), l.Position.Y - 0.6, l.Position.X + (left ? 0 : wide), l.Position.Y + 0.6));
            }

            var over = (from i in Enumerable.Range(0, drawn.Count)
                        from k in Enumerable.Range(0, drawn.Count)
                        let a = drawn[i]
                        let b = drawn[k]
                        where a.Sign && i != k && (!b.Sign || i < k) && a.X0 < b.X1 && b.X0 < a.X1 && a.Y0 < b.Y1 && b.Y0 < a.Y1
                        select a.What + " over " + b.What).ToList();
            _out.WriteLine($"{drawn.Count(d => d.Sign)} signs, {s.Labels.Count} labels: {s.Labels.Count(l => l.Name is "GND" or "5V" or "3V3" or "VBAT")} of them supplies");
            Assert.Empty(over);
            Assert.Contains(drawn, d => d.Sign);
        }

        private static bool Near(GridPoint a, GridPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 0.1;
    }
}
