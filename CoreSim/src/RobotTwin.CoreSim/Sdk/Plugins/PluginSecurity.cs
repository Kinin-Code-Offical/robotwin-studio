using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
#if NET5_0_OR_GREATER
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
#endif

namespace RobotTwin.CoreSim.Sdk
{
    /// <summary>
    /// [plugin-security] What a plugin may do beyond the SDK and plain .NET (collections, maths, text, its own memory). A
    /// plugin names the ones it needs in plugin.json ("permissions": ["files", "network"]); the host reads which APIs its
    /// assemblies reference (<see cref="PluginInspector"/>) and refuses one that uses more than it named. The user sees the
    /// list before an unsigned plugin first runs.
    /// </summary>
    public static class PluginPermissions
    {
        /// <summary>Reading and writing files and folders (System.IO's file system types, a StreamReader/Writer on a path).</summary>
        public const string Files = "files";

        /// <summary>The network (System.Net: sockets, HTTP, DNS).</summary>
        public const string Network = "network";

        /// <summary>Starting other programs (System.Diagnostics.Process).</summary>
        public const string Processes = "processes";

        /// <summary>Native code: P/Invoke, Marshal, NativeLibrary, unsafe code.</summary>
        public const string Native = "native";

        /// <summary>Reflection that reaches past the type system: invoking members, loading assemblies, emitting code. With it the other checks can be gone round, so it is the most trust a plugin can ask for.</summary>
        public const string Reflection = "reflection";

        /// <summary>The system: the registry, environment variables, ending the process.</summary>
        public const string System = "system";

        public static readonly string[] All = { Files, Network, Processes, Native, Reflection, System };

        /// <summary>What each one means, as the user is asked (Turkish, the app's source language).</summary>
        public static string Describe(string permission) => permission switch
        {
            Files => "dosya ve klasörleri okuyup yazar",
            Network => "ağa bağlanır (internet, yerel ağ)",
            Processes => "başka programları çalıştırır",
            Native => "yerel (native) kod çalıştırır",
            Reflection => "yansıma ile türlerin dışına çıkar (diğer denetimlerin dolanılmasına izin verir)",
            System => "kayıt defterine, ortam değişkenlerine erişir ya da uygulamayı kapatır",
            _ => permission
        };

        public static bool IsKnown(string permission) => All.Contains(permission, StringComparer.Ordinal);
    }

    /// <summary>[plugin-security] What an assembly's IL references, by the permission each use needs.</summary>
    public sealed class PluginInspection
    {
        /// <summary>The permissions its references need.</summary>
        public SortedSet<string> Required { get; } = new SortedSet<string>(StringComparer.Ordinal);

        /// <summary>An example use of each ("network: System.Net.Http.HttpClient"), for the message.</summary>
        public SortedDictionary<string, string> Evidence { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Why it could not be read (then nothing is known and it is not loaded unless its publisher is trusted).</summary>
        public string? Error { get; set; }

        internal void Need(string permission, string what)
        {
            Required.Add(permission);
            if (!Evidence.ContainsKey(permission)) Evidence[permission] = what;
        }
    }

    /// <summary>
    /// [plugin-security] Reads which APIs a plugin's assemblies reference (System.Reflection.Metadata, without loading them): the
    /// types it names and the members it calls on them, its P/Invoke methods and whether it holds unsafe code. It keeps an honest
    /// plugin to what it declared and makes another declare what it reaches for; it is not an OS sandbox (code with the
    /// reflection or native permission can do more than this sees).
    /// </summary>
    public static class PluginInspector
    {
        public static PluginInspection InspectDirectory(string directory)
        {
            var result = new PluginInspection();
            // every DLL the plugin's load context could load from its folder: all but the SDK's and the host's own names (those
            // are always the host's copies, PluginHost.IsHostAssembly), whatever a file calls itself
            foreach (var dll in Directory.GetFiles(directory, "*.dll", SearchOption.AllDirectories)
                         .Where(f => !Path.GetFileNameWithoutExtension(f).StartsWith("RobotTwin.CoreSim", StringComparison.OrdinalIgnoreCase) &&
                                     !PluginHost.IsHostAssembly(Path.GetFileNameWithoutExtension(f)))
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var one = Inspect(dll);
                if (one.Error != null && result.Error == null) result.Error = Path.GetFileName(dll) + ": " + one.Error;
                foreach (var p in one.Required) result.Need(p, one.Evidence.TryGetValue(p, out var e) ? e : p);
            }

            return result;
        }

        public static PluginInspection Inspect(string dllPath)
        {
            var result = new PluginInspection();
#if NET5_0_OR_GREATER
            try
            {
                using var stream = File.OpenRead(dllPath);
                using var pe = new PEReader(stream);
                if (!pe.HasMetadata)
                {
                    result.Need(PluginPermissions.Native, "yönetilmeyen DLL " + Path.GetFileName(dllPath));
                    return result;
                }

                var md = pe.GetMetadataReader();
                foreach (var h in md.TypeReferences)
                {
                    var t = md.GetTypeReference(h);
                    string full = Join(md.GetString(t.Namespace), md.GetString(t.Name));
                    if (ForType(full) is { } p) result.Need(p, full);
                }

                foreach (var h in md.MemberReferences)
                {
                    var m = md.GetMemberReference(h);
                    string? owner = OwnerName(md, m.Parent);
                    if (owner == null) continue;
                    string name = md.GetString(m.Name);
                    if (ForMember(owner, name, () => FirstParameterIsString(md, m.Signature)) is { } p) result.Need(p, owner + "." + name);
                }

                foreach (var h in md.MethodDefinitions)
                {
                    var def = md.GetMethodDefinition(h);
                    if ((def.Attributes & MethodAttributes.PinvokeImpl) != 0)
                    {
                        var import = def.GetImport();
                        string module = import.Module.IsNil ? "?" : md.GetString(md.GetModuleReference(import.Module).Name);
                        result.Need(PluginPermissions.Native, "P/Invoke " + module + "!" + md.GetString(def.Name));
                    }
                }

                foreach (var ca in md.GetModuleDefinition().GetCustomAttributes())
                {
                    if (AttributeName(md, md.GetCustomAttribute(ca)) == "System.Security.UnverifiableCodeAttribute")
                        result.Need(PluginPermissions.Native, "unsafe kod");
                }
            }
            catch (BadImageFormatException ex)
            {
                result.Error = "geçerli bir .NET derlemesi değil: " + Told.Of(ex).Turkish;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                result.Error = ex.Message;
            }
#else
            result.Error = "bu çalışma zamanında eklenti incelenemiyor";
#endif
            return result;
        }

        private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

        /// <summary>The permission naming a type needs (null: none).</summary>
        public static string? ForType(string full)
        {
            if (full.StartsWith("System.Net.", StringComparison.Ordinal) && !full.StartsWith("System.Net.Mime", StringComparison.Ordinal) && full != "System.Net.WebUtility")
                return PluginPermissions.Network;
            if (full is "System.Net.WebClient" or "System.Net.Dns" or "System.Net.HttpWebRequest" or "System.Net.WebRequest") return PluginPermissions.Network;
            if (full is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo") return PluginPermissions.Processes;
            if (full is "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo" or "System.IO.FileStream" or
                "System.IO.FileSystemWatcher" or "System.IO.DriveInfo" or "System.IO.FileSystemInfo" or "System.IO.Compression.ZipFile" or "System.IO.Pipes.NamedPipeClientStream" or
                "System.IO.Pipes.NamedPipeServerStream") return PluginPermissions.Files;
            if (full.StartsWith("System.IO.MemoryMappedFiles.", StringComparison.Ordinal)) return PluginPermissions.Files;
            if (full is "System.Runtime.InteropServices.Marshal" or "System.Runtime.InteropServices.NativeLibrary" or "System.Runtime.InteropServices.NativeMemory" or
                "System.Runtime.InteropServices.SafeHandle" or "System.Runtime.InteropServices.DllImportAttribute") return PluginPermissions.Native;
            if (full.StartsWith("System.Reflection.Emit.", StringComparison.Ordinal) || full == "System.Runtime.Loader.AssemblyLoadContext") return PluginPermissions.Reflection;
            if (full.StartsWith("Microsoft.Win32.Registry", StringComparison.Ordinal)) return PluginPermissions.System;
            return null;
        }

        /// <summary>The permission calling a member needs (null: none).</summary>
        public static string? ForMember(string owner, string name, Func<bool> firstParameterIsString)
        {
            switch (owner)
            {
                case "System.IO.StreamReader":
                case "System.IO.StreamWriter":
                    return name == ".ctor" && firstParameterIsString() ? PluginPermissions.Files : null;   // a path, not a stream
                case "System.Environment":
                    return name is "Exit" or "FailFast" or "SetEnvironmentVariable" ? PluginPermissions.System : null;
                case "System.Activator":
                    return name is "CreateInstance" or "CreateInstanceFrom" && firstParameterIsString() ? PluginPermissions.Reflection : null;
                case "System.Type":
                    return name is "InvokeMember" || (name == "GetType" && firstParameterIsString()) ? PluginPermissions.Reflection : null;
                case "System.Reflection.Assembly":
                    return name.StartsWith("Load", StringComparison.Ordinal) || name == "UnsafeLoadFrom" ? PluginPermissions.Reflection : null;
                case "System.Reflection.MethodBase":
                case "System.Reflection.MethodInfo":
                case "System.Reflection.ConstructorInfo":
                    return name == "Invoke" ? PluginPermissions.Reflection : null;
                case "System.Reflection.FieldInfo":
                case "System.Reflection.PropertyInfo":
                    return name is "SetValue" or "GetValue" ? PluginPermissions.Reflection : null;
                case "System.Delegate":
                    return name == "CreateDelegate" ? PluginPermissions.Reflection : null;
                case "System.AppDomain":
                    return name.StartsWith("Load", StringComparison.Ordinal) || name.StartsWith("ExecuteAssembly", StringComparison.Ordinal) ? PluginPermissions.Reflection : null;
                default:
                    return null;
            }
        }

#if NET5_0_OR_GREATER
        private static string? OwnerName(MetadataReader md, EntityHandle parent)
        {
            switch (parent.Kind)
            {
                case HandleKind.TypeReference:
                {
                    var t = md.GetTypeReference((TypeReferenceHandle)parent);
                    return Join(md.GetString(t.Namespace), md.GetString(t.Name));
                }
                case HandleKind.TypeSpecification:
                {
                    // a generic instance (List<int>): its definition's name, from the signature's first type
                    var spec = md.GetTypeSpecification((TypeSpecificationHandle)parent);
                    var r = md.GetBlobReader(spec.Signature);
                    if (r.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
                    r.ReadSignatureTypeCode();
                    var h = r.ReadTypeHandle();
                    return h.Kind == HandleKind.TypeReference ? OwnerName(md, h) : null;
                }
                default:
                    return null;
            }
        }

        private static string AttributeName(MetadataReader md, CustomAttribute ca)
        {
            if (ca.Constructor.Kind != HandleKind.MemberReference) return string.Empty;
            return OwnerName(md, md.GetMemberReference((MemberReferenceHandle)ca.Constructor).Parent) ?? string.Empty;
        }

        /// <summary>A method signature whose first parameter is a string (a path, a type name).</summary>
        private static bool FirstParameterIsString(MetadataReader md, BlobHandle signature)
        {
            var r = md.GetBlobReader(signature);
            var header = r.ReadSignatureHeader();
            if (header.Kind != SignatureKind.Method) return false;
            if (header.IsGeneric) r.ReadCompressedInteger();
            int count = r.ReadCompressedInteger();
            if (count == 0) return false;
            SkipType(ref r);   // the return type
            return r.ReadSignatureTypeCode() == SignatureTypeCode.String;
        }

        private static void SkipType(ref BlobReader r)
        {
            var code = r.ReadSignatureTypeCode();
            switch (code)
            {
                case SignatureTypeCode.Pointer:
                case SignatureTypeCode.ByReference:
                case SignatureTypeCode.SZArray:
                case SignatureTypeCode.Pinned:
                    SkipType(ref r);
                    break;
                case SignatureTypeCode.TypeHandle:
                    r.ReadTypeHandle();
                    break;
                case SignatureTypeCode.GenericTypeParameter:
                case SignatureTypeCode.GenericMethodParameter:
                    r.ReadCompressedInteger();
                    break;
                case SignatureTypeCode.GenericTypeInstance:
                {
                    r.ReadSignatureTypeCode();
                    r.ReadTypeHandle();
                    int n = r.ReadCompressedInteger();
                    for (int i = 0; i < n; i++) SkipType(ref r);
                    break;
                }
                case SignatureTypeCode.Array:
                {
                    SkipType(ref r);
                    r.ReadCompressedInteger();
                    int sizes = r.ReadCompressedInteger();
                    for (int i = 0; i < sizes; i++) r.ReadCompressedInteger();
                    int bounds = r.ReadCompressedInteger();
                    for (int i = 0; i < bounds; i++) r.ReadCompressedSignedInteger();
                    break;
                }
                case SignatureTypeCode.RequiredModifier:
                case SignatureTypeCode.OptionalModifier:
                    r.ReadTypeHandle();
                    SkipType(ref r);
                    break;
                case SignatureTypeCode.FunctionPointer:
                {
                    var h = r.ReadSignatureHeader();
                    if (h.IsGeneric) r.ReadCompressedInteger();
                    int n = r.ReadCompressedInteger();
                    SkipType(ref r);
                    for (int i = 0; i < n; i++) SkipType(ref r);
                    break;
                }
            }
        }
#endif
    }

    /// <summary>
    /// [plugin-security] A publisher's signing key: ECDSA on NIST P-256 with SHA-256 (ES256). Its public half (the point's X and
    /// Y, 64 bytes) is what a trust store holds; its fingerprint is the SHA-256 of those 64 bytes (the first 16 hex digits).
    /// </summary>
    public sealed class PluginSigningKey
    {
        private PluginSigningKey(ECParameters p) => Parameters = p;

        public ECParameters Parameters { get; }

        public bool HasPrivate => Parameters.D != null;

        public static PluginSigningKey Generate()
        {
            using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return new PluginSigningKey(ec.ExportParameters(true));
        }

        public byte[] PublicBytes => Parameters.Q.X!.Concat(Parameters.Q.Y!).ToArray();

        public string PublicKey => Convert.ToBase64String(PublicBytes);

        public string Fingerprint => Fingerprint64(PublicBytes);

        public static string Fingerprint64(byte[] publicBytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(publicBytes), 0, 8).Replace("-", string.Empty).ToLowerInvariant();
        }

        public static PluginSigningKey FromPublic(string base64)
        {
            var b = Convert.FromBase64String(base64);
            if (b.Length != 64) throw new InvalidDataException("Açık anahtar 64 bayt (P-256 noktasının X ve Y'si) olmalı.");
            return new PluginSigningKey(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = b.Take(32).ToArray(), Y = b.Skip(32).ToArray() } });
        }

        /// <summary>The key as a file: {"curve":"P-256","x","y","d"} (d only for the private key; keep that file to yourself).</summary>
        public string ToJson(bool includePrivate)
        {
            var o = new JsonObject
            {
                ["curve"] = "P-256", ["x"] = Convert.ToBase64String(Parameters.Q.X!), ["y"] = Convert.ToBase64String(Parameters.Q.Y!)
            };
            if (includePrivate && Parameters.D != null) o["d"] = Convert.ToBase64String(Parameters.D);
            return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        public static PluginSigningKey FromJson(string json)
        {
            var o = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Anahtar dosyası okunamadı.");
            string? Get(string k) => o[k]?.GetValue<string>();
            var p = new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = Convert.FromBase64String(Get("x") ?? string.Empty), Y = Convert.FromBase64String(Get("y") ?? string.Empty) }
            };
            if (Get("d") is { } d) p.D = Convert.FromBase64String(d);
            return new PluginSigningKey(p);
        }

        public byte[] Sign(byte[] data)
        {
            if (!HasPrivate) throw new InvalidOperationException("İmzalamak için özel anahtar gerekir.");
            using var ec = ECDsa.Create(Parameters);
            return ec.SignData(data, HashAlgorithmName.SHA256);   // IEEE P1363: r || s, 64 bytes
        }

        public bool Verify(byte[] data, byte[] signature)
        {
            using var ec = ECDsa.Create(new ECParameters { Curve = Parameters.Curve, Q = Parameters.Q });
            return ec.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
    }

    public enum PluginSignatureState { None, Valid, Invalid }

    /// <summary>
    /// [plugin-security] A plugin folder's signature.json: every file's SHA-256 (all of them, none left out, none added after),
    /// the publisher's name and public key, and the ES256 signature of the canonical text
    /// "robotwin-plugin-signature-v1", the plugin's id and version, then a "sha256  path" line per file in ordinal order.
    /// A changed, added or missing file, or a signature that does not verify, makes it Invalid.
    /// </summary>
    public sealed class PluginSignature
    {
        public const string FileName = "signature.json";
        private const string Header = "robotwin-plugin-signature-v1";

        public PluginSignatureState State { get; set; }
        public string Publisher { get; set; } = string.Empty;
        public string PublicKey { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public string? Problem { get; set; }

        /// <summary>The folder's files (relative, '/'-separated) and their SHA-256, without the signature itself.</summary>
        public static SortedDictionary<string, string> Hashes(string directory)
        {
            var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
            using var sha = SHA256.Create();
            foreach (var f in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(directory.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
                if (string.Equals(rel, FileName, StringComparison.OrdinalIgnoreCase)) continue;
                using var s = File.OpenRead(f);
                map[rel] = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", string.Empty).ToLowerInvariant();
            }

            return map;
        }

        /// <summary>The folder's content in one hash (what a user's approval is bound to).</summary>
        public static string ContentHash(string directory)
        {
            var text = string.Join("\n", Hashes(directory).Select(kv => kv.Value + "  " + kv.Key));
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static byte[] Canonical(string id, string version, SortedDictionary<string, string> files) =>
            Encoding.UTF8.GetBytes(Header + "\n" + id + "\n" + version + "\n" + string.Join("\n", files.Select(kv => kv.Value + "  " + kv.Key)));

        /// <summary>Signs a plugin folder (its plugin.json already there) with a publisher's private key.</summary>
        public static void Sign(string directory, PluginSigningKey key, string publisher)
        {
            var manifest = PluginManifest.Read(Path.Combine(directory, PluginManifest.FileName));
            var files = Hashes(directory);
            var sig = key.Sign(Canonical(manifest.Id, manifest.Version, files));
            var o = new JsonObject
            {
                ["format"] = Header, ["publisher"] = publisher, ["algorithm"] = "ES256", ["key"] = key.PublicKey,
                ["files"] = new JsonObject(files.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value))),
                ["signature"] = Convert.ToBase64String(sig)
            };
            File.WriteAllText(Path.Combine(directory, FileName), o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        public static PluginSignature Verify(string directory, PluginManifest manifest)
        {
            string path = Path.Combine(directory, FileName);
            if (!File.Exists(path)) return new PluginSignature { State = PluginSignatureState.None };
            var result = new PluginSignature { State = PluginSignatureState.Invalid };
            try
            {
                var o = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("signature.json okunamadı.");
                result.Publisher = o["publisher"]?.GetValue<string>() ?? string.Empty;
                result.PublicKey = o["key"]?.GetValue<string>() ?? string.Empty;
                var key = PluginSigningKey.FromPublic(result.PublicKey);
                result.Fingerprint = key.Fingerprint;
                if (o["algorithm"]?.GetValue<string>() != "ES256") throw new InvalidDataException("bilinmeyen imza algoritması");
                var listed = new SortedDictionary<string, string>(StringComparer.Ordinal);
                if (o["files"] is JsonObject files)
                    foreach (var kv in files) listed[kv.Key] = kv.Value?.GetValue<string>() ?? string.Empty;
                var actual = Hashes(directory);
                foreach (var kv in actual)
                {
                    if (!listed.TryGetValue(kv.Key, out var h)) throw new InvalidDataException($"imzadan sonra eklenmiş dosya: {kv.Key}");
                    if (!string.Equals(h, kv.Value, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"imzadan sonra değişmiş dosya: {kv.Key}");
                }

                foreach (var kv in listed)
                    if (!actual.ContainsKey(kv.Key)) throw new InvalidDataException($"imzadaki dosya eksik: {kv.Key}");
                var sig = Convert.FromBase64String(o["signature"]?.GetValue<string>() ?? string.Empty);
                if (!key.Verify(Canonical(manifest.Id, manifest.Version, actual), sig)) throw new InvalidDataException("imza doğrulanmadı");
                result.State = PluginSignatureState.Valid;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is FormatException || ex is JsonException || ex is IOException || ex is CryptographicException || ex is InvalidOperationException)
            {
                result.Problem = ex.Message;
            }

            return result;
        }
    }

    /// <summary>
    /// [plugin-security] The user's trust: publishers whose signed plugins load (by their key), and plugins the user allowed to
    /// run unsigned, each bound to its content's hash and the permissions it showed then (a changed file or a new permission
    /// asks again). Kept in %APPDATA%\RobotWinStudio\plugin-trust.json.
    /// </summary>
    public sealed class PluginTrust
    {
        public sealed class Publisher
        {
            public string Name { get; set; } = string.Empty;
            public string Key { get; set; } = string.Empty;
            public string Fingerprint { get; set; } = string.Empty;
        }

        public sealed class Approval
        {
            public string Id { get; set; } = string.Empty;
            public string ContentHash { get; set; } = string.Empty;
            public List<string> Permissions { get; set; } = new List<string>();
            public DateTime ApprovedAt { get; set; }
        }

        public List<Publisher> Publishers { get; set; } = new List<Publisher>();
        public List<Approval> Approvals { get; set; } = new List<Approval>();

        public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RobotWinStudio", "plugin-trust.json");

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

        public static PluginTrust Load(string path)
        {
            try
            {
                if (File.Exists(path)) return JsonSerializer.Deserialize<PluginTrust>(File.ReadAllText(path), Options) ?? new PluginTrust();
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException)
            {
            }

            return new PluginTrust();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }

        public bool Trusts(string fingerprint) => Publishers.Any(p => string.Equals(p.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));

        public void TrustPublisher(string name, string publicKey)
        {
            var key = PluginSigningKey.FromPublic(publicKey);
            Publishers.RemoveAll(p => p.Fingerprint == key.Fingerprint);
            Publishers.Add(new Publisher { Name = name, Key = publicKey, Fingerprint = key.Fingerprint });
        }

        public bool Approved(string id, string contentHash, IEnumerable<string> permissions) =>
            Approvals.Any(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase) && a.ContentHash == contentHash && permissions.All(a.Permissions.Contains));

        public void Approve(string id, string contentHash, IEnumerable<string> permissions)
        {
            Approvals.RemoveAll(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
            Approvals.Add(new Approval { Id = id, ContentHash = contentHash, Permissions = permissions.ToList(), ApprovedAt = DateTime.Now });
        }
    }

    public enum PluginVerdict { Load, NeedsApproval, Refuse }

    /// <summary>[plugin-security] What the host decided about a plugin, and why (for the plugin list and the approval prompt).</summary>
    public sealed class PluginDecision
    {
        public PluginVerdict Verdict { get; set; }
        public string Reason { get; set; } = string.Empty;
        public PluginSignature Signature { get; set; } = new PluginSignature();
        public PluginInspection Inspection { get; set; } = new PluginInspection();
        public string ContentHash { get; set; } = string.Empty;
        public bool TrustedPublisher { get; set; }
    }

    /// <summary>
    /// [plugin-security] The loading rules. A plugin's assemblies may use only the permissions its plugin.json names (else it is
    /// refused, naming the first use); a broken signature is refused; one signed by a publisher the user trusts loads; any
    /// other (unsigned, or signed by an unknown key) waits for the user's approval of its permissions, bound to its content.
    /// </summary>
    public static class PluginPolicy
    {
        public static PluginDecision Decide(PluginManifest manifest, PluginTrust trust)
        {
            var d = new PluginDecision { ContentHash = PluginSignature.ContentHash(manifest.Directory), Signature = PluginSignature.Verify(manifest.Directory, manifest) };
            d.Inspection = PluginInspector.InspectDirectory(manifest.Directory);
            var unknown = manifest.Permissions.Where(p => !PluginPermissions.IsKnown(p)).ToList();
            if (unknown.Count > 0) return Refuse(d, "Bilinmeyen izin: " + string.Join(", ", unknown));
            if (d.Signature.State == PluginSignatureState.Invalid) return Refuse(d, "İmza geçersiz: " + d.Signature.Problem);
            d.TrustedPublisher = d.Signature.State == PluginSignatureState.Valid && trust.Trusts(d.Signature.Fingerprint);
            var undeclared = d.Inspection.Required.Where(p => !manifest.Permissions.Contains(p)).ToList();
            if (undeclared.Count > 0)
            {
                string p = undeclared[0];
                return Refuse(d, $"Eklenti '{p}' iznini bildirmeden kullanıyor ({d.Inspection.Evidence[p]}); plugin.json'daki \"permissions\" listesine eklenmeli.");
            }

            if (d.Inspection.Error != null && !d.TrustedPublisher) return Refuse(d, "Eklenti incelenemedi: " + d.Inspection.Error);
            if (d.TrustedPublisher)
            {
                d.Verdict = PluginVerdict.Load;
                d.Reason = "İmzalı: " + d.Signature.Publisher;
                return d;
            }

            if (trust.Approved(manifest.Id, d.ContentHash, manifest.Permissions))
            {
                d.Verdict = PluginVerdict.Load;
                d.Reason = d.Signature.State == PluginSignatureState.Valid ? "Onaylı (imzalayan güvenilir listede değil: " + d.Signature.Publisher + ")" : "Onaylı (imzasız)";
                return d;
            }

            d.Verdict = PluginVerdict.NeedsApproval;
            d.Reason = (d.Signature.State == PluginSignatureState.Valid ? "İmzalayan tanınmıyor: " + d.Signature.Publisher + " (" + d.Signature.Fingerprint + ")" : "İmzasız") +
                       "; çalışması için onayınız gerekir" + (manifest.Permissions.Count > 0 ? ". İstediği izinler: " + string.Join(", ", manifest.Permissions.Select(PluginPermissions.Describe)) : "");
            return d;
        }

        private static PluginDecision Refuse(PluginDecision d, string why)
        {
            d.Verdict = PluginVerdict.Refuse;
            d.Reason = why;
            return d;
        }
    }
}
