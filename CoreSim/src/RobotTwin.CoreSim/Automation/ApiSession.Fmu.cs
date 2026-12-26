using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Fmi;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[fmu-disa] The loaded world, or [fmu-api] the draft's circuit, exported as an FMI co-simulation FMU, the engine inside its binary.</summary>
    public sealed partial class ApiSession
    {
        private void AddFmuExportMethods()
        {
            Add("world.export_fmu", "{path (.fmu), inputs[] (actuator.mode: voltage|duty|speed|torque|angle, pin.PIN), outputs[] (sensor.field, object.x|y|z|vx|vy|vz|wx|wy|wz|roll|pitch|yaw, pin.PIN.voltage, time), fmi_version=2|3, step_s=0.01, firmware=false, name?, runtime? (robotwin_fmu.dll, .so on Linux)} → {path, bytes, identifier, inputs[], outputs[]} — the loaded world as an FMI 2.0 or 3.0 co-simulation FMU: each communication step sets the inputs and runs the world; the names are checked by running the world once (errors: runtime_missing, invalid_param)", ExportWorldFmu);
            Add("circuit.export_fmu", "{path (.fmu), inputs?[] (a net's name or a pin: U1.OUT), outputs?[] (the same), fmi_version=2|3, step_s=0.0001, name?, runtime? (robotwin_fmu.dll, .so on Linux)} → {path, bytes, identifier, guid, step_s, fmi_version, inputs[], outputs[], left_out[], warnings[]} — the draft's circuit as an FMI 2.0 or 3.0 co-simulation FMU, its own parts with it: an input drives its net against GND, an output tells its net's voltage, the parameter ambient is the room's temperature; without inputs and outputs the ports are the first sheet's global labels shaped as inputs and outputs; left_out: the boards whose program does not run in it (errors: runtime_missing, invalid_param)", ExportCircuitFmu);
        }

        /// <summary>The FMU runtime: given, beside the engine (FmuRuntime\), or where the build publishes it.</summary>
        private string FmuRuntime(string? given)
        {
            // [esp32-linux] this system's build: robotwin_fmu.dll on Windows, robotwin_fmu.so on Linux
            bool windows = Path.DirectorySeparatorChar == '\\';
            string file = windows ? "robotwin_fmu.dll" : "robotwin_fmu.so";
            var candidates = new[]
            {
                given, Environment.GetEnvironmentVariable("ROBOTWIN_FMU_RUNTIME"),
                Path.Combine(AppContext.BaseDirectory, "FmuRuntime", file),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "RobotWin.FmuRuntime", "Release", "net10.0", windows ? "win-x64" : "linux-x64", "publish", file)
            };
            foreach (var c in candidates)
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return Path.GetFullPath(c);
            throw new ApiException(ApiException.NotFound, $"the FMU runtime ({file}) is not here: tools/scripts/build_fmu_runtime.{(windows ? "ps1" : "sh")} builds it", "runtime_missing", "runtime");
        }

        /// <summary>[fmu-api] The draft's circuit, solved once as the FMU will solve it, then written.</summary>
        private JsonNode ExportCircuitFmu(JsonObject? p)
        {
            string path = SafePath(J.ReqStr(p, "path"), ".fmu");
            var circuit = Chosen;
            double step = J.Num(p, "step_s", 1e-7, 1) ?? 1e-4;
            int version = J.Int(p, "fmi_version") ?? 2;
            if (version != 2 && version != 3) throw ApiException.BadParam("fmi_version", "2 or 3");
            string name = J.Str(p, "name") ?? (string.IsNullOrWhiteSpace(circuit.Title) ? Path.GetFileNameWithoutExtension(path) : circuit.Title);
            var ports = J.Has(p, "inputs") || J.Has(p, "outputs") ? NamedPorts(circuit, J.StrList(p, "inputs"), J.StrList(p, "outputs")) : CircuitFmuExporter.Ports(circuit);
            if (ports.All(x => x.Input)) throw ApiException.BadParam("outputs", "the first sheet has no global label shaped as an output: name nets or pins here and in inputs");
            string runtime = FmuRuntime(J.Str(p, "runtime"));

            var iface = CircuitFmuExporter.Interface(name, ports, step);
            CircuitFmuModel model;
            byte[] bytes;
            try
            {
                model = new CircuitFmuModel(iface, circuit, _host.Library);
                model.Initialise(0);
                model.DoStep(step);
                bytes = CircuitFmuExporter.Export(circuit, _host.Library, iface, runtime, version);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is RobotTwin.CoreSim.Analog.AnalogSimulationException)
            {
                throw new ApiException(ApiException.InvalidParams, "the circuit cannot be solved with these ports: " + CatalogueEnglish.Say(Told.Of(ex).English));
            }

            File.WriteAllBytes(path, bytes);
            JsonArray Listed(bool input) => new JsonArray(ports.Where(x => x.Input == input).Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["vr"] = x.ValueReference, ["unit"] = "V" }).ToArray());
            return new JsonObject
            {
                ["path"] = path, ["bytes"] = bytes.Length, ["identifier"] = CircuitFmuExporter.Identifier(name), ["guid"] = iface.Guid, ["step_s"] = J.N(step), ["fmi_version"] = version,
                ["inputs"] = Listed(true), ["outputs"] = Listed(false),
                ["left_out"] = J.Strs(Draft.Firmware.Select(f => f.BoardRefDes).Where(b => circuit.Parts.Any(x => string.Equals(x.RefDes, b, StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase)), ["warnings"] = J.Strs(model.Warnings)
            };
        }

        /// <summary>The nets and pins named as ports, as the circuit spells them.</summary>
        private List<CircuitFmuPort> NamedPorts(Schematic circuit, List<string> inputs, List<string> outputs)
        {
            if (outputs.Count == 0) throw ApiException.BadParam("outputs", "at least one output: a net's name or a pin (U1.OUT)");
            var compiled = CircuitCompiler.Compile(circuit, _host.Library);
            var known = compiled.NodeByNet.Keys.Concat(compiled.NodeByPin.Keys).ToList();
            var ports = new List<CircuitFmuPort>();
            var driven = new HashSet<int>();
            foreach (var (typed, input) in inputs.Select(n => (n, true)).Concat(outputs.Select(n => (n, false))))
            {
                string param = input ? "inputs" : "outputs";
                string name = known.FirstOrDefault(k => string.Equals(k, typed, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("net", typed, known);
                if (ports.Any(x => x.Name == name)) throw ApiException.BadParam(param, name + " is named twice");
                int node = CircuitFmuModel.NodeOf(compiled, name);
                if (input && node == 0) throw ApiException.BadParam(param, name + " is the circuit's ground");
                if (input && !driven.Add(node)) throw ApiException.BadParam(param, name + " is on the net of another input");
                ports.Add(new CircuitFmuPort { Name = name, Input = input, ValueReference = (uint)ports.Count });
            }

            return ports;
        }

        private JsonNode ExportWorldFmu(JsonObject? p)
        {
            var w = W;
            string path = SafePath(J.ReqStr(p, "path"), ".fmu");
            var inputs = J.StrList(p, "inputs");
            var outputs = J.StrList(p, "outputs");
            if (outputs.Count == 0) throw ApiException.BadParam("outputs", "at least one output: sensor.field, object.x …, pin.PIN.voltage or time");
            double step = J.Num(p, "step_s", 1e-5, 10) ?? 0.01;
            string name = J.Str(p, "name") ?? (string.IsNullOrWhiteSpace(w.World.Title) ? "world" : w.World.Title);
            string runtime = FmuRuntime(J.Str(p, "runtime"));
            WorldFmuInterface iface;
            try
            {
                iface = WorldFmuExporter.Interface(name, inputs, outputs, step, J.Bool(p, "firmware", false), w.Seed);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam(inputs.Any(x => ex.Message.StartsWith(x + ":", StringComparison.Ordinal)) ? "inputs" : "outputs", Told.Of(ex).English);
            }

            var design = Design(w, sensors: true);
            design.CarryParts(_host.Library);   // [parca-al-api] the FMU has the program's own catalogue only
            string json = design.ToJson();
            using (var check = new WorldFmuModel(iface, json))
            {
                try
                {
                    check.Check();
                }
                catch (InvalidOperationException ex)
                {
                    bool input = ex.Message.StartsWith("actuator.set", StringComparison.Ordinal) || ex.Message.StartsWith("pin.write", StringComparison.Ordinal);
                    throw ApiException.BadParam(input ? "inputs" : "outputs", "the exported world cannot " + (input ? "take" : "give") + " it: " + Told.Of(ex).English);
                }
            }

            int version = J.Int(p, "fmi_version") ?? 2;   // [fmu-disa] 2.0 or 3.0, the same runtime
            if (version != 2 && version != 3) throw ApiException.BadParam("fmi_version", "2 or 3");
            var bytes = WorldFmuExporter.Export(json, iface, runtime, w.World.Title, version);
            File.WriteAllBytes(path, bytes);
            return new JsonObject
            {
                ["path"] = path, ["bytes"] = bytes.Length, ["identifier"] = CircuitFmuExporter.Identifier(name), ["guid"] = iface.Guid, ["step_s"] = J.N(step), ["fmi_version"] = version,
                ["inputs"] = new JsonArray(iface.Ports.Where(x => x.Input).Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["vr"] = x.ValueReference, ["unit"] = x.Unit }).ToArray()),
                ["outputs"] = new JsonArray(iface.Ports.Where(x => !x.Input).Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["vr"] = x.ValueReference, ["unit"] = x.Unit }).ToArray())
            };
        }
    }
}
