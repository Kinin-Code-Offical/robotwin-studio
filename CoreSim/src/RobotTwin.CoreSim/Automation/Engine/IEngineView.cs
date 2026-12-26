using System.Collections.Generic;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [per-surec] What a scene draws of a running world (<see cref="IEngine.View"/>), taken at one moment: places in metres and in the
    /// world's frame unless a name says otherwise, big fields as arrays made for the caller. Design: docs/gelistirici/tasarim/ayri-surec-motor.md.
    /// </summary>
    public interface IEngineView
    {
        /// <summary>The simulated time of what is answered (s).</summary>
        double Time { get; }

        /// <summary>The newest frame the run published, when one came since the last call, copied into the caller's own: asked without holding the run, by one reader.</summary>
        bool TakeFrame(WorldFrame into);

        /// <summary>Where an object is drawn: between its steps, as it asks.</summary>
        (Vec3 Position, Quat Orientation)? DrawnPoseOf(string objectId);

        // ---------------------------------------------------------------- parts that bend, fold and break

        /// <summary>The objects that are in pieces.</summary>
        IReadOnlyList<string> PartedIds { get; }

        bool IsParted(string objectId);

        /// <summary>A broken object's pieces in its own frame; null for a whole one.</summary>
        IReadOnlyList<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? PiecesLocal(string objectId);

        /// <summary>[yarim-catlak] The objects with a crack that stopped in them.</summary>
        IReadOnlyList<string> CrackedIds { get; }

        /// <summary>Where an object's cracks show: lines with the way out of the surface, in the frame of the piece each is in, how deep the section is there (m), and that piece's place in the object's frame; null for one without.</summary>
        IReadOnlyList<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksLocal(string objectId);

        IReadOnlyList<(Vec3 Position, Quat Orientation, double Length)>? FlexPiecesLocal(string objectId);
        IReadOnlyList<(Vec3 Position, Quat Orientation)>? RegionPiecesLocal(string objectId);
        SheetReading? SheetOf(string objectId);

        /// <summary>A part's own body: its middle, its speed and mass, and whether it can move; null for what has none.</summary>
        BodyReading? BodyOf(string objectId);

        /// <summary>The torque on a servo's or motor's output shaft (N·m).</summary>
        double ShaftTorque(string objectId);

        /// <summary>Where a part's material turns to rubber and where it melts (°C; NaN: it does not); null for what is not in the heat network.</summary>
        (double GlassTransition, double MeltingPoint)? SofteningOf(string objectId);

        // ---------------------------------------------------------------- the shapes that touch

        IReadOnlyList<CollisionReading> CollisionShapes();

        /// <summary>The same bodies in the same order, where they are now.</summary>
        IReadOnlyList<(string BodyId, Vec3 Position, Quat Orientation)> CollisionPoses();

        // ---------------------------------------------------------------- liquids, vapour, jets and air

        int LiquidCount { get; }
        IReadOnlyList<LiquidParticles> Liquids();

        /// <summary>Each open water with its waves: a copy.</summary>
        IReadOnlyList<WaterBody> Waters();

        /// <summary>The solved air round each steaming liquid. The engine writes in one again four heat steps later: who draws it takes it before.</summary>
        IReadOnlyList<WorldPhysics.SteamView> Steam { get; }

        /// <summary>The puffs of vapour; with <paramref name="loose"/> only those outside the solved air.</summary>
        IReadOnlyList<PuffReading> Puffs(bool loose);

        IReadOnlyList<(Vec3 Position, Vec3 Normal, double Kg, string Species)> Condensate { get; }

        /// <summary>A vessel's jet; null while it does not blow.</summary>
        JetReading? JetOf(string objectId);

        // ---------------------------------------------------------------- lines, fields and light

        IReadOnlyList<Vec3>? RopeWay(string ropeId);

        /// <summary>A cable's wire, moved with the part its first end is plugged in as that part is drawn; null without a rope.</summary>
        IReadOnlyList<Vec3>? CableWay(string cableId);

        /// <summary>The heat that flows between parts: from the middle of the hotter to that of the colder (W), the largest first, none under <paramref name="least"/>.</summary>
        IReadOnlyList<(Vec3 From, Vec3 To, double FlowW)> HeatPaths(double least);

        (Vec3 From, Vec3 To, double Range)? SonarBeam(string objectId);
        bool HasFieldSources { get; }

        /// <summary>The magnets' and wires' field lines, the Earth's left out.</summary>
        IReadOnlyList<IReadOnlyList<Vec3>> MagneticLines(int perSource, int maxPoints);

        /// <summary>That field's strength at each point (T).</summary>
        IReadOnlyList<double> MagneticStrength(IReadOnlyList<Vec3> points);

        /// <summary>Its strength over a plane, <paramref name="nu"/> by <paramref name="nv"/> points: the one at (i, j) stands at i·nv + j (T).</summary>
        IReadOnlyList<double> MagneticMap(Vec3 corner, Vec3 u, Vec3 v, int nu, int nv);

        // ---------------------------------------------------------------- cells and soil

        /// <summary>A robot cell's machine: where its moving pieces are and its lamp; null for what is not one.</summary>
        CellState? CellOf(string objectId);

        /// <summary>The cartons the feeders brought in, and the light of the curtains and the photoelectric sensors.</summary>
        (IReadOnlyList<CellScene.Carton> Cartons, IReadOnlyList<CellScene.Beam> Beams) CellExtras();

        IReadOnlyList<Vec3> SoilClumps();

        /// <summary>The loose soil's colour (0xRRGGBB); null without soil.</summary>
        uint? SoilColour { get; }
    }
}
