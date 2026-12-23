using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Fmi;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fmu-disa] A world exported as an FMI 2.0 co-simulation FMU: its model run step by step gives what the same world run
    /// directly gives, bit for bit; the exported FMU, opened by our own FMI 2.0 importer, does the same; names it cannot
    /// read are refused at the export.
    /// </summary>
    public sealed class WorldFmuTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-worldfmu-" + Guid.NewGuid().ToString("N"));

        public WorldFmuTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A motor on the bench and a box falling onto the floor with an IMU on it.</summary>
        private string Bench(ApiSession s)
        {
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"seed\":3}");
            string motor = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"motor-tt\",\"position\":[0,0,0.05],\"fixed\":true}]}")["ids"]![0]!;
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0.5,0,0.4],\"name\":\"Kutu\"}]}");
            Ok(s, "sensor.add", "{\"name\":\"imu\",\"type\":\"imu\",\"object\":\"Kutu\"}");
            return motor;
        }

        private static string[] Outputs(string motor) => new[] { "Kutu.z", "Kutu.vz", motor + ".speed_rpm", "imu.linear_acceleration.2", "time" };

        /// <summary>The same world run directly: the motor's voltage set, then each step.</summary>
        private (double[] Z, double[] Rpm) Direct(ApiSession s, string motor, double volts, int steps, double h)
        {
            Ok(s, "actuator.set", "{\"name\":\"" + motor + "\",\"mode\":\"voltage\",\"value\":" + volts.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");
            var z = new double[steps];
            var rpm = new double[steps];
            for (int k = 0; k < steps; k++)
            {
                Ok(s, "sim.step", "{\"dt\":" + h.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"steps\":1}");
                z[k] = (double)((JsonArray)Ok(s, "object.get_pose", "{\"id\":\"Kutu\"}")["position"]!)[2]!;
                rpm[k] = (double)((JsonArray)Ok(s, "actuator.list")).First(a => (string?)a!["name"] == motor || (string?)a!["id"] == motor)!["speed_rpm"]!;
            }

            return (z, rpm);
        }

        [Fact]
        public void TheModelRunsTheWorldAsTheWorldRunsItself()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            string motor = Bench(s);
            var res = Ok(s, "world.save", "{\"path\":\"bench.rwworld\"}");
            Assert.NotNull(res);
            // the model from the world as the export would pack it
            string json = Sandbox.WorldDocument.Load(Path.Combine(_dir, "bench.rwworld")).ToJson();
            var iface = WorldFmuExporter.Interface("bench", new[] { motor + ".voltage" }, Outputs(motor), 0.01, false, 3);
            using var model = new WorldFmuModel(iface, json);
            model.Initialise(0);
            Assert.True(model.Set(0, 6.0));
            Assert.False(model.Set(1, 1.0));   // an output is not set

            using var direct = new ApiSession();
            Ok(direct, "world.load", "{\"world_json\":" + System.Text.Json.JsonSerializer.Serialize(json) + ",\"firmware\":false,\"seed\":3}");
            var (z, rpm) = Direct(direct, motor, 6.0, 40, 0.01);
            for (int k = 0; k < 40; k++)
            {
                model.DoStep(0.01);
                Assert.True(model.Get(1, out double mz));
                Assert.True(model.Get(3, out double mrpm));
                Assert.Equal(z[k], mz);   // bit for bit
                Assert.Equal(rpm[k], mrpm);
            }

            Assert.True(model.Get(5, out double t));
            Assert.Equal(0.4, t, 9);
            Assert.True(model.Get(4, out double az));
            _out.WriteLine($"z {z[^1]:F4} m, {rpm[^1]:F1} rpm, imu az {az:F2} m/s²");
            Assert.InRange(z[^1], 0.0, 0.1);    // the box has landed
            Assert.InRange(rpm[^1], 150, 210);  // the TT motor spun up towards 200 rpm
        }

        [Fact]
        public void TheExportRefusesWhatItCannotRead()
        {
            using var s = new ApiSession();
            string motor = Bench(s);
            var e = Request(s, "world.export_fmu", "{\"path\":\"x.fmu\",\"inputs\":[\"" + motor + ".volts\"],\"outputs\":[\"time\"],\"runtime\":\"" + typeof(WorldFmuTests).Assembly.Location.Replace("\\", "/") + "\"}")["error"]!;
            Assert.Equal("inputs", (string)e["data"]!["param"]!);
            e = Request(s, "world.export_fmu", "{\"path\":\"x.fmu\",\"outputs\":[\"Kutu.colour\"],\"runtime\":\"" + typeof(WorldFmuTests).Assembly.Location.Replace("\\", "/") + "\"}")["error"]!;
            Assert.Equal("outputs", (string)e["data"]!["param"]!);
        }

        /// <summary>The exported FMU in another tool's place: unpacked, its native binary loaded and stepped by our FMI 2.0 importer.</summary>
        [FmuRuntimeFact]
        public void AnExportedWorldRunsAsAnFmu()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            string motor = Bench(s);
            var res = Ok(s, "world.export_fmu", "{\"path\":\"bench.fmu\",\"inputs\":[\"" + motor + ".voltage\"],\"outputs\":[\"Kutu.z\",\"" + motor + ".speed_rpm\"],\"step_s\":0.01,\"runtime\":\""
                + CircuitFmuTests.RuntimeDll.Replace("\\", "/") + "\"}");
            _out.WriteLine(res.ToJsonString());
            if (Environment.GetEnvironmentVariable("RW_FMU_SAVE") is { Length: > 0 } save) File.Copy((string)res["path"]!, save, true);   // for an outside importer's check
            var fmu = FmuArchive.Open(File.ReadAllBytes((string)res["path"]!));
            string json;
            using (var zip = System.IO.Compression.ZipFile.OpenRead((string)res["path"]!))
            using (var reader = new StreamReader(zip.GetEntry("resources/world.json")!.Open()))
                json = reader.ReadToEnd();
            using var inst = FmuInstance.Open(fmu, "bench");
            try
            {
                inst.Initialise(0);
            }
            finally
            {
                foreach (var m in ((Fmu2Instance)inst).Messages) _out.WriteLine("FMU: " + m);
            }

            inst.Set(fmu.Description.Find(motor + ".voltage")!, 6.0);
            var zv = fmu.Description.Find("Kutu.z")!;
            var rv = fmu.Description.Find(motor + ".speed_rpm")!;
            using var direct = new ApiSession();
            Ok(direct, "world.load", "{\"world_json\":" + System.Text.Json.JsonSerializer.Serialize(json) + ",\"firmware\":false,\"seed\":3}");
            var (dz, drpm) = Direct(direct, motor, 6.0, 40, 0.01);
            double z = 0, rpm = 0;
            for (int k = 0; k < 40; k++)
            {
                inst.Step(0.01);
                z = inst.Get(zv);
                rpm = inst.Get(rv);
                Assert.Equal(dz[k], z);   // the native FMU runs the world as the engine does
                Assert.Equal(drpm[k], rpm);
            }

            _out.WriteLine($"FMU: z {z:F4} m, {rpm:F1} rpm");
            Assert.InRange(z, 0.0, 0.1);
            Assert.InRange(rpm, 150, 210);
        }

        /// <summary>
        /// [fmu-disa] The same world as an FMI 3.0 co-simulation FMU (the same runtime answers both), run through the FMI 3.0
        /// importer: its ports Float64, time its independent variable, every step the engine's own.
        /// </summary>
        [FmuRuntimeFact]
        public void AnExportedWorldRunsAsAnFmi3Fmu()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            string motor = Bench(s);
            var res = Ok(s, "world.export_fmu", "{\"path\":\"bench3.fmu\",\"fmi_version\":3,\"inputs\":[\"" + motor + ".voltage\"],\"outputs\":[\"Kutu.z\",\"" + motor + ".speed_rpm\"],\"step_s\":0.01,\"runtime\":\""
                + CircuitFmuTests.RuntimeDll.Replace("\\", "/") + "\"}");
            Assert.Equal(3, (int)res["fmi_version"]!);
            if (Environment.GetEnvironmentVariable("RW_FMU_SAVE3") is { Length: > 0 } save) File.Copy((string)res["path"]!, save, true);   // for an outside importer's check
            var fmu = FmuArchive.Open(File.ReadAllBytes((string)res["path"]!));
            Assert.Equal("3.0", fmu.Description.FmiVersion);
            string json;
            using (var zip = System.IO.Compression.ZipFile.OpenRead((string)res["path"]!))
            {
                Assert.NotNull(zip.GetEntry((OperatingSystem.IsWindows() ? "binaries/x86_64-windows/" : "binaries/x86_64-linux/") + (string)res["identifier"]! + (OperatingSystem.IsWindows() ? ".dll" : ".so")));
                using var reader = new StreamReader(zip.GetEntry("resources/world.json")!.Open());
                json = reader.ReadToEnd();
            }

            using var inst = FmuInstance.Open(fmu, "bench3");
            Assert.IsType<Fmu3Instance>(inst);
            inst.Initialise(0);
            inst.Set(fmu.Description.Find(motor + ".voltage")!, 6.0);
            var zv = fmu.Description.Find("Kutu.z")!;
            var rv = fmu.Description.Find(motor + ".speed_rpm")!;
            var time = fmu.Description.Find("time")!;
            using var direct = new ApiSession();
            Ok(direct, "world.load", "{\"world_json\":" + System.Text.Json.JsonSerializer.Serialize(json) + ",\"firmware\":false,\"seed\":3}");
            var (dz, drpm) = Direct(direct, motor, 6.0, 40, 0.01);
            for (int k = 0; k < 40; k++)
            {
                inst.Step(0.01);
                Assert.Equal(dz[k], inst.Get(zv));
                Assert.Equal(drpm[k], inst.Get(rv));
            }

            Assert.Equal(0.4, inst.Get(time), 9);
            _out.WriteLine($"FMI 3.0: z {inst.Get(zv):F4} m, {inst.Get(rv):F1} rpm at {inst.Get(time):F2} s");
        }

        /// <summary>
        /// Our FMU's binary carries its own .NET runtime, which cannot be unloaded: on Linux dlclose left its signal handlers
        /// pointing into unmapped code and the host crashed at a later garbage collection (CI, 17 December). Opened and let go
        /// twice, the host's threads then collect garbage and the process goes on.
        /// </summary>
        [FmuRuntimeFact]
        public void AWorldFmuLetGoLeavesItsHostWhole()
        {
            using var s = new ApiSession(new ApiHostOptions { Workspace = _dir });
            string motor = Bench(s);
            var res = Ok(s, "world.export_fmu", "{\"path\":\"letgo.fmu\",\"inputs\":[\"" + motor + ".voltage\"],\"outputs\":[\"Kutu.z\"],\"step_s\":0.01,\"runtime\":\""
                + CircuitFmuTests.RuntimeDll.Replace("\\", "/") + "\"}");
            var fmu = FmuArchive.Open(File.ReadAllBytes((string)res["path"]!));
            for (int round = 0; round < 2; round++)
            {
                using var inst = FmuInstance.Open(fmu, "letgo" + round);
                inst.Initialise(0);
                inst.Step(0.01);
            }

            long kept = 0;
            const int wanted = 20;
            bool done = false;   // two seconds or twenty collections, the later: on a busy computer two seconds gave six
            var workers = Enumerable.Range(0, 4).Select(_ => new System.Threading.Thread(() =>
            {
                while (!System.Threading.Volatile.Read(ref done))
                {
                    var junk = new byte[64 * 1024];
                    System.Threading.Interlocked.Add(ref kept, junk.Length);
                }
            })).ToArray();
            foreach (var w in workers) w.Start();
            int collections = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 2 || (collections < wanted && clock.Elapsed.TotalMinutes < 2))
            {
                GC.Collect(2, GCCollectionMode.Forced, true);
                collections++;
            }

            System.Threading.Volatile.Write(ref done, true);
            foreach (var w in workers) w.Join();
            _out.WriteLine($"{collections} collections, {kept / (1 << 20)} MB allocated after the FMU was let go");
            Assert.True(collections >= wanted);
        }
    }
}
