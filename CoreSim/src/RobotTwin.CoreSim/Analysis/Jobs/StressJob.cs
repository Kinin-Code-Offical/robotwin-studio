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
    }

    /// <summary>
    /// [hf-render] The meshes and factored stiffnesses a run's equal parts share (four wheels, ten cones): made for the first of
    /// them, kept until the last is solved.
    /// </summary>
    public sealed class StressModels
    {
        private readonly Dictionary<PartGeometry, PartGeometry> _first = new Dictionary<PartGeometry, PartGeometry>();
        private readonly Dictionary<PartGeometry, int> _left = new Dictionary<PartGeometry, int>();
        private readonly Dictionary<PartGeometry, (TetMesh Mesh, ElasticModel Model)> _made = new Dictionary<PartGeometry, (TetMesh, ElasticModel)>();

        public StressModels(IEnumerable<PartGeometry> parts)
        {
            var kinds = new List<PartGeometry>();
            foreach (var p in parts)
            {
                if (p.IsStatic) continue;   // held where it stands, each its own way
                var first = kinds.Find(k => k.Shape == p.Shape && k.MaterialName == p.MaterialName && k.Solid.SameAs(p.Solid));
                if (first == null) kinds.Add(first = p);
                _first[p] = first;
                _left[first] = (_left.TryGetValue(first, out int n) ? n : 0) + 1;
            }
        }

        internal (TetMesh Mesh, ElasticModel Model)? Of(PartGeometry part) =>
            _first.TryGetValue(part, out var first) && _made.TryGetValue(first, out var made) ? made : ((TetMesh, ElasticModel)?)null;

        internal void Keep(PartGeometry part, TetMesh mesh, ElasticModel model)
        {
            if (_first.TryGetValue(part, out var first) && _left[first] > 1) _made[first] = (mesh, model);
        }

        /// <summary>The part is solved: what the last of its kind used is let go.</summary>
        internal void Done(PartGeometry part)
        {
            if (_first.TryGetValue(part, out var first) && --_left[first] <= 0) _made.Remove(first);
        }
    }

    /// <summary>
    /// [analysis] Linear static stress of one part at chosen instants of the recorded run: tetrahedral
    /// FEM (or a beam model for slender links) loaded with the recorded contact forces, joint
    /// reactions, gravity and inertia (inertia relief), material from the part.
    /// </summary>
    public static class StressJob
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

        public static StressResult Run(PartGeometry part, AnalysisSettings s, IReadOnlyList<LoadSample> loads, CancellationToken cancel, Action<double>? progress = null, StressModels? models = null)
        {
            var mat = StructuralMaterial.For(part.MaterialName);
            var result = new StressResult { ObjectId = part.ObjectId, Name = part.Name, Material = mat.Name, Yield = mat.Yield, BodyOffset = part.BodyOffset, BodyTurn = part.BodyTurn };
            var instants = ChooseInstants(loads, s.StressInstants);
            if (instants.Count == 0)
            {
                result.Notes.Add("Bu parça için kayıtlı yük yok.");
                return result;
            }

            var b = part.Solid.Bounds.Size;
            var dims = new[] { b.X, b.Y, b.Z }.OrderByDescending(x => x).ToArray();
            bool slender = dims[1] > 0 && dims[0] / dims[1] >= 6 && (part.Shape == "box" || part.Shape == "cylinder");
            bool beam = s.StressMethod == "beam" ? part.Shape == "box" || part.Shape == "cylinder" : s.StressMethod == "auto" && slender;
            if (beam) return RunBeam(part, mat, s, result, loads, instants, cancel, progress);
            return RunTet(part, mat, s, result, loads, instants, cancel, progress, models);
        }

        private static FemLoadCase CaseOf(LoadSample ls, bool relief, bool joints = false)
        {
            var lc = new FemLoadCase { Time = ls.Time, Gravity = ls.Gravity, Omega = ls.Omega, InertiaRelief = relief };
            var list = ls.Loads;
            for (int k = 0; k < list.Count; k++)
            {
                var (p, f, kind) = list[k];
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

        /// <summary>[r-simulasyon] How many instants a block has (the same on any number of cores).</summary>
        private const int InstantBlock = 4;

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

        private static StressResult RunTet(PartGeometry part, StructuralMaterial mat, AnalysisSettings s, StressResult result, IReadOnlyList<LoadSample> loads, List<int> instants,
            CancellationToken cancel, Action<double>? progress, StressModels? models)
        {
            var size = part.Solid.Bounds.Size;
            double vol = Math.Max(1e-12, size.X * size.Y * size.Z);
            double h = s.StressElementSize > 0 ? s.StressElementSize : Math.Pow(vol / Math.Max(50, s.StressTargetCells), 1.0 / 3);
            var made = models?.Of(part);
            var mesh = made?.Mesh ?? TetMesh.FromSolid(part.Solid, h, 2);
            if (mesh.Elements.Count == 0)
            {
                result.Notes.Add("Ağ oluşturulamadı (parça eleman boyutundan küçük).");
                return result;
            }

            result.Method = "tet";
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
            if (mesh.Filled < 0.9) result.Notes.Add($"Ağ parçanın hacminin %{mesh.Filled * 100:0}'ini kaplıyor: eleman boyunu küçültün.");   // [ince-cidar]
            if (mesh.UnsnappedNodes > 0) result.Notes.Add($"{mesh.UnsnappedNodes} sınır düğümü eğri yüzeyin dışında kaldı.");
            if (mesh.StraightenedNodes > 0) result.Notes.Add($"{mesh.StraightenedNodes} ara düğüm, eğri yüzeye taşınınca elemanı bozacağı için düz kenarda bırakıldı.");
            if (mesh.DroppedCells > 0) result.Notes.Add($"Gövdeye yüzeyle bağlanmayan {mesh.DroppedCells} hücre (ayrı parçacık, ör. servo başlığı) ağdan çıkarıldı; onlara gelen yükler gövdenin en yakın yüzeyine aktarıldı.");
            var quality = mesh.Quality();   // [fem] d5-2
            result.Notes.Add(quality.Summary);
            if (quality.Warning is { } poor) result.Notes.Add(poor);
            // Relative CG residual by accuracy: thin parts are ill-conditioned, and 1e-6 already gives
            // stresses within a fraction of a percent of the 1e-8 reference.
            double tol = s.Accuracy switch { AccuracyPreset.Reference => 1e-8, AccuracyPreset.Fine => 1e-7, _ => 1e-6 };
            var model = made?.Model.Beside() ?? new ElasticModel(mesh, mat.Clone()) { Tolerance = tol };
            double baseYield = mat.Yield;
            bool relief = true;
            if (part.IsStatic)
            {
                // A static part stands on its lowest face: hold the nodes there, no inertia relief.
                double minZ = mesh.Nodes.Min(n => (part.Position + part.Orientation.Rotate(n)).Z);
                model.FixNodes(n => (part.Position + part.Orientation.Rotate(n)).Z < minZ + 0.5 * mesh.ElementSize);
                relief = !model.HasUserSupports;
                if (!relief) result.Notes.Add("Sabit parça: en alt yüzeyi mesnetli kabul edildi.");
            }

            if (relief) result.Notes.Add("Serbest parça: atalet dengesi (inertia relief) ile çözüldü — yükleri dengeleyen rijit ivme gövde kuvveti olarak uygulandı.");
            if (made == null) model.Assemble(cancel);
            // [r-simulasyon] the instants in blocks of a fixed size shared by the cores: a block starts its solver from zero and
            // each instant in it from the one before, so the frames are the same bit for bit on one core or many
            model.PrepareDirect(relief, cancel, s.Cores);   // every instant solved directly: the frames do not hang on the order
            if (made == null) models?.Keep(part, mesh, model.Beside());
            var like = Repeated(model);
            var solved = Enumerable.Range(0, instants.Count).Where(k => like[k] == k).ToArray();
            var frames = new StressFrame[instants.Count];
            var spare = new System.Collections.Concurrent.ConcurrentBag<ElasticModel> { model };
            int done = 0, blocks = (solved.Length + InstantBlock - 1) / InstantBlock;
            var gate = new object();
            Shared(blocks, s, cancel, block =>
            {
                var own = spare.TryTake(out var m) ? m : model.Beside();   // [hf-render] factored once, shared
                try
                {
                    own.ColdStart();
                    for (int q = block * InstantBlock; q < Math.Min(solved.Length, (block + 1) * InstantBlock); q++)
                    {
                        frames[solved[q]] = SolveInstant(own, solved[q]);
                        int n = System.Threading.Interlocked.Increment(ref done);
                        lock (gate) progress?.Invoke((double)n / solved.Length);
                    }
                }
                finally
                {
                    spare.Add(own);
                }
            });
            for (int k = 0; k < frames.Length; k++)
                if (like[k] != k) frames[k] = frames[like[k]].At(loads[instants[k]].Time);
            result.Frames.AddRange(frames);

            // [hf-render] Each instant's earlier one with the same loads on the mesh, to a thousandth of their sum (itself: none). What
            // stands still, or is carried along evenly, is solved once: the stress is linear in the loads.
            int[] Repeated(ElasticModel em)
            {
                var of = new int[instants.Count];
                var kept = new List<(int K, double[] F, double Sum, double Yield)>();
                for (int k = 0; k < instants.Count; k++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var ls = loads[instants[k]];
                    At(em, ls);
                    var f = em.LoadVector(CaseOf(ls, relief, joints: true), out _, out _);
                    double sum = 0;
                    foreach (double x in f) sum += Math.Abs(x);
                    of[k] = k;
                    foreach (var (j, g, gs, yield) in kept)
                    {
                        double most = SameLoads * Math.Min(sum, gs), off = Math.Abs(sum - gs);
                        if (off > most || Math.Abs(yield - em.Material.Yield) > SameLoads * yield) continue;
                        off = 0;
                        for (int i = 0; i < f.Length && off <= most; i++) off += Math.Abs(f[i] - g[i]);
                        if (off > most) continue;
                        of[k] = j;
                        break;
                    }

                    if (of[k] != k) continue;
                    if (kept.Count == 16) kept.RemoveAt(0);
                    kept.Add((k, f, sum, em.Material.Yield));
                }

                return of;
            }

            // [thermal] strength at this instant's temperature, and the free thermal strain
            // (stress only where the part is held; scaled with the softened modulus).
            double At(ElasticModel em, LoadSample ls)
            {
                double temp = part.TemperatureAt?.Invoke(ls.Time) ?? part.ReferenceTemperature;
                em.Material.Yield = baseYield * mat.YieldFactor(temp);
                em.ThermalStrain = mat.Alpha * (temp - part.ReferenceTemperature) * mat.ModulusFactor(temp);
                return temp;
            }

            StressFrame SolveInstant(ElasticModel em, int k)
            {
                cancel.ThrowIfCancellationRequested();
                var ls = loads[instants[k]];
                double temp = At(em, ls);
                var sol = em.Solve(CaseOf(ls, relief, joints: true), cancel);
                var frame = new StressFrame
                {
                    Time = ls.Time,
                    Temperature = temp,
                    MaxVonMises = sol.MaxVonMises,
                    MaxDisplacement = sol.MaxDisplacement,
                    MinSafetyFactor = sol.MinSafetyFactor,
                    ReactionRatio = sol.ReactionRatio,
                    TotalLoad = sol.TotalLoad,
                    Iterations = sol.Solver.Iterations,
                    LoadCount = ls.Loads.Count,
                    VonMises = sol.VonMises.Select(v => (float)v).ToArray(),
                    Displacement = sol.Displacement.Select(v => (float)v).ToArray()
                };
                return frame;
            }

            // The critical instant as the exact discrete problem, so another solver (CalculiX, ANSYS,
            // Abaqus via .inp) can reproduce it: consistent nodal loads incl. gravity and the
            // inertia-relief body forces, and the supports that were used.
            int ci = -1;
            for (int k = 0; k < result.Frames.Count; k++)
                if (ci < 0 || result.Frames[k].MaxVonMises > result.Frames[ci].MaxVonMises) ci = k;
            if (ci >= 0)
            {
                var critCase = CaseOf(loads[instants[ci]], relief, joints: true);
                result.ExportForces = model.LoadVector(critCase, out _, out _);
                var fixedDof = relief && !model.HasUserSupports ? model.ThreeTwoOne() : model.Fixed;
                result.ExportFixed = Enumerable.Range(0, fixedDof.Length).Where(i => fixedDof[i]).ToArray();
                result.ExportYoung = mat.E;
                result.ExportPoisson = mat.Nu;
                result.ExportTime = result.Frames[ci].Time;
                if (s.StressMeshCheck) MeshConvergence(part, mat, s, result, critCase, relief, P98(result.Frames[ci].VonMises), cancel);
            }

            AddFatigue(mat, result);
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
            var modal = model.NaturalFrequencies(6, free ? null : model.Fixed, free, cancel);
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

        /// <summary>[fatigue] The part's S-N fatigue over the run's frames (Analysis/Fem/Fatigue.cs), in the report's notes.</summary>
        private static void AddFatigue(StructuralMaterial mat, StressResult result)
        {
            if (result.Frames.Count < 2) return;
            result.Fatigue = Fatigue.Evaluate(mat, result);
            result.Notes.Add(Fatigue.Describe(mat, result.Fatigue));
        }

        /// <summary>98th percentile of nodal von Mises: the peak away from point-load singularities.</summary>
        public static double P98(float[] values)
        {
            if (values.Length == 0) return 0;
            var sorted = values.Select(v => (double)v).OrderBy(v => v).ToArray();
            return sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(0.98 * (sorted.Length - 1)))];
        }

        /// <summary>
        /// [convergence] Solves the critical instant again on two coarser meshes (1.4× and 1.96× the element size) and runs a
        /// three-grid study of the representative peak stress (<see cref="Numerics.GridConvergence"/>): its observed order,
        /// the grid-independent value it tends to and the fine mesh's convergence index. Point contacts are singular (their
        /// peak grows without bound under refinement in every FEM code), so the study uses the 98th percentile.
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
                (double H, double P98, double Peak)? SolveAt(double h)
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
                    return (mesh.ElementSize, P98(sol.VonMises.Select(v => (float)v).ToArray()), sol.MaxVonMises);
                }

                // the user's mesh is the finest; two coarser ones cost a fraction of it
                var medium = SolveAt(result.ElementSize * 1.4);
                var coarser = medium != null ? SolveAt(result.ElementSize * 1.96) : null;
                if (medium is not { } m2) return;
                result.MeshChange = Math.Abs(coarse - m2.P98) / coarse;
                string Mpa(double v) => Design.SiValue.Format(v, "Pa");
                if (coarser is { } m3 && m3.H > m2.H * 1.05 && m2.H > result.ElementSize * 1.05)
                {
                    var study = Numerics.GridConvergence.ThreeGrids(result.ElementSize, coarse, m2.H, m2.P98, m3.H, m3.P98);
                    result.MeshGci = study.GciFine;
                    result.MeshExtrapolated = study.Extrapolated;
                    result.Notes.Add($"Ağ yakınsaması (kritik an, %98'lik temsilî tepe gerilme): eleman {result.ElementSize * 1000:0.##} mm'de {Mpa(coarse)}, {m2.H * 1000:0.##} mm'de {Mpa(m2.P98)}, {m3.H * 1000:0.##} mm'de {Mpa(m3.P98)}.");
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
                    result.Notes.Add($"Ağ yakınsaması (kritik an, %98'lik temsilî tepe gerilme): eleman {result.ElementSize * 1000:0.##} mm'de {Mpa(coarse)}, {m2.H * 1000:0.##} mm'de {Mpa(m2.P98)}, fark %{result.MeshChange * 100:0.#}.");
                    result.Notes.Add(result.MeshChange > 0.10 ? "Ağa duyarlı: daha küçük eleman boyu seçin." : "Ağdan bağımsız sayılır.");
                }

                result.Notes.Add("Nokta yüklerin altındaki tekil tepe her FEM kodunda ağ inceldikçe büyür; bu yüzden %98'lik değer izlenir.");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                result.Notes.Add("Ağ yakınsaması denetlenemedi: " + ex.Message);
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
            result.BeamCircular = section.Circular;
            result.BeamUp = up;
            result.BeamWidth = section.Circular ? section.Diameter : section.Width;
            result.BeamHeight = section.Circular ? section.Diameter : section.Height;
            result.ElementSize = len / elements;
            var proto = new BeamModel(start, end, elements, section, mat, up);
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
                var beam = new BeamModel(start, end, elements, section, mat, up);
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
                    TotalLoad = ls.Magnitude,
                    LoadCount = ls.Loads.Count,
                    VonMises = sol.VonMises.Select(v => (float)v).ToArray(),
                    Displacement = disp
                };
                int n = System.Threading.Interlocked.Increment(ref beamDone);
                lock (beamGate) progress?.Invoke((double)n / instants.Count);
            });
            result.Frames.AddRange(beamFrames);

            AddFatigue(mat, result);
            return result;
        }
    }
}
