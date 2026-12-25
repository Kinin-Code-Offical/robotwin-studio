using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kirik-yuzey] How a part parts: where its crack goes and what surface it leaves (Mechanics/CrackSurface.cs). The crack's plane parts the solid, with
    /// its mass and its collisions; its roughness, small beside the part, is the drawn pieces' alone, and both sides of it fit.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The way each broken object's fibres run (its body's frame): along it, as it was whole.</summary>
        private readonly Dictionary<string, Vec3> _grains = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// [kirik-yuzey] The star a blow opens in a brittle plate: where it struck, the plate's normal and thickness, and its cracks, each with the one it
        /// shares a piece with next to it.
        /// </summary>
        private sealed class Star
        {
            public Vec3 Point, Normal;
            public double Thick;
            public List<CrackSurface> Cracks = new List<CrackSurface>();
        }

        /// <summary>How wide a plate is over its length at the least, and how thin over its width at the most, to part in a star; and the fewest and the most cracks of one.</summary>
        private const double Broad = 0.35, Flat = 1.0 / 6;

        private const int FewestRays = 4, MostRays = 14;

        /// <summary>
        /// Whether a brittle plate parts round a point instead of across: where what struck it, or stands on it, is near the section that gives. The cracks
        /// are as many as the blow's speed over the slowest that breaks it, to its root (Vandenberghe and others, Phys. Rev. Lett. 110, 174302): that is the
        /// fourth root of its energy over what bends the plate to its strength, σ²·V/(18·E).
        /// </summary>
        private Star? StarOf(SceneBody body, Breakable part, SolidSection at, in SolidSection.Load load, bool knock)
        {
            var o = part.Item.Object;
            if (o.Kind == WorldObjectKind.Board || CrackSurface.KindOf(o.Material) != BreakKind.Glassy || !NoHollow(body)) return null;
            var axes = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.Select(u => body.PrincipalAxes.Rotate(u)).OrderByDescending(part.Span).ToArray();
            double length = part.Span(axes[0]), width = part.Span(axes[1]), thick = part.Span(axes[2]);
            if (width < Broad * length || thick > Flat * width) return null;

            // what presses the hardest on one of its faces, away from its edges
            BodyLoad? hardest = null;
            foreach (var l in _breakLoads)
                if (l.Source is LoadSource.Contact or LoadSource.Applied && !(l.Source == LoadSource.Contact && l.By is not { IsStatic: false }) && !(hardest is { } h && h.Force.LengthSquared >= l.Force.LengthSquared)) hardest = l;
            if (hardest is not { } hit) return null;
            Vec3 point = body.Orientation.InverseRotate(hit.Point - body.Position), normal = axes[2], push = body.Orientation.InverseRotate(hit.Force);
            if (Math.Abs(push.Dot(normal)) < 0.7 * push.Length || Math.Abs((point - at.Centre).Dot(at.Normal)) > 0.15 * length) return null;
            if (push.Dot(normal) < 0) normal = -normal;   // the way it is pushed: the cracks begin on the face there
            foreach (var axis in new[] { axes[0], axes[1] })
            {
                var along = part.Mesh.Vertices.Select(v => (v - point).Dot(axis)).ToList();
                if (Math.Min(along.Max(), -along.Min()) < 2 * thick) return null;
            }

            double bends = part.Material.Ultimate * part.Material.Ultimate * length * width * thick / (18 * part.Material.Stiffness);
            double energy = knock && _groups.TryGetValue(body, out int g) ? _struckGroups[g].Energy : 0;
            int rays = (int)Math.Round(FewestRays * Math.Pow(Math.Max(1, energy / bends), 0.25));
            int left = MostFragments - (_broken.TryGetValue(o.Id, out var list) ? Fragments(list) : 1);
            rays = Math.Min(Math.Max(FewestRays, rays), Math.Min(MostRays, left));
            if (rays < FewestRays) return null;
            int seed = 7919 * (_breaks.Count + 1) + o.Id.Length;
            var middle = part.Mesh.Vertices.Select(v => (v - point).Dot(normal)).ToList();
            var star = new Star { Point = point + normal * ((middle.Max() + middle.Min()) / 2), Normal = normal, Thick = thick };
            var chance = new Random(seed);
            double first = chance.NextDouble();
            for (int i = 0; i < rays; i++)
            {
                double turn = 2 * Math.PI * (i + first + 0.5 * (chance.NextDouble() - 0.5)) / rays;
                star.Cracks.Add(CrackSurface.Radial(o.Material, star.Point, axes[0] * Math.Cos(turn) + normal.Cross(axes[0]) * Math.Sin(turn), normal, thick, length / 2, load.Tension, seed + i));
            }

            return star;
        }

        /// <summary>The wedges between a star's cracks; null where one of them comes out empty.</summary>
        private static List<MeshModel>? Wedges(MeshModel mesh, Star star)
        {
            var wedges = new List<MeshModel>();
            for (int i = 0; i < star.Cracks.Count; i++)
            {
                var one = CutApart(mesh, star.Point, star.Cracks[i].Normal).Where(m => Side(m, star.Cracks[i]) > 0).ToList();
                var both = one.SelectMany(m => CutApart(m, star.Point, star.Cracks[(i + 1) % star.Cracks.Count].Normal)).Where(m => Side(m, star.Cracks[(i + 1) % star.Cracks.Count]) < 0).ToList();
                if (both.Count == 0) return null;
                wedges.AddRange(both);
            }

            return wedges;
        }

        /// <summary>Which side of a crack's plane a mesh's farthest point lies on.</summary>
        private static double Side(MeshModel m, CrackSurface c)
        {
            double far = 0;
            foreach (var v in m.Vertices)
            {
                double d = (v - c.Point).Dot(c.Normal);
                if (Math.Abs(d) > Math.Abs(far)) far = d;
            }

            return far;
        }

        /// <summary>
        /// [kirik-yuzey] The broken surfaces are made beside the run as soon as a part breaks, for a view that shows them at once; off, each is made when it is
        /// asked for, and a run nobody looks at makes none.
        /// </summary>
        public bool DrawsBreaksAhead { get; set; }

        /// <summary>
        /// The pieces of a break as they are drawn, one for each solid (its mesh in its own frame, and where its middle was in the part); null where they are
        /// drawn as what they are. The run does not wait for them: they are small beside the part and nothing in the physics asks for them.
        /// </summary>
        private Lazy<MeshModel?[]>? Drawing(Breakable part, SceneBody body, Star? star, CrackSurface? crack, List<(MeshModel Mesh, Vec3 At)> solids)
        {
            if (star == null && crack == null || part.Item.Object.Kind == WorldObjectKind.Board) return null;   // (a board's piece is drawn with its copper)
            int among = _broken.TryGetValue(part.Item.Object.Id, out var list) ? list.Count : 0;
            var (old, solid) = (list?.Find(p => ReferenceEquals(p.Body, body)), part.Mesh);
            var made = new Lazy<MeshModel?[]>(() =>
            {
                var whole = old?.Base ?? solid;
                // (a lower surface where a steep one leaves other pieces than the cracks' planes did, or is too steep for the mesh; the plain cut at the last)
                foreach (double share in new[] { 1, 0.6, 0.25, 0.02 })
                    if ((star != null ? DrawnWedges(whole, star, share, solids) : DrawnApart(whole, solid, crack!, share, among, solids)) is { } drawn && Array.TrueForAll(drawn, d => d != null)) return drawn;
                return new MeshModel?[solids.Count];
            });
            if (DrawsBreaksAhead) System.Threading.Tasks.Task.Run(() => made.Value);
            return made;
        }

        /// <summary>The wedges as they are drawn, one for each solid (its own frame).</summary>
        private static MeshModel?[]? DrawnWedges(MeshModel whole, Star star, double share, List<(MeshModel Mesh, Vec3 At)> solids)
        {
            var drawn = new MeshModel?[solids.Count];
            var sizes = solids.Select(s => Math.Cbrt(Math.Max(0, MassProperties.FromMesh(s.Mesh, 1).Mass))).ToArray();
            var wedges = new List<MeshModel>[star.Cracks.Count];
            System.Threading.Tasks.Parallel.For(0, wedges.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 1 }, i =>
            {
                CrackSurface a = star.Cracks[i], b = star.Cracks[(i + 1) % star.Cracks.Count];
                double fine = Math.Max(star.Thick * 1.5, a.Fine(AreaAcross(whole, a.Point, a.Normal) / 2, 70));
                wedges[i] = fine > 0 && Parted(whole, a, share, fine) is { } one ? one.Ahead.SelectMany(m => Parted(m, b, share, fine)?.Behind ?? new List<MeshModel>()).ToList() : new List<MeshModel>();
            });
            if (wedges.Sum(w => w.Count) != solids.Count) return null;
            // [cizim-boslugu] The two beside a crack are each cut on their own: where it runs steep between narrow triangles they may not come out alike, and a hole of some mm shows between them
            if (Math.Abs(wedges.Sum(w => w.Sum(m => MassProperties.FromMesh(m, 1).Mass)) / MassProperties.FromMesh(whole, 1).Mass - 1) > 1e-4) return null;
            foreach (var mesh in wedges.SelectMany(w => w)) Give(drawn, solids, sizes, mesh, _ => true);

            return drawn;
        }

        /// <summary>
        /// A drawn mesh to the solid it is, of those that may have it: the one whose middle and size it has; a splinter that is none of them to the one it is
        /// nearest to.
        /// </summary>
        private static void Give(MeshModel?[] drawn, List<(MeshModel Mesh, Vec3 At)> solids, double[] sizes, MeshModel mesh, Func<int, bool> may)
        {
            var mass = MassProperties.FromMesh(mesh, 1);
            double size = Math.Cbrt(Math.Max(0, mass.Mass));
            double Unlike(int i) => (mass.CenterOfMass - solids[i].At).Length + Math.Abs(size - sizes[i]);
            double Away(int i) => new MeshBvh(solids[i].Mesh).ClosestPoint(mass.CenterOfMass - solids[i].At, double.MaxValue, out _, out _, out double d) ? d : double.PositiveInfinity;
            var these = Enumerable.Range(0, solids.Count).Where(may).ToList();
            int to = these.OrderBy(Unlike).DefaultIfEmpty(-1).First();
            if (to >= 0 && Unlike(to) > 0.2 * sizes[to]) to = these.OrderBy(Away).First();
            if (to < 0) return;
            var own = drawn[to] ??= new MeshModel();
            int from = own.Vertices.Count;
            foreach (var v in mesh.Vertices) own.Vertices.Add(v - solids[to].At);
            foreach (int k in mesh.Indices) own.Indices.Add(from + k);
        }

        private CrackSurface? CrackOf(Breakable part, SolidSection at, in SolidSection.Load load)
        {
            var o = part.Item.Object;
            bool board = o.Kind == WorldObjectKind.Board;
            if (!_grains.TryGetValue(o.Id, out var grain))
            {
                var axes = part.Sections.Sections.Select(s => s.Normal).Distinct().ToList();
                _grains[o.Id] = grain = axes.Count > 0 ? axes.OrderByDescending(part.Span).First() : at.Normal;
            }

            // it goes no farther off its plane than a third of what is left on either side
            var along = part.Mesh.Vertices.Select(v => (v - at.Centre).Dot(at.Normal)).ToList();
            double room = 0.33 * Math.Min(along.Max(), -along.Min());
            return room > 0 ? CrackSurface.Of(board ? "FR4" : o.Material, at, load, grain, room, 7919 * (_breaks.Count + 1) + o.Id.Length, !board) : null;
        }

        /// <summary>The drawn pieces of what a crack parts, one for each solid (its own frame); null where they do not match, one for all or for some.</summary>
        private static MeshModel?[]? DrawnApart(MeshModel whole, MeshModel solid, CrackSurface crack, double share, int among, List<(MeshModel Mesh, Vec3 At)> solids)
        {
            double area = solid.Vertices.Count > 0 ? AreaAcross(solid, crack.Point, crack.Normal) : 0;
            if (!(area > 0) || !(crack.Most > 0)) return null;
            int shares = Math.Max(60, 260 / (1 + among / 8));   // (in many pieces, each surface in fewer triangles)
            if (Parted(whole, crack, share, crack.Fine(area, shares)) is not { } cut || cut.Ahead.Count + cut.Behind.Count != solids.Count) return null;
            var drawn = new MeshModel?[solids.Count];
            var sizes = solids.Select(s => Math.Cbrt(Math.Max(0, MassProperties.FromMesh(s.Mesh, 1).Mass))).ToArray();
            foreach (var (side, sign) in new[] { (cut.Ahead, 1), (cut.Behind, -1) })
                foreach (var mesh in side)
                    Give(drawn, solids, sizes, mesh, i => sign * (solids[i].At - crack.Point).Dot(crack.Normal) > 0);
            return drawn;
        }

        /// <summary>A mesh parted along a share of a crack's surface; null where it is too steep for the mesh.</summary>
        private static (List<MeshModel> Ahead, List<MeshModel> Behind)? Parted(MeshModel mesh, CrackSurface crack, double share, double fine) =>
            RoughCut.Along(mesh, crack.Point, crack.Normal, crack.U, (u, v, edge) => share * crack.Height(u, v, edge), share * crack.Most, fine, crack.Edged);

        /// <summary>A closed mesh's area in a plane (m²): the plane's outline, by what each triangle it runs through adds.</summary>
        private static double AreaAcross(MeshModel mesh, Vec3 point, Vec3 normal)
        {
            var u = normal.AnyPerpendicular().Normalized();
            var v = normal.Cross(u);
            double sum = 0;
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                Vec3 In(int k) => mesh.Vertices[mesh.Indices[t + k]] - point;
                Vec3? from = null, to = null;
                for (int k = 0; k < 3; k++)
                {
                    Vec3 a = In(k), b = In((k + 1) % 3);
                    double da = a.Dot(normal) + 1e-11, db = b.Dot(normal) + 1e-11;
                    if (da > 0 == db > 0) continue;
                    var x = a + (b - a) * (da / (da - db));
                    if (da > 0) from = x;
                    else to = x;
                }

                if (from is { } f && to is { } g) sum += f.Dot(u) * g.Dot(v) - g.Dot(u) * f.Dot(v);
            }

            return Math.Abs(sum) / 2;
        }

        /// <summary>The two halves of a bend's metal (straight) as it tears through in its middle; null where they cannot be made.</summary>
        private (MeshModel Near, MeshModel Far)? TornHalves(PartBend b)
        {
            // the two halves as the one solid they were: without the faces they met at
            var one = new MeshModel();
            foreach (var half in new[] { b.Skin.NearHalf, b.Skin.FarHalf })
            {
                int from = one.Vertices.Count;
                one.Vertices.AddRange(half.Vertices);
                for (int t = 0; t + 2 < half.Indices.Count; t += 3)
                {
                    if (Enumerable.Range(0, 3).All(k => Math.Abs(half.Vertices[half.Indices[t + k]].Dot(b.Skin.Along)) < 1e-8)) continue;
                    for (int k = 0; k < 3; k++) one.Indices.Add(from + half.Indices[t + k]);
                }
            }

            var o = _items[b.ObjectId].Object;
            var load = b.Section.Of(Vec3.Zero, b.Skin.Axis * b.Holds * (b.Angle < 0 ? -1 : 1), Strength(b.Material, 1));
            double area = AreaAcross(one, Vec3.Zero, b.Skin.Along), room = 0.5 * Math.Min(b.Skin.To, -b.Skin.From);
            if (!(area > 0) || !(room > 0)) return null;
            var crack = CrackSurface.Of(o.Material, b.Section, load, b.Skin.Along, room, 7919 * (_breaks.Count + 1) + o.Id.Length, false);
            foreach (double share in new[] { 1, 0.6, 0.25, 0.02 })
                if (Parted(one, crack, share, crack.Fine(area, 260)) is { } cut && cut.Ahead.Count == 1 && cut.Behind.Count == 1) return (cut.Behind[0], cut.Ahead[0]);
            return null;
        }
    }
}
