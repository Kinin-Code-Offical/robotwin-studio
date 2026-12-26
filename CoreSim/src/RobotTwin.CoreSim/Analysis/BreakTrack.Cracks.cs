using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    // [catlak-kayit] The cracks that stopped in parts over a recording: a part's cracks as they stood from one blow to the next.
    public sealed partial class BreakTrack
    {
        /// <summary>A part's cracks from a moment on, until its next stage; none in it: they are gone.</summary>
        public sealed class CrackStage
        {
            public string ObjectId { get; set; } = string.Empty;
            public double From { get; set; }
            public List<Crack> Cracks { get; } = new List<Crack>();
        }

        /// <summary>One crack: where it shows (its body's frame, with the way out of the surface there), and where that body is.</summary>
        public sealed class Crack
        {
            public IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines { get; set; } = Array.Empty<(Vec3, Vec3, Vec3)>();
            public double Depth { get; set; }

            /// <summary>The broken part's piece it is in, by its place in the list of them; −1 in a whole part.</summary>
            public int Piece { get; set; } = -1;

            /// <summary>In a whole part: its body in the object's frame.</summary>
            public Vec3 At { get; set; }
            public Quat Turn { get; set; } = Quat.Identity;
        }

        public List<CrackStage> CrackStages { get; } = new List<CrackStage>();

        /// <summary>When a crack first stopped in a part; null for one that never had any.</summary>
        public double? CrackedAt(string objectId) => CrackStages.FirstOrDefault(s => string.Equals(s.ObjectId, objectId, StringComparison.OrdinalIgnoreCase))?.From;

        private CrackStage? CracksFrom(string objectId, double time) =>
            CrackStages.LastOrDefault(s => s.From <= time && string.Equals(s.ObjectId, objectId, StringComparison.OrdinalIgnoreCase));

        private void AddCracks(double time, WorldPhysics physics)
        {
            foreach (string id in physics.CrackedIds.Concat(CrackStages.Select(s => s.ObjectId)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                var pieces = physics.PiecesOf(id);
                var now = new List<Crack>();
                foreach (var c in physics.StoppedCracks)
                {
                    if (!string.Equals(c.ObjectId, id, StringComparison.OrdinalIgnoreCase)) continue;
                    int piece = -1;
                    for (int i = 0; pieces != null && i < pieces.Count && piece < 0; i++)
                        if (ReferenceEquals(pieces[i].Body, c.In)) piece = i;
                    var one = new Crack { Lines = c.Lines, Depth = c.Depth, Piece = piece };
                    if (piece < 0)
                    {
                        if (physics.PoseOf(id) is not { } pose) continue;
                        var back = pose.Orientation.Conjugate;
                        (one.At, one.Turn) = (back.Rotate(c.In.Position - pose.Position), (back * c.In.Orientation).Normalized());
                    }

                    now.Add(one);
                }

                var last = CracksFrom(id, double.PositiveInfinity);
                if (last == null ? now.Count == 0 : last.Cracks.Count == now.Count && last.Cracks.Zip(now, (a, b) => ReferenceEquals(a.Lines, b.Lines) && a.Piece == b.Piece).All(x => x)) continue;
                var stage = new CrackStage { ObjectId = id, From = time };
                stage.Cracks.AddRange(now);
                CrackStages.Add(stage);
            }
        }

        /// <summary>A part's cracks at a moment (world), the part itself standing at <paramref name="pose"/>; null while it has none.</summary>
        public List<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksAt(string objectId, double time, (Vec3 Position, Quat Orientation) pose)
        {
            if (CracksFrom(objectId, time) is not { Cracks: { Count: > 0 } cracks }) return null;
            var pieces = cracks.Any(c => c.Piece >= 0) ? At(objectId, time) : null;
            var list = new List<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>();
            foreach (var c in cracks)
            {
                if (c.Piece < 0) list.Add((c.Lines, c.Depth, pose.Position + pose.Orientation.Rotate(c.At), (pose.Orientation * c.Turn).Normalized()));
                else if (pieces != null && c.Piece < pieces.Count) list.Add((c.Lines, c.Depth, pieces[c.Piece].Position, pieces[c.Piece].Orientation));
            }

            return list.Count > 0 ? list : null;
        }

        internal void WriteCracks(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            void Put(Vec3 v)
            {
                w.Write((float)v.X);
                w.Write((float)v.Y);
                w.Write((float)v.Z);
            }

            w.Write(CrackStages.Count);
            foreach (var stage in CrackStages)
            {
                w.Write(stage.ObjectId);
                w.Write(stage.From);
                w.Write(stage.Cracks.Count);
                foreach (var c in stage.Cracks)
                {
                    w.Write(c.Depth);
                    w.Write(c.Piece);
                    Put(c.At);
                    Put(new Vec3(c.Turn.X, c.Turn.Y, c.Turn.Z));
                    w.Write((float)c.Turn.W);
                    w.Write(c.Lines.Count);
                    foreach (var (from, to, way) in c.Lines)
                    {
                        Put(from);
                        Put(to);
                        Put(way);
                    }
                }
            }
        }

        internal void ReadCracks(BinaryReader r)
        {
            Vec3 Take() => new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int stages = r.ReadInt32(); stages > 0; stages--)
            {
                var stage = new CrackStage { ObjectId = r.ReadString(), From = r.ReadDouble() };
                for (int cracks = r.ReadInt32(); cracks > 0; cracks--)
                {
                    var c = new Crack { Depth = r.ReadDouble(), Piece = r.ReadInt32(), At = Take() };
                    var turn = Take();
                    c.Turn = new Quat(r.ReadSingle(), turn.X, turn.Y, turn.Z).Normalized();
                    var lines = new List<(Vec3, Vec3, Vec3)>();
                    for (int k = r.ReadInt32(); k > 0; k--) lines.Add((Take(), Take(), Take()));
                    c.Lines = lines;
                    stage.Cracks.Add(c);
                }

                CrackStages.Add(stage);
            }
        }
    }
}
