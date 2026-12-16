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
    /// every sample from there keeps where the pieces are. [canli-hasar] A part that bent is in pieces too, held together by its bends.
    /// </summary>
    public sealed class BreakTrack
    {
        /// <summary>A part in the same pieces from one break to the next.</summary>
        public sealed class Stage
        {
            public string ObjectId { get; set; } = string.Empty;

            /// <summary>Each piece's mesh, in its own frame (its origin the piece's middle).</summary>
            public List<MeshModel> Meshes { get; } = new List<MeshModel>();

            /// <summary>[canli-hasar] The bends that hold pieces together.</summary>
            public List<Bend> Bends { get; } = new List<Bend>();

            /// <summary>Something came off: there are more pieces than its bends hold together.</summary>
            public bool Parted => Meshes.Count > Bends.Count + 1;

            public List<double> Times { get; } = new List<double>();

            /// <summary>At each time, seven numbers a piece: x y z (m, world) and the quaternion x y z w.</summary>
            public List<float[]> Poses { get; } = new List<float[]>();
        }

        /// <summary>[canli-hasar] A bend between two pieces: its middle and axis in the frame of the one it stands on, and the outline of the cut round them.</summary>
        public sealed class Bend
        {
            public int On { get; set; }
            public int To { get; set; }
            public Vec3 At { get; set; }
            internal WorldPhysics.BendSkin Skin { get; set; } = null!;

            /// <summary>The metal between the two where they are now.</summary>
            internal (MeshModel Mesh, Vec3 Position, Quat Orientation) Between((Vec3 X, Quat Q) on, Quat to)
            {
                var turn = on.Q.Conjugate * to;
                double angle = 2 * Math.Atan2(turn.X * Skin.Axis.X + turn.Y * Skin.Axis.Y + turn.Z * Skin.Axis.Z, turn.W);
                if (angle > Math.PI) angle -= 2 * Math.PI;
                if (angle < -Math.PI) angle += 2 * Math.PI;
                return (Skin.At(angle), on.X + on.Q.Rotate(At), on.Q);
            }
        }

        public List<Stage> Stages { get; } = new List<Stage>();

        /// <summary>The broken parts as they are now.</summary>
        public void Add(double time, WorldPhysics physics)
        {
            foreach (string id in physics.PartedIds)
            {
                if (physics.PiecesOf(id) is not { } pieces) continue;
                var stage = Stages.LastOrDefault(s => string.Equals(s.ObjectId, id, StringComparison.OrdinalIgnoreCase));
                var bends = physics.Bends.Where(b => !b.Parted && string.Equals(b.ObjectId, id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (stage == null || stage.Meshes.Count != pieces.Count || stage.Bends.Count != bends.Count || pieces.Where((p, i) => !ReferenceEquals(stage.Meshes[i], p.Shown)).Any())
                {
                    stage = new Stage { ObjectId = id };
                    stage.Meshes.AddRange(pieces.Select(p => p.Shown));
                    int Of(SceneBody body) => Enumerable.Range(0, pieces.Count).First(i => ReferenceEquals(pieces[i].Body, body));
                    foreach (var b in bends)
                        stage.Bends.Add(new Bend { On = Of(b.Near), To = Of(b.Far), At = b.Near.Orientation.InverseRotate(b.Point - b.Near.Position), Skin = new WorldPhysics.BendSkin(b.Skin.NearHalf, b.Skin.FarHalf, b.Skin.Axis, b.Skin.Along, b.Skin.From, b.Skin.To, b.Skin.Turned) });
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

        /// <summary>When a part first broke (the sample it was seen in pieces at); null while it stayed whole, or only bent.</summary>
        public double? BrokeAt(string objectId) => First(objectId, s => s.Parted);

        /// <summary>[canli-hasar] When it was first no longer as it was drawn: bent, or broken.</summary>
        public double? ChangedAt(string objectId) => First(objectId, _ => true);

        private double? First(string objectId, Func<Stage, bool> which)
        {
            double? first = null;
            foreach (var s in Stages)
                if (string.Equals(s.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) && s.Times.Count > 0 && which(s) && !(first <= s.Times[0])) first = s.Times[0];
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
            foreach (var b in stage.Bends)
                list.Add(b.Between((list[b.On].Item2, list[b.On].Item3), list[b.To].Item3));
            return list;
        }

        private static void Write(BinaryWriter w, MeshModel m)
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

        private static MeshModel ReadMesh(BinaryReader r)
        {
            var mesh = new MeshModel();
            for (int i = r.ReadInt32(); i > 0; i--) mesh.Vertices.Add(new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            for (int i = r.ReadInt32(); i > 0; i--) mesh.Indices.Add(r.ReadInt32());
            return mesh;
        }

        internal void Write(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(Stages.Count);
            foreach (var stage in Stages)
            {
                w.Write(stage.ObjectId);
                w.Write(stage.Meshes.Count);
                foreach (var m in stage.Meshes) Write(w, m);

                w.Write(stage.Times.Count);
                for (int i = 0; i < stage.Times.Count; i++)
                {
                    w.Write(stage.Times[i]);
                    foreach (float v in stage.Poses[i]) w.Write(v);
                }
            }
        }

        /// <summary>[canli-hasar] The bends, beside the stages (an entry of their own: a recording made before them has none).</summary>
        internal void WriteBends(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            void Put(Vec3 v)
            {
                w.Write((float)v.X);
                w.Write((float)v.Y);
                w.Write((float)v.Z);
            }

            foreach (var stage in Stages)
            {
                w.Write(stage.Bends.Count);
                foreach (var b in stage.Bends)
                {
                    w.Write(b.On);
                    w.Write(b.To);
                    Put(b.At);
                    Put(b.Skin.Axis);
                    Put(b.Skin.Along);
                    w.Write(b.Skin.From);
                    w.Write(b.Skin.To);
                    w.Write(b.Skin.Turned.Length);
                    foreach (double t in b.Skin.Turned) w.Write((float)t);
                    Write(w, b.Skin.NearHalf);
                    Write(w, b.Skin.FarHalf);
                }
            }
        }

        internal void ReadBends(BinaryReader r)
        {
            Vec3 Take() => new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            foreach (var stage in Stages)
                for (int i = r.ReadInt32(); i > 0; i--)
                {
                    var b = new Bend { On = r.ReadInt32(), To = r.ReadInt32(), At = Take() };
                    var axis = Take().Normalized();
                    var along = Take().Normalized();
                    double from = r.ReadDouble(), to = r.ReadDouble();
                    var turned = new double[r.ReadInt32()];
                    for (int k = 0; k < turned.Length; k++) turned[k] = r.ReadSingle();
                    b.Skin = new WorldPhysics.BendSkin(ReadMesh(r), ReadMesh(r), axis, along, from, to, turned);
                    stage.Bends.Add(b);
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
                for (int m = 0; m < meshes; m++) stage.Meshes.Add(ReadMesh(r));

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
