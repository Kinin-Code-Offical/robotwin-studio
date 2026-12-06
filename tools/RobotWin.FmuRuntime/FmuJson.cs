using System.Text.Json;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;

namespace RobotWin.FmuRuntime
{
    /// <summary>
    /// [fmu-export] Source-generated JSON metadata for what the FMU reads: the schematic (with the options it is saved
    /// with: camel case, enums as strings) and its ports. A NativeAOT binary cannot make the serializer's generic types by
    /// reflection.
    /// </summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(Schematic))]
    internal partial class SchematicJson : JsonSerializerContext
    {
    }

    /// <summary>[fmu-export] The ports file, written with the serializer's defaults (property names as they are).</summary>
    [JsonSerializable(typeof(CircuitFmuInterface))]
    internal partial class InterfaceJson : JsonSerializerContext
    {
    }

    /// <summary>[fmu-disa] A world, with the options its files are written with (camel case, enums as strings).</summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true)]
    [JsonSerializable(typeof(RobotTwin.CoreSim.Sandbox.WorldDocument))]
    internal partial class WorldJson : JsonSerializerContext
    {
    }

    /// <summary>[fmu-disa] A world FMU's interface file.</summary>
    [JsonSerializable(typeof(WorldFmuInterface))]
    internal partial class WorldInterfaceJson : JsonSerializerContext
    {
    }
}
