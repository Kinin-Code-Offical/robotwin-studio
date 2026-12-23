using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    public sealed partial class FbdProgram
    {
        /// <summary>[b50-kucuk-duzenleyiciler] The blocks given and the links between them, as a program of one network (to copy).</summary>
        public FbdProgram Part(FbdNetwork net, IEnumerable<string> ids)
        {
            var kept = new HashSet<string>(ids, StringComparer.Ordinal);
            var part = Load(new FbdProgram { Declarations = Declarations, Networks = { net } }.Save());
            part.Networks[0].Comment = "";
            part.Networks[0].Blocks.RemoveAll(b => !kept.Contains(b.Id));
            part.Networks[0].Links.RemoveAll(l => !kept.Contains(l.From) || !kept.Contains(l.To));
            return part;
        }

        /// <summary>
        /// Puts a copied part into a network, its upper left corner at (<paramref name="x"/>, <paramref name="y"/>): every
        /// block gets an id of its own, a timer or a counter whose name is taken the next free one, and the variables this
        /// program does not declare yet come with it. The new blocks' ids.
        /// </summary>
        public List<string> Insert(FbdNetwork net, FbdProgram part, double x, double y)
        {
            var from = Load(part.Save());
            var blocks = from.Networks.SelectMany(n => n.Blocks).Where(b => KindOf(b.Kind) != null).ToList();
            if (blocks.Count == 0) return new List<string>();
            var taken = new HashSet<string>(Networks.SelectMany(n => n.Blocks).Where(b => KindOf(b.Kind) is { Instance: true }).Select(b => b.Name)
                .Concat(StDeclarations.Read(Declarations).Select(v => v.Name)), StringComparer.OrdinalIgnoreCase);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in blocks.Where(b => KindOf(b.Kind)!.Instance && b.Name.Length > 0))
            {
                string name = InstanceNames.Free(b.Name, taken);
                taken.Add(name);
                if (name != b.Name) renamed[b.Name] = name;
                b.Name = name;
            }

            var made = new Dictionary<string, string>(StringComparer.Ordinal);
            double dx = x - blocks.Min(b => b.X), dy = y - blocks.Min(b => b.Y);
            foreach (var b in blocks)
            {
                string id = NewId(net, KindOf(b.Kind)!.Key);
                made[b.Id] = id;
                b.Id = id;
                b.X += dx;
                b.Y += dy;
                if (!KindOf(b.Kind)!.Instance) b.Name = InstanceNames.Follow(b.Name, renamed);
                net.Blocks.Add(b);
            }

            foreach (var l in from.Networks.SelectMany(n => n.Links))
                if (made.TryGetValue(l.From, out var a) && made.TryGetValue(l.To, out var c))
                    net.Links.Add(new FbdLink { From = a, Output = l.Output, To = c, Input = l.Input });
            Declarations = InstanceNames.Declared(Declarations, from.Declarations, blocks.Where(b => !KindOf(b.Kind)!.Instance).Select(b => b.Name).Concat(blocks.Select(b => b.Value)));
            return blocks.Select(b => b.Id).ToList();
        }
    }
}
