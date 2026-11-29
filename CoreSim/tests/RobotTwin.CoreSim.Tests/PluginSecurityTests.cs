using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sdk;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [plugin-security] The plugin system's security model: a plugin's code is read before it runs and may use only the
    /// permissions its plugin.json names; a signature binds every file to its publisher's key; a plugin that is unsigned, or
    /// signed by a key the user does not trust, waits for the user's approval of exactly that content and those permissions;
    /// the SDK's version rule refuses another major and a later minor.
    /// </summary>
    public class PluginSecurityTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-plugin-sec-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public PluginSecurityTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>A plugin folder with one WorldBehavior whose OnStep runs <paramref name="body"/> (then returns), and its plugin.json.</summary>
        private string Plugin(string name, Action<ILGenerator, TypeBuilder> body, params string[] permissions)
        {
            string folder = Path.Combine(_dir, name);
            Directory.CreateDirectory(folder);
            string asmName = "Sec" + name;
            var ab = new PersistedAssemblyBuilder(new AssemblyName(asmName), typeof(object).Assembly);
            var mb = ab.DefineDynamicModule(asmName);
            var tb = mb.DefineType("Sec." + name, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class, typeof(WorldBehavior));
            var baseCtor = typeof(WorldBehavior).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes)!;
            var ctor = tb.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, CallingConventions.Standard, Type.EmptyTypes);
            var cil = ctor.GetILGenerator();
            cil.Emit(OpCodes.Ldarg_0);
            cil.Emit(OpCodes.Call, baseCtor);
            cil.Emit(OpCodes.Ret);
            var step = tb.DefineMethod(nameof(WorldBehavior.OnStep), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
                typeof(void), new[] { typeof(IBehaviorContext), typeof(double) });
            var il = step.GetILGenerator();
            body(il, tb);
            il.Emit(OpCodes.Ret);
            tb.CreateType();
            using (var fs = File.Create(Path.Combine(folder, asmName + ".dll"))) ab.Save(fs);
            string perms = string.Join(", ", permissions.Select(p => "\"" + p + "\""));
            File.WriteAllText(Path.Combine(folder, PluginManifest.FileName),
                "{ \"id\": \"sec." + name.ToLowerInvariant() + "\", \"name\": \"" + name + "\", \"version\": \"1.0.0\", \"author\": \"test\", \"assembly\": \"" + asmName +
                ".dll\", \"permissions\": [" + perms + "] }");
            return folder;
        }

        private static void Nothing(ILGenerator il, TypeBuilder tb)
        {
        }

        private static void Http(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Newobj, typeof(System.Net.Http.HttpClient).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Pop);
        }

        private static void ReadFile(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Ldstr, "C:\\secret.txt");
            il.Emit(OpCodes.Call, typeof(File).GetMethod(nameof(File.ReadAllText), new[] { typeof(string) })!);
            il.Emit(OpCodes.Pop);
        }

        private static void StartProcess(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Ldstr, "cmd.exe");
            il.Emit(OpCodes.Call, typeof(System.Diagnostics.Process).GetMethod(nameof(System.Diagnostics.Process.Start), new[] { typeof(string) })!);
            il.Emit(OpCodes.Pop);
        }

        private static void ReaderOnPath(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Ldstr, "C:\\secret.txt");
            il.Emit(OpCodes.Newobj, typeof(StreamReader).GetConstructor(new[] { typeof(string) })!);
            il.Emit(OpCodes.Pop);
        }

        private static void ReaderOnMemory(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Newobj, typeof(MemoryStream).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Newobj, typeof(StreamReader).GetConstructor(new[] { typeof(Stream) })!);
            il.Emit(OpCodes.Pop);
        }

        private static void PInvoke(ILGenerator il, TypeBuilder tb)
        {
            var m = tb.DefinePInvokeMethod("GetTickCount", "kernel32.dll", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard, typeof(uint), Type.EmptyTypes, CallingConvention.Winapi, CharSet.Auto);
            il.Emit(OpCodes.Call, m);
            il.Emit(OpCodes.Pop);
        }

        private static void Invoke(ILGenerator il, TypeBuilder tb)
        {
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Callvirt, typeof(MethodBase).GetMethod(nameof(MethodBase.Invoke), new[] { typeof(object), typeof(object[]) })!);
            il.Emit(OpCodes.Pop);
        }

        [Fact]
        public void TheInspectorFindsWhatTheCodeReachesFor()
        {
            void Expect(string name, Action<ILGenerator, TypeBuilder> body, params string[] required)
            {
                var r = PluginInspector.InspectDirectory(Plugin(name, body));
                _out.WriteLine($"{name}: {string.Join(", ", r.Required)} — {string.Join("; ", r.Evidence.Values)}");
                Assert.Null(r.Error);
                Assert.Equal(required.OrderBy(x => x, StringComparer.Ordinal), r.Required);
            }

            Expect("Plain", Nothing);
            Expect("Http", Http, PluginPermissions.Network);
            Expect("Files", ReadFile, PluginPermissions.Files);
            Expect("Proc", StartProcess, PluginPermissions.Processes);
            Expect("PathReader", ReaderOnPath, PluginPermissions.Files);
            Expect("MemReader", ReaderOnMemory);   // a reader on a stream reaches no file
            Expect("Native", PInvoke, PluginPermissions.Native);
            Expect("Reflect", Invoke, PluginPermissions.Reflection);
        }

        private PluginHost Host() => new PluginHost(new BehaviorRegistry(), new PartLibrary()) { TrustPath = Path.Combine(_dir, "trust.json") };

        [Fact]
        public void APluginUsingMoreThanItDeclaredIsRefusedAndOneWithinItWaitsForTheUser()
        {
            var host = Host();
            var undeclared = host.LoadDirectory(Path.GetDirectoryName(Plugin("Http", Http))!).Single(p => p.Id == "sec.http");
            Assert.False(undeclared.IsLoaded);
            Assert.False(undeclared.PendingApproval);
            Assert.Contains("'network'", undeclared.Error);
            Assert.Contains("System.Net.Http.HttpClient", undeclared.Error);

            Directory.Delete(Path.Combine(_dir, "Http"), true);
            var declared = Host().LoadDirectory(Path.GetDirectoryName(Plugin("Http", Http, PluginPermissions.Network))!).Single(p => p.Id == "sec.http");
            Assert.True(declared.PendingApproval, declared.Error);
            Assert.Contains("İmzasız", declared.Decision!.Reason);
            Assert.Contains(PluginPermissions.Describe(PluginPermissions.Network), declared.Decision.Reason);
        }

        /// <summary>
        /// A DLL in the plugin's folder whose name looks like the framework's ("System.Evil") is read like any other: the load
        /// context would load it (the host has no assembly of that name), so it can not hide what it does behind its name. One
        /// named as a real framework assembly is never loaded from the folder: the host's own is used.
        /// </summary>
        [Fact]
        public void ADllNamedLikeTheFrameworkIsStillRead()
        {
            string folder = Plugin("Plain", Nothing);
            string evil = Plugin("Evil", Http);
            File.Copy(Directory.GetFiles(evil, "*.dll").Single(), Path.Combine(folder, "System.Evil.dll"));
            Directory.Delete(evil, true);
            var r = PluginInspector.InspectDirectory(folder);
            Assert.Contains(PluginPermissions.Network, r.Required);
            Assert.True(PluginHost.IsHostAssembly("System.Net.Http"));
            Assert.False(PluginHost.IsHostAssembly("System.Evil"));
            var p = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.False(p.IsLoaded);
            Assert.Contains("'network'", p.Error);
        }

        [Fact]
        public void ApprovalHoldsForThatContentOnly()
        {
            string folder = Plugin("Plain", Nothing);
            var host = Host();
            var p = host.LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.True(p.PendingApproval);
            p = host.Approve("sec.plain")!;
            Assert.True(p.IsLoaded, p.Error);
            host.Unload("sec.plain");

            // a new host (the app started again) remembers it …
            var again = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.True(again.IsLoaded, again.Error ?? again.Decision?.Reason);
            Assert.Equal("Onaylı (imzasız)", again.Decision!.Reason);
            Host().Unload("sec.plain");

            // … until a file changes
            File.AppendAllText(Path.Combine(folder, PluginManifest.FileName), " ");
            var changed = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.True(changed.PendingApproval);
        }

        [Fact]
        public void ASignatureBindsEveryFileToItsPublisher()
        {
            string folder = Plugin("Plain", Nothing);
            var key = PluginSigningKey.Generate();
            PluginSignature.Sign(folder, key, "ACME Robotik");
            var manifest = PluginManifest.Read(Path.Combine(folder, PluginManifest.FileName));
            var sig = PluginSignature.Verify(folder, manifest);
            Assert.Equal(PluginSignatureState.Valid, sig.State);
            Assert.Equal("ACME Robotik", sig.Publisher);
            Assert.Equal(key.Fingerprint, sig.Fingerprint);

            // signed by a key the user does not know: it waits, naming the publisher and its fingerprint
            var host = Host();
            var unknown = host.LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.True(unknown.PendingApproval);
            Assert.Contains("İmzalayan tanınmıyor: ACME Robotik (" + key.Fingerprint + ")", unknown.Decision!.Reason);

            // the publisher trusted: it loads without asking
            var trust = PluginTrust.Load(host.TrustPath);
            trust.TrustPublisher("ACME Robotik", key.PublicKey);
            trust.Save(host.TrustPath);
            var trusted = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.True(trusted.IsLoaded, trusted.Error);
            Assert.Equal("İmzalı: ACME Robotik", trusted.Decision!.Reason);
            Host().Unload("sec.plain");

            // a changed byte, an added file: refused, whoever signed it
            string dll = Directory.GetFiles(folder, "*.dll").Single();
            File.AppendAllText(dll, "x");
            var tampered = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.False(tampered.IsLoaded);
            Assert.Contains("imzadan sonra değişmiş dosya: " + Path.GetFileName(dll), tampered.Error);
            PluginSignature.Sign(folder, key, "ACME Robotik");
            File.WriteAllText(Path.Combine(folder, "extra.txt"), "eklendi");
            var added = Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain");
            Assert.Contains("imzadan sonra eklenmiş dosya: extra.txt", added.Error);

            // another key's signature over the same files does not verify as the first's
            File.Delete(Path.Combine(folder, "extra.txt"));
            var other = PluginSigningKey.Generate();
            PluginSignature.Sign(folder, other, "ACME Robotik");
            Assert.NotEqual(key.Fingerprint, PluginSignature.Verify(folder, manifest).Fingerprint);
            Assert.True(Host().LoadDirectory(_dir).Single(x => x.Id == "sec.plain").PendingApproval);   // the name alone is not trust
        }

        [Fact]
        public void AKeyFileRoundTripsAndItsPublicHalfOnlyVerifies()
        {
            var key = PluginSigningKey.Generate();
            var data = System.Text.Encoding.UTF8.GetBytes("robotwin");
            var back = PluginSigningKey.FromJson(key.ToJson(includePrivate: true));
            Assert.True(back.HasPrivate);
            var sig = back.Sign(data);
            Assert.Equal(64, sig.Length);   // IEEE P1363 r || s
            var pub = PluginSigningKey.FromJson(key.ToJson(includePrivate: false));
            Assert.False(pub.HasPrivate);
            Assert.True(pub.Verify(data, sig));
            Assert.False(pub.Verify(System.Text.Encoding.UTF8.GetBytes("robotwiN"), sig));
            Assert.Throws<InvalidOperationException>(() => pub.Sign(data));
            Assert.Equal(key.Fingerprint, PluginSigningKey.FromPublic(key.PublicKey).Fingerprint);
        }

        [Fact]
        public void TheSdkVersionRuleRefusesAnotherMajorAndALaterMinor()
        {
            string dir = Path.GetDirectoryName(Plugin("Plain", Nothing))!;
            var m = PluginManifest.Read(Path.Combine(dir, "Plain", PluginManifest.FileName));
            Assert.Empty(m.Validate());
            m.SdkVersion = SdkInfo.ApiVersion - 1;
            Assert.Contains(m.Validate(), e => e.Contains("eski bir SDK"));
            m.SdkVersion = SdkInfo.ApiVersion + 1;
            Assert.Contains(m.Validate(), e => e.Contains("daha yeni bir SDK"));
            m.SdkVersion = SdkInfo.ApiVersion;
            m.SdkMinor = SdkInfo.ApiMinor + 1;
            Assert.Contains(m.Validate(), e => e.Contains("istiyor"));
            m.SdkMinor = SdkInfo.ApiMinor;
            Assert.Empty(m.Validate());
        }
    }
}
