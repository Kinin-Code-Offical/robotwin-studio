using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ui-sema-hiyerarsi] Labels turned into symbols and wires; the netlist never changes.</summary>
    public class SchematicTidyTests
    {
        [Fact]
        public void The_vehicle_schematics_get_symbols_and_keep_their_nets()
        {
            var lib = PartLibrary.Default;
            foreach (var build in new Func<PartLibrary, Schematic>[] { VehicleTemplates.LineFollower, l => VehicleTemplates.ObstacleAvoider(l), VehicleTemplates.MicroQuadcopter })
            {
                var s = build(lib);
                int labels = s.Labels.Count, parts = s.Parts.Count;
                var original = s.Parts.Select(p => p.RefDes).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var raw = s.BuildNetlist(lib);
                var r = SchematicTidy.Apply(s, lib);
                Assert.True(r.Symbols > 0, s.Title + ": no symbol");
                Assert.True(s.Labels.Count < labels, s.Title + ": labels " + labels + " -> " + s.Labels.Count);
                Assert.Equal(parts + r.Symbols, s.Parts.Count);
                // every pin of the original parts is on a net with the same pins of them, and the same name, as before
                var after = s.BuildNetlist(lib);
                foreach (var n in raw.Nets)
                {
                    var was = n.Connections.Where(c => original.Contains(c.RefDes)).Select(c => c.RefDes + "." + c.Pin).ToHashSet();
                    foreach (var c in n.Connections.Where(c => original.Contains(c.RefDes)))
                    {
                        var m = after.NetOf(c.RefDes, c.Pin);
                        Assert.NotNull(m);
                        var now = m!.Connections.Where(x => original.Contains(x.RefDes)).Select(x => x.RefDes + "." + x.Pin).ToHashSet();
                        Assert.True(was.SetEquals(now), s.Title + ": " + c.RefDes + "." + c.Pin);
                        if (!n.IsAutoNamed) Assert.Equal(n.Name.ToUpperInvariant(), m.Name.ToUpperInvariant());
                    }
                }
            }
        }
    }
}
