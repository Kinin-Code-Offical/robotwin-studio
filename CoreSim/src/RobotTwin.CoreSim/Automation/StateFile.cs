using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [gercek-checkpoint] A run's state written to bytes and read back in another session or another process of the same
    /// build: every object the state reaches, field by field, as <see cref="StateCopy"/> copies it. What belongs to the
    /// program rather than the run is written by name and found again when read: the session and the part library (the
    /// caller's), a type's single instances in its static fields (an operator of <c>PhysicsOperator.All</c>, a comparer),
    /// types and methods; a JSON value is written as its text. Hash sets and dictionaries are filled again where their keys
    /// hash apart in the new process. A state that holds something outside the program (a handle, a thread, a task still
    /// running, code compiled in memory) cannot be written: <see cref="Unwritable"/> says what.
    /// </summary>
    internal static class StateFile
    {
        public sealed class Unwritable : Exception
        {
            public Unwritable(string what) : base(what)
            {
            }
        }

        private const int Magic = 0x54535752;   // "RWST"
        private const int Format = 1;

        private enum Kind : byte
        {
            Data = 1,
            Array = 2,
            Text = 3,
            Boxed = 4,
            Type = 5,
            Member = 6,
            Named = 7,
            Single = 8,
            Json = 9,
            Delegate = 10,
            Done = 11,
        }

        // ------------------------------------------------------------------ writing

        /// <summary>The state's bytes. <paramref name="name"/> names what belongs to the caller (null: the run's own).</summary>
        public static byte[] Write(object root, Func<object, string?> name)
        {
            var w = new Writer(name);
            return w.Run(root);
        }

        private sealed class Writer
        {
            private readonly Func<object, string?> _name;
            private readonly Dictionary<object, int> _ids = new Dictionary<object, int>(StateCopy.Same.Instance);
            private readonly List<object> _objects = new List<object>();
            private readonly Dictionary<Type, int> _types = new Dictionary<Type, int>();
            private readonly List<Type> _typeList = new List<Type>();
            private readonly Dictionary<Type, Dictionary<object, (FieldInfo Field, int Index)>> _singles = new Dictionary<Type, Dictionary<object, (FieldInfo, int)>>();
            private bool _sealed;

            public Writer(Func<object, string?> name) => _name = name;

            public byte[] Run(object root)
            {
                Id(root);
                using (var discover = new BinaryWriter(Stream.Null))
                    for (int k = 0; k < _objects.Count; k++)
                        Body(_objects[k], discover, true);   // every object the state reaches gets its number

                _sealed = true;
                foreach (var o in _objects) TypeId(o.GetType());
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
                {
                    w.Write(Magic);
                    w.Write(Format);
                    var headers = new MemoryStream();
                    using (var h = new BinaryWriter(headers, System.Text.Encoding.UTF8, true))
                        foreach (var o in _objects) Header(o, h);
                    w.Write(_typeList.Count);
                    foreach (var t in _typeList) w.Write(TypeName(t));
                    w.Write(_objects.Count);
                    w.Write(headers.ToArray());
                    foreach (var o in _objects) Body(o, w, false);
                }

                return ms.ToArray();
            }

            private int TypeId(Type t)
            {
                if (_types.TryGetValue(t, out int id)) return id;
                if (t.Assembly.IsDynamic)
                    throw new Unwritable("a type compiled in memory: " + t.FullName);
                _types[t] = id = _typeList.Count;
                _typeList.Add(t);
                return id;
            }

            private static string TypeName(Type t) => t.AssemblyQualifiedName ?? throw new Unwritable("a type without a name: " + t);

            private int Id(object? o)
            {
                if (o == null) return 0;
                if (_ids.TryGetValue(o, out int id)) return id;
                if (_sealed) throw new InvalidOperationException("an object met only in the second pass: " + o.GetType());
                Check(o);
                _objects.Add(o);
                _ids[o] = _objects.Count;
                return _objects.Count;
            }

            private void Check(object o)
            {
                var t = o.GetType();
                if (o is string || o is MemberInfo || t.IsPrimitive || t.IsEnum || o is Delegate || _name(o) != null) return;
                if (o is System.Threading.Tasks.Task task)
                {
                    if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) return;
                    throw new Unwritable("a task that has not finished (" + t.Name + ")");
                }

                if (StateCopy.Refused(t) || o is Assembly || o is Module || t == typeof(Pointer)) throw new Unwritable(t.FullName ?? t.Name);
                if (t.IsArray && ((Array)o).Rank > 0 && Enumerable.Range(0, ((Array)o).Rank).Any(r => ((Array)o).GetLowerBound(r) != 0))
                    throw new Unwritable("an array that does not start at 0");
            }

            private static bool IsJsonRoot(object o) => o is JsonNode n && n.Parent == null;

            private void Header(object o, BinaryWriter h)
            {
                var t = o.GetType();
                if (_name(o) is { } named)
                {
                    h.Write((byte)Kind.Named);
                    h.Write(named);
                    return;
                }

                switch (o)
                {
                    case string s:
                        h.Write((byte)Kind.Text);
                        h.Write(s.Length);
                        foreach (char c in s) h.Write((ushort)c);
                        return;
                    case Type type:
                        h.Write((byte)Kind.Type);
                        h.Write(TypeName(type));
                        return;
                    case MethodBase m:
                        h.Write((byte)Kind.Member);
                        h.Write(TypeName(m.DeclaringType ?? throw new Unwritable("a method outside a type")));
                        h.Write(m.MetadataToken);
                        var args = m.IsGenericMethod ? m.GetGenericArguments() : Type.EmptyTypes;
                        h.Write(args.Length);
                        foreach (var ga in args) h.Write(TypeName(ga));
                        return;
                    case MemberInfo mi:
                        throw new Unwritable("a " + mi.MemberType.ToString().ToLowerInvariant() + " (" + mi.Name + ")");
                    case Delegate d:
                        var list = d.GetInvocationList();
                        h.Write((byte)Kind.Delegate);
                        h.Write(TypeId(t));
                        h.Write(list.Length);
                        foreach (var part in list)
                        {
                            h.Write(Id(part.Method));
                            h.Write(Id(part.Target));
                        }

                        return;
                    case System.Threading.Tasks.Task task:
                        h.Write((byte)Kind.Done);
                        h.Write(TypeId(t));
                        h.Write(t.IsGenericType ? Id(t.GetProperty("Result")!.GetValue(task)) : 0);
                        return;
                }

                if (t.IsPrimitive || t.IsEnum)
                {
                    h.Write((byte)Kind.Boxed);
                    h.Write(TypeId(t));
                    Plain(t, o, h);
                    return;
                }

                if (!t.IsValueType && StateCopy.Locate(o, t, _singles) is { } at)
                {
                    h.Write((byte)Kind.Single);
                    h.Write(TypeName(at.Field.DeclaringType!));
                    h.Write(at.Field.Name);
                    h.Write(at.Index);
                    return;
                }

                if (IsJsonRoot(o))
                {
                    h.Write((byte)Kind.Json);
                    h.Write(((JsonNode)o).ToJsonString());
                    return;
                }

                if (o is Array a)
                {
                    h.Write((byte)Kind.Array);
                    h.Write(TypeId(t));
                    h.Write(a.Rank);
                    for (int r = 0; r < a.Rank; r++) h.Write(a.GetLength(r));
                    return;
                }

                h.Write((byte)Kind.Data);
                h.Write(TypeId(t));
            }

            /// <summary>An object's contents (its fields, an array's items); references as numbers.</summary>
            private void Body(object o, BinaryWriter w, bool discovering)
            {
                var t = o.GetType();
                if (_name(o) != null || o is string || o is MemberInfo || t.IsPrimitive || t.IsEnum) return;
                if (o is Delegate d)
                {
                    if (discovering)
                        foreach (var part in d.GetInvocationList())
                        {
                            Id(part.Method);
                            Id(part.Target);
                        }

                    return;
                }

                if (o is System.Threading.Tasks.Task)
                {
                    if (discovering && t.IsGenericType) Id(t.GetProperty("Result")!.GetValue(o));
                    return;
                }

                if (!t.IsValueType && StateCopy.Locate(o, t, _singles) != null || IsJsonRoot(o)) return;
                if (o is Array a)
                {
                    Items(a, t.GetElementType()!, w);
                    return;
                }

                foreach (var f in StateCopy.FieldsOf(t)) Value(f.FieldType, f.GetValue(o), w);
            }

            private void Items(Array a, Type e, BinaryWriter w)
            {
                if (a.Length == 0) return;
                if (e.IsPrimitive)
                {
                    var raw = new byte[Buffer.ByteLength(a)];
                    Buffer.BlockCopy(a, 0, raw, 0, raw.Length);
                    w.Write(raw);
                    return;
                }

                if (Blittable(e))
                {
                    w.Write(Pinned(a));
                    return;
                }

                foreach (var item in a) Value(e, item, w);   // row by row
            }

            private void Value(Type ft, object? v, BinaryWriter w)
            {
                if (ft.IsPrimitive || ft.IsEnum)
                {
                    if (ft == typeof(IntPtr) || ft == typeof(UIntPtr))
                    {
                        if (v is IntPtr p && p != IntPtr.Zero || v is UIntPtr u && u != UIntPtr.Zero) throw new Unwritable("a native pointer");
                        return;
                    }

                    Plain(ft, v!, w);
                    return;
                }

                if (ft.IsPointer) throw new Unwritable("a pointer");
                if (Nullable.GetUnderlyingType(ft) is { } inner)
                {
                    w.Write(v != null);   // a boxed nullable is its value or null
                    if (v != null) Value(inner, v, w);
                    return;
                }

                if (ft.IsValueType)
                {
                    foreach (var f in StateCopy.FieldsOf(ft)) Value(f.FieldType, f.GetValue(v), w);
                    return;
                }

                w.Write(Id(v));
            }
        }

        private static void Plain(Type t, object v, BinaryWriter w)
        {
            if (t.IsEnum) t = Enum.GetUnderlyingType(t);
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Boolean: w.Write(Convert.ToBoolean(v)); break;
                case TypeCode.Char: w.Write((ushort)Convert.ToChar(v)); break;
                case TypeCode.SByte: w.Write(Convert.ToSByte(v)); break;
                case TypeCode.Byte: w.Write(Convert.ToByte(v)); break;
                case TypeCode.Int16: w.Write(Convert.ToInt16(v)); break;
                case TypeCode.UInt16: w.Write(Convert.ToUInt16(v)); break;
                case TypeCode.Int32: w.Write(Convert.ToInt32(v)); break;
                case TypeCode.UInt32: w.Write(Convert.ToUInt32(v)); break;
                case TypeCode.Int64: w.Write(Convert.ToInt64(v)); break;
                case TypeCode.UInt64: w.Write(Convert.ToUInt64(v)); break;
                case TypeCode.Single: w.Write(BitConverter.SingleToInt32Bits((float)v)); break;
                case TypeCode.Double: w.Write(BitConverter.DoubleToInt64Bits((double)v)); break;
                default: throw new Unwritable("a plain value of " + t);
            }
        }

        private static object ReadPlain(Type t, BinaryReader r)
        {
            var u = t.IsEnum ? Enum.GetUnderlyingType(t) : t;
            object v = Type.GetTypeCode(u) switch
            {
                TypeCode.Boolean => r.ReadBoolean(),
                TypeCode.Char => (char)r.ReadUInt16(),
                TypeCode.SByte => r.ReadSByte(),
                TypeCode.Byte => r.ReadByte(),
                TypeCode.Int16 => r.ReadInt16(),
                TypeCode.UInt16 => r.ReadUInt16(),
                TypeCode.Int32 => r.ReadInt32(),
                TypeCode.UInt32 => r.ReadUInt32(),
                TypeCode.Int64 => r.ReadInt64(),
                TypeCode.UInt64 => r.ReadUInt64(),
                TypeCode.Single => BitConverter.Int32BitsToSingle(r.ReadInt32()),
                TypeCode.Double => BitConverter.Int64BitsToDouble(r.ReadInt64()),
                _ => throw new InvalidDataException("a plain value of " + t),
            };
            return t.IsEnum ? Enum.ToObject(t, v) : v;
        }

        private static readonly ConcurrentDictionary<Type, int> Strides = new ConcurrentDictionary<Type, int>();

        /// <summary>A struct of plain numbers laid out as in memory (a Vec3): its array is written as one block.</summary>
        private static bool Blittable(Type e) => Stride(e) > 0;

        /// <summary>The bytes between two items of an array of a plain struct (0: not plain).</summary>
        private static int Stride(Type e) => Strides.GetOrAdd(e, x =>
        {
            if (!x.IsValueType || x.IsPrimitive || x.IsEnum || StateCopy.Holds(x)) return 0;
            try
            {
                var probe = Array.CreateInstance(x, 2);
                var handle = GCHandle.Alloc(probe, GCHandleType.Pinned);
                try
                {
                    return (int)((long)Marshal.UnsafeAddrOfPinnedArrayElement(probe, 1) - (long)Marshal.UnsafeAddrOfPinnedArrayElement(probe, 0));
                }
                finally
                {
                    handle.Free();
                }
            }
            catch (ArgumentException)
            {
                return 0;
            }
        });

        private static byte[] Pinned(Array a)
        {
            var raw = new byte[(long)Stride(a.GetType().GetElementType()!) * a.Length];
            var handle = GCHandle.Alloc(a, GCHandleType.Pinned);
            try
            {
                Marshal.Copy(handle.AddrOfPinnedObject(), raw, 0, raw.Length);
            }
            finally
            {
                handle.Free();
            }

            return raw;
        }

        private static void Unpin(Array a, byte[] raw)
        {
            var handle = GCHandle.Alloc(a, GCHandleType.Pinned);
            try
            {
                Marshal.Copy(raw, 0, handle.AddrOfPinnedObject(), raw.Length);
            }
            finally
            {
                handle.Free();
            }
        }

        // ------------------------------------------------------------------ reading

        /// <summary>The state written by <see cref="Write"/>; <paramref name="named"/> gives back what was written by name.</summary>
        public static object Read(byte[] data, Func<string, object> named)
        {
            using var r = new BinaryReader(new MemoryStream(data), System.Text.Encoding.UTF8);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a run's state");
            if (r.ReadInt32() != Format) throw new InvalidDataException("a state of another format");
            int typeCount = r.ReadInt32();
            var types = new Type[typeCount];
            for (int i = 0; i < typeCount; i++)
            {
                string n = r.ReadString();
                types[i] = Type.GetType(n, false) ?? throw new InvalidDataException("a type this build does not have: " + n);
            }

            int count = r.ReadInt32();
            var objects = new object?[count + 1];
            var kinds = new Kind[count + 1];
            var later = new List<(int Id, Type Type, (int Method, int Target)[] Parts)>();
            var tasks = new List<(int Id, Type Type, int Result)>();
            for (int id = 1; id <= count; id++)
            {
                var kind = (Kind)r.ReadByte();
                kinds[id] = kind;
                switch (kind)
                {
                    case Kind.Named:
                        objects[id] = named(r.ReadString());
                        break;
                    case Kind.Text:
                    {
                        int n = r.ReadInt32();
                        var chars = new char[n];
                        for (int i = 0; i < n; i++) chars[i] = (char)r.ReadUInt16();
                        objects[id] = new string(chars);
                        break;
                    }

                    case Kind.Type:
                        objects[id] = Type.GetType(r.ReadString(), true);
                        break;
                    case Kind.Member:
                        objects[id] = Member(r);
                        break;
                    case Kind.Delegate:
                    {
                        var t = types[r.ReadInt32()];
                        var parts = new (int, int)[r.ReadInt32()];
                        for (int i = 0; i < parts.Length; i++) parts[i] = (r.ReadInt32(), r.ReadInt32());
                        later.Add((id, t, parts));
                        break;
                    }

                    case Kind.Done:
                        tasks.Add((id, types[r.ReadInt32()], r.ReadInt32()));
                        break;
                    case Kind.Boxed:
                        objects[id] = ReadPlain(types[r.ReadInt32()], r);
                        break;
                    case Kind.Single:
                        objects[id] = Single(r);
                        break;
                    case Kind.Json:
                        objects[id] = JsonNode.Parse(r.ReadString());
                        break;
                    case Kind.Array:
                    {
                        var t = types[r.ReadInt32()];
                        var lengths = new int[r.ReadInt32()];
                        for (int i = 0; i < lengths.Length; i++) lengths[i] = r.ReadInt32();
                        objects[id] = Array.CreateInstance(t.GetElementType()!, lengths);
                        break;
                    }

                    case Kind.Data:
                        objects[id] = Blank(types[r.ReadInt32()]);
                        break;
                    default:
                        throw new InvalidDataException("an unknown kind of object (" + (int)kind + ")");
                }
            }

            foreach (var (id, t, parts) in later)   // closures on their (already made) targets
            {
                var made = parts.Select(p => Delegate.CreateDelegate(t, objects[p.Target], (MethodInfo)objects[p.Method]!)).ToArray();
                objects[id] = made.Length == 1 ? made[0] : Delegate.Combine(made);
            }

            foreach (var (id, t, result) in tasks)
                objects[id] = t.IsGenericType
                    ? typeof(System.Threading.Tasks.Task).GetMethod("FromResult")!.MakeGenericMethod(t.GetGenericArguments()[0]).Invoke(null, new[] { objects[result] })
                    : System.Threading.Tasks.Task.CompletedTask;

            var hashed = new List<object>();
            for (int id = 1; id <= count; id++)
            {
                if (kinds[id] != Kind.Data && kinds[id] != Kind.Array) continue;
                var o = objects[id]!;
                var t = o.GetType();
                if (o is Array a) ReadItems(a, t.GetElementType()!, r, objects);
                else
                    foreach (var f in StateCopy.FieldsOf(t))
                        if (!(f.FieldType == typeof(IntPtr) || f.FieldType == typeof(UIntPtr))) f.SetValue(o, ReadValue(f.FieldType, r, objects));
                if (StateCopy.IsHashed(t)) hashed.Add(o);
            }

            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("bytes past the state's end");
            StateCopy.Rehash(hashed);   // keys whose hash codes are this process's own (an object's identity, a tuple's)
            return objects[1]!;
        }

        private static object Blank(Type t)
        {
#if NETSTANDARD2_1
            return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
#else
            return RuntimeHelpers.GetUninitializedObject(t);
#endif
        }

        private static MethodBase Member(BinaryReader r)
        {
            var t = Type.GetType(r.ReadString(), true)!;
            int token = r.ReadInt32();
            var args = new Type[r.ReadInt32()];
            for (int i = 0; i < args.Length; i++) args[i] = Type.GetType(r.ReadString(), true)!;
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            MethodBase? found = t.GetMethods(all).FirstOrDefault(m => m.MetadataToken == token) ?? (MethodBase?)t.GetConstructors(all).FirstOrDefault(c => c.MetadataToken == token);
            if (found == null) throw new InvalidDataException("a method this build does not have: " + t.FullName + " #" + token);
            return args.Length > 0 && found is MethodInfo mi ? mi.MakeGenericMethod(args) : found;
        }

        private static object Single(BinaryReader r)
        {
            var t = Type.GetType(r.ReadString(), true)!;
            string field = r.ReadString();
            int index = r.ReadInt32();
            var f = t.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    ?? throw new InvalidDataException("a static field this build does not have: " + t.FullName + "." + field);
            var v = f.GetValue(null) ?? throw new InvalidDataException(t.FullName + "." + field + " is empty");
            if (index == -2) return v.GetType().GetProperty("Value")!.GetValue(v) ?? throw new InvalidDataException(t.FullName + "." + field + " made nothing");
            if (index < 0) return v;
            var many = StateCopy.Many(v, f) ?? throw new InvalidDataException(t.FullName + "." + field + " is not a list");
            return many.Cast<object>().ElementAt(index);
        }

        private static void ReadItems(Array a, Type e, BinaryReader r, object?[] objects)
        {
            if (a.Length == 0) return;
            if (e.IsPrimitive)
            {
                var raw = r.ReadBytes(Buffer.ByteLength(a));
                Buffer.BlockCopy(raw, 0, a, 0, raw.Length);
                return;
            }

            if (Blittable(e))
            {
                Unpin(a, r.ReadBytes(Stride(e) * a.Length));
                return;
            }

            if (a.Rank == 1)
            {
                for (int i = 0; i < a.Length; i++) a.SetValue(ReadValue(e, r, objects), i);
                return;
            }

            var idx = new int[a.Rank];
            for (int n = 0; n < a.Length; n++)
            {
                a.SetValue(ReadValue(e, r, objects), idx);
                for (int k = a.Rank - 1; k >= 0; k--)
                {
                    if (++idx[k] < a.GetLength(k)) break;
                    idx[k] = 0;
                }
            }
        }

        private static object? ReadValue(Type ft, BinaryReader r, object?[] objects)
        {
            if (ft.IsPrimitive || ft.IsEnum) return ReadPlain(ft, r);
            if (Nullable.GetUnderlyingType(ft) is { } inner) return r.ReadBoolean() ? ReadValue(inner, r, objects) : null;
            if (ft.IsValueType)
            {
                var boxed = Blank(ft);
                foreach (var f in StateCopy.FieldsOf(ft))
                    if (!(f.FieldType == typeof(IntPtr) || f.FieldType == typeof(UIntPtr))) f.SetValue(boxed, ReadValue(f.FieldType, r, objects));
                return boxed;
            }

            int id = r.ReadInt32();
            if (id < 0 || id >= objects.Length) throw new InvalidDataException("a reference past the state's objects");
            return objects[id];
        }
    }
}
