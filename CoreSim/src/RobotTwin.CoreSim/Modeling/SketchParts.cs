using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Modeling
{
    public sealed partial class ConstrainedSketch
    {
        /// <summary>
        /// [b50-kucuk-duzenleyiciler] What is picked as a sketch of its own (to copy): the entities with their points, the
        /// points picked alone, and the relations and dimensions that hold wholly within them. A point fixed in place is
        /// not fixed in the copy, which goes somewhere else.
        /// </summary>
        public ConstrainedSketch Part(IEnumerable<string> ids)
        {
            var kept = new HashSet<string>(ids, StringComparer.Ordinal);
            var part = Clone();
            part.Entities.RemoveAll(e => !kept.Contains(e.Id));
            foreach (var e in part.Entities)
                foreach (var p in PointsOf(e)) kept.Add(p);
            part.Points.RemoveAll(p => !kept.Contains(p.Id));
            part.Constraints.RemoveAll(c => c.Kind == SketchConstraintKind.Fix || !kept.Contains(c.A) || (c.B != null && !kept.Contains(c.B)) || (c.C != null && !kept.Contains(c.C)));
            return part;
        }

        private static IEnumerable<string> PointsOf(SketchEntity e) =>
            new[] { e.Start, e.End, e.Center }.Where(p => p != null).Select(p => p!).Concat(e.Through ?? Enumerable.Empty<string>());

        /// <summary>
        /// Puts a copied part in, its lower left point corner at (<paramref name="x"/>, <paramref name="y"/>), everything under
        /// ids of its own and its relations with it. The new entities' ids, and those of points that stand alone.
        /// </summary>
        public List<string> Insert(ConstrainedSketch part, double x, double y)
        {
            var from = part.Clone();
            if (from.Points.Count == 0) return new List<string>();
            var made = new Dictionary<string, string>(StringComparer.Ordinal);
            string? New(string? id) => id != null && made.TryGetValue(id, out var to) ? to : null;
            double dx = x - from.Points.Min(p => p.X), dy = y - from.Points.Min(p => p.Y);
            foreach (var p in from.Points) made[p.Id] = AddPoint(p.X + dx, p.Y + dy).Id;
            var result = new List<string>();
            var held = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in from.Entities)
            {
                foreach (var p in PointsOf(e)) held.Add(p);
                string prefix = new string(e.Id.TakeWhile(char.IsLetter).ToArray());
                string id = Next(prefix.Length > 0 ? prefix : "L", Entities.Select(q => q.Id));
                made[e.Id] = id;
                e.Id = id;
                e.Start = New(e.Start);
                e.End = New(e.End);
                e.Center = New(e.Center);
                e.Through = e.Through?.Select(p => made[p]).ToList();
                Entities.Add(e);
                result.Add(id);
            }

            foreach (var c in from.Constraints)
            {
                if (New(c.A) is not { } a || (c.B != null && New(c.B) == null) || (c.C != null && New(c.C) == null)) continue;
                c.Id = Next("C", Constraints.Select(q => q.Id));
                c.A = a;
                c.B = New(c.B);
                c.C = New(c.C);
                Constraints.Add(c);
            }

            result.AddRange(from.Points.Where(p => !held.Contains(p.Id)).Select(p => made[p.Id]));
            return result;
        }
    }
}
