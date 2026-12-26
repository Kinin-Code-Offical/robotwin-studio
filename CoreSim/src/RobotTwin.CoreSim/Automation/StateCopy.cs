using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [gercek-checkpoint] A run's state copied whole: every object the run reaches, field by field, so every part of it comes
    /// back to the bit (bodies and their warm-started contact impulses, sleep and the adaptive step, the circuit's last Newton
    /// solution, the boards' memory, heat, liquids, cables, every random generator), however a subsystem holds it, with no
    /// per-subsystem code to fall behind when a subsystem grows a field. Strings, types and methods are shared (they never
    /// change), so are objects with no fields (comparers, locks) and the objects the caller names (the session, the part
    /// library). A closure is made again on its copied target. A hash set or dictionary keyed by identity is filled again,
    /// in its order, since its copied keys hash apart from the originals. A run that holds something outside the process (a
    /// native handle, a thread, a stream) cannot be copied: <see cref="NotCopyable"/> says what and where, and the caller
    /// keeps the run another way.
    /// </summary>
    internal sealed class StateCopy
    {
        /// <summary>The run holds something that lives outside its own objects.</summary>
        public sealed class NotCopyable : Exception
        {
            public NotCopyable(string what, string where) : base(what + " (" + where + ")")
            {
                What = what;
                Where = where;
            }

            public string What { get; }

            public string Where { get; }
        }

        private enum Kind
        {
            Share,
            Refuse,
            Delegate,
            FlatArray,
            RefArray,
            StructArray,
            Object,
        }

        private sealed class Plan
        {
            public Kind Kind;
            public FieldInfo[] Refs = Array.Empty<FieldInfo>();      // reference fields: mapped
            public FieldInfo[] Structs = Array.Empty<FieldInfo>();   // struct fields that hold references: fixed in place
            public FieldInfo[] Pointers = Array.Empty<FieldInfo>();  // IntPtr fields: a non-zero one is outside the process
            public FieldInfo[] All = Array.Empty<FieldInfo>();       // every instance field, base class first (the digest's order)
        }

        private static readonly ConcurrentDictionary<Type, Plan> Plans = new ConcurrentDictionary<Type, Plan>();
        private static readonly ConcurrentDictionary<Type, bool> HoldsRefs = new ConcurrentDictionary<Type, bool>();

        private static readonly Func<object, object> Memberwise = (Func<object, object>)Delegate.CreateDelegate(typeof(Func<object, object>),
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!);

        private readonly Dictionary<object, object> _map = new Dictionary<object, object>(Same.Instance);
        private readonly Queue<(object From, object To, string Where)> _work = new Queue<(object, object, string)>();
        private readonly List<object> _hashed = new List<object>();

        // the single instances found in each type's static fields, looked for afresh for every copy (a material named since
        // the last one is one of them too)
        private readonly Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> _singles = new Dictionary<Type, Dictionary<object, (FieldInfo, int)>>();

        /// <summary>Bytes of plain values copied (numbers, flags, characters).</summary>
        public long Bytes { get; private set; }

        /// <summary>Objects copied.</summary>
        public int Objects => _map.Count;

        private StateCopy(IEnumerable<object> shared)
        {
            foreach (var o in shared) _map[o] = o;
        }

        /// <summary>A copy of <paramref name="root"/> and all it reaches; <paramref name="shared"/> objects stay themselves.</summary>
        public static T Copy<T>(T root, IEnumerable<object> shared, out StateCopy copier) where T : class
        {
            copier = new StateCopy(shared);
            var copy = (T)copier.Map(root, "root")!;
            copier.Drain();
            copier.Rehash();
            return copy;
        }

        private object? Map(object? o, string where)
        {
            if (o == null) return null;
            if (_map.TryGetValue(o, out var done)) return done;
            var t = o.GetType();
            var plan = PlanOf(t);
            if (plan.Kind == Kind.Object && !t.IsValueType && Locate(o, t, _singles) != null) return o;
            switch (plan.Kind)
            {
                case Kind.Share:
                    return o;
                case Kind.Refuse:
                    // a task that has finished never changes again (its result, its fault): kept as it is
                    if (o is System.Threading.Tasks.Task finished && finished.IsCompleted) return o;
                    throw new NotCopyable(t.FullName ?? t.Name, where);
                case Kind.Delegate:
                    return MapDelegate((Delegate)o, where);
            }

            object copy = t.IsArray ? ((Array)o).Clone() : Memberwise(o);
            _map[o] = copy;
            if (plan.Kind == Kind.FlatArray)
            {
                var e = t.GetElementType()!;
                Bytes += e.IsPrimitive ? Buffer.ByteLength((Array)o) : ((Array)o).LongLength * Math.Max(1, FieldsOf(e).Length) * 8L;
                return copy;
            }

            if (IsHashed(t)) _hashed.Add(copy);
            _work.Enqueue((o, copy, where));
            return copy;
        }

        private object MapDelegate(Delegate d, string where)
        {
            var list = d.GetInvocationList();
            Delegate result;
            if (list.Length > 1)
            {
                var parts = new Delegate[list.Length];
                for (int i = 0; i < list.Length; i++) parts[i] = (Delegate)MapDelegate(list[i], where);
                result = Delegate.Combine(parts)!;
            }
            else if (d.Target == null)
            {
                result = d;
            }
            else
            {
                var target = Map(d.Target, where + "→" + d.Method.Name)!;
                result = ReferenceEquals(target, d.Target) ? d : Delegate.CreateDelegate(d.GetType(), target, d.Method);
            }

            _map[d] = result;
            return result;
        }

        private void Drain()
        {
            while (_work.Count > 0)
            {
                var (from, to, where) = _work.Dequeue();
                var t = from.GetType();
                var plan = PlanOf(t);
                if (plan.Kind == Kind.RefArray)
                {
                    var src = (Array)from;
                    var dst = (Array)to;
                    if (src.Rank == 1)
                    {
                        int lo = src.GetLowerBound(0);
                        for (int i = lo; i < lo + src.Length; i++)
                            if (src.GetValue(i) is { } v) dst.SetValue(Map(v, where), i);
                    }
                    else
                    {
                        foreach (var idx in Indices(src))
                            if (src.GetValue(idx) is { } v) dst.SetValue(Map(v, where), idx);
                    }

                    continue;
                }

                if (plan.Kind == Kind.StructArray)
                {
                    var dst = (Array)to;
                    foreach (var idx in Indices(dst))
                    {
                        var boxed = dst.GetValue(idx);
                        if (boxed == null) continue;
                        FixStruct(boxed, where);
                        dst.SetValue(boxed, idx);
                    }

                    continue;
                }

                Fix(to, plan, where);
            }
        }

        /// <summary>Maps the reference fields of a fresh member-wise copy (or a boxed struct) to their copies.</summary>
        private void Fix(object o, Plan plan, string where)
        {
            foreach (var f in plan.Pointers) CheckPointer(f, o, where);
            foreach (var f in plan.Refs)
                if (f.GetValue(o) is { } v) f.SetValue(o, Map(v, where + "." + f.Name));
            foreach (var f in plan.Structs)
            {
                var boxed = f.GetValue(o);
                if (boxed == null) continue;
                FixStruct(boxed, where + "." + f.Name);
                f.SetValue(o, boxed);
            }

            Bytes += plan.All.Length * 8L;
        }

        private void FixStruct(object boxed, string where) => Fix(boxed, PlanOf(boxed.GetType()), where);

        private static void CheckPointer(FieldInfo f, object o, string where)
        {
            var v = f.GetValue(o);
            if (v is IntPtr p && p != IntPtr.Zero || v is UIntPtr u && u != UIntPtr.Zero)
                throw new NotCopyable("native pointer " + f.DeclaringType?.Name + "." + f.Name, where);
        }

        /// <summary>A hash set or dictionary whose copied keys no longer find themselves is filled again, in its order.</summary>
        private void Rehash() => Rehash(_hashed);

        /// <summary>Hash sets and dictionaries whose keys no longer find themselves (their hash codes changed) filled again, in their order.</summary>
        internal static void Rehash(IEnumerable<object> hashed)
        {
            foreach (var c in hashed)
            {
                if (c is IDictionary d)
                {
                    var entries = new List<DictionaryEntry>(d.Count);
                    bool lost = false;
                    foreach (DictionaryEntry e in d)
                    {
                        entries.Add(e);
                        if (!d.Contains(e.Key)) lost = true;
                    }

                    if (!lost) continue;
                    d.Clear();
                    foreach (var e in entries) d.Add(e.Key, e.Value);
                    continue;
                }

                var t = c.GetType();
                var contains = t.GetMethod("Contains")!;
                var items = ((IEnumerable)c).Cast<object?>().ToList();
                if (items.All(i => (bool)contains.Invoke(c, new[] { i })!)) continue;
                t.GetMethod("Clear")!.Invoke(c, null);
                var add = t.GetMethod("Add")!;
                foreach (var i in items) add.Invoke(c, new[] { i });
            }
        }

        internal static bool IsHashed(Type t)
        {
            if (t == typeof(Hashtable)) return true;
            if (!t.IsGenericType) return false;
            var g = t.GetGenericTypeDefinition();
            return g == typeof(Dictionary<,>) || g == typeof(HashSet<>) || g == typeof(ConcurrentDictionary<,>);
        }

        private static IEnumerable<int[]> Indices(Array a)
        {
            if (a.Length == 0) yield break;
            int rank = a.Rank;
            var idx = new int[rank];
            for (int r = 0; r < rank; r++) idx[r] = a.GetLowerBound(r);
            while (true)
            {
                yield return (int[])idx.Clone();
                int k = rank - 1;
                while (k >= 0)
                {
                    if (++idx[k] <= a.GetUpperBound(k)) break;
                    idx[k] = a.GetLowerBound(k);
                    k--;
                }

                if (k < 0) yield break;
            }
        }

        private static Plan PlanOf(Type t) => Plans.GetOrAdd(t, MakePlan);


        /// <summary>
        /// One of the instances a type keeps in its own static fields (an operator of <c>PhysicsOperator.All</c>, a named
        /// material, a comparer's single instance): the program compares them by identity, so they stay themselves.
        /// </summary>
        internal static bool IsSingleton(object o, Type t, Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> found) => Locate(o, t, found) != null;

        /// <summary>Where a single instance is kept: the static field, and its place in the field's list (−1: the field itself, −2: its lazy value).</summary>
        /// <param name="cache">the types looked at so far in this copy or write: a type's statics are read once a pass, not once ever</param>
        internal static (FieldInfo Field, int Index)? Locate(object o, Type t, Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> cache)
        {
            if (!cache.TryGetValue(t, out var map)) cache[t] = map = Scan(t);
            return map.Count > 0 && map.TryGetValue(o, out var at) ? at : ((FieldInfo, int)?)null;
        }

        private static Dictionary<object, (FieldInfo Field, int Index)> Scan(Type x)
        {
            var found = new Dictionary<object, (FieldInfo, int)>(Same.Instance);
            for (var c = x; c != null && c != typeof(object); c = c.BaseType)
                foreach (var f in c.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.IsLiteral || c.ContainsGenericParameters) continue;
                    object? v;
                    try
                    {
                        v = f.GetValue(null);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (v == null) continue;
                    if (LazyValue(v) is { } made && x.IsInstanceOfType(made))
                    {
                        if (!found.ContainsKey(made)) found[made] = (f, -2);   // made on first use (the learned model)
                        continue;
                    }

                    if (x.IsInstanceOfType(v))
                    {
                        if (!found.ContainsKey(v)) found[v] = (f, -1);
                        continue;
                    }

                    if (Many(v, f) is not { } many) continue;
                    int i = 0;
                    foreach (var item in Now(v, many))
                    {
                        if (item != null && x.IsInstanceOfType(item) && !found.ContainsKey(item)) found[item] = (f, i);
                        i++;
                    }
                }

            return found;
        }

        /// <summary>
        /// What the run uses but does not hold (a type's single instance, the session's part library): where it is kept, not
        /// what it holds now. Others change it as they go (scripts and plugins fill the process's behaviour registry) while the
        /// run stands still, and a checkpoint keeps it as itself; null for the run's own.
        /// </summary>
        internal static string? KeptName(object o, Type t, Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> singles)
        {
            if (t.IsValueType) return null;
            if (t == typeof(Design.PartLibrary)) return "library";
            return Locate(o, t, singles) is { } at
                ? at.Field.DeclaringType!.FullName + "." + at.Field.Name + "#" + at.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : null;
        }

        /// <summary>A <see cref="Lazy{T}"/>'s value once it has been made (null before, or for anything else).</summary>
        internal static object? LazyValue(object v)
        {
            var t = v.GetType();
            if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(Lazy<>)) return null;
            return (bool)t.GetProperty("IsValueCreated")!.GetValue(v)! ? t.GetProperty("Value")!.GetValue(v) : null;
        }

        /// <summary>A static field's list of instances: a dictionary's values, an array, a generic list.</summary>
        internal static IEnumerable? Many(object v, FieldInfo f) =>
            v is IDictionary map ? map.Values : v is Array || v is IEnumerable && !(v is string) && f.FieldType.IsGenericType ? (IEnumerable)v : null;

        /// <summary>
        /// [ortak-tablo] What a static list holds at this moment. Another session in the process may be filling it (a vapour's
        /// table, an open model's surface, each made the first time it is asked for): its owner locks the list to do so, and one
        /// that does not is read again. A checkpoint of one session failed while another's kettle came to the boil.
        /// </summary>
        internal static List<object?> Now(object list, IEnumerable items)
        {
            for (int tries = 0; ; tries++)
            {
                try
                {
                    lock (list) return items.Cast<object?>().ToList();
                }
                catch (InvalidOperationException) when (tries < 100)
                {
                    System.Threading.Thread.Yield();
                }
            }
        }

        private static Plan MakePlan(Type t)
        {
            if (Shared(t)) return new Plan { Kind = Kind.Share };
            if (Refused(t)) return new Plan { Kind = Kind.Refuse };
            if (typeof(Delegate).IsAssignableFrom(t)) return new Plan { Kind = Kind.Delegate };
            if (t.IsArray)
            {
                var e = t.GetElementType()!;
                if (e.IsPointer) return new Plan { Kind = Kind.Refuse };
                if (!e.IsValueType) return new Plan { Kind = Kind.RefArray };
                if (e == typeof(IntPtr) || e == typeof(UIntPtr)) return new Plan { Kind = Kind.Refuse };
                return new Plan { Kind = Holds(e) ? Kind.StructArray : Kind.FlatArray };
            }

            var all = FieldsOf(t);
            if (all.Any(f => f.FieldType.IsPointer)) return new Plan { Kind = Kind.Refuse };
            return new Plan
            {
                Kind = !t.IsValueType && all.Length == 0 ? Kind.Share : Kind.Object,
                All = all,
                Refs = all.Where(f => !f.FieldType.IsValueType).ToArray(),
                Structs = all.Where(f => f.FieldType.IsValueType && !IsPointer(f.FieldType) && Holds(f.FieldType)).ToArray(),
                Pointers = all.Where(f => IsPointer(f.FieldType)).ToArray(),
            };
        }

        private static bool IsPointer(Type t) => t == typeof(IntPtr) || t == typeof(UIntPtr);

        /// <summary>A value type that holds a reference (or a pointer) somewhere in its fields.</summary>
        internal static bool Holds(Type t) => HoldsRefs.GetOrAdd(t, x =>
            !x.IsValueType || IsPointer(x) || (!x.IsPrimitive && !x.IsEnum && FieldsOf(x).Any(f => Holds(f.FieldType))));

        /// <summary>Every instance field, base class first.</summary>
        internal static FieldInfo[] FieldsOf(Type t) => Fields.GetOrAdd(t, AllFields);

        private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new ConcurrentDictionary<Type, FieldInfo[]>();

        private static FieldInfo[] AllFields(Type t)
        {
            var chain = new List<Type>();
            for (var c = t; c != null && c != typeof(object) && c != typeof(ValueType); c = c.BaseType) chain.Add(c);
            chain.Reverse();
            return chain.SelectMany(c => c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)).ToArray();
        }

        /// <summary>Never changes, or is not the run's: kept, not copied.</summary>
        internal static bool Shared(Type t) =>
            t == typeof(string) || t.IsPrimitive || t.IsEnum || typeof(MemberInfo).IsAssignableFrom(t) || typeof(Assembly).IsAssignableFrom(t)
            || typeof(Module).IsAssignableFrom(t) || t == typeof(Pointer) || t == typeof(Design.PartLibrary)
            || (t.Assembly == typeof(object).Assembly || t.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true)
               && (typeof(IEqualityComparer).IsAssignableFrom(t) || typeof(IComparer).IsAssignableFrom(t) || IsGenericComparer(t));

        private static bool IsGenericComparer(Type t) => t.GetInterfaces().Any(i => i.IsGenericType &&
            (i.GetGenericTypeDefinition() == typeof(IEqualityComparer<>) || i.GetGenericTypeDefinition() == typeof(IComparer<>)));

        /// <summary>Lives outside the run's objects: a handle, a thread, a stream, a weak reference.</summary>
        internal static bool Refused(Type t) =>
            typeof(System.Runtime.InteropServices.SafeHandle).IsAssignableFrom(t) || typeof(System.Threading.Thread).IsAssignableFrom(t)
            || typeof(System.Threading.Tasks.Task).IsAssignableFrom(t) || typeof(System.IO.Stream).IsAssignableFrom(t)
            || typeof(System.IO.TextWriter).IsAssignableFrom(t) || typeof(System.IO.TextReader).IsAssignableFrom(t)
            || typeof(System.Threading.WaitHandle).IsAssignableFrom(t) || typeof(System.Diagnostics.Process).IsAssignableFrom(t)
            || typeof(System.Threading.CancellationTokenSource).IsAssignableFrom(t) || typeof(System.Threading.Timer).IsAssignableFrom(t)
            || typeof(WeakReference).IsAssignableFrom(t) || t.IsGenericType && t.GetGenericTypeDefinition() == typeof(WeakReference<>)
            || t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ConditionalWeakTable<,>)
            || t.Name == "Socket" || t.Name == "MemoryMappedFile" || t.Name == "MemoryMappedViewAccessor";

        /// <summary>Wall-clock values: not the run's state (a profile's timings, when something was taken).</summary>
        internal static bool WallClock(Type t) => Nullable.GetUnderlyingType(t) is { } held ? WallClock(held) : t == typeof(System.Diagnostics.Stopwatch) || t == typeof(DateTime) || t == typeof(DateTimeOffset);

        /// <summary>
        /// Fields that measure the computer, not the run: wall-clock seconds, bytes allocated, the costs that choose between
        /// solving side by side and one after the other (the result is the same either way). And what a picture draws from,
        /// made when the first one asks for it: a run looked at is the run. Copied with the rest; left out of the digest and
        /// of a comparison, since two runs to the same state hold them apart.
        /// </summary>
        private static readonly HashSet<string> Measures = new HashSet<string>(StringComparer.Ordinal)
        {
            "SimRunner.LastStepWall", "SimRunner.TotalWall", "SimRunner.FirmwareSeconds", "SimRunner.CircuitSeconds", "SimRunner.MechanicsSeconds",
            "RunnerOptions.Workspace", "RunnerOptions.FirmwareSearchPath", "WorldDocument.Workspace",   // where this computer keeps the files
            "SimRunner.Instruments",   // [alet-api] an oscilloscope's screen; its probes' loads and samples are the circuit's own
            "SimRunner.AvrSeconds", "SimRunner.RadioSeconds", "SimRunner.SensorSeconds",
            "SimRunner.FirmwareBytes", "SimRunner.CircuitBytes", "SimRunner.MechanicsBytes",
            "PhysicsScene.PhaseTimes", "PhysicsScene._phaseMark",
            "PhysicsScene._islandCostInTurn", "PhysicsScene._islandCostSideBySide", "PhysicsScene._islandMeasured", "PhysicsScene._islandMeasuredCount",
            "PhysicsScene._islandMeasuringSideBySide", "PhysicsScene._narrowCostInTurn", "PhysicsScene._narrowCostSideBySide",
            "PhysicsScene._narrowMeasured", "PhysicsScene._narrowMeasuredCount", "PhysicsScene._narrowMeasuringSideBySide",
            "LiquidBody._phase", "ClothSheet.StepTicks", "WorldPhysics.CableSeconds", "WorldPhysics._opSeconds", "WorldPhysics._opBytes", "WorldPhysics._opStamp", "WorldPhysics._opAllocated",
            "WorldPhysics._frameItems", "WorldPhysics._frameWires", "Item.FrameAt",   // where the frames published for drawing have what
            "RunnerBase.Ticks", "WorldPhysics._lapBytes", "WorldPhysics._lapStamp", "MachinePlc.ScanMicros",
            "PhysicsScene.NarrowSideBySide", "PhysicsScene.IslandsSideBySide",
            "PhysicsScene._narrowOps", "PhysicsScene._narrowOpCount",   // the side-by-side narrow phase's work list, gathered again before each use
            "LiquidBody._seen", "LiquidBody._pushes", "LiquidBody._seenIn", "LiquidBody._seenFrom", "LiquidBody._seenUsed",   // the walls' images each particle sees, found again each substep into lists by the thread that came to it
            "WorldRunner._looks", "WorldRunner._modelTrees", "WorldRunner._visualMeshes", "WorldRunner._bends", "WorldRunner._wingLooks",
            "WorldRunner._cableLooks", "WorldRunner._laid", "WorldRunner._pinPlaces", "SimRunner._screens", "WorldRunner._pieces",   // [geri-donus-dosya] the pictures' shapes
            "VehicleRunner._look", "VehicleRunner._labels", "VehicleRunner._ground",   // [arac-resmi] a vehicle's
            "CollisionShape._core", "CollisionShape._skin",   // [ortak-sekil] (a shape is shared by the runs of a process: whichever asks first makes it for all)
            "CollisionShape._planeSpans", "CollisionShape._sideBySide", "ApproximateGeometry._boardPins", "WorldSensing._bodies",   // [ayni-ozet] worked out when first asked for, by the run or by a picture
            "LightUnit.Axis", "LightUnit.Position",   // where a light stands now, set before each look
            "SceneBody.Seen", "PhysicsScene.SeenTime",   // [uc-serit] what the ropes see of the bodies, taken again before each look
            "PlateSheet._whole", "PlateSheet._arm", "PlateSheet._inertia", "PlateSheet._inverse",   // a sheet as one body, gathered from its pieces before each use
            "WorldPhysics._steamBeside", "WorldPhysics._steamWork", "WorldPhysics._ropesAheadTicks", "WorldPhysics._ropesBeside", "WorldPhysics._publishDue", "WorldPhysics._bodiesWork", "WorldPhysics._ropesWork", "WorldPhysics._lateWork", "WorldPhysics._meanwhile",
            "WorldPhysics._bodiesApart", "WorldPhysics._ropesApart", "WorldPhysics._lateApart", "WorldPhysics._handedOver", "WorldPhysics.StepsOnLanes", "WorldPhysics._besideTicks", "WorldPhysics._lateTicks", "WorldPhysics._ropesAfter", "WorldPhysics._bodiesTicks", "WorldPhysics.BodiesTicksByProcessor",
            "AnalogSimulator._costInTurn", "AnalogSimulator._costSideBySide", "AnalogSimulator._measured", "AnalogSimulator._measuredCalls", "AnalogSimulator._measuringSideBySide",
            "AnalogSimulator.PartsSideBySide",   // which of the two ways was found cheaper
            "AnalogSimulator._signals", "AnalogSimulator._signalKeys", "AnalogSimulator._unpublished",   // [bakilan-kosu] the devices' reports by name, written when they are asked for
            "CircuitBooks._all",   // its entries once more, in the order the parts solved side by side came in
        };

        /// <summary>
        /// Types that measure the computer (a step's phase times) or are a step's scratch, worked out again before they are
        /// read (the narrow phase's work lists, a contact patch's eigen-decomposition for the substep, the frames published for drawing).
        /// </summary>
        private static readonly HashSet<string> Scratch = new HashSet<string>(StringComparer.Ordinal) { "PhysicsTimes", "NarrowWork", "PatchCache", "FrameMemory", "ChipMark", "ChipAhead", "ClothTurns", "PlateFilm", "WireGrip", "WirePieceGrip", "TouchCuts" };

        private static Type Element(Type t) => t.IsArray ? Element(t.GetElementType()!) : t;

        private static readonly ConcurrentDictionary<Type, Dictionary<FieldInfo, FieldInfo>> CountFields = new ConcurrentDictionary<Type, Dictionary<FieldInfo, FieldInfo>>();

        /// <summary>
        /// How many of an array field's items are in use, when the object keeps that beside it (<c>_contacts</c> and
        /// <c>_contactCount</c>, <c>_ops</c> and <c>_opCount</c>): the rest is spare room holding what an earlier step left, not
        /// the run's state. Null: the whole array.
        /// </summary>
        internal static int? InUse(FieldInfo f, object owner)
        {
            if (!f.FieldType.IsArray || f.FieldType.GetArrayRank() != 1) return null;
            var map = CountFields.GetOrAdd(owner.GetType(), t =>
            {
                var all = FieldsOf(t);
                var counts = all.Where(x => x.FieldType == typeof(int)).ToDictionary(x => StateDiff.Name(x).TrimStart('_').ToLowerInvariant(), x => x);
                var found = new Dictionary<FieldInfo, FieldInfo>();
                foreach (var a in all.Where(x => x.FieldType.IsArray && x.FieldType.GetArrayRank() == 1))
                {
                    string n = StateDiff.Name(a).TrimStart('_').ToLowerInvariant();
                    foreach (var one in new[] { n, n.EndsWith("es", StringComparison.Ordinal) ? n.Substring(0, n.Length - 2) : n, n.EndsWith("s", StringComparison.Ordinal) ? n.Substring(0, n.Length - 1) : n })
                        if (counts.TryGetValue(one + "count", out var c))
                        {
                            found[a] = c;
                            break;
                        }
                }

                return found;
            });
            if (!map.TryGetValue(f, out var count)) return null;
            int n = (int)count.GetValue(owner)!;
            return f.GetValue(owner) is Array arr && n >= 0 && n <= arr.Length ? n : (int?)null;
        }

        internal static bool Measure(FieldInfo f) =>
            WallClock(f.FieldType) || Scratch.Contains(Element(f.FieldType).Name) || Measures.Contains((f.DeclaringType?.Name ?? string.Empty) + "." + StateDiff.Name(f));

        /// <summary>Identity, not equality.</summary>
        internal sealed class Same : IEqualityComparer<object>
        {
            public static readonly Same Instance = new Same();

            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

            public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }
    }

    /// <summary>
    /// [gercek-checkpoint] A run's state summed up: a SHA-256 over every value the run reaches, by what it holds, not where in
    /// memory (a list by its items, a dictionary by its entries in order, a hash set by its items in any order). Two runs at
    /// the same state have the same digest; wall-clock values (a profile's timings) are left out.
    /// </summary>
    internal sealed class StateDigest
    {
        private readonly Dictionary<object, byte[]> _memo = new Dictionary<object, byte[]>(StateCopy.Same.Instance);
        private readonly HashSet<object> _open = new HashSet<object>(StateCopy.Same.Instance);
        private readonly Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> _singles = new Dictionary<Type, Dictionary<object, (FieldInfo, int)>>();
        private Func<object, string?>? _name;
        private static readonly byte[] Null = { 0 }, Cycle = { 1 };

        /// <summary>The digest of each value, the roots in their order; deep graphs on a thread with room for them.</summary>
        /// <param name="name">what the state names rather than holds (the session, its host): counted by that name</param>
        public static List<byte[]> Of(IReadOnlyList<object?> roots, Func<object, string?>? name = null)
        {
            List<byte[]>? result = null;
            Exception? failed = null;
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    var d = new StateDigest { _name = name };
                    result = roots.Select(r => d.Hash(r)).ToList();
                }
                catch (Exception ex)
                {
                    failed = ex;
                }
            }, 512 * 1024 * 1024);
            th.Start();
            th.Join();
            if (failed != null) throw new InvalidOperationException("state digest failed: " + failed.Message, failed);
            return result!;
        }

        public static string Hex(byte[] h) => string.Concat(h.Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));

        public static byte[] Combine(IEnumerable<byte[]> parts)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var p in parts) sha.AppendData(p);
            return sha.GetHashAndReset();
        }

        private byte[] Hash(object? o)
        {
            if (o == null) return Null;
            var t = o.GetType();
            if (o is string s) return Sha(Encoding.UTF8.GetBytes(s), 2);
            if (t.IsPrimitive || t.IsEnum) return Sha(Prim(o), 3);
            if (o is MemberInfo m) return Sha(Encoding.UTF8.GetBytes((m.DeclaringType?.FullName ?? string.Empty) + "::" + m.Name), 4);
            if (o is StringBuilder text) return Sha(Encoding.UTF8.GetBytes(text.ToString()), 8);   // what it says, not the pieces it is held in and what they held before
            if (o is System.Text.Json.Nodes.JsonNode json) return Sha(Encoding.UTF8.GetBytes(json.ToJsonString()), 6);   // its text, not how it is held
            if (StateCopy.WallClock(t) || StateCopy.Refused(t) || o is Assembly || o is Module) return Sha(Encoding.UTF8.GetBytes(t.FullName ?? t.Name), 5);
            if (!t.IsValueType && (_name?.Invoke(o) ?? StateCopy.KeptName(o, t, _singles)) is { } kept) return Sha(Encoding.UTF8.GetBytes(kept), 7);
            bool boxed = t.IsValueType;
            if (!boxed)
            {
                if (_memo.TryGetValue(o, out var known)) return known;
                if (!_open.Add(o)) return Cycle;
            }

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes(t.FullName ?? t.Name));
            Write(sha, o, t);
            var h = sha.GetHashAndReset();
            if (!boxed)
            {
                _open.Remove(o);
                _memo[o] = h;
            }

            return h;
        }

        private void Write(IncrementalHash sha, object o, Type t)
        {
            switch (o)
            {
                case Delegate d:
                    foreach (var part in d.GetInvocationList())
                    {
                        sha.AppendData(Hash(part.Method));
                        sha.AppendData(Hash(part.Target));
                    }

                    return;
                case Array a when t.GetElementType() is { } e && e.IsPrimitive:
                    sha.AppendData(BitConverter.GetBytes(a.Length));
                    var raw = new byte[Buffer.ByteLength(a)];
                    Buffer.BlockCopy(a, 0, raw, 0, raw.Length);
                    sha.AppendData(raw);
                    return;
                case Array a:
                    sha.AppendData(BitConverter.GetBytes(a.Length));
                    foreach (var item in a) sha.AppendData(Hash(item));
                    return;
            }

            if (Unordered(t))
            {
                // a hash set's (or a concurrent dictionary's) order follows its keys' hash codes: its items in an order of
                // their own (what they hold near the surface), so the walk meets everything else in the same order too
                var items = Canonical(Entries(o), _singles);
                sha.AppendData(BitConverter.GetBytes(items.Count));
                foreach (var x in items) sha.AppendData(Hash(x));
                return;
            }

            if (Collection(t))
            {
                int n = 0;
                foreach (var e in Entries(o))
                {
                    sha.AppendData(Hash(e));
                    n++;
                }

                sha.AppendData(BitConverter.GetBytes(n));
                return;
            }

            foreach (var f in StateCopy.FieldsOf(t))
            {
                if (StateCopy.Measure(f)) continue;
                var v = f.GetValue(o);
                if (v is Array used && StateCopy.InUse(f, o) is { } n)
                {
                    sha.AppendData(Prefix(used, n));   // the items in use, not the room behind them
                    continue;
                }

                if (f.FieldType == typeof(IntPtr) || f.FieldType == typeof(UIntPtr)) continue;   // where something sits, not what
                sha.AppendData(v != null && (f.FieldType.IsPrimitive || f.FieldType.IsEnum) ? Prim(v) : Hash(v));
            }
        }

        /// <summary>The digest of an array's first <paramref name="n"/> items.</summary>
        private byte[] Prefix(Array a, int n)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes(a.GetType().FullName ?? "array"));
            sha.AppendData(BitConverter.GetBytes(n));
            for (int i = 0; i < n; i++)
            {
                var item = a.GetValue(i);
                sha.AppendData(item != null && (item.GetType().IsPrimitive || item.GetType().IsEnum) ? Prim(item) : Hash(item));
            }

            return sha.GetHashAndReset();
        }

        /// <summary>A collection of the base library: digested by its items (its spare capacity and free slots are not state).</summary>
        internal static bool Collection(Type t) =>
            t.Namespace != null && t.Namespace.StartsWith("System.Collections", StringComparison.Ordinal) && typeof(IEnumerable).IsAssignableFrom(t)
            && !t.IsValueType;

        internal static bool Unordered(Type t)
        {
            if (t == typeof(Hashtable)) return true;
            if (!t.IsGenericType) return false;
            var g = t.GetGenericTypeDefinition();
            return g == typeof(HashSet<>) || g == typeof(ConcurrentDictionary<,>) || g == typeof(ConcurrentBag<>);
        }

        /// <summary>An unordered collection's items in an order of their own: by what they hold near the surface.</summary>
        internal static List<object?> Canonical(IEnumerable<object?> items, Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> singles) =>
            items.Select((x, i) => (x, Key: Hex(Shallow(x, 3, singles)), i)).OrderBy(e => e.Key, StringComparer.Ordinal).ThenBy(e => e.i).Select(e => e.x).ToList();

        /// <summary>A digest of an object's plain values a few references deep (a reference further down: its type).</summary>
        private static byte[] Shallow(object? o, int depth, Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> singles)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Add(object? x, int d)
            {
                if (x == null)
                {
                    sha.AppendData(Null);
                    return;
                }

                var t = x.GetType();
                sha.AppendData(Encoding.UTF8.GetBytes(t.FullName ?? t.Name));
                if (x is string s) sha.AppendData(Encoding.UTF8.GetBytes(s));
                else if (x is System.Text.Json.Nodes.JsonNode json) sha.AppendData(Encoding.UTF8.GetBytes(json.ToJsonString()));
                else if (t.IsPrimitive || t.IsEnum) sha.AppendData(Prim(x));
                else if (StateCopy.KeptName(x, t, singles) is { } kept) sha.AppendData(Encoding.UTF8.GetBytes(kept));
                else if (d <= 0 || x is Delegate || x is MemberInfo || StateCopy.Refused(t) || StateCopy.WallClock(t)) return;
                else if (x is Array a)
                {
                    sha.AppendData(BitConverter.GetBytes(a.Length));
                    int n = 0;
                    foreach (var e in a)
                        if (n++ < 16) Add(e, d - 1);
                }
                else if (Collection(t))
                {
                    int n = 0;
                    foreach (var e in Entries(x))
                        if (n++ < 16) Add(e, d - 1);
                    sha.AppendData(BitConverter.GetBytes(n));
                }
                else
                    foreach (var f in StateCopy.FieldsOf(t))
                        if (!StateCopy.Measure(f) && f.FieldType != typeof(IntPtr) && f.FieldType != typeof(UIntPtr)) Add(f.GetValue(x), d - 1);
            }

            Add(o, depth);
            return sha.GetHashAndReset();
        }

        internal static IEnumerable<object?> Entries(object o)
        {
            if (o is IDictionary d)
            {
                foreach (DictionaryEntry e in d) yield return new KeyValuePair<object?, object?>(e.Key, e.Value);
                yield break;
            }

            foreach (var e in (IEnumerable)o) yield return e;
        }

        internal static byte[] Prim(object v) => v switch
        {
            double x => BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(x)),
            float x => BitConverter.GetBytes(x),
            int x => BitConverter.GetBytes(x),
            long x => BitConverter.GetBytes(x),
            bool x => BitConverter.GetBytes(x),
            byte x => new[] { x },
            sbyte x => new[] { (byte)x },
            short x => BitConverter.GetBytes(x),
            ushort x => BitConverter.GetBytes(x),
            uint x => BitConverter.GetBytes(x),
            ulong x => BitConverter.GetBytes(x),
            char x => BitConverter.GetBytes(x),
            Enum e => BitConverter.GetBytes(Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture)),
            _ => Encoding.UTF8.GetBytes(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
        };

        private static byte[] Sha(byte[] data, byte tag)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(new[] { tag });
            sha.AppendData(data);
            return sha.GetHashAndReset();
        }
    }

    /// <summary>
    /// [gercek-checkpoint] Two states side by side: each plain value at the same place in both, the largest numeric
    /// difference and the first place they differ. Collections are compared by their items in order (a hash set by its items'
    /// digests); objects met before are not walked twice.
    /// </summary>
    internal sealed class StateDiff
    {
        public double MaxAbs;
        public string? FirstKey;
        public string? FirstA, FirstB;
        public long Differences;

        /// <summary>The fields (type.field) where the differences are.</summary>
        public readonly HashSet<string> Fields = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<(object, object)> _seen = new HashSet<(object, object)>(new PairSame());
        private readonly Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> _singles = new Dictionary<Type, Dictionary<object, (FieldInfo, int)>>();

        private sealed class PairSame : IEqualityComparer<(object, object)>
        {
            public bool Equals((object, object) x, (object, object) y) => ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);

            public int GetHashCode((object, object) p) => RuntimeHelpers.GetHashCode(p.Item1) * 31 + RuntimeHelpers.GetHashCode(p.Item2);
        }

        private sealed class Path
        {
            public Path? Up;
            public string Step = string.Empty;
            public string? Owner;
            public bool InStruct;

            public override string ToString()
            {
                var steps = new List<string>();
                for (var p = this; p != null; p = p.Up) steps.Add(p.Step);
                steps.Reverse();
                return string.Concat(steps).TrimStart('.');
            }
        }

        public bool Equal => Differences == 0;

        public static StateDiff Of(object? a, object? b, string root, double tolerance)
        {
            var d = new StateDiff { _tolerance = tolerance };
            var th = new System.Threading.Thread(() => d.Walk(a, b, new Path { Step = root }), 512 * 1024 * 1024);
            th.Start();
            th.Join();
            return d;
        }

        private double _tolerance;

        private void Differ(Path at, string a, string b, double abs)
        {
            if (abs <= _tolerance) return;
            Differences++;
            if (abs > MaxAbs || double.IsNaN(abs)) MaxAbs = double.IsNaN(abs) ? double.PositiveInfinity : abs;
            for (var p = at; p != null; p = p.Up)
                if (p.Owner != null && !p.InStruct)
                {
                    Fields.Add(p.Owner + p.Step);
                    break;
                }
            if (FirstKey != null) return;
            FirstKey = at.ToString();
            FirstA = a;
            FirstB = b;
        }

        private static string Text(object? v) => v == null ? "null" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        private void Walk(object? a, object? b, Path at)
        {
            if (a == null || b == null)
            {
                if (a != null || b != null) Differ(at, Text(a), Text(b), double.PositiveInfinity);
                return;
            }

            var t = a.GetType();
            if (t != b.GetType())
            {
                Differ(at, t.Name, b.GetType().Name, double.PositiveInfinity);
                return;
            }

            if (t.IsPrimitive || t.IsEnum || a is string)
            {
                Plain(a, b, at);
                return;
            }

            if (a is MemberInfo || StateCopy.WallClock(t) || StateCopy.Refused(t) || a is Assembly || a is Module) return;
            if (ReferenceEquals(a, b)) return;   // one object both sides hold: kept, not the run's
            string? keptA = StateCopy.KeptName(a, t, _singles), keptB = StateCopy.KeptName(b, t, _singles);
            if (keptA != null || keptB != null)
            {
                if (keptA != keptB) Differ(at, keptA ?? Text(a), keptB ?? Text(b), double.PositiveInfinity);
                return;
            }

            if (a is System.Text.Json.Nodes.JsonNode ja)
            {
                string sa = ja.ToJsonString(), sb = ((System.Text.Json.Nodes.JsonNode)b).ToJsonString();
                if (sa != sb) Differ(at, sa, sb, double.PositiveInfinity);
                return;
            }

            if (!t.IsValueType && !_seen.Add((a, b))) return;
            if (a is StringBuilder ta)
            {
                string sa = ta.ToString(), sb = ((StringBuilder)b).ToString();
                if (sa != sb) Differ(at, sa, sb, double.PositiveInfinity);
                return;
            }

            if (a is Delegate da)
            {
                var la = da.GetInvocationList();
                var lb = ((Delegate)b).GetInvocationList();
                if (la.Length != lb.Length) Differ(at, la.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), lb.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), double.PositiveInfinity);
                for (int i = 0; i < Math.Min(la.Length, lb.Length); i++) Walk(la[i].Target, lb[i].Target, new Path { Up = at, Step = "→" + la[i].Method.Name });
                return;
            }

            if (a is Array aa)
            {
                var ab = (Array)b;
                if (aa.Length != ab.Length)
                {
                    Differ(new Path { Up = at, Step = ".Length" }, aa.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), ab.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), double.PositiveInfinity);
                    return;
                }

                int i = 0;
                var eb = ab.GetEnumerator();
                foreach (var x in aa)
                {
                    eb.MoveNext();
                    Walk(x, eb.Current, new Path { Up = at, Step = "[" + i++ + "]" });
                }

                return;
            }

            if (StateDigest.Collection(t))
            {
                bool unordered = StateDigest.Unordered(t);
                var xa = unordered ? StateDigest.Canonical(StateDigest.Entries(a), _singles) : StateDigest.Entries(a).ToList();
                var xb = unordered ? StateDigest.Canonical(StateDigest.Entries(b), _singles) : StateDigest.Entries(b).ToList();
                if (xa.Count != xb.Count)
                    Differ(new Path { Up = at, Step = ".Count" }, xa.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), xb.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), double.PositiveInfinity);
                for (int i = 0; i < Math.Min(xa.Count, xb.Count); i++)
                {
                    if (xa[i] is KeyValuePair<object?, object?> ka && xb[i] is KeyValuePair<object?, object?> kb)
                    {
                        string key = "[" + Text(ka.Key) + "]";
                        Walk(ka.Key, kb.Key, new Path { Up = at, Step = key + ".key" });
                        Walk(ka.Value, kb.Value, new Path { Up = at, Step = key });
                    }
                    else
                    {
                        Walk(xa[i], xb[i], new Path { Up = at, Step = "[" + i + "]" });
                    }
                }

                return;
            }

            foreach (var f in StateCopy.FieldsOf(t))
            {
                if (StateCopy.Measure(f) || f.FieldType == typeof(IntPtr) || f.FieldType == typeof(UIntPtr)) continue;
                if (StateCopy.InUse(f, a) is { } na && StateCopy.InUse(f, b) is { } nb && f.GetValue(a) is Array ua && f.GetValue(b) is Array ub)
                {
                    // the items in use (their counts compare as fields of their own)
                    var at2 = new Path { Up = at, Step = "." + Name(f), Owner = f.DeclaringType?.Name, InStruct = f.DeclaringType?.IsValueType == true };
                    for (int i = 0; i < Math.Min(na, nb); i++) Walk(ua.GetValue(i), ub.GetValue(i), new Path { Up = at2, Step = "[" + i + "]" });
                    continue;
                }

                Walk(f.GetValue(a), f.GetValue(b), new Path { Up = at, Step = "." + Name(f), Owner = f.DeclaringType?.Name, InStruct = f.DeclaringType?.IsValueType == true });
            }
        }

        /// <summary>A field's name as written (a property's backing field by its property).</summary>
        internal static string Name(FieldInfo f)
        {
            string n = f.Name;
            int lt = n.IndexOf('<');
            int gt = n.IndexOf('>');
            return lt == 0 && gt > 1 ? n.Substring(1, gt - 1) : n;
        }

        private void Plain(object a, object b, Path at)
        {
            switch (a)
            {
                case double x:
                {
                    double y = (double)b;
                    if (BitConverter.DoubleToInt64Bits(x) != BitConverter.DoubleToInt64Bits(y))
                        Differ(at, Text(x), Text(y), double.IsNaN(x) && double.IsNaN(y) ? 0 : Math.Abs(x - y));
                    return;
                }
                case float x:
                {
                    float y = (float)b;
                    if (BitConverter.SingleToInt32Bits(x) != BitConverter.SingleToInt32Bits(y))
                        Differ(at, Text(x), Text(y), float.IsNaN(x) && float.IsNaN(y) ? 0 : Math.Abs((double)x - y));
                    return;
                }
                case string sa:
                    if (!string.Equals(sa, (string)b, StringComparison.Ordinal)) Differ(at, sa, (string)b, double.PositiveInfinity);
                    return;
                case bool _:
                case char _:
                case Enum _:
                    if (!a.Equals(b)) Differ(at, Text(a), Text(b), double.PositiveInfinity);
                    return;
                default:
                    if (!a.Equals(b))
                    {
                        double x = Convert.ToDouble(a, System.Globalization.CultureInfo.InvariantCulture);
                        double y = Convert.ToDouble(b, System.Globalization.CultureInfo.InvariantCulture);
                        Differ(at, Text(a), Text(b), Math.Abs(x - y));
                    }

                    return;
            }
        }
    }
}
