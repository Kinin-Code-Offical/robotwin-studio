using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Jobs
{
    /// <summary>A part to analyse: its solid in the body frame and how it sits in the world.</summary>
    public sealed class PartGeometry
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public Solid Solid { get; set; } = null!;
        public string MaterialName { get; set; } = "PLA";
        public bool IsStatic { get; set; }
        public Vec3 Position { get; set; }
        public Quat Orientation { get; set; } = Quat.Identity;
        public double Mass { get; set; }

        /// <summary>[katman-dayanimi] How much of it is solid (a print's walls and infill), and the planes it comes apart along (the body's frame); null: as strong every way.</summary>
        public double Solidity { get; set; } = 1;

        public WeakPlanes? Weak { get; set; }

        internal Fem.StructuralMaterial Stuff => Fem.StructuralMaterial.For(MaterialName).Filled(Solidity);

        /// <summary>[thermal] Part temperature at a simulation time (°C), from the recording; null = ambient.</summary>
        public Func<double, double>? TemperatureAt { get; set; }

        /// <summary>Temperature at which the part is stress-free (assembly temperature, °C).</summary>
        public double ReferenceTemperature { get; set; } = 25;

        /// <summary>Body centre relative to the object origin, in the object frame (replay placement).</summary>
        public Vec3 BodyOffset { get; set; }

        /// <summary>Rotation of the body relative to the object (object frame): a wheel's body is its model turned so the
        /// cylinder axis runs along the axle. Mesh and grid coordinates are in the body frame.</summary>
        public Quat BodyTurn { get; set; } = Quat.Identity;

        /// <summary>"box", "cylinder", "sphere", "hull", "mesh".</summary>
        public string Shape { get; set; } = "box";

        /// <summary>Box half extents; cylinder (r, r, half height).</summary>
        public Vec3 Size { get; set; }

        /// <summary>[kabuk-hava] A hollow part with walls at least this thick (m), thicker only towards its hollow; null for a full one.</summary>
        internal Func<double, Solid>? Walled { get; set; }

        /// <summary>
        /// [kabuk-hava] The part as a lattice with cells this long (m) sees it: a wall thinner than a cell fell between their middles and let the air through. A cell and
        /// a half holds it on a slope too.
        /// </summary>
        internal Solid On(double cell) => Walled?.Invoke(1.5 * cell) ?? Solid;

        /// <summary>[kabuk-hava] How thin it is to a lattice (m): its least extent; a hollow part's walls are made as thick as it takes.</summary>
        internal double Thinnest => Walled != null ? double.PositiveInfinity : 2 * Math.Min(Size.X, Math.Min(Size.Y, Size.Z));
    }

    /// <summary>
    /// [hf-render] The meshes and factored stiffnesses a run's equal parts share (four wheels, ten cones): made for the first of
    /// them, kept until the last is solved.
    /// </summary>
    public sealed class StressModels
    {
        /// <summary>[darbe-yuku] The blows of the parts solved so far, as their own give made them: what they pass on to the parts joined to them.</summary>
        internal StressJob.BlowBook Blows { get; } = new StressJob.BlowBook();

        /// <summary>[montaj-kipleri] The run's blows on parts joined together (null: none, or parts asked about alone).</summary>
        internal StressJob.JoinedParts? Joined { get; set; }

        private readonly Dictionary<PartGeometry, PartGeometry> _first = new Dictionary<PartGeometry, PartGeometry>();
        private readonly Dictionary<PartGeometry, int> _left = new Dictionary<PartGeometry, int>();
        private readonly Dictionary<PartGeometry, (TetMesh Mesh, ElasticModel Model)> _made = new Dictionary<PartGeometry, (TetMesh, ElasticModel)>();
        private readonly Dictionary<PartGeometry, object> _struck = new Dictionary<PartGeometry, object>();   // [darbe-yuku] how they swing under a blow

        public StressModels(IEnumerable<PartGeometry> parts)
        {
            var kinds = new List<PartGeometry>();
            foreach (var p in parts)
            {
                if (p.IsStatic) continue;   // held where it stands, each its own way
                var first = kinds.Find(k => k.Shape == p.Shape && k.MaterialName == p.MaterialName && k.Solidity == p.Solidity && WeakPlanes.Same(k.Weak, p.Weak) && k.Solid.SameAs(p.Solid));
                if (first == null) kinds.Add(first = p);
                _first[p] = first;
                _left[first] = (_left.TryGetValue(first, out int n) ? n : 0) + 1;
            }
        }

        private readonly object _gate = new object();   // [kip-hiz] several parts are made ready at once

        /// <summary>[kip-hiz] The first of its kind: equal parts are one.</summary>
        internal PartGeometry FirstOf(PartGeometry part) => _first.TryGetValue(part, out var first) ? first : part;

        internal (TetMesh Mesh, ElasticModel Model)? Of(PartGeometry part)
        {
            lock (_gate) return _first.TryGetValue(part, out var first) && _made.TryGetValue(first, out var made) ? made : ((TetMesh, ElasticModel)?)null;
        }

        internal void Keep(PartGeometry part, TetMesh mesh, ElasticModel model)
        {
            lock (_gate)
                if (_first.TryGetValue(part, out var first) && (_left[first] > 1 || Joined != null)) _made[first] = (mesh, model);
        }

        /// <summary>[darbe-yuku] What <paramref name="make"/> makes for the first of a kind, for every one of them.</summary>
        internal T Once<T>(PartGeometry part, Func<T> make) where T : class
        {
            if (!_first.TryGetValue(part, out var first)) return make();
            lock (_gate)
                if (_struck.TryGetValue(first, out var made)) return (T)made;
            var its = make();
            lock (_gate) _struck[first] = its;
            return its;
        }

        /// <summary>The part is solved: what the last of its kind used is let go.</summary>
        internal void Done(PartGeometry part)
        {
            lock (_gate)
            {
                if (!_first.TryGetValue(part, out var first) || --_left[first] > 0) return;
                _made.Remove(first);
                _struck.Remove(first);
            }
        }
    }

    /// <summary>
    /// [analysis] Linear static stress of one part at chosen instants of the recorded run: tetrahedral
    /// FEM (or a beam model for slender links) loaded with the recorded contact forces, joint
    /// reactions, gravity and inertia (inertia relief), material from the part.
    /// </summary>
    public static partial class StressJob
    {
        /// <summary>
        /// Indices of the instants to solve: half at the largest load peaks, apart from one another, and half evenly spaced.
        /// [hf-render] The peaks first: chosen after the even ones, a peak next to one of them was left out, and a motor's hardest
        /// moment (a start's twist, two samples in) stood unsolved, its stress read at 2 % of what it was.
        /// </summary>
        public static List<int> ChooseInstants(IReadOnlyList<LoadSample> loads, int count)
        {
            int m = loads.Count;
            var set = new SortedSet<int>();
            if (m == 0) return new List<int>();
            count = Math.Max(1, Math.Min(count, m));
            var size = new double[m];
            for (int i = 0; i < m; i++) size[i] = loads[i].Magnitude;
            var hardest = Enumerable.Range(0, m).OrderByDescending(i => size[i]).ThenBy(i => i).ToArray();
            void Peaks(int until, int apart)
            {
                foreach (int i in hardest)
                {
                    if (set.Count >= until) break;
                    if (!set.Any(j => Math.Abs(j - i) < apart)) set.Add(i);
                }
            }

            int sep = Math.Max(1, m / (2 * count));
            Peaks(Math.Max(1, count / 2), sep);
            int even = count - set.Count;
            for (int k = 0; k < even; k++) set.Add(even == 1 ? m - 1 : (int)Math.Round(k * (m - 1.0) / (even - 1)));
            Peaks(count, sep);   // an even one that is a peak too leaves room for one more
            Peaks(count, 1);
            return set.ToList();
        }

        public static StressResult Run(PartGeometry part, AnalysisSettings s, IReadOnlyList<LoadSample> loads, CancellationToken cancel, Action<double>? progress = null, StressModels? models = null) =>
            Run(part, s, loads, cancel, progress, models, null);

        /// <param name="lane">[render-serit] Other parts are solved beside it: its factor waits for room.</param>
        internal static StressResult Run(PartGeometry part, AnalysisSettings s, IReadOnlyList<LoadSample> loads, CancellationToken cancel, Action<double>? progress, StressModels? models, StressLanes.Lane? lane)
        {
            var mat = part.Stuff;
            var result = new StressResult { ObjectId = part.ObjectId, Name = part.Name, Material = mat.Name, Yield = mat.Yield, Solidity = part.Solidity, Layered = part.Weak?.Layers == true, Brittle = mat.Crushes > 0, Grain = part.Weak is { } planes && (!planes.Layers || mat.AcrossShare < 1) ? planes.Axis : Vec3.Zero, BodyOffset = part.BodyOffset, BodyTurn = part.BodyTurn };
            var instants = ChooseInstants(loads, s.StressInstants);
            if (instants.Count == 0)
            {
                result.Notes.Add("Bu parça için kayıtlı yük yok.");
                return result;
            }

            var b = part.Solid.Bounds.Size;
            var dims = new[] { b.X, b.Y, b.Z }.OrderByDescending(x => x).ToArray();
            bool slender = dims[1] > 0 && dims[0] / dims[1] >= 6 && (part.Shape == "box" || part.Shape == "cylinder");
            // [darbe-yuku] a blow swings a slender part in itself: that is solved on its mesh; [ince-kip] so are its natural frequencies
            bool beam = s.StressMethod == "beam" ? part.Shape == "box" || part.Shape == "cylinder" : s.StressMethod == "auto" && slender && !s.StressModal && !instants.Any(i => loads[i].Struck);
            if (beam && s.StressModal) result.Notes.Add("Doğal frekanslar kiriş yöntemiyle hesaplanmaz.");
            if (beam) return RunBeam(part, mat, s, result, loads, instants, cancel, progress);
            return RunTet(part, mat, s, result, loads, instants, cancel, progress, models, lane);
        }

        private static FemLoadCase CaseOf(LoadSample ls, bool relief, bool joints = false)
        {
            var lc = new FemLoadCase { Time = ls.Time, Gravity = ls.Gravity, Omega = ls.Omega, InertiaRelief = relief };
            var list = ls.Loads;
            if (joints) lc.Touches.AddRange(ls.Touching());   // [hf-render] over the faces that touch
            for (int k = 0; k < list.Count; k++)
            {
                var (p, f, kind) = list[k];
                if (joints && kind != LoadSample.KindJoint && kind != LoadSample.KindJointTorque) continue;
                if (joints && kind == LoadSample.KindJoint)
                {
                    // [analysis] the joint's force and the couple recorded after it (two forces about the anchor) as one load,
                    // spread over the part round the anchor (ElasticModel.AddJointLoad)
                    var m = Vec3.Zero;
                    while (k + 1 < list.Count && list[k + 1].Kind == LoadSample.KindJointTorque)
                    {
                        var (tp, tf, _) = list[++k];
                        m += (tp - p).Cross(tf);
                    }

                    lc.Joints.Add(new JointLoad(p, f, m));
                    continue;
                }

                lc.Loads.Add(new PointLoad(p, f));
            }

            return lc;
        }

        /// <summary>[hf-render] How near two instants' nodal loads are (a share of their sum) for one solution to serve both.</summary>
        private const double SameLoads = 1e-3;

        /// <summary>
        /// [hf-render] The shares of a part's strength between which its mesh is made to settle: under the first a stress several
        /// times off decides nothing, past the second the part gives way whatever the figure is, and a linear solution's is no
        /// stress any more.
        /// </summary>
        private const double HardFrom = 0.05, GivesWay = 1.25;

        private const int MostRounds = 5, MostElements = 60000;

        /// <summary>[darbe-yuku] The hardest of a part's blows besides those solved, worked out for the parts joined to it.</summary>
        private const int MostBlows = 120;

        /// <summary>[hf-render] Round a node, out to two of the elements there: cut to half their length.</summary>
        private static RefineRegion Round(TetMesh mesh, int node)
        {
            double longest = 0;
            foreach (var el in mesh.Elements)
            {
                if (Array.IndexOf(el, node) < 0) continue;
                for (int a = 0; a < 4; a++)
                    for (int b = a + 1; b < 4; b++) longest = Math.Max(longest, (mesh.Nodes[el[a]] - mesh.Nodes[el[b]]).Length);
            }

            var at = mesh.Nodes[node];
            var wide = new Vec3(1, 1, 1) * (2 * longest);
            return new RefineRegion(at - wide, at + wide, 0.5 * longest);
        }

        /// <summary>[hf-render] An instant's loads on the mesh, with the temperature and the strength the part has then.</summary>
        private readonly struct Given
        {
            public Given(FemLoadCase lc, double[] f, Vec3 relief, double total, double temperature, double yield)
            {
                Case = lc;
                F = f;
                Relief = relief;
                Total = total;
                Temperature = temperature;
                Yield = yield;
            }

            public readonly FemLoadCase Case;
            public readonly double[] F;
            public readonly Vec3 Relief;
            public readonly double Total, Temperature, Yield;
        }

        /// <summary>
        /// [hf-render] The few load vectors (at right angles, of size one) that give each of <paramref name="f"/> to within
        /// <see cref="SameLoads"/> of its size, and each one's shares of them. The one worst given so far is taken next, the
        /// largest first, so the result is the same every time.
        /// </summary>
        internal static (List<double[]> Few, double[][] Share) Spanning(double[][] f, CancellationToken cancel = default)
        {
            var few = new List<double[]>();
            var share = new double[f.Length][];
            var left = new double[f.Length][];
            var size = new double[f.Length];
            var rest = new double[f.Length];
            for (int k = 0; k < f.Length; k++)
            {
                left[k] = (double[])f[k].Clone();
                share[k] = new double[f.Length];
                rest[k] = size[k] = Math.Sqrt(Product(f[k], f[k]));
            }

            while (few.Count < f.Length)
            {
                cancel.ThrowIfCancellationRequested();
                int worst = -1;
                for (int k = 0; k < f.Length; k++)
                {
                    if (!(rest[k] > SameLoads * size[k])) continue;
                    if (worst < 0 || few.Count == 0 && size[k] > size[worst] || few.Count > 0 && rest[k] / size[k] > rest[worst] / size[worst]) worst = k;
                }

                if (worst < 0) break;
                var q = (double[])left[worst].Clone();
                double scale = 1 / rest[worst];
                for (int i = 0; i < q.Length; i++) q[i] *= scale;
                int at = few.Count;
                few.Add(q);
                for (int k = 0; k < f.Length; k++)
                {
                    if (k != worst && !(rest[k] > SameLoads * size[k])) continue;
                    double c = Product(q, left[k]);
                    share[k][at] = c;
                    var l = left[k];
                    for (int i = 0; i < l.Length; i++) l[i] -= c * q[i];
                    rest[k] = k == worst ? 0 : Math.Sqrt(Product(l, l));
                }
            }

            return (few, share);
        }

        private static double Product(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        /// <summary>
        /// [r-simulasyon] The bodies 0 … count−1 on the cores the settings give; a failure inside comes out as itself (as the
        /// loop on one core threw it), not wrapped.
        /// </summary>
        private static void Shared(int count, AnalysisSettings s, CancellationToken cancel, Action<int> body)
        {
            try
            {
                System.Threading.Tasks.Parallel.For(0, count, new System.Threading.Tasks.ParallelOptions
                {
                    CancellationToken = cancel,
                    MaxDegreeOfParallelism = s.Cores > 0 ? s.Cores : Environment.ProcessorCount
                }, body);
            }
            catch (AggregateException ae) when (ae.InnerExceptions.Count >= 1)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
            }
        }

        /// <summary>[montaj-kipleri] A part meshed and factored as its stress will ask for it, for the blows on the parts it is joined to.</summary>
        internal static BlowResponse? ResponseOf(PartGeometry part, AnalysisSettings s, StressModels models, CancellationToken cancel)
        {
            if (part.IsStatic) return null;
            return models.Once(part, () =>
            {
                var mat = part.Stuff;
                double tol = ToleranceOf(s);
                ElasticModel On(TetMesh its)
                {
                    var m = new ElasticModel(its, mat.Clone()) { Tolerance = tol, Weak = part.Weak };
                    m.Assemble(cancel);
                    return m;
                }

                var made = models.Of(part);
                var mesh = made?.Mesh ?? TetMesh.FromSolid(part.Solid, CellOf(part, s), 2);
                var model = made?.Model.Beside() ?? On(mesh);
                if (made == null) models.Keep(part, mesh, model.Beside());
                return new BlowResponse(part.Solid, mesh, model.Beside(), true, On, Bears(mat, part.Weak), s, cancel, many: true);
            });
        }

        /// <summary>[katman-dayanimi] The least stress a part gives at any way.</summary>
        private static double Bears(StructuralMaterial mat, WeakPlanes? weak) => weak == null ? mat.Yield : Math.Min(mat.Yield, mat.Ultimate * weak.Least);

        private static double CellOf(PartGeometry part, AnalysisSettings s)
        {
            var size = part.Solid.Bounds.Size;
            return s.StressElementSize > 0 ? s.StressElementSize : TetMesh.CellFor(part.Solid, Math.Pow(Math.Max(1e-12, size.X * size.Y * size.Z) / Math.Max(50, s.StressTargetCells), 1.0 / 3));
        }

        // Relative CG residual by accuracy: thin parts are ill-conditioned, and 1e-6 already gives
        // stresses within a fraction of a percent of the 1e-8 reference.
        private static double ToleranceOf(AnalysisSettings s) => s.Accuracy switch { AccuracyPreset.Reference => 1e-8, AccuracyPreset.Fine => 1e-7, _ => 1e-6 };

        private static StressResult RunTet(PartGeometry part, StructuralMaterial mat, AnalysisSettings s, StressResult result, IReadOnlyList<LoadSample> loads, List<int> instants,
            CancellationToken cancel, Action<double>? progress, StressModels? models, StressLanes.Lane? lane)
        {
            // how far this part is: its mesh, how it swings under its blows, its moments
            bool struck = instants.Any(i => loads[i].Struck);
            double far = 0, meshed = struck ? 0.3 : 0.4, swung = struck ? 0.75 : meshed;
            var telling = new object();
            void Tell(double at)
            {
                lock (telling)
                    if (at > far) progress?.Invoke(far = at);
            }

            double h = CellOf(part, s);
            var made = models?.Of(part);
            var mesh = made?.Mesh ?? TetMesh.FromSolid(part.Solid, h, 2);
            if (mesh.Elements.Count == 0)
            {
                result.Notes.Add("Ağ oluşturulamadı (parça eleman boyutundan küçük).");
                return result;
            }

            result.Method = "tet";
            double tol = ToleranceOf(s);
            double baseYield = mat.Yield, bears = Bears(mat, part.Weak);
            bool relief = true;
            ElasticModel On(TetMesh its)
            {
                var m = new ElasticModel(its, mat.Clone()) { Tolerance = tol, Weak = part.Weak };
                if (part.IsStatic)
                {
                    // A static part stands on its lowest face: hold the nodes there, no inertia relief.
                    double minZ = its.Nodes.Min(n => (part.Position + part.Orientation.Rotate(n)).Z);
                    m.FixNodes(n => (part.Position + part.Orientation.Rotate(n)).Z < minZ + 0.5 * its.ElementSize);
                    relief = !m.HasUserSupports;
                }

                m.Assemble(cancel);
                return m;
            }

            Tell(0.8 * meshed);
            var model = made?.Model.Beside() ?? On(mesh);
            Tell(meshed);
            StressFrame[] frames = Array.Empty<StressFrame>();

            // [darbe-yuku] each instant's loads; at a blow those of the moment the part is strained most, with how it swings then
            var asked = instants.Select(i => (Loads: loads[i], Swing: (SwingLoad?)null, More: (FemLoadCase?)null, Told: (BlowTold?)null)).ToArray();
            Blows();
            FemLoadCase CaseAt(int k)
            {
                var lc = CaseOf(asked[k].Loads, relief, joints: true);
                if (asked[k].More is { } more) lc.Include(more);
                lc.Swing = asked[k].Swing;
                return lc;
            }

            All();
            if (made == null) models?.Keep(part, mesh, model.Beside());
            if (s.AutoMesh) Settle();
            result.Frames.AddRange(frames);
            result.Order = mesh.Order;
            result.ElementSize = mesh.ElementSize;
            result.Nodes = new float[mesh.Nodes.Count * 3];
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                result.Nodes[3 * i] = (float)mesh.Nodes[i].X;
                result.Nodes[3 * i + 1] = (float)mesh.Nodes[i].Y;
                result.Nodes[3 * i + 2] = (float)mesh.Nodes[i].Z;
            }

            result.Elements = mesh.Elements.SelectMany(e => e).ToArray();
            result.Surface = mesh.Surface.SelectMany(f => f).ToArray();
            result.Notes.Add($"{mesh.Elements.Count} ikinci derece dörtyüzlü (T10), {mesh.Nodes.Count} düğüm, eleman boyu {mesh.ElementSize * 1000:0.##} mm.");
            if (mesh.MinElementSize < 0.99 * mesh.ElementSize)   // [d5-1]
                result.Notes.Add($"En ince eleman {mesh.MinElementSize * 1000:0.##} mm.");
            if (result.MeshChosen)
                result.Notes.Add(result.MeshSettled
                    ? $"Ağ bu parça için seçildi: en zorlanan yerde yarı boy elemanla en büyük gerilme %{result.MeshChange * 100:0.#} değişiyor."
                    : $"En büyük gerilme ağla yakınsamıyor: en zorlanan yerde yarı boy elemanla %{result.MeshChange * 100:0.#} değişiyor (keskin bir iç köşede ağ inceldikçe büyür).");
            if (mesh.Filled < 0.9) result.Notes.Add($"Ağ parçanın hacminin %{mesh.Filled * 100:0}'ini kaplıyor: eleman boyunu küçültün.");   // [ince-cidar]
            if (mesh.UnsnappedNodes > 0) result.Notes.Add($"{mesh.UnsnappedNodes} sınır düğümü eğri yüzeyin dışında kaldı.");
            if (mesh.StraightenedNodes > 0) result.Notes.Add($"{mesh.StraightenedNodes} ara düğüm, eğri yüzeye taşınınca elemanı bozacağı için düz kenarda bırakıldı.");
            if (mesh.DroppedCells > 0) result.Notes.Add($"Gövdeye yüzeyle bağlanmayan {mesh.DroppedCells} hücre (ayrı parçacık, ör. servo başlığı) ağdan çıkarıldı; onlara gelen yükler gövdenin en yakın yüzeyine aktarıldı.");
            var quality = mesh.Quality();   // [fem] d5-2
            result.Notes.Add(quality.Summary);
            if (quality.Warning is { } poor) result.Notes.Add(poor);
            if (relief) result.Notes.Add("Serbest parça: atalet dengesi (inertia relief) ile çözüldü — yükleri dengeleyen rijit ivme gövde kuvveti olarak uygulandı.");
            else result.Notes.Add("Sabit parça: en alt yüzeyi mesnetli kabul edildi.");

            void Blows()
            {
                if (!asked.Any(a => a.Loads.Struck)) return;
                BlowResponse Make()
                {
                    model.PrepareDirect(relief, cancel, s.Cores);   // [genis-carpan] factored here, once: the blows' own and every instant after go by it
                    return new BlowResponse(part.Solid, mesh, model.Beside(), relief, On, bears, s, cancel);
                }

                var blow = models?.Once(part, Make) ?? Make();
                if (blow.Factored(mesh, relief) is { } ready) model = ready;   // [render-bellek] a joined part's was factored for its blows: not again, and not twice in memory
                else model.PrepareDirect(relief, cancel, s.Cores);
                Tell(meshed + 0.3 * (swung - meshed));
                blow.Progress = at => Tell(meshed + (0.3 + 0.6 * at) * (swung - meshed));
                // [montaj-kipleri] the blows on what it is joined to, each worked out once for every part, before the cores share the moments
                var joined = models?.Joined;
                var light = new bool[asked.Length];
                if (joined != null)
                {
                    // what a rigid part's loads do not strain to a fortieth of its strength no swing brings to a twentieth: taken as it is
                    Shared(asked.Length, s, cancel, k =>
                    {
                        var ls = asked[k].Loads;
                        if (!ls.Struck || ls.Joined.Count == 0) return;
                        var em = blow.Beside();
                        At(em, ls);
                        light[k] = 2 * BlowResponse.Largest(blow.StressOf(em, ls), Array.Empty<double[]>(), Array.Empty<double>()) < HardFrom * bears;
                    });
                    for (int k = 0; k < asked.Length; k++)
                        if (!light[k])
                            foreach (var (its, _) in asked[k].Loads.Joined) joined.Solve(its);
                }

                Shared(asked.Length, s, cancel, k =>
                {
                    var ls = asked[k].Loads;
                    if (!ls.Struck || light[k]) return;
                    var em = blow.Beside();
                    At(em, ls);
                    if (joined != null && ls.Joined.Count > 0 && WorstJoined(blow, em, ls, part.ObjectId, joined, cancel) is { } hard)
                    {
                        asked[k] = hard;
                        return;
                    }

                    var (worst, swing, told) = blow.Worst(em, ls, models?.Blows);
                    asked[k] = (worst, swing, null, told);
                });

                // and its other blows, which the parts joined to it may be asked about
                if (models == null || joined != null) return;
                var solved = new HashSet<int>(instants);
                var others = Enumerable.Range(0, loads.Count).Where(i => !solved.Contains(i) && loads[i].Blows.Any(b => b.Mass > 0)).OrderByDescending(i => loads[i].Magnitude).ThenBy(i => i).Take(MostBlows).ToArray();
                Shared(others.Length, s, cancel, k =>
                {
                    var em = blow.Beside();
                    At(em, loads[others[k]]);
                    blow.Keep(em, loads[others[k]], models.Blows);
                });
            }

            // Every instant on the model as it is. [hf-render] The stress is linear in the loads, and a part's thirty instants are
            // made of a few: its weight, its inertia and its joints' forces turn and grow. The loads that span them all to a
            // thousandth are solved, and each instant put together from them: three to nine solutions for most parts (a wheel's
            // contact goes round, and it takes them all).
            void All()
            {
                bool Make() => model.PrepareDirect(relief, cancel, s.Cores);
                bool direct = lane?.Factor(model.FactorSize(relief), Make, cancel) ?? Make();
                var given = new Given[instants.Count];
                var spare = new System.Collections.Concurrent.ConcurrentBag<ElasticModel> { model };
                void Each(int count, Action<ElasticModel, int> body) => Shared(count, s, cancel, k =>
                {
                    var own = spare.TryTake(out var m) ? m : model.Beside();   // factored once, shared
                    try
                    {
                        body(own, k);
                    }
                    finally
                    {
                        spare.Add(own);
                    }
                });
                Each(given.Length, (em, k) =>
                {
                    double temp = At(em, asked[k].Loads);
                    var lc = CaseAt(k);
                    var f = em.LoadVector(lc, out var accel, out double total);
                    given[k] = new Given(lc, f, accel, total, temp, em.Material.Yield);
                });
                var like = Repeated(given);
                var own = Enumerable.Range(0, given.Length).Where(k => like[k] == k).ToArray();
                var (few, share) = Spanning(own.Select(k => given[k].F).ToArray(), cancel);
                var fixedDof = relief && !model.HasUserSupports ? model.ThreeTwoOne() : model.Fixed;
                var moved = new double[few.Count][];
                int done = 0, all = few.Count + own.Length;
                void Step() => Tell(swung + (1 - swung) * System.Threading.Interlocked.Increment(ref done) / all);

                void Solve(ElasticModel em, int q)
                {
                    em.ColdStart();   // the same on any number of cores, in any order
                    double most = 1e-9;   // its largest share of any instant: one that is a hundredth of them all may be a hundred times less exact
                    foreach (var c in share) most = Math.Max(most, Math.Abs(c[q]) / Math.Max(1e-300, Math.Sqrt(Product(c, c))));
                    em.Tolerance = Math.Min(1e-3, tol / most);
                    moved[q] = em.Moved(few[q], fixedDof, cancel, out _);
                    em.Tolerance = tol;
                    Step();
                }

                if (direct) Each(few.Count, Solve);
                else   // too wide to factor: one after another, each on every core
                    for (int q = 0; q < few.Count; q++) Solve(model, q);

                var solved = new StressFrame[given.Length];
                Each(own.Length, (em, i) =>
                {
                    int k = own[i];
                    var g = given[k];
                    At(em, loads[instants[k]]);
                    var u = new double[g.F.Length];
                    for (int q = 0; q < moved.Length; q++)
                    {
                        double c = share[i][q];
                        if (c == 0) continue;
                        var m = moved[q];
                        for (int d = 0; d < u.Length; d++) u[d] += c * m[d];
                    }

                    var sol = new FemSolution { Displacement = u };
                    em.Read(sol, g.Case, g.F, fixedDof, g.Relief, g.Total);
                    solved[k] = new StressFrame
                    {
                        Time = g.Case.Time,
                        Temperature = g.Temperature,
                        MaxVonMises = sol.MaxVonMises,
                        MaxDisplacement = sol.MaxDisplacement,
                        MinSafetyFactor = sol.MinSafetyFactor,
                        Split = sol.Split,
                        SplitNode = sol.SplitNode,
                        Used = Floats(sol.Used),
                        ReactionRatio = sol.ReactionRatio,
                        TotalLoad = sol.TotalLoad,
                        LoadCount = loads[instants[k]].Loads.Count,
                        VonMises = sol.VonMises.Select(v => (float)v).ToArray(),
                        Displacement = sol.Displacement.Select(v => (float)v).ToArray()
                    };
                    Step();
                });
                for (int k = 0; k < solved.Length; k++)
                    if (like[k] != k) solved[k] = solved[like[k]].At(loads[instants[k]].Time);
                frames = solved;
            }

            int Hardest()
            {
                int at = 0;
                for (int k = 1; k < frames.Length; k++)
                    if (frames[k].Harder(frames[at])) at = k;
                return at;
            }

            // [katman-dayanimi] the stress a mesh is judged by, and where: the largest, or where a weak plane gives before the material does what that plane feels
            (double Peak, int Node) Judged(double most, int node, double split, int splitNode, double safety) =>
                split * safety > 1 - 1e-9 ? (split * mat.Ultimate, splitNode) : (most, node);

            // [hf-render] The mesh a part that works hard needs: its hardest instant solved again with elements half as long round the
            // place where the stress is largest, and again, until that stress changes by no more than the render's 5 % or a finer mesh
            // brings it no nearer (an inside corner without a round grows for ever) or the part is seen to give way; then every
            // instant once on that mesh, or on the one it had where the first finer one said the same.
            void Settle()
            {
                var regions = new List<RefineRegion>();
                for (int again = 0; again < 3; again++)
                {
                    int k = Hardest();
                    double works = 1 / frames[k].MinSafetyFactor;   // its share of the strength
                    if (!(works > HardFrom && works < GivesWay)) return;
                    var (peak, node) = Judged(frames[k].MaxVonMises, Array.IndexOf(frames[k].VonMises, frames[k].VonMises.Max()), frames[k].Split, frames[k].SplitNode, frames[k].MinSafetyFactor);
                    double was = double.PositiveInfinity;
                    int stuck = 0;
                    var (onMesh, onModel) = (mesh, model);
                    result.MeshChosen = true;
                    for (int round = 0; ; round++)
                    {
                        regions.Add(Round(onMesh, node));
                        var finer = TetMesh.FromSolidLocal(part.Solid, h, regions, 2, maxElements: MostElements);
                        double off = double.NaN;
                        ElasticModel? its = null;
                        if (finer.Elements.Count > onMesh.Elements.Count && finer.Elements.Count < MostElements)
                        {
                            its = On(finer);
                            At(its, asked[k].Loads);
                            var sol = its.Solve(CaseAt(k), cancel);
                            var (now, there) = Judged(sol.MaxVonMises, sol.MaxVonMisesNode, sol.Split, sol.SplitNode, sol.MinSafetyFactor);
                            off = Math.Abs(now - peak) / Math.Max(1e-300, now);
                            (peak, node, works) = (now, there, 1 / sol.MinSafetyFactor);
                        }

                        if (its != null)
                        {
                            result.MeshChange = off;
                            // A load's place finer than the mesh is found in rounds that halve the difference; at a sharp inside corner each
                            // one is as large as the last (1 − 2^−0.46 = 27 % at a right angle).
                            stuck = off > 0.8 * was ? stuck + 1 : 0;
                            was = off;
                        }

                        result.MeshSettled = off <= AnalysisRun.AutoLoad;
                        bool done = result.MeshSettled || its == null || stuck == 2 || round + 1 >= MostRounds;
                        if (works >= GivesWay && !result.MeshSettled)
                        {
                            (result.MeshChange, result.MeshChosen, result.MeshSettled) = (double.NaN, false, true);   // nothing to settle: it gives way
                            (onMesh, onModel) = (finer, its!);
                            break;
                        }

                        if (done && !result.MeshSettled && stuck > 0) (onMesh, onModel) = (mesh, model);   // no mesh settles it: the one it had is as good
                        else if (its != null && !(result.MeshSettled && round == 0)) (onMesh, onModel) = (finer, its);
                        if (done) break;
                    }

                    if (ReferenceEquals(onMesh, mesh)) return;
                    (mesh, model) = (onMesh, onModel);
                    All();
                    if (!result.MeshSettled || !result.MeshChosen || Hardest() == k) return;   // another instant, with another place, is the hardest now: it is asked too
                }
            }

            // [hf-render] Each instant's earlier one with the same loads on the mesh, to a thousandth of their sum (itself: none): what
            // stands still, or is carried along evenly, is shown by one solution.
            int[] Repeated(Given[] given)
            {
                var of = new int[given.Length];
                var kept = new List<(int K, double Sum)>();
                for (int k = 0; k < given.Length; k++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var f = given[k].F;
                    double sum = 0;
                    foreach (double x in f) sum += Math.Abs(x);
                    of[k] = k;
                    foreach (var (j, gs) in kept)
                    {
                        double most = SameLoads * Math.Min(sum, gs), off = Math.Abs(sum - gs);
                        if (off > most || Math.Abs(given[j].Yield - given[k].Yield) > SameLoads * given[j].Yield) continue;
                        off = 0;
                        var g = given[j].F;
                        for (int i = 0; i < f.Length && off <= most; i++) off += Math.Abs(f[i] - g[i]);
                        if (off > most) continue;
                        of[k] = j;
                        break;
                    }

                    if (of[k] != k) continue;
                    if (kept.Count == 16) kept.RemoveAt(0);
                    kept.Add((k, sum));
                }

                return of;
            }

            // [thermal] strength at this instant's temperature, and the free thermal strain
            // (stress only where the part is held; scaled with the softened modulus).
            double At(ElasticModel em, LoadSample ls)
            {
                double temp = part.TemperatureAt?.Invoke(ls.Time) ?? part.ReferenceTemperature;
                em.Material.Yield = baseYield * mat.YieldFactor(temp);
                if (part.Weak != null || mat.Crushes > 0) (em.Material.Ultimate, em.Material.Crushes) = (mat.Ultimate * mat.UltimateFactor(temp), mat.Crushes * mat.UltimateFactor(temp));
                em.ThermalStrain = mat.Alpha * (temp - part.ReferenceTemperature) * mat.ModulusFactor(temp);
                return temp;
            }

            // The critical instant as the exact discrete problem, so another solver (CalculiX, ANSYS,
            // Abaqus via .inp) can reproduce it: consistent nodal loads incl. gravity and the
            // inertia-relief body forces, and the supports that were used.
            int ci = -1;
            for (int k = 0; k < result.Frames.Count; k++)
                if (ci < 0 || result.Frames[k].Harder(result.Frames[ci])) ci = k;
            if (ci >= 0)
            {
                var critCase = CaseAt(ci);
                if (asked[ci].Told is { } told) result.Notes.Add(told.Words);
                At(model, asked[ci].Loads);   // [yorulma-isi] as warm as it is then, not as the last instant solved with it left it
                result.ExportForces = model.LoadVector(critCase, out _, out _);
                var fixedDof = relief && !model.HasUserSupports ? model.ThreeTwoOne() : model.Fixed;
                result.ExportFixed = Enumerable.Range(0, fixedDof.Length).Where(i => fixedDof[i]).ToArray();
                result.ExportYoung = mat.E;
                result.ExportPoisson = mat.Nu;
                result.ExportTime = result.Frames[ci].Time;
                if (s.StressMeshCheck && !result.MeshChosen) MeshConvergence(part, mat, s, result, critCase, relief, result.Frames[ci].MaxVonMises, cancel);
            }

            var hit = new Dictionary<int, HardBlow>();
            for (int k = 0; k < asked.Length; k++)
                if (loads[instants[k]] is { Struck: true } ls) hit[instants[k]] = new HardBlow(ls.After(0, _ => 0), asked[k].Loads, asked[k].More, asked[k].Swing, BlowSize(ls));
            Wear(model, mat, relief, relief && !model.HasUserSupports ? model.ThreeTwoOne() : model.Fixed, model.PrepareDirect(relief, cancel, s.Cores), () => MomentsOf(loads, hit, MostBetween), At, result, s, cancel);
            if (s.StressModal) AddModal(model, relief, result, cancel);
            return result;
        }

        /// <summary>
        /// [modal] The part's lowest natural frequencies (Analysis/Fem/ElasticModel.Modal.cs) where it is held for the stress
        /// (a free part's rigid-body modes left out), in the report's notes: a motor, a propeller or a gear that shakes it near
        /// one of them makes it resonate.
        /// </summary>
        private static void AddModal(ElasticModel model, bool free, StressResult result, CancellationToken cancel)
        {
            var modal = model.NaturalFrequencies(6, free ? null : model.Fixed, free, cancel, null, 1e-4);   // in a note of four digits
            result.Modal = modal;
            if (modal.Frequencies.Count == 0)
            {
                result.Notes.Add("Doğal frekanslar bulunamadı.");
                return;
            }

            string Hz(double f) => f >= 1000 ? (f / 1000).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " kHz" : f.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " Hz";
            result.Notes.Add($"Doğal frekanslar ({(free ? "serbest parça, rijit kipler dışında" : "mesnetli")}): {string.Join(", ", modal.Frequencies.Select(Hz))}" +
                             (modal.Converged ? string.Empty : " (yakınsamadı)"));
            result.Notes.Add($"En düşük doğal frekans {Hz(modal.Frequencies[0])}: parçayı bu frekansa yakın sallayan bir motor, pervane ya da dişli onu rezonansa sokar.");
        }

        private static float[] Floats(double[] values) => values.Length == 0 ? Array.Empty<float>() : values.Select(v => (float)v).ToArray();

        /// <summary>98th percentile of nodal von Mises: the peak away from point-load singularities.</summary>
        public static double P98(float[] values)
        {
            if (values.Length == 0) return 0;
            var sorted = values.Select(v => (double)v).OrderBy(v => v).ToArray();
            return sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(0.98 * (sorted.Length - 1)))];
        }

        /// <summary>
        /// [convergence] Solves the critical instant again on two coarser meshes (1.4× and 1.96× the element size) and runs a
        /// three-grid study of the largest stress (<see cref="Numerics.GridConvergence"/>): its observed order, the
        /// grid-independent value it tends to and the fine mesh's convergence index. [hf-render] It was the 98th percentile's, for a
        /// contact's load grew with every refinement; the loads enter over the faces they act on now, and what is reported is what is studied.
        /// </summary>
        private static void MeshConvergence(PartGeometry part, StructuralMaterial mat, AnalysisSettings s, StressResult result, FemLoadCase lc, bool relief,
            double coarse, CancellationToken cancel)
        {
            if (result.NodeCount > 6000 || coarse <= 0)
            {
                result.Notes.Add("Ağ yakınsaması: ağ büyük olduğu için ayrıca denetlenmedi.");
                return;
            }

            try
            {
                (double H, double Peak)? SolveAt(double h)
                {
                    var mesh = TetMesh.FromSolid(part.Solid, h, 2);
                    if (mesh.Elements.Count == 0) return null;
                    var model = new ElasticModel(mesh, mat) { Tolerance = s.Accuracy == AccuracyPreset.Reference ? 1e-8 : 1e-7 };
                    if (part.IsStatic)
                    {
                        double minZ = mesh.Nodes.Min(n => (part.Position + part.Orientation.Rotate(n)).Z);
                        model.FixNodes(n => (part.Position + part.Orientation.Rotate(n)).Z < minZ + 0.5 * mesh.ElementSize);
                    }

                    model.Assemble(cancel);
                    var sol = model.Solve(lc, cancel);
                    return (mesh.ElementSize, sol.MaxVonMises);
                }

                // the user's mesh is the finest; two coarser ones cost a fraction of it
                var medium = SolveAt(result.ElementSize * 1.4);
                var coarser = medium != null ? SolveAt(result.ElementSize * 1.96) : null;
                if (medium is not { } m2) return;
                if (m2.H < result.ElementSize * 1.02)
                {
                    // the same mesh again says nothing of it
                    result.Notes.Add("Ağ yakınsaması: daha iri ağ aynı çıktığı için denetlenemedi.");
                    return;
                }

                result.MeshChange = Math.Abs(coarse - m2.Peak) / coarse;
                string Mpa(double v) => Design.SiValue.Format(v, "Pa");
                if (coarser is { } m3 && m3.H > m2.H * 1.05 && m2.H > result.ElementSize * 1.05)
                {
                    var study = Numerics.GridConvergence.ThreeGrids(result.ElementSize, coarse, m2.H, m2.Peak, m3.H, m3.Peak);
                    result.MeshGci = study.GciFine;
                    result.MeshExtrapolated = study.Extrapolated;
                    result.Notes.Add($"Ağ yakınsaması (kritik an, en büyük gerilme): eleman {result.ElementSize * 1000:0.##} mm'de {Mpa(coarse)}, {m2.H * 1000:0.##} mm'de {Mpa(m2.Peak)}, {m3.H * 1000:0.##} mm'de {Mpa(m3.Peak)}.");
                    result.Notes.Add(study.Kind switch
                    {
                        Numerics.ConvergenceKind.Monotonic => $"Tekdüze yakınsıyor (gözlenen mertebe {study.Order:0.0}); ağdan bağımsız değer ≈ {Mpa(study.Extrapolated)}, ağ belirsizliği (GCI) %{study.GciFine * 100:0.#}.",
                        Numerics.ConvergenceKind.Oscillatory => $"Salınarak yakınsıyor; belirsizlik bandı %{study.GciFine * 100:0.#}.",
                        Numerics.ConvergenceKind.Converged => "Üç ağda aynı: ağdan bağımsız.",
                        _ => "Ağ inceldikçe fark büyüyor: henüz yakınsama bölgesinde değil (ya da gerilme tekil); daha küçük eleman boyu seçin."
                    });
                    if (study.Kind is Numerics.ConvergenceKind.Monotonic or Numerics.ConvergenceKind.Oscillatory && study.GciFine > 0.10)
                        result.Notes.Add("Ağa duyarlı: daha küçük eleman boyu seçin.");
                }
                else
                {
                    result.Notes.Add($"Ağ yakınsaması (kritik an, en büyük gerilme): eleman {result.ElementSize * 1000:0.##} mm'de {Mpa(coarse)}, {m2.H * 1000:0.##} mm'de {Mpa(m2.Peak)}, fark %{result.MeshChange * 100:0.#}.");
                    result.Notes.Add(result.MeshChange > 0.10 ? "Ağa duyarlı: daha küçük eleman boyu seçin." : "Ağdan bağımsız sayılır.");
                }

            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                result.Notes.Add("Ağ yakınsaması denetlenemedi: " + Told.Of(ex).Turkish);
            }
        }

        private static StressResult RunBeam(PartGeometry part, StructuralMaterial mat, AnalysisSettings s, StressResult result, IReadOnlyList<LoadSample> loads, List<int> instants,
            CancellationToken cancel, Action<double>? progress)
        {
            var bb = part.Solid.Bounds;
            var c = bb.Center;
            var sz = bb.Size;
            Vec3 axis, up;
            var section = new BeamSection();
            double len;
            if (part.Shape == "cylinder" && sz.Z >= sz.X)
            {
                axis = Vec3.UnitZ;
                up = Vec3.UnitX;
                len = sz.Z;
                section.Circular = true;
                section.Diameter = Math.Min(sz.X, sz.Y);
            }
            else
            {
                var d = new[] { (sz.X, Vec3.UnitX), (sz.Y, Vec3.UnitY), (sz.Z, Vec3.UnitZ) }.OrderByDescending(x => x.Item1).ToArray();
                axis = d[0].Item2;
                len = d[0].Item1;
                up = d[2].Item2;   // thinnest direction = section height
                section.Width = d[1].Item1;
                section.Height = d[2].Item1;
                if (part.Shape == "cylinder")
                {
                    section.Circular = true;
                    section.Diameter = Math.Min(d[1].Item1, d[2].Item1);
                }
            }

            var start = c - axis * (len / 2);
            var end = c + axis * (len / 2);
            const int elements = 24;
            result.Method = "beam";
            if (part.Weak is { } grain) mat = mat.Lengthwise(grain.Axis.Dot(axis));   // [lif-esnekligi]
            result.BeamCircular = section.Circular;
            result.BeamUp = up;
            result.BeamWidth = section.Circular ? section.Diameter : section.Width;
            result.BeamHeight = section.Circular ? section.Diameter : section.Height;
            result.ElementSize = len / elements;
            var proto = new BeamModel(start, end, elements, section, mat, up) { Weak = part.Weak };
            result.Nodes = new float[(elements + 1) * 3];
            for (int i = 0; i <= elements; i++)
            {
                var p = proto.NodePosition(i);
                result.Nodes[3 * i] = (float)p.X;
                result.Nodes[3 * i + 1] = (float)p.Y;
                result.Nodes[3 * i + 2] = (float)p.Z;
            }

            result.Elements = Enumerable.Range(0, elements).SelectMany(i => new[] { i, i + 1 }).ToArray();
            result.Notes.Add($"İnce uzun parça: {elements} elemanlı 3B Euler–Bernoulli kiriş ({(section.Circular ? "Ø" + (section.Diameter * 1000).ToString("0.#") + " mm daire" : (section.Width * 1000).ToString("0.#") + " × " + (section.Height * 1000).ToString("0.#") + " mm dikdörtgen")} kesit).");
            result.Notes.Add("Gerilme: eksenel + iki eksende eğilme + burulma, dış liflerde von Mises; kesme gerilmesi ihmal edildi.");
            var beamFrames = new StressFrame[instants.Count];
            int beamDone = 0;
            var beamGate = new object();
            Shared(instants.Count, s, cancel, k =>   // [r-simulasyon] each instant its own beam: shared by the cores
            {
                cancel.ThrowIfCancellationRequested();
                var ls = loads[instants[k]];
                var beam = new BeamModel(start, end, elements, section, mat, up) { Weak = part.Weak };
                var sol = beam.Solve(CaseOf(ls, true));
                var disp = new float[(elements + 1) * 3];
                for (int i = 0; i <= elements; i++)
                {
                    var u = sol.Displacement(i);
                    disp[3 * i] = (float)u.X;
                    disp[3 * i + 1] = (float)u.Y;
                    disp[3 * i + 2] = (float)u.Z;
                }

                beamFrames[k] = new StressFrame
                {
                    Time = ls.Time,
                    MaxVonMises = sol.MaxVonMises,
                    MaxDisplacement = sol.MaxDisplacement,
                    MinSafetyFactor = sol.MinSafetyFactor,
                    Split = sol.Split,
                    SplitNode = sol.SplitNode,
                    Used = Floats(sol.Used),
                    TotalLoad = ls.Magnitude,
                    LoadCount = ls.Loads.Count,
                    VonMises = sol.VonMises.Select(v => (float)v).ToArray(),
                    Displacement = disp
                };
                int n = System.Threading.Interlocked.Increment(ref beamDone);
                lock (beamGate) progress?.Invoke((double)n / instants.Count);
            });
            result.Frames.AddRange(beamFrames);

            WearBeam(() => new BeamModel(start, end, elements, section, mat, up) { Weak = part.Weak }, MomentsOf(loads, new Dictionary<int, HardBlow>(), MostBetweenInABeam), mat, result, s, cancel);
            return result;
        }
    }
}
