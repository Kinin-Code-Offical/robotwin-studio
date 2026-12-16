using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [canli-kirilma] The parts that broke over a recording, for the replay: each break opens a stage with its pieces' meshes, and
    /// every sample from there keeps where the pieces are.
    /// </summary>
    public sealed class BreakTrack
    {
        /// <summary>A part in the same pieces from one break to the next.</summary>
        public sealed class Stage
        {
            public string ObjectId { get; set; } = string.Empty;

            /// <summary>Each piece's mesh, in its own frame (its origin the piece's middle).</summary>
            public List<MeshModel> Meshes { get; } = new List<MeshModel>();

            public List<double> Times { get; } = new List<double>();

            /// <summary>At each time, seven numbers a piece: x y z (m, world) and the quaternion x y z w.</summary>
            public List<float[]> Poses { get; } = new List<float[]>();
        }

        public List<Stage> Stages { get; } = new List<Stage>();

        /// <summary>The broken parts as they are now.</summary>
        public void Add(double time, WorldPhysics physics)
        {
            if (physics.Breaks.Count == 0) return;
            foreach (string id in physics.Breaks.Select(b => b.ObjectId).Distinct())
            {
                if (physics.PiecesOf(id) is not { } pieces) continue;
                var stage = Stages.LastOrDefault(s => string.Equals(s.ObjectId, id, StringComparison.OrdinalIgnoreCase));
                if (stage == null || stage.Meshes.Count != pieces.Count || pieces.Where((p, i) => !ReferenceEquals(stage.Meshes[i], p.Mesh)).Any())
                {
                    stage = new Stage { ObjectId = id };
                    stage.Meshes.AddRange(pieces.Select(p => p.Mesh));
                    Stages.Add(stage);
                }

                var at = new float[pieces.Count * 7];
                for (int i = 0; i < pieces.Count; i++)
                {
                    var (x, q) = (pieces[i].Body.Position, pieces[i].Body.Orientation);
                    new[] { (float)x.X, (float)x.Y, (float)x.Z, (float)q.X, (float)q.Y, (float)q.Z, (float)q.W }.CopyTo(at, i * 7);
                }

                stage.Times.Add(time);
                stage.Poses.Add(at);
            }
        }

        /// <summary>When a part first broke (the sample it was seen in pieces at); null while it stayed whole.</summary>
        public double? BrokeAt(string objectId)
        {
            double? first = null;
            foreach (var s in Stages)
                if (string.Equals(s.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) && s.Times.Count > 0 && !(first <= s.Times[0])) first = s.Times[0];
            return first;
        }

        /// <summary>A part's pieces at a moment (world), between the samples on either side of it; null while it is whole.</summary>
        public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? At(string objectId, double time)
        {
            Stage? stage = null;
            foreach (var s in Stages)
                if (string.Equals(s.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) && s.Times.Count > 0 && s.Times[0] <= time) stage = s;
            if (stage == null) return null;
            int f = stage.Times.BinarySearch(time);
            if (f < 0) f = ~f - 1;
            f = Math.Max(0, f);
            var at = stage.Poses[f];
            // [video-olay] a slow picture falls between two samples: moved on evenly, turned the shorter way
            double part = f + 1 < stage.Times.Count ? (time - stage.Times[f]) / (stage.Times[f + 1] - stage.Times[f]) : 0;
            if (part > 1e-6 && part < 1)
            {
                var next = stage.Poses[f + 1];
                var between = new float[at.Length];
                for (int i = 0; i < at.Length; i += 7)
                {
                    double same = 0;
                    for (int k = 3; k < 7; k++) same += at[i + k] * next[i + k];
                    for (int k = 0; k < 7; k++) between[i + k] = (float)(at[i + k] + part * ((k > 2 && same < 0 ? -next[i + k] : next[i + k]) - at[i + k]));
                }

                at = between;
            }

            var list = new List<(MeshModel, Vec3, Quat)>(stage.Meshes.Count);
            for (int i = 0; i < stage.Meshes.Count; i++)
                list.Add((stage.Meshes[i], new Vec3(at[i * 7], at[i * 7 + 1], at[i * 7 + 2]), new Quat(at[i * 7 + 6], at[i * 7 + 3], at[i * 7 + 4], at[i * 7 + 5]).Normalized()));
            return list;
        }

        internal void Write(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(Stages.Count);
            foreach (var stage in Stages)
            {
                w.Write(stage.ObjectId);
                w.Write(stage.Meshes.Count);
                foreach (var m in stage.Meshes)
                {
                    w.Write(m.Vertices.Count);
                    foreach (var v in m.Vertices)
                    {
                        w.Write((float)v.X);
                        w.Write((float)v.Y);
                        w.Write((float)v.Z);
                    }

                    w.Write(m.Indices.Count);
                    foreach (int i in m.Indices) w.Write(i);
                }

                w.Write(stage.Times.Count);
                for (int i = 0; i < stage.Times.Count; i++)
                {
                    w.Write(stage.Times[i]);
                    foreach (float v in stage.Poses[i]) w.Write(v);
                }
            }
        }

        internal static BreakTrack Read(BinaryReader r)
        {
            var track = new BreakTrack();
            int stages = r.ReadInt32();
            for (int k = 0; k < stages; k++)
            {
                var stage = new Stage { ObjectId = r.ReadString() };
                int meshes = r.ReadInt32();
                for (int m = 0; m < meshes; m++)
                {
                    var mesh = new MeshModel();
                    for (int i = r.ReadInt32(); i > 0; i--) mesh.Vertices.Add(new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    for (int i = r.ReadInt32(); i > 0; i--) mesh.Indices.Add(r.ReadInt32());
                    stage.Meshes.Add(mesh);
                }

                int samples = r.ReadInt32();
                for (int i = 0; i < samples; i++)
                {
                    stage.Times.Add(r.ReadDouble());
                    var at = new float[meshes * 7];
                    for (int v = 0; v < at.Length; v++) at[v] = r.ReadSingle();
                    stage.Poses.Add(at);
                }

                track.Stages.Add(stage);
            }

            return track;
        }
    }
}
