using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-ortak-nesne] A world object as one physical thing: its identity, its body (the solid the rigid solver moves), its
    /// one material and its state. The subsystems read it rather than keep copies: its temperature is the heat network's
    /// (the one writer of it), and a device that needs it (a cell, a winding) follows it. The first slice of the shared
    /// physical object (docs/gelistirici/tasarim/hibrit-fizik.md, step 3): identity, body, material and its state, each
    /// state field read from its one owner (temperature and phase the heat network's, deformation the flexible solver's,
    /// magnetisation the magnet's or its winding's, current each circuit device's own).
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

        /// <summary>Its phase now as the heat network holds it ("katı" for one that has no heat node or does not melt).</summary>
        public string Phase => PhaseOf();

        /// <summary>A flexible body's deflection, stresses and yield now as its solver last read them; null for a rigid one.</summary>
        public FlexReading? Deformation => DeformationOf();

        /// <summary>
        /// Its magnetisation now along its own +Z (A/m, the field's sheet current): a permanent magnet's Br/μ0, a winding's
        /// turns × its current / its length; 0 for a part that is neither.
        /// </summary>
        public double Magnetisation => MagnetisationOf();

        /// <summary>Its devices in the circuit, each with its own current and voltage (the circuit the one writer of them); empty for a part outside it.</summary>
        public IReadOnlyList<AnalogDevice> Devices => DevicesOf();

        internal Func<string> PhaseOf = () => "katı";
        internal Func<FlexReading?> DeformationOf = () => null;
        internal Func<double> MagnetisationOf = () => 0;
        internal Func<IReadOnlyList<AnalogDevice>> DevicesOf = () => Array.Empty<AnalogDevice>();
    }
}
