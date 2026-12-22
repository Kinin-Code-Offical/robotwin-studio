using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [zemin-bant] What a run's floor looks like to its pictures, its cameras and its line sensors: how much of the light each
    /// point gives back. A world's tapes are the ones its own line sensors read (<see cref="FloorOptics"/>), with their finish and wear.
    /// </summary>
    public sealed class RunnerFloor
    {
        /// <summary>A printed track's tape reflects no more than this.</summary>
        private const double Tape = 0.07;

        private readonly Func<double, double, double> _at;
        private readonly Func<double, double, bool> _tape;

        private RunnerFloor(Func<double, double, double> at, Func<double, double, bool> tape, IReadOnlyList<SurfaceRegion> regions)
        {
            _at = at;
            _tape = tape;
            Regions = regions;
        }

        /// <summary>[zemin-render] The floor's patches of another material.</summary>
        public IReadOnlyList<SurfaceRegion> Regions { get; }

        /// <summary>[zemin-render] A tape or a printed line lies at (x, y): the floor's own material does not show there.</summary>
        public bool Covered(double x, double y) => _tape(x, y);

        /// <summary>How much of the light the floor gives back at (x, y): ~0.85 white, ~0.06 black tape.</summary>
        public double Reflectance(double x, double y) => _at(x, y);

        /// <summary>An arena's printed track.</summary>
        public static RunnerFloor Of(Arena arena) => new RunnerFloor(arena.Reflectance, (x, y) => arena.Reflectance(x, y) <= Tape, arena.Regions);

        /// <summary>A world's floor when something is drawn on it (a track, tapes); null: a plain floor.</summary>
        public static RunnerFloor? Of(WorldSpec environment)
        {
            bool track = environment.Track != "none" || environment.Lines.Count > 0;
            if (environment.Sensing == null || FloorOptics.AllTapes(environment).Count == 0) return track ? Of(environment.ToArena()) : null;
            var arena = environment.ToArena();
            var optics = new FloorOptics(environment);
            return new RunnerFloor((x, y) =>
            {
                var here = optics.At(x, y);
                // (the edge of the floor and its patches of another material as an arena has them)
                return here.Tape < 0 && (here.Tape == -2 || arena.Regions.Any(r => r.Contains(x, y))) ? arena.Reflectance(x, y) : here.Diffuse;
            }, (x, y) => optics.At(x, y).Tape >= 0, arena.Regions);
        }
    }
}
