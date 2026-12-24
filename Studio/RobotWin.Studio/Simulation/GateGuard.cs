using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using RobotTwin.CoreSim.Automation;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [kapi-nobetcisi] Stands between the window and a running world while the app is checked (--journeys): whoever asks a world that
    /// runs for something without the gate (<see cref="SimThread"/>) reads what the simulation is just changing. It goes well nearly
    /// always and fails once in a long while, somewhere else; here each such call is told, with the place it was made from.
    /// </summary>
    public class GateGuard : DispatchProxy
    {
        private static readonly ConcurrentDictionary<string, int> Seen = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        private object _engine = null!;
        private Func<bool> _runs = null!;
        private ConcurrentDictionary<object, object> _parts = null!;

        /// <summary>Whether the worlds started from now on are watched.</summary>
        public static bool On { get; set; }

        /// <summary>The calls made without the gate so far, each place once with how often; they are forgotten then.</summary>
        public static IReadOnlyList<string> Take()
        {
            var all = Seen.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} ×{kv.Value}").ToList();
            Seen.Clear();
            return all;
        }

        /// <summary>The engine itself, or while <see cref="On"/> one that watches how it is asked; <paramref name="runs"/>: whether its world moves now.</summary>
        internal static IEngine Over(IEngine engine, Func<bool> runs) => On ? (IEngine)Watch(typeof(IEngine), engine, runs, new ConcurrentDictionary<object, object>()) : engine;

        private static object Watch(Type face, object engine, Func<bool> runs, ConcurrentDictionary<object, object> parts)
        {
            object made = Create(face, typeof(GateGuard));
            var guard = (GateGuard)made;
            (guard._engine, guard._runs, guard._parts) = (engine, runs, parts);
            return made;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (!SimThread.OnSimThread && !Monitor.IsEntered(SimThread.Gate) && !Free(method!) && _runs()) Seen.AddOrUpdate($"{method!.DeclaringType!.Name}.{method.Name} @ {Caller()}", 1, (_, n) => n + 1);
            object? got;
            try
            {
                got = method!.Invoke(_engine, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            // its parts (its arms, its circuit, its view) are watched as it is
            return got != null && method.ReturnType is { IsInterface: true } face && face.Namespace == typeof(IEngine).Namespace && face.Name.StartsWith("IEngine", StringComparison.Ordinal)
                ? _parts.GetOrAdd(got, part => Watch(face, part, _runs, _parts)) : got;
        }

        /// <summary>What may be asked at any time: the view itself, and its newest published frame, which is made to be read beside the run.</summary>
        private static bool Free(MethodInfo method) => method.Name is "get_" + nameof(IEngine.View) or nameof(IEngineView.TakeFrame);

        /// <summary>The app's own frames that led to the call, the nearest first.</summary>
        private static string Caller() => string.Join(" < ", new StackTrace(2, false).GetFrames().Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType is { } t && t != typeof(GateGuard) && t.Assembly == typeof(GateGuard).Assembly).Take(4).Select(m => m!.DeclaringType!.Name + "." + m.Name));
    }
}
