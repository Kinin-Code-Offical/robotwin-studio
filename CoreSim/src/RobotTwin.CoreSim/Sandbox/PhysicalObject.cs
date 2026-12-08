using System;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-ortak-nesne] A world object as one physical thing: its identity, its body (the solid the rigid solver moves), its
    /// one material and its state. The subsystems read it rather than keep copies: its temperature is the heat network's
    /// (the one writer of it), and a device that needs it (a cell, a winding) follows it. The first slice of the shared
    /// physical object (docs/gelistirici/tasarim/hibrit-fizik.md, step 3): identity, body, material and temperature.
    /// </summary>
    public sealed class PhysicalObject
    {
        internal PhysicalObject(WorldObject source, SceneBody? body, Func<double> temperature, Func<StructuralMaterial?> structure)
        {
            Source = source;
            Body = body;
            _temperature = temperature;
            _structure = structure;
        }

        private readonly Func<double> _temperature;
        private readonly Func<StructuralMaterial?> _structure;

        /// <summary>The world's own record of it (its id, name, shape, parameters).</summary>
        public WorldObject Source { get; }

        public string Id => Source.Id;

        public string Name => Source.Name;

        /// <summary>Its solid in the rigid solver; null for one that has none (an empty, a light).</summary>
        public SceneBody? Body { get; }

        /// <summary>
        /// Its one material: the name the world gives it and every table's reading of it (contact surface, structure and heat,
        /// conductivity, loss), read here rather than by each subsystem from the name.
        /// </summary>
        public ObjectMaterial Material => _material != null && _material.Name == (Source.Material ?? string.Empty) ? _material : _material = new ObjectMaterial(Source.Material);

        private ObjectMaterial? _material;

        /// <summary>Its material's structural and thermal properties at its temperature; null for one without a heat node.</summary>
        public StructuralMaterial? Structure => _structure();

        /// <summary>Its temperature now (°C): its node's in the heat network, the room's for one without.</summary>
        public double Temperature => _temperature();
    }
}
