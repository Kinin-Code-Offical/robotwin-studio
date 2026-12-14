using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [akicilik-olcum] The engine's code compiled for speed before the first run needs it. .NET compiles a method quickly the
    /// first time and well once it has seen it work: the first seconds of a program's first run took four to ten times what the
    /// same world takes later, and a world that keeps up with the clock fell behind it. Once the window is up and idle, two small
    /// machines run out of sight on a spare core, one after the other, until their steps cost what they will; a run started
    /// meanwhile stops them.
    /// </summary>
    internal static class EngineWarmUp
    {
        /// <summary>The longest one works (seconds of wall clock), and the cores it asks for.</summary>
        private const double Longest = 8;

        private const int Cores = 4;

        private static volatile bool _stop;
        private static Thread? _thread;

        /// <summary>How long it worked and what its steps cost at first and at the end (ms a simulated second), for --bench.</summary>
        public static string Report { get; private set; } = "yapılmadı";

        public static void Begin()
        {
            if (_thread != null || _stop || Environment.ProcessorCount < Cores) return;
            _thread = new Thread(Work) { IsBackground = true, Name = "RobotWin warm-up", Priority = ThreadPriority.Lowest };
            _thread.Start();
        }

        /// <summary>A run starts: the machine is its own now.</summary>
        public static void End() => _stop = true;

        /// <summary>Whether it has finished or been stopped (--bench measures a run as a user starts one, some seconds after the window).</summary>
        public static bool Done { get; private set; }

        private static void Work()
        {
            var clock = Stopwatch.StartNew();
            var report = new System.Text.StringBuilder();
            try
            {
                // wheels, a board's program and a circuit; then welded arms, fast rotors and their loose wires
                foreach (var world in new Func<WorldDocument>[] { () => WorldExamples.Car(PartLibrary.Default), () => WorldExamples.MiniDrone(PartLibrary.Default) })
                {
                    if (_stop) break;
                    var w = world();
                    // with its pins' places known its wires hang and pull as ropes, as in the app
                    using var runner = new WorldRunner(w, new RunnerOptions { Firmware = true, Seed = 1 }, new ApproximateGeometry(w, PartLibrary.Default) { Pins = true });
                    double first = double.NaN, cost = double.NaN, began = clock.Elapsed.TotalSeconds;
                    var costs = new System.Collections.Generic.List<double>();   // of each quarter of a simulated second
                    bool warm = false;
                    while (!_stop && !warm && clock.Elapsed.TotalSeconds - began < Longest)
                    {
                        double t0 = clock.Elapsed.TotalSeconds;
                        for (int i = 0; i < 25 && !_stop; i++) runner.Step(0.01);
                        cost = (clock.Elapsed.TotalSeconds - t0) / 0.25 * 1000;
                        if (double.IsNaN(first)) first = cost;
                        costs.Add(cost);
                        int n = costs.Count;   // warm: the last second no cheaper than the one before it, two seconds in at least
                        warm = n >= 12 && costs.GetRange(n - 4, 4).Average() > 0.93 * costs.GetRange(n - 8, 4).Average();
                    }

                    report.Append(FormattableString.Invariant($"{clock.Elapsed.TotalSeconds - began:0.0} s, simülasyon saniyesi {first:0} → {cost:0} ms{(_stop ? " (koşu başlayınca bırakıldı)" : string.Empty)} · "));
                }

                Report = report.ToString().TrimEnd(' ', '·');
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.IO.IOException or RobotTwin.CoreSim.Analog.AnalogSimulationException)
            {
                Report = "yarıda kaldı: " + ex.Message;   // nothing depends on it
            }
            finally
            {
                Done = true;
            }
        }
    }
}
