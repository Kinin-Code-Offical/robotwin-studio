using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What a scene draws of a world in this process: a run's (<see cref="RunnerEngine"/>), or one the app laid out itself while nothing runs.</summary>
    public sealed class PhysicsView : IEngineView
    {
        private readonly WorldPhysics _world;

        public PhysicsView(WorldPhysics world) => _world = world;

        public double Time => _world.Scene.Time;
        public bool TakeFrame(WorldFrame into) => _world.TakeFrame(into);
        public (Vec3 Position, Quat Orientation)? DrawnPoseOf(string objectId) => _world.RenderPoseOf(objectId);

        // ---------------------------------------------------------------- parts that bend, fold and break

        public IReadOnlyList<string> PartedIds => _world.PartedIds.ToList();
        public bool IsParted(string objectId) => _world.PiecesOf(objectId) != null;
        public IReadOnlyList<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? PiecesLocal(string objectId) => _world.PiecesLocal(objectId);
        public IReadOnlyList<string> CrackedIds => _world.CrackedIds.ToList();
        public IReadOnlyList<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksLocal(string objectId) => _world.CracksLocal(objectId);
        public IReadOnlyList<(Vec3 Position, Quat Orientation, double Length)>? FlexPiecesLocal(string objectId) => _world.FlexPiecesLocal(objectId);
        public IReadOnlyList<(Vec3 Position, Quat Orientation)>? RegionPiecesLocal(string objectId) => _world.RegionPiecesLocal(objectId);

        public SheetReading? SheetOf(string objectId)
        {
            if (_world.ClothOf(objectId) is not { } sheet) return null;
            var at = sheet.Positions;
            var xyz = new float[3 * at.Count];
            for (int k = 0; k < at.Count; k++)
            {
                var p = at[k];
                (xyz[3 * k], xyz[3 * k + 1], xyz[3 * k + 2]) = ((float)p.X, (float)p.Y, (float)p.Z);
            }

            return new SheetReading(sheet.Nx, sheet.Ny, xyz);
        }

        /// <summary>
        /// The object as a whole: its mass, where its centre of mass is and how fast that goes. [vurgu-kutle] It was its first
        /// solid alone: a motor read 21 g beside its 30, its shaft being a body of its own, and a flexible part one of its pieces. The cables' ends it carries are not its own.
        /// </summary>
        public BodyReading? BodyOf(string objectId)
        {
            if (_world.Scene.FindBody(objectId) is not { } b) return null;
            bool moves = !b.IsStatic && b.Mass > 0 && !double.IsInfinity(b.Mass);
            if (!moves) return new BodyReading(b.Position, b.Velocity, b.Mass, false);
            double mass = 0;
            Vec3 centre = Vec3.Zero, momentum = Vec3.Zero;
            foreach (var part in _world.MassesOf(objectId))
            {
                if (part.IsStatic || !(part.OwnMass > 0) || double.IsInfinity(part.OwnMass)) continue;
                mass += part.OwnMass;
                centre += part.Position * part.OwnMass;
                momentum += part.Velocity * part.OwnMass;
            }

            return mass > 0 ? new BodyReading(centre / mass, momentum / mass, mass, true) : new BodyReading(b.Position, b.Velocity, b.OwnMass, true);
        }

        public double ShaftTorque(string objectId) => _world.ShaftTorque(objectId);

        public (double GlassTransition, double MeltingPoint)? SofteningOf(string objectId) =>
            _world.MaterialOf(objectId) is { } m ? (m.GlassTransition, m.MeltingPoint) : ((double, double)?)null;

        // ---------------------------------------------------------------- the shapes that touch

        public IReadOnlyList<CollisionReading> CollisionShapes() =>
            Parts().Select(b => new CollisionReading(b.Id, b.IsStatic, b.Pieces is { Length: > 0 },
                b.Pieces is { Length: > 0 } pieces ? pieces.Select(Shape).ToList() : b.EffectiveShape is { } one ? new[] { Shape(one) } : Array.Empty<ShapeReading>(), b.Position, b.Orientation)).ToList();

        public IReadOnlyList<(string BodyId, Vec3 Position, Quat Orientation)> CollisionPoses() => Parts().Select(b => (b.Id, b.Position, b.Orientation)).ToList();

        // (the floor, obstacles and the ground are not parts)
        private IEnumerable<SceneBody> Parts() => _world.Scene.Bodies.Where(b => !b.IsStatic || b.Tag is WorldObject);

        private static ShapeReading Shape(CollisionShape s) => new ShapeReading(s.Kind, s.HalfExtents, s.Radius, s.HalfHeight, s.Vertices.ToArray());

        // ---------------------------------------------------------------- liquids, vapour, jets and air

        public int LiquidCount => _world.Liquids.Count;

        public IReadOnlyList<LiquidParticles> Liquids() =>
            _world.Liquids.Select(l => new LiquidParticles(l.Object.Id, l.Body.Kind.Id, l.Body.Spacing, l.Body.Snapshot(), l.Body.VelocitySnapshot())).ToList();

        public IReadOnlyList<WaterBody> Waters() => _world.Waters.Select(w => w.Snapshot()).ToList();
        public IReadOnlyList<WorldPhysics.SteamView> Steam => _world.Steam;

        public IReadOnlyList<PuffReading> Puffs(bool loose)
        {
            var all = _world.Vapour;
            int from = loose ? Math.Min(_world.SolvedVapour, all.Count) : 0;
            var puffs = new PuffReading[all.Count - from];
            for (int i = 0; i < puffs.Length; i++)
            {
                var p = all[from + i];
                puffs[i] = new PuffReading(p.Position, p.Radius, p.Species, p.VapourDensity, p.MistDensity, p.Opacity, p.Temperature);
            }

            return puffs;
        }

        public IReadOnlyList<(Vec3 Position, Vec3 Normal, double Kg, string Species)> Condensate => _world.Condensate;

        public JetReading? JetOf(string objectId) =>
            _world.GasOf(objectId) is not { } g || g.MassFlow <= 1e-6 || _world.NozzleOf(objectId) is not { } n ? null
                : new JetReading(n.Point, n.Direction, _world.VelocityAt(objectId, n.Point), _world.NozzleExitDiameter(objectId), g.MassFlow, g.ExitVelocity, g.Thrust, g.SmokeRate, n.Hot, n.Water);

        // ---------------------------------------------------------------- lines, fields and light

        public IReadOnlyList<Vec3>? RopeWay(string ropeId) => _world.RopeWay(ropeId)?.ToArray();
        public IReadOnlyList<Vec3>? CableWay(string cableId) => _world.DrawnCablePoints(cableId);

        public IReadOnlyList<(Vec3 From, Vec3 To, double FlowW)> HeatPaths(double least)
        {
            var paths = new List<(Vec3, Vec3, double)>();
            foreach (var (from, to, flow) in _world.HeatPaths())
            {
                if (flow < least) break;   // largest first
                if (_world.PoseOf(from) is { } a && _world.PoseOf(to) is { } b) paths.Add((a.Position, b.Position, flow));
            }

            return paths;
        }

        public (Vec3 From, Vec3 To, double Range)? SonarBeam(string objectId) => _world.SonarBeam(objectId);
        public bool HasFieldSources => _world.HasFieldSources;
        public IReadOnlyList<IReadOnlyList<Vec3>> MagneticLines(int perSource, int maxPoints) => _world.MagneticFieldLines(perSource, false, maxPoints);
        public IReadOnlyList<double> MagneticStrength(IReadOnlyList<Vec3> points) => points.Select(p => _world.MagneticSourcesAt(p).Length).ToArray();
        public IReadOnlyList<double> MagneticMap(Vec3 corner, Vec3 u, Vec3 v, int nu, int nv) => _world.MagneticFieldSlice(corner, u, v, nu, nv, false).Cast<Vec3>().Select(b => b.Length).ToArray();

        // ---------------------------------------------------------------- cells and soil

        public CellState? CellOf(string objectId) => _world.DocumentObject(objectId) is { } o ? CellState.Of(o, _world) : null;

        public (IReadOnlyList<CellScene.Carton> Cartons, IReadOnlyList<CellScene.Beam> Beams) CellExtras()
        {
            var cartons = new List<CellScene.Carton>();
            var beams = new List<CellScene.Beam>();
            CellScene.Take(_world, cartons, beams);
            return (cartons, beams);
        }

        public IReadOnlyList<Vec3> SoilClumps() => _world.Scene.SoilClumps.Select(b => b.Position).ToArray();
        public uint? SoilColour => _world.TerrainRun?.SoilLayer is { } layer ? layer.ColorArgb & 0xFFFFFF : (uint?)null;
    }
}
