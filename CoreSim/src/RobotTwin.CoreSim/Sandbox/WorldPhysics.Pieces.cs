using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kirilma-sonuclari] What a break changes beside the bodies (Sandbox/WorldPhysics.Fracture.cs). Each piece is a part of its own to
    /// everything that acts on parts: it has its share of the heat where it was in the part, its own surface to the air and to what it
    /// touches, its own face to the wind, and steel or a magnet broken in two is two of them. The part's other pieces used to take no heat,
    /// no wind and no magnet's pull, the one that went on as the part kept the whole's, and grew back to the whole's shape as it warmed.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The piece (or the whole part) a body is.</summary>
        private static Item OwnerOf(Item it, SceneBody body) => it.Parts?.Find(p => ReferenceEquals(p.Body, body)) ?? it;

        /// <summary>A part's nodes: its own, and where it is broken each piece's.</summary>
        private IEnumerable<ThermalNode> NodesOf(ThermalNode n)
        {
            yield return n;
            if (n.Item.Parts == null) yield break;
            foreach (var p in n.Item.Parts)
                if (_thermalByBody.TryGetValue(p.Body, out var piece)) yield return piece;
        }

        /// <summary>
        /// A part's temperature in each cell of a grid laid over it while it was whole (its body's frame then), wherever its pieces are now:
        /// what a recording made from the start of the run goes on with. Null for a part with no temperature of its own.
        /// </summary>
        public double[]? TemperaturesOver(string objectId, HeatGrid grid)
        {
            if (!_thermal.TryGetValue(objectId, out var whole)) return null;
            if (whole.Item.Parts == null && whole.Field is { } one && one.Count == grid.Count) return one.T;
            var nodes = NodesOf(whole).ToList();
            var t = new double[grid.Count];
            for (int c = 0; c < t.Length; c++)
            {
                var p = grid.Centre(c);
                var n = nodes.OrderBy(k => Apart(k.Item.Body, p - k.Item.InWhole)).First();
                t[c] = n.Field is { } f ? f.T[f.Grid.CellAt(p - n.Item.InWhole)] : n.T;
            }

            return t;
        }

        /// <summary>
        /// A part of <paramref name="it"/> (<paramref name="body"/>) is now <paramref name="bodies"/>, the first of them the same body, each
        /// with its middle at <paramref name="offsets"/> in the frame the part had.
        /// </summary>
        private void Settle(Item it, SceneBody body, IReadOnlyList<SceneBody> bodies, IReadOnlyList<Vec3> offsets)
        {
            var owner = OwnerOf(it, body);
            var centre = owner.Centre;
            var place = owner.InWhole;
            var items = new List<Item> { owner };
            for (int i = 1; i < bodies.Count; i++)
            {
                var piece = new Item { Object = it.Object, Body = bodies[i], ShapeTurn = it.ShapeTurn, Centre = centre + it.ShapeTurn.Rotate(offsets[i]), InWhole = place + offsets[i] };
                (it.Parts ??= new List<Item>()).Add(piece);
                items.Add(piece);
            }

            owner.Centre = centre + it.ShapeTurn.Rotate(offsets[0]);
            owner.InWhole = place + offsets[0];
            owner.HasPrev = false;
            body.Plate = null;   // what falls as a sheet falls is no sheet now
            foreach (var b in bodies) _surfaceSamples.Remove(b);
            if (_airBoxes != null && _airBoxes.RemoveAll(a => ReferenceEquals(a.Item, it)) > 0 && _airBoxes.Count == 0) _airBoxes = null;   // the box of air was the whole part's
            Sdk?.Parted(bodies);
            ShareHeat(body, items, offsets);
            PartMagnets(items);
        }

        /// <summary>The part's heat on its pieces, as it lay in it.</summary>
        private void ShareHeat(SceneBody body, List<Item> items, IReadOnlyList<Vec3> offsets)
        {
            if (!_thermalByBody.TryGetValue(body, out var old)) return;
            var field = old.Field;
            double capacity = old.Capacity, was = old.T, mass = items.Sum(p => p.Body.Mass), heat = 0, given = 0;
            var (grid, cells, c0) = (field?.Grid, field?.T.ToArray(), field?.C.ToArray());
            if (field == null) heat = capacity * was;
            else
                for (int c = 0; c < field.Count; c++) heat += c0![c] * cells![c];
            double At(Vec3 p) => grid == null ? was : cells![grid.CellAt(p)];

            // the paths it has by its joints, to be joined to the piece each is on; what it touches is found again
            var joined = new List<(ThermalLink Link, bool AtA)>();
            foreach (var (link, atA) in old.Links.ToList())
            {
                Detach(link);
                if (!link.Touch && !link.Radiation) joined.Add((link, atA));
            }

            _touching.Clear();
            _touchNow.Clear();
            foreach (var l in _thermalLinks.Where(l => l.Touch).ToList()) Detach(l);

            old.Links.Clear();
            old.Wet.Clear();
            old.Solids.Clear();
            old.CellLinks = null;
            old.RadiatedCells = old.CoveredCells = old.GroundCells = null;
            old.Radiated = old.Covered = old.GGround = old.Shaded = old.GStill = 0;
            var nodes = new List<ThermalNode>();
            for (int i = 0; i < items.Count; i++)
            {
                var b = items[i].Body;
                var size = SizeOf(b);
                var n = i == 0 ? old : new ThermalNode { Item = items[i], Material = old.Material, State = old.State, Melted = old.Melted };
                n.Capacity = capacity * b.Mass / mass;
                n.Area = Math.Max(1e-8, SkinOf(items[i], b));
                n.Across = Middle(size);
                (n.Rest, n.Ball) = (RestOver(size, b.EffectiveShape, n.Area), false);
                n.Solids.Add(b);
                n.Field = old.Devices.Count == 0 && b.Pieces == null ? BuildHeatField(b, n.Material, n.Capacity, n.Area) : null;
                if (n.Field is { } f)
                {
                    for (int c = 0; c < f.Count; c++) f.T[c] = f.T0[c] = At(f.Grid.Centre(c) + offsets[i]);
                    n.T = f.Mean();
                }
                else n.T = grid == null ? was : MeanNear(i);

                n.T0 = n.T;
                given += n.Capacity * n.T;
                _thermalByBody[b] = n;
                KeepContactHeatByCells(n, b);   // [temas-isisi-yeri]
                nodes.Add(n);
                if (i > 0) _thermalNodes.Add(n);
                // its shape is the one it has at this temperature: it grows and shrinks from there
                double grown = 1 + n.Material.Alpha * (n.T - _ambient);
                if (b.Shape is { } shape && double.IsFinite(grown) && n.Material.Alpha > 0 && shape.Grown(1 / Math.Clamp(grown, 0.9, 1.1)) is { } cold) _drawn[b] = (cold, Math.Clamp(grown, 0.9, 1.1), Math.Clamp(grown, 0.9, 1.1));
                else _drawn.Remove(b);
            }

            // (a piece's cells are not the part's: what their rounding made or lost)
            double off = (heat - given) / nodes.Sum(n => n.Capacity);
            foreach (var n in nodes)
            {
                n.T += off;
                n.T0 = n.T;
                if (n.Field == null) continue;
                for (int c = 0; c < n.Field.Count; c++) n.Field.T0[c] = n.Field.T[c] += off;
            }

            foreach (var (link, atA) in joined)
            {
                var at = old;
                var world = old.Item.Body.Position;
                if (link.Joint != null && Scene.Joints.Find(j => j.Id == link.Joint) is { } sj)
                {
                    bool child = _thermalByBody.TryGetValue(sj.ChildBody, out var c) && nodes.Contains(c);
                    if (child) at = c!;
                    else if (sj.ParentBody != null && _thermalByBody.TryGetValue(sj.ParentBody, out var p) && nodes.Contains(p)) at = p;
                    world = sj.WorldAnchor;
                }

                if (atA) (link.A, link.CellA) = (at, CellOf(at, at.Item.Body, world));
                else (link.B, link.CellB) = (at, CellOf(at, at.Item.Body, world));
                _thermalLinks.Add(link);
                Attach(link.A, link, true);
                Attach(link.B, link, false);
            }

            BuildTouching();
            BuildRadiation();

            double MeanNear(int i)
            {
                double sum = 0, cap = 0;
                for (int c = 0; c < field!.Count; c++)
                {
                    var p = grid!.Centre(c);
                    int near = 0;
                    double least = double.PositiveInfinity;
                    for (int k = 0; k < items.Count; k++)
                    {
                        double d = Apart(items[k].Body, p - offsets[k]);
                        if (d < least) (near, least) = (k, d);
                    }

                    if (near != i) continue;
                    sum += c0![c] * cells![c];
                    cap += c0[c];
                }

                return cap > 0 ? sum / cap : At(offsets[i]);
            }
        }
    }
}
