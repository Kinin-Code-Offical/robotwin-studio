using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Sdk.Scripting
{
    /// <summary>
    /// [davranis-api] The behaviour types of a world's own C# scripts for hosts without a window: compiled once for one content, found by
    /// every run an API session makes of a world with those scripts (an experiment's, a picture's copy), and forgotten when nobody holds
    /// them. None of their code runs in this process. Two worlds may give different scripts the same type names: each finds its own. A run
    /// nobody asked the API for (the app's own, in the process that serves it) keeps the process's list.
    /// </summary>
    internal sealed class ScriptTypes : IDisposable
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ScriptTypes> All = new Dictionary<string, ScriptTypes>(StringComparer.Ordinal);
        private static readonly object Compiling = new object();   // one build at a time: two of the same scripts would write one folder

        private readonly string _key;
        private PluginHost? _host;
        private int _holders;

        private ScriptTypes(string key, bool allowed)
        {
            _key = key;
            Allowed = allowed;
            Registry = None();
        }

        public bool Allowed { get; }

        /// <summary>The scripts' types, above the ones every world has.</summary>
        public BehaviorRegistry Registry { get; }

        /// <summary>The compiler's answer; null where it was not asked.</summary>
        public ScriptBuildResult? Build { get; private set; }

        private static string? KeyOf(WorldDocument world, bool allowed)
        {
            var used = world.Sdk.Scripts.Where(s => s.Enabled).ToList();
            return used.Count == 0 ? null : (allowed ? "1" : "0") + string.Join("\u0001", used.Select(s => s.Name + "\u0002" + s.Source));
        }

        /// <summary>Whether the API session whose request is being answered runs scripts; null outside one. The threads a request starts are in it.</summary>
        private static readonly AsyncLocal<bool?> Asked = new AsyncLocal<bool?>();

        [ThreadStatic]
        private static BehaviorRegistry? _building;

        /// <summary>The worlds taken up until the scope ends are an API session's, which runs scripts or does not.</summary>
        public static Scope Ask(bool allowed)
        {
            var scope = new Scope(Asked.Value, _building, true);
            Asked.Value = allowed;
            return scope;
        }

        /// <summary>The world built on this thread until the scope ends finds these types (null: the process's).</summary>
        public static Scope Give(BehaviorRegistry? types)
        {
            var scope = new Scope(null, _building, false);
            _building = types;
            return scope;
        }

        public readonly struct Scope : IDisposable
        {
            private readonly bool? _asked;
            private readonly BehaviorRegistry? _before;
            private readonly bool _ask;

            internal Scope(bool? asked, BehaviorRegistry? before, bool ask) => (_asked, _before, _ask) = (asked, before, ask);

            public void Dispose()
            {
                if (_ask) Asked.Value = _asked;
                else _building = _before;
            }
        }

        /// <summary>The types given to the world being built on this thread.</summary>
        public static BehaviorRegistry? Given => _building;

        /// <summary>The types every world has, without any world's scripts.</summary>
        public static BehaviorRegistry None() => new BehaviorRegistry(WorldSdkRuntime.DefaultRegistry());

        /// <summary>The types a run of a world finds, as whoever takes it up: an API session's are its own scripts' or none; null for the process's list.</summary>
        public static BehaviorRegistry? Of(WorldDocument world)
        {
            if (!(Asked.Value is { } allowed)) return null;
            lock (Gate)
                if (KeyOf(world, allowed) is { } key && All.TryGetValue(key, out var held)) return held.Registry;
            return None();
        }

        /// <summary>
        /// The world's enabled scripts compiled and their types read, held until disposed; null when it has none. Where they are not
        /// <paramref name="allowed"/> nothing is compiled, and the registry says so to the runs that ask for them.
        /// </summary>
        public static ScriptTypes? Hold(WorldDocument world, bool allowed, string? workRoot)
        {
            if (!(KeyOf(world, allowed) is { } key)) return null;
            lock (Compiling)
            {
                lock (Gate)
                {
                    if (All.TryGetValue(key, out var there))
                    {
                        there._holders++;
                        return there;
                    }
                }

                var made = new ScriptTypes(key, allowed);
                if (allowed) made.Load(world, workRoot);
                else
                    made.Registry.NoScripts = (EventCodes.ScriptNotAllowed, new Told(
                        "Dünyanın C# betikleri çalışmıyor: bu sunucu --scripts ile başlatılmadı.",
                        "The world's C# scripts are not run: this server was not started with --scripts."));
                made._holders = 1;
                lock (Gate) All[key] = made;
                return made;
            }
        }

        private void Load(WorldDocument world, string? workRoot)
        {
            var files = world.Sdk.Scripts.Where(s => s.Enabled).Select(s => (s.Name, s.Source)).ToList();
            Build = ScriptCompiler.Build(files, "RobotWinWorldScripts", workRoot: workRoot);
            if (!Build.Success || Build.AssemblyPath == null)
            {
                Registry.NoScripts = (EventCodes.ScriptNotBuilt, Under(Build.Summary));
                return;
            }

            _host = new PluginHost(Registry, new PartLibrary());
            var loaded = _host.LoadScripts(Build.AssemblyPath);
            if (loaded.Error != null) Registry.NoScripts = (EventCodes.ScriptNotBuilt, Under(loaded.Error));
        }

        private static Told Under(string why) => new Told("Dünyanın C# betikleri çalışmıyor: " + why, "The world's C# scripts are not run: " + CatalogueEnglish.Say(why));

        public void Dispose()
        {
            lock (Gate)
            {
                if (--_holders > 0) return;
                All.Remove(_key);
            }

            _host?.Unload(BehaviorRegistry.ScriptId);
            _host = null;
        }
    }
}
