using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[d10-7] What a repair did, and what it could not mend.</summary>
    public sealed class MeshRepairReport
    {
        public int Welded { get; internal set; }
        public int Degenerate { get; internal set; }
        public int Duplicates { get; internal set; }
        public int TJunctions { get; internal set; }
        public int HolesFilled { get; internal set; }
        public int Flipped { get; internal set; }

        /// <summary>Open edges left (holes too large or too twisted to fill), and edges shared by more than two faces.</summary>
        public int OpenEdges { get; internal set; }

        public int NonManifoldEdges { get; internal set; }

        public bool Changed => Welded + Degenerate + Duplicates + TJunctions + HolesFilled + Flipped > 0;

        public bool Closed => OpenEdges == 0 && NonManifoldEdges == 0;

        /// <summary>One line for the status bar: what was mended, then what is left ("" when nothing was wrong); each piece through <paramref name="tr"/> (the app's translation).</summary>
        public string Summary(Func<string, string>? tr = null)
        {
            string T(string x) => tr?.Invoke(x) ?? x;
            var done = new List<string>();
            if (Welded > 0) done.Add(T($"{Welded} kopya köşe birleştirildi"));
            if (Degenerate > 0) done.Add(T($"{Degenerate} sıfır alanlı yüz silindi"));
            if (Duplicates > 0) done.Add(T($"{Duplicates} çift yüz silindi"));
            if (TJunctions > 0) done.Add(T($"{TJunctions} T-bağlantı onarıldı"));
            if (HolesFilled > 0) done.Add(T($"{HolesFilled} delik dolduruldu"));
            if (Flipped > 0) done.Add(T($"{Flipped} ters yüz çevrildi"));
            string left = OpenEdges > 0 || NonManifoldEdges > 0
                ? T($"kalan: {OpenEdges} açık kenar, {NonManifoldEdges} çok yüzlü kenar (kapalı katı değil)")
                : string.Empty;
            if (done.Count == 0) return left;
            return T("Ağ onarıldı:") + " " + string.Join(", ", done) + (left.Length > 0 ? "; " + left : string.Empty);
        }
    }

    /// <summary>
    /// [d10-7] An imported mesh made whole, as a slicer or a CAD import mends one: coincident vertices welded, faces of no
    /// area and faces given twice dropped, T-junctions split, holes up to a size filled (a fan from their middle, so a
    /// hole that is not flat closes too), and every face turned the same way, outwards. What it cannot mend (a hole too
    /// large, an edge three faces share) is counted, not hidden.
    /// </summary>
    public static class MeshRepair
    {
        /// <summary>The largest hole filled, in edges around it: a gap left by a few missing triangles, not an opening the part has.</summary>
        public const int MaxHoleEdges = 64;

        public static MeshRepairReport Repair(PolyMesh m, double tolerance, int maxHoleEdges = MaxHoleEdges)
        {
            var r = new MeshRepairReport();
            int faceCount = m.Faces.Count;
            r.Welded = m.Weld(tolerance);
            r.Degenerate = faceCount - m.Faces.Count;   // a face whose corners the weld made one is gone with it
            r.Degenerate += m.RemoveDegenerateFaces(tolerance * tolerance * 1e-3);
            r.Duplicates = RemoveDuplicateFaces(m);
            r.TJunctions = m.FixTJunctions(tolerance);
            r.HolesFilled = FillHoles(m, maxHoleEdges);
            r.Flipped = MeshEdit.RecalculateNormals(m);
            m.RemoveUnusedVertices();
            foreach (var faces in m.EdgeFaces().Values)
            {
                if (faces.Count == 1) r.OpenEdges++;
                else if (faces.Count > 2) r.NonManifoldEdges++;
            }

            return r;
        }

        /// <summary>Drops a face whose corners another face already has (either way round). Returns how many went.</summary>
        public static int RemoveDuplicateFaces(PolyMesh m)
        {
            var seen = new HashSet<string>();
            var keep = new List<int[]>();
            int dropped = 0;
            foreach (var f in m.Faces)
            {
                string key = string.Join(",", f.OrderBy(i => i));
                if (seen.Add(key)) keep.Add(f);
                else dropped++;
            }

            if (dropped == 0) return 0;
            m.Faces.Clear();
            m.Faces.AddRange(keep);
            return dropped;
        }

        /// <summary>
        /// [ortak-kenar] Drops the faces that lie on each other back to back, both of them: where the corners of a sliver were made one its two sides are left
        /// so, a fin with nothing in it, and one of them gone alone opens the body it stands on. Returns how many went.
        /// </summary>
        public static int RemoveFins(PolyMesh m)
        {
            var at = new Dictionary<string, List<int>>();
            var gone = new HashSet<int>();
            for (int f = 0; f < m.Faces.Count; f++)
            {
                string key = string.Join(",", m.Faces[f].OrderBy(i => i));
                if (!at.TryGetValue(key, out var same)) at[key] = same = new List<int>();
                int back = same.FindIndex(g => BackToBack(m.Faces[g], m.Faces[f]));
                if (back < 0)
                {
                    same.Add(f);
                    continue;
                }

                gone.Add(f);
                gone.Add(same[back]);
                same.RemoveAt(back);
            }

            if (gone.Count == 0) return 0;
            var keep = m.Faces.Where((_, f) => !gone.Contains(f)).ToList();
            m.Faces.Clear();
            m.Faces.AddRange(keep);
            return gone.Count;
        }

        /// <summary>The same corners, walked the other way.</summary>
        private static bool BackToBack(int[] a, int[] b)
        {
            int n = a.Length, from = Array.IndexOf(b, a[0]);
            if (b.Length != n || from < 0) return false;
            for (int i = 0; i < n; i++)
                if (b[(from - i + n) % n] != a[i]) return false;
            return true;
        }

        /// <summary>
        /// Closes each hole (a loop of edges with a face on one side only) of at most <paramref name="maxEdges"/> edges: a
        /// triangle fan from its middle, wound against the faces around it so the fill faces the same way.
        /// </summary>
        public static int FillHoles(PolyMesh m, int maxEdges = MaxHoleEdges)
        {
            // each open edge as its face walks it (a → b): the hole's loop runs the other way, b → a
            var next = new Dictionary<int, List<int>>();
            int open = 0;
            var edgeFaces = m.EdgeFaces();
            foreach (var f in m.Faces)
                for (int i = 0; i < f.Length; i++)
                {
                    int a = f[i], b = f[(i + 1) % f.Length];
                    if (a == b || edgeFaces[PolyMesh.EdgeKey(a, b)].Count != 1) continue;
                    if (!next.TryGetValue(b, out var list)) next[b] = list = new List<int>();
                    list.Add(a);
                    open++;
                }

            if (open == 0) return 0;
            int filled = 0;
            var used = new HashSet<(int, int)>();
            foreach (int start in next.Keys.ToList())
            {
                foreach (int first in next[start].ToList())
                {
                    if (used.Contains((start, first))) continue;
                    var loop = new List<int> { start };
                    int at = first;
                    used.Add((start, first));
                    bool closed = false;
                    while (loop.Count <= maxEdges)
                    {
                        if (at == start)
                        {
                            closed = true;
                            break;
                        }

                        loop.Add(at);
                        if (!next.TryGetValue(at, out var outs)) break;
                        int pick = outs.FirstOrDefault(n => !used.Contains((at, n)));
                        if (outs.All(n => used.Contains((at, n)))) break;
                        used.Add((at, pick));
                        at = pick;
                    }

                    if (!closed || loop.Count < 3) continue;
                    if (loop.Count == 3)
                    {
                        m.AddFace(loop[0], loop[1], loop[2]);
                    }
                    else
                    {
                        var c = new Vec3(loop.Average(i => m.Vertices[i].X), loop.Average(i => m.Vertices[i].Y), loop.Average(i => m.Vertices[i].Z));
                        int mid = m.AddVertex(c);
                        for (int i = 0; i < loop.Count; i++) m.AddFace(loop[i], loop[(i + 1) % loop.Count], mid);
                    }

                    filled++;
                }
            }

            return filled;
        }
    }
}
