using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-katman] What the physics holds and does, laid over a picture and given as numbers beside it: the collision shapes,
    /// the contacts, the forces and moments on each part, the centres of mass, the principal axes, the joints with their
    /// limits. The numbers are the engine's own (contacts.list's contacts, the strength analysis' loads); each has the pixel
    /// it is drawn at, so that nobody has to read an arrow.
    /// </summary>
    internal sealed class PhysicsLayers
    {
        public static readonly string[] Kinds = { "collision", "contacts", "forces", "com", "inertia", "joints" };

        /// <summary>The colour of each thing drawn (red, green, blue, 0 … 1).</summary>
        public static readonly IReadOnlyDictionary<string, (double R, double G, double B)> Colours = new Dictionary<string, (double, double, double)>
        {
            ["collision"] = (0.10, 0.78, 0.86), ["contacts"] = (1.00, 0.85, 0.10), ["joints"] = (0.93, 0.30, 0.85), ["com"] = (0.08, 0.08, 0.10),
            ["inertia_1"] = (0.90, 0.22, 0.20), ["inertia_2"] = (0.25, 0.75, 0.30), ["inertia_3"] = (0.25, 0.45, 0.95),
            ["weight"] = (0.30, 0.55, 1.00), ["contact"] = (1.00, 0.35, 0.22), ["joint"] = (1.00, 0.62, 0.10), ["coupling"] = (0.62, 0.42, 0.90), ["rope"] = (0.35, 0.82, 0.35), ["applied"] = (0.98, 0.78, 0.12), ["rest"] = (0.72, 0.52, 0.98)
        };

        private sealed class Mark
        {
            public string Layer = string.Empty, Colour = string.Empty;
            public string? Label, Pair;   // the two ends of one push are written once
            public JsonObject Row = new JsonObject();
            public Vec3 At, Force, Torque;
            public Vec3? Normal;
            public double Width = 1;
            public readonly List<(Vec3 A, Vec3 B, string? Colour)> Lines = new List<(Vec3, Vec3, string?)>();
        }

        private readonly List<string> _kinds = new List<string>();
        private readonly List<Mark> _marks = new List<Mark>();
        private bool _wholeStep;
        private double _arm;   // the size of the largest part forces are drawn on (m)

        /// <summary>The layers asked for, gathered from a world as it is now; <paramref name="only"/>: of these objects alone.</summary>
        public static PhysicsLayers Gather(WorldRunner w, IReadOnlyCollection<string> kinds, ISet<string>? only = null)
        {
            var layers = new PhysicsLayers();
            layers._kinds.AddRange(Kinds.Where(kinds.Contains));
            if (w.Physics is not { } physics) return layers;
            var objects = w.World.Objects.Where(o => only == null || only.Contains(o.Id)).Select(o => (Object: o, Bodies: physics.BodiesOf(o.Id))).Where(x => x.Bodies.Count > 0).ToList();
            foreach (string kind in layers._kinds)
                switch (kind)
                {
                    case "collision": layers.Collision(objects); break;
                    case "contacts": layers.Contacts(w, only); break;
                    case "forces": layers.Forces(w, physics, objects); break;
                    case "com": layers.Centres(physics, objects); break;
                    case "inertia": layers.Inertia(objects); break;
                    case "joints": layers.Joints(w, physics, only); break;
                }

            return layers;
        }

        private static JsonObject Named(WorldObject o) => new JsonObject { ["object"] = o.Id, ["name"] = o.Name };

        // ------------------------------------------------------------------ the shapes the contacts are found on

        private void Collision(List<(WorldObject Object, IReadOnlyList<SceneBody> Bodies)> objects)
        {
            foreach (var (o, bodies) in objects)
            {
                var mark = new Mark { Layer = "collision", Colour = "collision", Width = 0.9, At = Middle(bodies), Row = Named(o) };
                var shapes = new JsonArray();
                foreach (var b in bodies)
                {
                    if (!b.Collides) continue;
                    foreach (var s in b.Pieces is { Length: > 0 } pieces ? pieces : b.EffectiveShape is { } one ? new[] { one } : Array.Empty<CollisionShape>())
                    {
                        var row = new JsonObject { ["shape"] = s.Kind switch { ShapeKind.ConvexHull => "hull", _ => s.Kind.ToString().ToLowerInvariant() } };
                        if (s.Kind == ShapeKind.Box) row["size_m"] = J.V(s.HalfExtents * 2);
                        else if (s.Kind == ShapeKind.Sphere) row["radius_m"] = J.N(s.Radius);
                        else if (s.Kind == ShapeKind.Cylinder) (row["radius_m"], row["height_m"]) = (J.N(s.Radius), J.N(2 * s.HalfHeight));
                        else (row["vertices"], row["faces"]) = (s.Mesh?.Vertices.Count ?? s.Vertices.Count, s.Mesh != null ? s.Mesh.Indices.Count / 3 : s.Planes.Length);
                        shapes.Add(row);
                        foreach (var (p, q) in EdgesOf(s)) mark.Lines.Add((b.ToWorld(p), b.ToWorld(q), null));
                    }
                }

                if (shapes.Count == 0) continue;   // it meets nothing (a zone, a ghost)
                mark.Row["shapes"] = shapes;
                _marks.Add(mark);
            }
        }

        /// <summary>A shape's edges in its body's frame: a hull's and a box's own, a round one's rims, a mesh's folds over 25°.</summary>
        internal static List<(Vec3 A, Vec3 B)> EdgesOf(CollisionShape s)
        {
            var lines = new List<(Vec3, Vec3)>();
            void Ring(Vec3 c, Vec3 u, Vec3 v)
            {
                const int n = 32;
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * i / n, b = 2 * Math.PI * (i + 1) / n;
                    lines.Add((c + u * Math.Cos(a) + v * Math.Sin(a), c + u * Math.Cos(b) + v * Math.Sin(b)));
                }
            }

            if (s.Kind == ShapeKind.Sphere)
            {
                Vec3 x = Vec3.UnitX * s.Radius, y = Vec3.UnitY * s.Radius, z = Vec3.UnitZ * s.Radius;
                Ring(s.LocalCentre, x, y);
                Ring(s.LocalCentre, y, z);
                Ring(s.LocalCentre, z, x);
                return lines;
            }

            if (s.Kind == ShapeKind.Cylinder)
            {
                Vec3 x = Vec3.UnitX * s.Radius, y = Vec3.UnitY * s.Radius, up = Vec3.UnitZ * s.HalfHeight;
                Ring(s.LocalCentre + up, x, y);
                Ring(s.LocalCentre - up, x, y);
                foreach (var r in new[] { x, y, -x, -y }) lines.Add((s.LocalCentre + r - up, s.LocalCentre + r + up));
                return lines;
            }

            var seen = new HashSet<(int, int)>();
            if (s.Mesh is { } mesh && (s.Kind == ShapeKind.Mesh || s.Planes.Length == 0))
            {
                var normals = new Dictionary<(int, int), Vec3>();
                var folds = new List<(int, int)>();
                double flat = Math.Cos(25 * Math.PI / 180);
                for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
                {
                    int i = mesh.Indices[t], j = mesh.Indices[t + 1], k = mesh.Indices[t + 2];
                    var n = (mesh.Vertices[j] - mesh.Vertices[i]).Cross(mesh.Vertices[k] - mesh.Vertices[i]);
                    if (n.Length < 1e-18) continue;
                    n = n.Normalized();
                    foreach (var (a, b) in new[] { (i, j), (j, k), (k, i) })
                    {
                        var key = a < b ? (a, b) : (b, a);
                        if (!normals.TryGetValue(key, out var other)) normals[key] = n;
                        else
                        {
                            seen.Add(key);
                            if (other.Dot(n) < flat) folds.Add(key);
                        }
                    }
                }

                foreach (var key in normals.Keys)
                    if (!seen.Contains(key)) folds.Add(key);   // an open border
                foreach (var (a, b) in folds) lines.Add((mesh.Vertices[a], mesh.Vertices[b]));
                return lines;
            }

            // a convex solid: round each face its own corners in turn
            double near = 1e-4 * s.BoundingRadius + 1e-7;
            var corners = s.AllCorners;
            foreach (var plane in s.Planes)
            {
                var ring = new List<int>();
                var centre = Vec3.Zero;
                for (int i = 0; i < corners.Count; i++)
                    if (Math.Abs(plane.Distance(corners[i])) < near)
                    {
                        ring.Add(i);
                        centre += corners[i];
                    }

                if (ring.Count < 3) continue;
                centre /= ring.Count;
                var e1 = (corners[ring[0]] - centre).Normalized();
                var e2 = plane.Normal.Cross(e1);
                ring.Sort((a, b) => Math.Atan2((corners[a] - centre).Dot(e2), (corners[a] - centre).Dot(e1)).CompareTo(Math.Atan2((corners[b] - centre).Dot(e2), (corners[b] - centre).Dot(e1))));
                for (int q = 0; q < ring.Count; q++)
                {
                    int a = ring[q], b = ring[(q + 1) % ring.Count];
                    if (a != b && seen.Add(a < b ? (a, b) : (b, a))) lines.Add((corners[a], corners[b]));
                }
            }

            return lines;
        }

        // ------------------------------------------------------------------ contacts and forces

        /// <summary>One contact as <c>contacts.list</c> gives it.</summary>
        public static JsonObject ContactRow(WorldRunner w, in ContactSample c, bool asleep)
        {
            var (_, aId, aName) = w.LabelOf(c.A);
            var (_, bId, bName) = c.B != null ? w.LabelOf(c.B) : ("floor", null!, null!);
            var row = new JsonObject
            {
                ["a"] = aId, ["a_name"] = aName, ["b"] = bId, ["b_name"] = bName, ["point"] = J.V(c.Point), ["normal"] = J.V(c.Normal),
                ["normal_force_n"] = J.N(c.NormalForce), ["friction_force_n"] = J.N(c.FrictionForce), ["friction"] = J.V(c.Friction), ["slip_speed_m_s"] = J.N(c.SlipSpeed), ["penetration_m"] = J.N(c.Penetration),
            };
            if (asleep) row["asleep"] = true;
            return row;
        }

        /// <summary>Every contact now: the last substep's, and of the bodies asleep those they fell asleep on (from <paramref name="Awake"/> on).</summary>
        public static (List<ContactSample> All, int Awake) ContactsNow(WorldRunner w)
        {
            var samples = new List<ContactSample>();
            w.Physics?.Scene.CopyContacts(samples);
            int awake = samples.Count;
            if (w.Physics != null) samples.AddRange(w.Physics.RestingContacts());   // [cizge-eksik] a body asleep still rests on what held it
            return (samples, awake);
        }

        private void Contacts(WorldRunner w, ISet<string>? only)
        {
            var (all, awake) = ContactsNow(w);
            for (int k = 0; k < all.Count; k++)
            {
                var c = all[k];
                if (only != null && !only.Contains(w.LabelOf(c.A).Id) && (c.B == null || !only.Contains(w.LabelOf(c.B).Id))) continue;
                _marks.Add(new Mark { Layer = "contacts", Colour = "contacts", At = c.Point, Normal = c.Normal, Row = ContactRow(w, c, k >= awake) });
            }
        }

        private void Forces(WorldRunner w, WorldPhysics physics, List<(WorldObject Object, IReadOnlyList<SceneBody> Bodies)> objects)
        {
            var scene = physics.Scene;
            var contacts = new List<ContactSample>();
            _wholeStep = physics.LastStepContacts(contacts);
            var loads = new List<BodyLoad>();
            foreach (var (o, bodies) in objects)
            {
                var own = new HashSet<SceneBody>(bodies);
                var sums = new List<(string Source, string? By, string? Id, Vec3 Force, Vec3 Moment, Vec3 At, double Weight)>();   // the moment about the world's origin
                var needed = Vec3.Zero;
                double listed = 0;
                void Add(string source, string? by, string? id, Vec3 at, Vec3 force, Vec3 torque)
                {
                    double f = force.Length;
                    needed -= force;
                    listed += f;
                    int i = sums.FindIndex(s => s.Source == source && s.By == by && s.Id == id);
                    var (f0, m0, p0, w0) = i >= 0 ? (sums[i].Force, sums[i].Moment, sums[i].At, sums[i].Weight) : (Vec3.Zero, Vec3.Zero, Vec3.Zero, 0);
                    double share = Math.Max(f, 1e-12);
                    var sum = (source, by, id, f0 + force, m0 + at.Cross(force) + torque, p0 + at * share, w0 + share);
                    if (i >= 0) sums[i] = sum;
                    else sums.Add(sum);
                }

                bool moves = false, asleep = true;
                foreach (var b in bodies)
                {
                    if (b.IsStatic) continue;
                    moves = true;
                    asleep &= scene.IsSleeping(b);
                    needed += b.StepAcceleration * b.Mass;
                    Add("weight", null, null, b.Position, scene.Gravity * b.Mass, Vec3.Zero);
                    loads.Clear();
                    BodyLoads.On(scene, b, contacts, loads);
                    foreach (var l in loads)
                    {
                        if (l.By != null && own.Contains(l.By)) continue;   // within the object
                        string? by = l.By != null ? w.LabelOf(l.By).Id : l.Source == LoadSource.Contact ? "floor" : null;
                        string? id = l.Joint?.Id ?? l.Coupling?.Id ?? (l.Rope != null ? physics.RopeIdOf(l.Rope) : null);
                        Add(l.Source.ToString().ToLowerInvariant(), by, id, l.Point, l.Force, l.Torque);
                    }
                }

                if (!moves) continue;
                _arm = Math.Max(_arm, Size(bodies));
                // (a body asleep is held by the contacts of its last step awake, which still brought its last creep to a stop)
                if (_wholeStep && scene.Time > 0 && needed.Length > (asleep ? 0.01 : 0.003) * listed) Add("rest", null, null, Middle(bodies), needed, Vec3.Zero);
                foreach (var s in sums)
                {
                    var at = s.At / s.Weight;
                    var torque = s.Moment - at.Cross(s.Force);
                    double f = s.Force.Length, t = torque.Length;
                    if (f < 1e-9 && t < 1e-12) continue;
                    if (t < 1e-4 * f * Math.Max(1e-3, Size(bodies))) (torque, t) = (Vec3.Zero, 0);   // rounding
                    var row = Named(o);
                    row["source"] = s.Source;
                    if (s.By != null) (row["by"], row["by_name"]) = (s.By, w.World.Find(s.By)?.Name);
                    if (s.Id != null) row["id"] = s.Id;
                    row["point"] = J.V(at);
                    row["force"] = J.V(s.Force);
                    row["force_n"] = J.N(f);
                    row["torque"] = J.V(torque);
                    row["torque_nm"] = J.N(t);
                    _marks.Add(new Mark
                    {
                        Layer = "forces", Colour = s.Source, At = at, Force = s.Force, Torque = torque, Row = row,
                        Pair = s.Id ?? (s.By == null ? null : string.CompareOrdinal(o.Id, s.By) < 0 ? o.Id + "|" + s.By : s.By + "|" + o.Id),
                        Label = f >= 1e-9 ? LayerPainter.Short(f, "N") : LayerPainter.Short(t, "N·m")
                    });
                }
            }
        }

        // ------------------------------------------------------------------ masses

        private static Vec3 Middle(IReadOnlyList<SceneBody> bodies)
        {
            double m = 0;
            var sum = Vec3.Zero;
            foreach (var b in bodies)
            {
                m += b.Mass;
                sum += b.Position * b.Mass;
            }

            return m > 0 ? sum / m : bodies[0].Position;
        }

        private static double Size(IReadOnlyList<SceneBody> bodies) => bodies.Max(b => b.EffectiveShape?.BoundingRadius ?? 0);

        private void Centres(WorldPhysics physics, List<(WorldObject Object, IReadOnlyList<SceneBody> Bodies)> objects)
        {
            var moving = objects.Where(x => x.Bodies.Any(b => !b.IsStatic)).ToList();
            foreach (var (o, bodies) in moving)
            {
                double mass = bodies.Sum(b => b.Mass);
                var row = Named(o);
                row["point"] = J.V(Middle(bodies));
                row["mass_kg"] = J.N(mass);
                _marks.Add(new Mark { Layer = "com", Colour = "com", At = Middle(bodies), Row = row, Label = LayerPainter.Short(mass * 1000, "g") });
            }

            // the parts joined to each other have one centre together
            var group = new Dictionary<SceneBody, int>();
            for (int i = 0; i < moving.Count; i++)
                foreach (var b in moving[i].Bodies) group[b] = i;
            var root = Enumerable.Range(0, moving.Count).ToArray();
            int Root(int i) => root[i] == i ? i : root[i] = Root(root[i]);
            foreach (var j in physics.Scene.Joints)
                if (j.Enabled && !j.Broken && j.B != null && group.TryGetValue(j.A, out int a) && group.TryGetValue(j.B, out int b)) root[Root(a)] = Root(b);
            foreach (var g in Enumerable.Range(0, moving.Count).GroupBy(Root).Where(g => g.Count() > 1))
            {
                var bodies = g.SelectMany(i => moving[i].Bodies).ToList();
                double mass = bodies.Sum(b => b.Mass);
                _marks.Add(new Mark
                {
                    Layer = "com", Colour = "joints", At = Middle(bodies), Width = 1.5, Label = LayerPainter.Short(mass * 1000, "g"),
                    Row = new JsonObject { ["objects"] = J.Strs(g.Select(i => moving[i].Object.Id).ToList()), ["point"] = J.V(Middle(bodies)), ["mass_kg"] = J.N(mass) }
                });
            }
        }

        private void Inertia(List<(WorldObject Object, IReadOnlyList<SceneBody> Bodies)> objects)
        {
            foreach (var (o, bodies) in objects)
            {
                if (bodies.All(b => b.IsStatic)) continue;
                var centre = Middle(bodies);
                double mass = bodies.Sum(b => b.Mass);
                var tensor = Mat3.Zero;
                foreach (var b in bodies)
                {
                    var r = b.Position - centre;
                    tensor = tensor + Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) + (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * b.Mass;
                }

                var (moments, axes) = tensor.SymmetricEigen();
                var order = new[] { (moments.X, new Vec3(axes.M00, axes.M10, axes.M20)), (moments.Y, new Vec3(axes.M01, axes.M11, axes.M21)), (moments.Z, new Vec3(axes.M02, axes.M12, axes.M22)) }
                    .OrderBy(x => x.Item1).ToArray();
                var row = Named(o);
                row["point"] = J.V(centre);
                row["moments_kg_m2"] = new JsonArray(order.Select(x => (JsonNode?)J.N(x.Item1)).ToArray());
                row["axes"] = new JsonArray(order.Select(x => (JsonNode?)J.V(x.Item2)).ToArray());
                row["gyration_m"] = new JsonArray(order.Select(x => (JsonNode?)J.N(Math.Sqrt(Math.Max(0, x.Item1) / mass))).ToArray());
                var mark = new Mark { Layer = "inertia", Colour = "inertia_1", At = centre, Width = 1.6, Row = row };
                for (int k = 0; k < 3; k++)
                {
                    var arm = order[k].Item2 * Math.Sqrt(Math.Max(0, order[k].Item1) / mass);   // as long as its radius of gyration
                    mark.Lines.Add((centre - arm, centre + arm, "inertia_" + (k + 1)));
                }

                _marks.Add(mark);
            }
        }

        // ------------------------------------------------------------------ joints

        private void Joints(WorldRunner w, WorldPhysics physics, ISet<string>? only)
        {
            const double deg = 180 / Math.PI;
            foreach (var j in physics.Scene.Joints)
            {
                string a = w.LabelOf(j.A).Id;
                string? b = j.B != null ? w.LabelOf(j.B).Id : null;
                if (only != null && !only.Contains(a) && (b == null || !only.Contains(b))) continue;
                if (a == b && j.Kind is JointKind.Configurable or JointKind.Fixed) continue;   // a bending part's own pieces
                var child = j.ChildBody;
                var parent = j.ParentBody;
                var anchor = j.WorldAnchor;
                var axis = j.WorldAxis.Normalized();
                var row = new JsonObject
                {
                    ["id"] = j.Id, ["kind"] = j.Kind.ToString().ToLowerInvariant(), ["a"] = a, ["b"] = b, ["moving"] = w.LabelOf(child).Id, ["point"] = J.V(anchor)
                };
                var mark = new Mark { Layer = "joints", Colour = "joints", At = anchor, Width = 1.4, Row = row };
                double size = Math.Min(child.EffectiveShape?.BoundingRadius ?? 0.05, parent is { IsStatic: false } ? parent.EffectiveShape?.BoundingRadius ?? 0.05 : double.MaxValue);
                size = Math.Max(1e-3, 0.6 * size);
                if (j.Kind is JointKind.Hinge or JointKind.Slider) row["axis"] = J.V(axis);
                if (j.Kind == JointKind.Hinge)
                {
                    row["angle_deg"] = J.N(j.Angle * deg);
                    row["lower_deg"] = j.Lower is { } lo ? J.N(lo * deg) : null;
                    row["upper_deg"] = j.Upper is { } up ? J.N(up * deg) : null;
                    row["speed_rad_s"] = J.N(j.Speed);
                    mark.Label = LayerPainter.Short(j.Angle * deg, "°").Replace(" m°", "m°").Replace(" °", "°");
                    if (Math.Abs(j.Angle * deg) < 0.05) mark.Label = "0°";

                    // the needle: from the axis towards the moving part's middle, or any way across it for a wheel; where it was
                    // at nought, and so where the limits are
                    var out1 = child.Position - anchor;
                    out1 -= axis * out1.Dot(axis);
                    var needle = out1.Length > 0.05 * size ? out1.Normalized() : child.Orientation.Rotate(j.AxisC.AnyPerpendicular()).Normalized();
                    Vec3 At(double angle) => Quat.FromAxisAngle(axis, angle - j.Angle).Rotate(needle) * (0.8 * size);
                    mark.Lines.Add((anchor - axis * size, anchor + axis * size, null));
                    mark.Lines.Add((anchor, anchor + needle * size, null));
                    if (j.Lower is { } from && j.Upper is { } to && to > from)
                    {
                        int parts = Math.Max(2, (int)Math.Ceiling(Math.Min(to - from, 2 * Math.PI) / 0.12));
                        double span = Math.Min(to - from, 2 * Math.PI);
                        for (int k = 0; k < parts; k++) mark.Lines.Add((anchor + At(from + span * k / parts), anchor + At(from + span * (k + 1) / parts), null));
                        mark.Lines.Add((anchor, anchor + At(from), null));
                        mark.Lines.Add((anchor, anchor + At(to), null));
                    }
                }
                else if (j.Kind == JointKind.Slider)
                {
                    row["position_m"] = J.N(j.Position);
                    row["lower_m"] = j.Lower is { } lo ? J.N(lo) : null;
                    row["upper_m"] = j.Upper is { } up ? J.N(up) : null;
                    row["speed_m_s"] = J.N(j.Speed);
                    mark.Label = LayerPainter.Short(Math.Abs(j.Position) < 5e-7 ? 0 : j.Position, "m");
                    var zero = anchor - axis * j.Position;
                    Vec3 low = zero + axis * (j.Lower ?? j.Position - size), high = zero + axis * (j.Upper ?? j.Position + size), side = axis.AnyPerpendicular().Normalized() * (0.25 * size);
                    mark.Lines.Add((low, high, null));
                    if (j.Lower != null) mark.Lines.Add((low - side, low + side, null));
                    if (j.Upper != null) mark.Lines.Add((high - side, high + side, null));
                }

                row["force"] = J.V(j.ReactionForce);
                row["force_n"] = J.N(j.ReactionForce.Length);
                row["torque"] = J.V(j.ReactionTorque);
                row["torque_nm"] = J.N(j.ReactionTorque.Length);
                if (j.Broken || !j.Enabled) row["broken"] = j.Broken;
                _marks.Add(mark);
            }
        }

        // ------------------------------------------------------------------ the drawing

        /// <summary>The largest of 1, 2 and 5 times a power of ten not over a length: an arrow's scale a person can say.</summary>
        private static double Round(double x)
        {
            double ten = Math.Pow(10, Math.Floor(Math.Log10(x))), m = x / ten;
            return (m >= 5 ? 5 : m >= 2 ? 2 : 1) * ten;
        }

        /// <summary>
        /// Draws the layers over a picture and gives their numbers: each row with its pixel (<c>px</c>, of the picture as cut
        /// to <paramref name="corner"/>) and whether nothing is in front of it.
        /// </summary>
        public JsonObject Draw(LayerPainter paint, double distance, int smaller, double? arrowScale, bool labels, (int X, int Y) corner)
        {
            double unit = paint.Unit, metres = paint.MetresPerPixel(distance);
            double force = _marks.Select(m => m.Force.Length).DefaultIfEmpty(0).Max(), torque = _marks.Select(m => m.Torque.Length).DefaultIfEmpty(0).Max();
            double perNewton = arrowScale ?? (force > 0 ? Round(0.3 * smaller * metres / force) : 0);
            double perNewtonMetre = torque > 0 ? Round(0.09 * smaller * metres / torque) : 0;
            var result = new JsonObject();
            foreach (string kind in _kinds) result[kind] = new JsonArray();
            foreach (var m in _marks)
            {
                var colour = Colours[m.Colour];
                foreach (var (a, b, c) in m.Lines) paint.Line(a, b, c != null ? Colours[c] : colour, m.Width * unit, m.Layer == "collision" ? 0.22 : 0.45, m.Layer != "collision");
                if (m.Normal is { } n)
                {
                    paint.Line(m.At, m.At + n * (14 * unit * metres), colour, 1.3 * unit, 0.5, true);
                    paint.Dot(m.At, 2.4 * unit, colour);
                }

                if (m.Torque.Length > 0.1 * force * _arm) paint.Turn(m.At, m.Torque, m.Torque.Length * perNewtonMetre, colour, 1.6 * unit);
                if (m.Force.Length > 0) paint.Arrow(m.At, m.At + m.Force * perNewton, colour, 2.2 * unit);
                if (m.Layer == "com") paint.Quartered(m.At, 4.5 * m.Width * unit, colour);
                if (m.Layer == "joints" && m.Lines.Count == 0) paint.Dot(m.At, 3 * unit, colour);
            }

            // the texts last, the largest loads' first: one that would lie over another is left out
            var written = new HashSet<string>();
            if (labels)
                foreach (var m in _marks.Where(m => m.Label != null).OrderBy(m => m.Layer == "forces" ? 0 : 1).ThenByDescending(m => m.Force.Length))
                    if (m.Pair == null || !written.Contains(m.Pair))
                        if (paint.Text(m.Force.Length > 0 ? m.At + m.Force * perNewton : m.At, m.Label!) && m.Pair != null) written.Add(m.Pair);

            foreach (var m in _marks)
            {
                if (paint.PixelOf(m.At) is { } p)
                {
                    m.Row["px"] = new JsonArray(Math.Round(p.U - corner.X, 1), Math.Round(p.V - corner.Y, 1));
                    m.Row["visible"] = p.Seen;
                }

                if (m.Force.Length > 0 && paint.PixelOf(m.At + m.Force * perNewton) is { } tip)
                    m.Row["tip_px"] = new JsonArray(Math.Round(tip.U - corner.X, 1), Math.Round(tip.V - corner.Y, 1));
                ((JsonArray)result[m.Layer]!).Add(m.Row);
            }

            var legend = new JsonObject();
            foreach (string c in Colours.Keys)
                if (_marks.Any(m => m.Colour == c || m.Lines.Any(l => l.Colour == c)))
                    legend[c] = new JsonArray((int)Math.Round(255 * Colours[c].R), (int)Math.Round(255 * Colours[c].G), (int)Math.Round(255 * Colours[c].B));
            result["legend"] = legend;
            if (_kinds.Contains("forces"))
            {
                result["metres_per_newton"] = J.N(perNewton);
                result["metres_per_newton_metre"] = J.N(perNewtonMetre);
                result["contacts_over"] = _wholeStep ? "step" : "substep";   // of one substep only the rest cannot be told
            }

            return result;
        }
    }
}
