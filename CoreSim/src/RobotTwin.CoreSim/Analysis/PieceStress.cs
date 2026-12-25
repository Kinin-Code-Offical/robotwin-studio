using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [parca-gerilme] The stress in a part once it has broken or bent: in each piece that came off on its own shape, and in what its bends still hold
    /// together as the one bent solid it is, under what touches it, what holds it, its weight and how it moves. The whole part's own result ends where the
    /// part did.
    /// </summary>
    public sealed class PieceStress
    {
        public string ObjectId { get; set; } = string.Empty;

        /// <summary>The pieces it is of, by their numbers in the run (<see cref="BreakTrack.Stage.Numbers"/>): one, or those its bends hold together.</summary>
        public int[] Numbers { get; set; } = Array.Empty<int>();

        /// <summary>Which of them each node is on; empty when there is one.</summary>
        public byte[] NodeOf { get; set; } = Array.Empty<byte>();

        /// <summary>Its nodes each in its piece's own frame (the piece's middle the origin), straight where a bend curves it.</summary>
        public StressResult Stress { get; set; } = null!;

        /// <summary>What is to be drawn of a part in pieces: a solved solid with where each of its nodes is (a node's number, its place in its piece), or a piece that was not solved.</summary>
        public sealed class Part
        {
            public StressResult? Stress { get; internal set; }
            public int[] Numbers { get; internal set; } = Array.Empty<int>();
            public Func<int, Vec3, Vec3> Place { get; internal set; } = (_, v) => v;

            /// <summary>The surface in the world, for one that was not solved.</summary>
            public MeshModel? Drawn { get; internal set; }
        }

        /// <summary>A broken or bent part at a moment; null while it is whole or when the recording solved none of it.</summary>
        public static List<Part>? At(AnalysisResult r, string objectId, double time)
        {
            if (r.PieceStress.Count == 0 || r.Breaks?.PiecesAt(objectId, time) is not { } pieces) return null;
            var by = pieces.ToDictionary(p => p.Number);
            var list = new List<Part>();
            foreach (var x in r.PieceStress)
            {
                if (!string.Equals(x.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) || !x.Numbers.All(by.ContainsKey)) continue;
                var places = x.Numbers.Select(n => by[n].Place).ToArray();
                var of = x.NodeOf;
                list.Add(new Part { Stress = x.Stress, Numbers = x.Numbers, Place = (n, v) => places[n < of.Length ? of[n] : 0](v) });
                foreach (int n in x.Numbers) by.Remove(n);
            }

            list.AddRange(by.Values.Select(p => new Part { Numbers = new[] { p.Number }, Drawn = p.Drawn }));
            return list;
        }

        /// <summary>
        /// The pieces a part's bends hold together as the one solid they are at the end of the recording's loads on them: its surface, its loads, and what
        /// takes a point of it back to its piece. In the frame of the first piece.
        /// </summary>
        internal static (MeshModel Surface, List<LoadSample> Loads, Func<Vec3, (int Piece, Vec3 At)> Back)? Held(BreakTrack track, PieceRecord of)
        {
            if (track.PiecesAt(of.ObjectId, of.Loads[of.Loads.Count - 1][0].Time + 1e-9) is not { } all) return null;
            var pieces = of.Pieces.Select(p => all.Find(x => x.Number == p.Number)).ToArray();
            if (pieces.Any(p => p.Place == null)) return null;
            var (x0, q0) = (pieces[0].X, pieces[0].Q);
            Vec3 In(Vec3 world) => q0.InverseRotate(world - x0);

            const double mm = 1000;
            var surface = new MeshModel();
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = PolyMesh.FromMeshModel(of.Pieces[i].Mesh, mm, 1e-4);
                foreach (var (skin, at, on) in pieces[i].Bends)
                {
                    // its side of the bend in slices, and open where the other side goes on
                    double from = on ? skin.From : 0, to = on ? 0 : skin.To, step = (skin.To - skin.From) / WorldPhysics.BendSkin.Steps;
                    for (double s = from + step; s < to - step / 2; s += step) MeshCut.Bisect(p, (at + skin.Along * s) * mm, skin.Along, null, BisectMode.Cut, false);
                    p.Faces.RemoveAll(f => f.All(v => Math.Abs((p.Vertices[v] / mm - at).Dot(skin.Along)) < 1e-6));
                }

                var m = p.ToMeshModel(1 / mm);
                int first = surface.Vertices.Count;
                foreach (var v in m.Vertices) surface.Vertices.Add(In(pieces[i].Place(v)));
                foreach (int k in m.Indices) surface.Indices.Add(first + k);
            }

            var loads = new List<LoadSample>();
            foreach (var moment in of.Loads)
            {
                var one = new LoadSample { Time = moment[0].Time, Gravity = moment[0].Gravity, Omega = moment[0].Omega, Mass = moment.Sum(m => m.Mass), Fixed = moment.Any(m => m.Fixed) };
                for (int i = 0; i < moment.Length; i++)
                {
                    var turn = (q0.Conjugate * pieces[i].Q).Normalized();
                    int touches = one.Touches.Count;
                    foreach (var (p, f, kind) in moment[i].Loads) one.Loads.Add((In(pieces[i].Place(p)), turn.Rotate(f), kind));
                    foreach (short t in moment[i].TouchOf) one.TouchOf.Add((short)(t > 0 ? t + touches : t < 0 ? t - touches : 0));
                    foreach (var n in moment[i].Touches) one.Touches.Add(turn.Rotate(n));
                }

                loads.Add(one);
            }

            (int, Vec3) Back(Vec3 v)
            {
                var world = x0 + q0.Rotate(v);
                (int, Vec3) best = (0, v);
                double least = double.PositiveInfinity;
                for (int i = 0; i < pieces.Length; i++)
                {
                    var (at, past) = pieces[i].Back(world);
                    if (past < least) (best, least) = ((i, at), past);
                }

                return best;
            }

            return (surface, loads, Back);
        }
    }

    /// <summary>[parca-gerilme] What a recording gathers of a piece, or of those a part's bends hold together, for its stress: at each moment each one's loads, but for what they pass each other.</summary>
    internal sealed class PieceRecord
    {
        public string ObjectId = string.Empty;
        public (int Number, MeshModel Mesh)[] Pieces = Array.Empty<(int, MeshModel)>();
        public double Mass;
        public WeakPlanes? Weak;   // [katman-dayanimi] the part's own
        public readonly List<LoadSample[]> Loads = new List<LoadSample[]>();
    }
}
