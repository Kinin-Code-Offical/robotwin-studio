using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Compute;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [gpu-toplu-deney] Many runs of a world of boxes at once (docs/gelistirici/tasarim/test-api-0.14-kalan.md, 6): the boxes and
    /// how each run's start differs (seeded), stepped together on the GPU when there is one (Compute/BatchRigid.cs), else across
    /// the CPU's cores; the answer is where the boxes end up across the runs, every run's end if asked, and how fast it went.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddGpuBatchMethods()
        {
            Add("experiment.gpu_batch", "{boxes: [{name?, size [x,y,z] m, mass kg, friction?=0.5, fixed?=false, position [x,y,z] m, turn? [w,x,y,z], velocity? [x,y,z] m/s, spin? [x,y,z] rad/s}], runs=1000 (≤ 1 000 000), seconds | steps, step?=1/60 s, substeps?=8, passes: integer = 4, gravity?=9.80665, vary?: {position_m (σ), velocity_m_s (σ), turn_deg (σ, about a random axis), friction (± share)}, seed?=1, device?: auto|cpu|gpu, ends?=false (every run's end, ≤ 20000 runs)} → {device, runs, steps, seconds, runs_per_s, boxes: [{name, mean [x,y,z], spread [x,y,z], lowest, highest, moving}], ends?: [[[x,y,z,qw,qx,qy,qz]…]…]}", GpuBatch);
        }

        private static double Normal(Random r)
        {
            double u = 1 - r.NextDouble(), v = r.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
        }

        private JsonNode GpuBatch(JsonObject? p)
        {
            if (!(J.Get(p, "boxes") is JsonArray list) || list.Count == 0) throw ApiException.BadParam("boxes", "at least one box: {size, mass, position}");
            var world = new BatchRigid
            {
                Step = J.Num(p, "step", 1e-5, 0.1) ?? 1.0 / 60, Substeps = J.Int(p, "substeps") ?? 8, Iterations = J.Int(p, "passes") ?? 4,
                Gravity = J.Num(p, "gravity", -1000, 1000) ?? 9.80665,
            };
            var bases = new List<BatchState>();
            for (int i = 0; i < list.Count; i++)
            {
                string at = "boxes[" + i + "]";
                if (!(list[i] is JsonObject b)) throw ApiException.BadParam(at, "{size, mass, position}");
                var size = Point(b, "size") ?? throw ApiException.BadParam(at + ".size", "[x, y, z] m");
                var pos = Point(b, "position") ?? throw ApiException.BadParam(at + ".position", "[x, y, z] m");
                bool isFixed = J.Bool(b, "fixed", false);
                double mass = J.Num(b, "mass", 1e-9, 1e9) ?? (isFixed ? 1 : throw ApiException.BadParam(at + ".mass", "kg, above 0"));
                double mu = J.Num(b, "friction", 0, 10) ?? 0.5;
                world.Boxes.Add(new BatchBox { Name = J.Str(b, "name") ?? "box" + i, SizeX = size.X, SizeY = size.Y, SizeZ = size.Z, Mass = mass, Friction = mu, Fixed = isFixed });
                var s = BatchState.At(pos.X, pos.Y, pos.Z, mu);
                if (J.Get(b, "turn") is JsonArray q)
                {
                    if (q.Count != 4 || !q.All(x => x is JsonValue jv && jv.TryGetValue(out double _))) throw ApiException.BadParam(at + ".turn", "a quaternion [w, x, y, z]");
                    double w = (double)q[0]!, x = (double)q[1]!, y = (double)q[2]!, z = (double)q[3]!, n = Math.Sqrt(w * w + x * x + y * y + z * z);
                    if (!(n > 0)) throw ApiException.BadParam(at + ".turn", "a quaternion that is not zero");
                    (s.Qw, s.Qx, s.Qy, s.Qz) = ((float)(w / n), (float)(x / n), (float)(y / n), (float)(z / n));
                }

                if (Point(b, "velocity") is { } v) (s.Vx, s.Vy, s.Vz) = ((float)v.X, (float)v.Y, (float)v.Z);
                if (Point(b, "spin") is { } sp) (s.Wx, s.Wy, s.Wz) = ((float)sp.X, (float)sp.Y, (float)sp.Z);
                bases.Add(s);
            }

            int runs = J.Int(p, "runs") ?? 1000;
            int steps = J.Int(p, "steps", 1, 10_000_000) ?? (J.Num(p, "seconds", 1e-6, 1e5) is { } sec ? (int)Math.Ceiling(sec / world.Step) : throw ApiException.BadParam("seconds", "how long each run is (seconds, or steps)"));
            var faults = world.Faults(runs, steps);
            if (faults.Length > 0) throw ApiException.BadParam("boxes", faults[0]);

            // each run's start: the boxes' own, varied by the seeded scatter
            var vary = J.Get(p, "vary") as JsonObject;
            double sPos = J.Num(vary, "position_m", 0, 100) ?? 0, sVel = J.Num(vary, "velocity_m_s", 0, 1000) ?? 0, sTurn = (J.Num(vary, "turn_deg", 0, 360) ?? 0) * Math.PI / 180,
                sMu = J.Num(vary, "friction", 0, 1) ?? 0;
            var rng = new Random(J.Int(p, "seed") ?? 1);
            int nb = bases.Count;
            var start = new BatchState[runs * nb];
            for (int r = 0; r < runs; r++)
            for (int i = 0; i < nb; i++)
            {
                var s = bases[i];
                if (!world.Boxes[i].Fixed)
                {
                    s.Px += (float)(sPos * Normal(rng));
                    s.Py += (float)(sPos * Normal(rng));
                    s.Pz += (float)(sPos * Normal(rng));
                    s.Vx += (float)(sVel * Normal(rng));
                    s.Vy += (float)(sVel * Normal(rng));
                    s.Vz += (float)(sVel * Normal(rng));
                    if (sTurn > 0)
                    {
                        // a turn by a normal angle about a random axis, before the box's own
                        var axis = new Vec3(Normal(rng), Normal(rng), Normal(rng));
                        if (axis.Length < 1e-12) axis = Vec3.UnitZ;
                        axis = axis.Normalized();
                        double a = sTurn * Normal(rng) / 2, c = Math.Cos(a), sn = Math.Sin(a);
                        double tw = c, tx = sn * axis.X, ty = sn * axis.Y, tz = sn * axis.Z;
                        double w = tw * s.Qw - tx * s.Qx - ty * s.Qy - tz * s.Qz, x = tw * s.Qx + tx * s.Qw + ty * s.Qz - tz * s.Qy;
                        double y = tw * s.Qy - tx * s.Qz + ty * s.Qw + tz * s.Qx, z = tw * s.Qz + tx * s.Qy - ty * s.Qx + tz * s.Qw;
                        (s.Qw, s.Qx, s.Qy, s.Qz) = ((float)w, (float)x, (float)y, (float)z);
                    }

                    if (sMu > 0) s.Mu = (float)Math.Max(0, s.Mu * (1 + sMu * (2 * rng.NextDouble() - 1)));
                }

                start[r * nb + i] = s;
            }

            var preference = J.Str(p, "device") switch
            {
                null or "auto" => (ComputeDevice?)null,
                "cpu" => ComputeDevice.Cpu,
                "gpu" => ComputeDevice.Gpu,
                _ => throw ApiException.BadParam("device", "one of auto | cpu | gpu")
            };
            BatchResult res;
            using (var device = GpuCompute.Open(preference))
            {
                if (device == null && preference == ComputeDevice.Gpu) throw ApiException.BadParam("device", "no GPU: " + GpuCompute.LastProblem);
                try
                {
                    res = world.Run(start, runs, steps, device);
                }
                catch (GpuException ex) when (preference != ComputeDevice.Gpu)
                {
                    res = world.RunCpu(start, runs, steps);   // the GPU failed: the CPU answers the same
                    res.Device = "cpu (the GPU failed: " + Told.Of(ex).English + ")";
                }
            }

            var boxes = new JsonArray();
            for (int i = 0; i < nb; i++)
            {
                double[] mean = new double[3], sq = new double[3];
                double low = double.MaxValue, high = double.MinValue;
                int moving = 0;
                for (int r = 0; r < runs; r++)
                {
                    var s = res.At(r, i);
                    mean[0] += s.Px;
                    mean[1] += s.Py;
                    mean[2] += s.Pz;
                    sq[0] += (double)s.Px * s.Px;
                    sq[1] += (double)s.Py * s.Py;
                    sq[2] += (double)s.Pz * s.Pz;
                    low = Math.Min(low, s.Pz);
                    high = Math.Max(high, s.Pz);
                    if (Math.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy + s.Vz * s.Vz) > 0.01) moving++;
                }

                for (int k = 0; k < 3; k++)
                {
                    mean[k] /= runs;
                    sq[k] = Math.Sqrt(Math.Max(0, sq[k] / runs - mean[k] * mean[k]));
                }

                boxes.Add(new JsonObject
                {
                    ["name"] = world.Boxes[i].Name, ["mean"] = J.Arr(mean), ["spread"] = J.Arr(sq), ["lowest"] = J.N(low), ["highest"] = J.N(high),
                    ["moving"] = moving   // runs it ends faster than 1 cm/s in
                });
            }

            var answer = new JsonObject
            {
                ["device"] = res.Device, ["runs"] = runs, ["steps"] = steps, ["seconds"] = J.N(res.Seconds), ["runs_per_s"] = J.N(res.RunsPerSecond), ["boxes"] = boxes
            };
            if (J.Bool(p, "ends", false))
            {
                if (runs > 20000) throw ApiException.BadParam("ends", "every run's end for 20000 runs at most");
                var ends = new JsonArray();
                for (int r = 0; r < runs; r++)
                    ends.Add(new JsonArray(Enumerable.Range(0, nb).Select(i =>
                    {
                        var s = res.At(r, i);
                        return (JsonNode)J.Arr(new double[] { s.Px, s.Py, s.Pz, s.Qw, s.Qx, s.Qy, s.Qz });
                    }).ToArray()));
                answer["ends"] = ends;
            }

            return answer;
        }
    }
}
