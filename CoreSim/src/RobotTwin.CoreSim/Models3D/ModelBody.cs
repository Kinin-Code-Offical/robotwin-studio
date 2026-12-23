using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [govde-uretici] The body and the plug places a part's own model gives the physics (metres, object frame), worked out from
    /// the model itself, for the app and for a run without a window alike. (A run without a window had them from two baked tables,
    /// so a part with other parameters than the tables' stood in as the nearest one's box.)
    /// </summary>
    public sealed class ModelBody
    {
        /// <summary>The body's box (metres, object frame).</summary>
        public Vec3 Min { get; private set; }

        public Vec3 Max { get; private set; }

        /// <summary>Where each pin's cable plugs in, by the pin's name.</summary>
        public Dictionary<string, Vec3> Pins { get; } = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A piece whose two smaller extents are both under this is a wire or a pin, not a body (m).</summary>
        private const double ThinPiece = 0.004;

        /// <summary>In a part with nothing thicker than <see cref="ThinPiece"/>: a wire or a pin is under this across (m), and long for it.</summary>
        private const double WirePiece = 0.0017, WireLength = 2.5;

        /// <summary>The grid a body's corners lie on (m): two corners closer than this are one.</summary>
        private const double Grid = 1e-4;

        private const double Mm = 1e-3;

        /// <summary>The solid pieces' hull; null for a model that spans no volume.</summary>
        public List<Vec3>? Hull { get; private set; }

        /// <summary>Where its output turns ("horn", "shaft", "knob", "stick") and points out of the part; null for a part with none.</summary>
        public (string Name, Vec3 Pivot, Vec3 Axis)? Port { get; private set; }

        /// <summary>The face an ultrasonic module looks out of and where it looks.</summary>
        public (Vec3 Origin, Vec3 Axis)? Sensor { get; private set; }

        /// <summary>Its main shell's size without the leads it stands on: where its heat goes out.</summary>
        public Vec3 Package { get; private set; }

        /// <summary>What its hull encloses (m³); 0 without one.</summary>
        public double Volume { get; private set; }

        /// <summary>The body of a part standing on its own in the world; null when it is no part, or no cable reaches its model.</summary>
        public static ModelBody? Of(WorldObject o, PartLibrary? of = null)
        {
            var library = of ?? PartLibrary.Default;
            if (o.Kind != WorldObjectKind.Component || o.PartId == null || library.Find(o.PartId) is not { } def) return null;
            var preset = o.PresetId != null ? library.FindPreset(o.PresetId) : null;
            var p = library.ResolveParameters(def, preset, o.Parameters);
            var kept = Made.GetValue(PartModels.Of(def, p), m => new Answer(Make(def, p, m)));
            return kept.Body;
        }

        /// <summary>
        /// A pin's place on the body a run has for the part (metres): the model's, at the same spot of the body each way (the same
        /// place when the bodies agree; a lead's tip under the body stays under it). Null when the model has no such pin.
        /// </summary>
        public static Vec3? PlaceOn(WorldObject o, string pin, WorldBodyGeometry body, PartLibrary? library = null)
        {
            if (Of(o, library) is not { } e || !e.Pins.TryGetValue(pin, out var p)) return null;
            static double Map(double v, double a0, double a1, double b0, double b1)
            {
                double size = a1 - a0;
                if (size < 1e-6) return v - (a0 + a1) / 2 + (b0 + b1) / 2;
                return b0 + (v - a0) / size * (b1 - b0);
            }

            return new Vec3(Map(p.X, e.Min.X, e.Max.X, body.Min.X, body.Max.X), Map(p.Y, e.Min.Y, e.Max.Y, body.Min.Y, body.Max.Y), Map(p.Z, e.Min.Z, e.Max.Z, body.Min.Z, body.Max.Z));
        }

        private sealed class Answer
        {
            public Answer(ModelBody? body) => Body = body;

            public ModelBody? Body { get; }
        }

        /// <summary>Worked out once a model: the same model is the same part with the same parameters (<see cref="ModelRequest.Key"/>).</summary>
        private static readonly ConditionalWeakTable<PartModel, Answer> Made = new ConditionalWeakTable<PartModel, Answer>();

        private static ModelBody? Make(PartDefinition def, IReadOnlyDictionary<string, string> p, PartModel model)
        {
            var body = new ModelBody();
            foreach (var pin in def.Pins)
            {
                string pad = def.ResolvePad(pin, p);
                foreach (var a in model.Anchors)
                {
                    if (!string.Equals(a.Pad, pad, StringComparison.OrdinalIgnoreCase)) continue;
                    body.Pins[pin.Name] = Place(a.Position);
                    break;
                }
            }

            if (body.Pins.Count == 0 && def.Pins.Count > 0) return null;   // a model no cable can be plugged into: the app draws a plain one
            var full = model.Bounds;
            var own = model.Solid ?? (model.Body ?? model.Lens)?.Bounds();   // (a clear LED is its lens)
            bool chip = own is { } c && model.Solid == null && Small(def, p, c, full);
            var shell = model.Solid ?? (own is { } b ? OnItsFeet(chip ? full : b, b, full) : (Rect3D?)null);   // (one that names its body stands on it)
            var box = shell ?? full;
            (body.Min, body.Max) = (Place(new Point3D(box.X, box.Y, box.Z)), Place(new Point3D(box.X + box.SizeX, box.Y + box.SizeY, box.Z + box.SizeZ)));
            bool machine = CellParts.IsCellPart(def.Id);
            body.Hull = HullOf(model, shell == null ? ((Vec3, Vec3)?)null : (body.Min, body.Max), !machine);   // (a machine's links, rods and fingers are bodies of their own)
            if (body.Hull != null) body.Volume = MassProperties.FromMesh(ConvexHull.Compute(body.Hull).ToMesh(), 1).Volume;
            var package = own == null || chip ? full : own.Value;
            body.Package = new Vec3(package.SizeX * Mm, package.SizeY * Mm, package.SizeZ * Mm);
            if (!machine) body.Port = PortOf(model);
            if (def.Id.IndexOf("sr04", StringComparison.OrdinalIgnoreCase) >= 0 || def.Name.IndexOf("HC-SR04", StringComparison.OrdinalIgnoreCase) >= 0 || def.Id.IndexOf("ultrason", StringComparison.OrdinalIgnoreCase) >= 0)
                body.Sensor = Face(body.Pins.Values, Place(new Point3D(full.X, full.Y, full.Z)), Place(new Point3D(full.X + full.SizeX, full.Y + full.SizeY, full.Z + full.SizeZ)));
            return body;
        }

        private static Vec3 At(Point3D p) => new Vec3(p.X * Mm, p.Y * Mm, p.Z * Mm);

        /// <summary>
        /// A number on a grid, one that lies half way always outward: a model's sines differ in their last bit from one processor to
        /// another, and a corner half way between two places of the grid went to either.
        /// </summary>
        private static double Step(double v, double grid) => Math.Sign(v) * Math.Floor(Math.Abs(v) / grid + 0.5 + 1e-6);

        /// <summary>A place to the micrometre.</summary>
        private static Vec3 Place(Point3D p) => new Vec3(Step(p.X * Mm, 1e-6) * 1e-6, Step(p.Y * Mm, 1e-6) * 1e-6, Step(p.Z * Mm, 1e-6) * 1e-6);

        /// <summary>The port sits where things attach (horn top, shaft end) and points out of the part.</summary>
        private static (string, Vec3, Vec3)? PortOf(PartModel model)
        {
            if ((Output(model) ?? model.Moving.FirstOrDefault()) is not { } spin) return null;
            var axis = new Vec3(spin.Axis.X, spin.Axis.Y, spin.Axis.Z);
            var tip = spin.Name == "stick" ? spin.Pivot : spin.Tip;   // a lever leans about its foot
            if (Math.Abs(axis.Y) > 0.9 && axis.Y < 0)
            {
                // a gearbox's shaft comes out of both sides: its +y end, as the other parts have it
                axis = -axis;
                tip = new Point3D(tip.X, 2 * spin.Pivot.Y - tip.Y, tip.Z);
            }

            return (spin.Name, Place(tip), new Vec3(axis.X + 0.0, axis.Y + 0.0, axis.Z + 0.0));   // (no −0)
        }

        /// <summary>The output that turns is a rotor of its own; a knob or a lever is part of the body.</summary>
        private static PartMoving? Output(PartModel model) => model.Moving.FirstOrDefault(x => x.Name == "horn" || x.Name == "shaft");

        /// <summary>An ultrasonic module looks away from its pin header, out of the face there.</summary>
        private static (Vec3, Vec3) Face(ICollection<Vec3> pins, Vec3 min, Vec3 max)
        {
            var centre = (min + max) * 0.5;
            double x = centre.X - (pins.Count > 0 ? pins.Average(p => p.X) : max.X), y = centre.Y - (pins.Count > 0 ? pins.Average(p => p.Y) : centre.Y);
            if (Math.Sqrt(x * x + y * y) < 1e-6) (x, y) = (-1, 0);
            return Math.Abs(x) >= Math.Abs(y)
                ? (new Vec3(x < 0 ? min.X : max.X, centre.Y, centre.Z), new Vec3(Math.Sign(x), 0, 0))
                : (new Vec3(centre.X, y < 0 ? min.Y : max.Y, centre.Z), new Vec3(0, Math.Sign(y), 0));
        }

        /// <summary>A shell much smaller than its part (the chip of a module board): alone, it would let the rest sink.</summary>
        private static bool Small(PartDefinition def, IReadOnlyDictionary<string, string> p, Rect3D shell, Rect3D full)
        {
            if (p.TryGetValue("model", out var m) && m.IndexOf("Coreless", StringComparison.OrdinalIgnoreCase) >= 0) return false;   // its footprint is two 30 mm wires, not body
            if (def.Id == ServoLeads.PartId) return false;   // nor is a servo's lead, however long it is set
            if (def.Id == AvionicsParts.EMatchId || def.Id == AvionicsParts.Ms5837Id) return false;   // an igniter is its head, a depth sensor its housing, not their leads
            return shell.SizeX * shell.SizeY < 0.3 * full.SizeX * full.SizeY;
        }

        /// <summary>The body: no cable pigtail, leads, horn or shaft beside or over it, but down to the lowest point the part stands on.</summary>
        private static Rect3D OnItsFeet(Rect3D footprint, Rect3D shell, Rect3D full)
        {
            double z0 = Math.Min(shell.Z, full.Z);
            return new Rect3D(footprint.X, footprint.Y, z0, footprint.SizeX, footprint.SizeY, shell.Z + shell.SizeZ - z0);
        }

        // ------------------------------------------------------------------ the hull

        private static List<Vec3>? HullOf(PartModel model, (Vec3 Min, Vec3 Max)? clip, bool moving)
        {
            var meshes = model.Faces.Select(f => f.Mesh).ToList();
            foreach (var m in new[] { model.Body, model.Lens, model.Screen })
                if (m != null) meshes.Add(m);
            meshes.AddRange(model.Lamps.Select(l => l.Mesh));
            var output = Output(model);
            foreach (var part in model.Moving)
                if (moving && part != output) meshes.AddRange(part.Faces.Select(f => f.Mesh));

            var pieces = meshes.SelectMany(Pieces).ToList();
            var corners = new List<Vec3>();
            double feet = double.MaxValue;
            void Gather(bool small)
            {
                foreach (var (points, dims) in pieces)
                    if (!Thin(dims, small)) Add(points, clip, corners);
                    else foreach (var p in points) feet = Math.Min(feet, p.Z);
            }

            Gather(false);
            if (corners.Count < 4) Gather(true);   // a small part: its pieces are its body
            if (corners.Count < 4) return null;

            // the part stands on its pin tails or feet, so the hull does too
            double floor = clip?.Min.Z ?? feet, low = corners.Min(p => p.Z);
            if (low > floor + 0.0005) corners.AddRange(corners.Where(p => p.Z <= low + 0.001).Select(p => new Vec3(p.X, p.Y, floor)).ToList());

            // (touching takes 64 of a hull's corners however many it has: a limit of 120 here made a Ø25 mm gear motor a millimetre
            // thicker all round, on a 1.6 mm grid)
            var hull = ConvexHull.Compute(Snap(corners));
            return hull.IsDegenerate || hull.Vertices.Count < 4 ? null : hull.Vertices.ToList();
        }

        private static bool Thin(double[] dims, bool small) => small ? dims[1] < WirePiece && dims[2] > WireLength * dims[1] : dims[1] < ThinPiece;

        /// <summary>A mesh's triangles by what hangs together (corners at one place are one corner): each piece's corners and its extents, sorted.</summary>
        private static IEnumerable<(List<Vec3> Points, double[] Dims)> Pieces(MeshBuilder mesh)
        {
            var at = mesh.Positions;
            var index = mesh.Indices;
            var parent = Enumerable.Range(0, at.Count).ToArray();
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }

            var b = mesh.Bounds();
            double unit = Math.Max(1e-12, (b.SizeX + b.SizeY + b.SizeZ) * 1e-6);
            var first = new Dictionary<(long, long, long), int>();
            for (int i = 0; i < at.Count; i++)
            {
                var key = ((long)Math.Round(at[i].X / unit), (long)Math.Round(at[i].Y / unit), (long)Math.Round(at[i].Z / unit));
                if (first.TryGetValue(key, out int same)) parent[Root(i)] = Root(same);
                else first[key] = i;
            }

            for (int i = 0; i + 2 < index.Count; i += 3)
            {
                parent[Root(index[i + 1])] = Root(index[i]);
                parent[Root(index[i + 2])] = Root(index[i]);
            }

            foreach (var piece in index.Distinct().GroupBy(Root))
            {
                var box = Rect3D.Empty;
                foreach (int i in piece) box.Union(at[i]);
                var dims = new[] { box.SizeX * Mm, box.SizeY * Mm, box.SizeZ * Mm };
                Array.Sort(dims);
                yield return (piece.Select(i => At(at[i])).ToList(), dims);
            }
        }

        /// <summary>A piece's corners inside the body's box: one that crosses it keeps its section there, one beside it is left out.</summary>
        private static void Add(List<Vec3> points, (Vec3 Min, Vec3 Max)? clip, List<Vec3> corners)
        {
            if (clip is not { } c)
            {
                corners.AddRange(points);
                return;
            }

            const double pad = 0.0005;
            var (min, max) = Bounds(points);
            if (min.X > c.Max.X + pad || max.X < c.Min.X - pad || min.Y > c.Max.Y + pad || max.Y < c.Min.Y - pad || min.Z > c.Max.Z + pad || max.Z < c.Min.Z - pad) return;
            static double In(double v, double a, double b) => Math.Min(Math.Max(v, a), b);
            corners.AddRange(points.Select(p => new Vec3(In(p.X, c.Min.X, c.Max.X), In(p.Y, c.Min.Y, c.Max.Y), In(p.Z, c.Min.Z, c.Max.Z))));
        }

        private static (Vec3 Min, Vec3 Max) Bounds(List<Vec3> points)
        {
            Vec3 min = points[0], max = points[0];
            foreach (var p in points)
            {
                min = new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            return (min, max);
        }

        private static List<Vec3> Snap(List<Vec3> points)
        {
            var seen = new HashSet<(long, long, long)>();
            var on = new List<Vec3>();
            foreach (var p in points)
            {
                var key = ((long)Step(p.X, Grid), (long)Step(p.Y, Grid), (long)Step(p.Z, Grid));
                if (seen.Add(key)) on.Add(new Vec3(key.Item1 * Grid, key.Item2 * Grid, key.Item3 * Grid));
            }

            return on;
        }
    }
}
