using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kapali-ag] The convex pieces of a closed model, kept on disk between runs: a car's eleven closed body panels took 40 s
    /// to cut into pieces each time its world opened, and the same pieces come back from the file in milliseconds. A file is
    /// named by the mesh's every coordinate and index, the cut's settings and the cutting's version
    /// (<see cref="CutVersion"/>), and holds the pieces' points bit for bit. [kesim-surumu] It was named by the build: every
    /// update of the app cut every model afresh, 40 s for that car's panels each time, though the cutting had not changed.
    /// </summary>
    public static partial class ConvexDecomposition
    {
        /// <summary>Where found pieces are kept (%LOCALAPPDATA%/RobotWin/collision); null: in memory only.</summary>
        public static string? DiskCacheRoot { get; set; } = DefaultDiskRoot();

        /// <summary>Most files kept; past it the oldest half goes.</summary>
        private const int DiskFiles = 4000;

        /// <summary>
        /// [kesim-surumu] The cutting's version, part of every kept file's name: raise it with any change that can alter the
        /// pieces a mesh is cut into, so pieces an older cutting found are never met. ConcaveCollisionTests pins the pieces
        /// of three shapes to this number; a change of the cutting that forgets it fails there.
        /// </summary>
        internal const int CutVersion = 2;

        private static readonly string FilePrefix = "k" + CutVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-";

        private static string? DefaultDiskRoot()
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "RobotWin", "collision");
            }
            catch (Exception e) when (e is PlatformNotSupportedException || e is InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>The file a mesh's pieces are kept in, or null without a cache folder.</summary>
        private static string? DiskPath(MeshModel mesh, double tolerance, int maxPieces)
        {
            string? root = DiskCacheRoot;
            if (string.IsNullOrEmpty(root)) return null;
            var bytes = new byte[8 * (3 + 3 * mesh.Vertices.Count + mesh.Indices.Count)];
            int at = 0;
            void Put(long x)
            {
                for (int k = 0; k < 8; k++) bytes[at++] = (byte)(x >> (8 * k));
            }

            Put(BitConverter.DoubleToInt64Bits(tolerance));
            Put(maxPieces);
            Put(mesh.Vertices.Count);
            foreach (var v in mesh.Vertices)
            {
                Put(BitConverter.DoubleToInt64Bits(v.X));
                Put(BitConverter.DoubleToInt64Bits(v.Y));
                Put(BitConverter.DoubleToInt64Bits(v.Z));
            }

            foreach (int i in mesh.Indices) Put(i);
            using var sha = SHA256.Create();
            string hash = string.Concat(sha.ComputeHash(bytes).Take(16).Select(b => b.ToString("x2")));
            return Path.Combine(root, FilePrefix + hash + ".bin");
        }

        /// <summary>The pieces kept for the mesh, or null (none kept, or a file that does not read whole).</summary>
        private static List<List<Vec3>>? ReadDisk(string? path)
        {
            if (path == null || !File.Exists(path)) return null;
            try
            {
                using var reader = new BinaryReader(File.OpenRead(path));
                int count = reader.ReadInt32();
                if (count < 1 || count > 100000) return null;
                var pieces = new List<List<Vec3>>(count);
                for (int p = 0; p < count; p++)
                {
                    int n = reader.ReadInt32();
                    if (n < 0 || n > 10000000) return null;
                    var points = new List<Vec3>(n);
                    for (int k = 0; k < n; k++) points.Add(new Vec3(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble()));
                    pieces.Add(points);
                }

                return reader.BaseStream.Position == reader.BaseStream.Length ? pieces : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Keeps the pieces (as far as the disk allows: a full or read-only one only costs the next run the cutting).</summary>
        private static void WriteDisk(string? path, List<List<Vec3>> pieces)
        {
            if (path == null) return;
            try
            {
                string dir = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(dir);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var writer = new BinaryWriter(File.Create(temp)))
                {
                    writer.Write(pieces.Count);
                    foreach (var p in pieces)
                    {
                        writer.Write(p.Count);
                        foreach (var v in p)
                        {
                            writer.Write(v.X);
                            writer.Write(v.Y);
                            writer.Write(v.Z);
                        }
                    }
                }

                try
                {
                    if (File.Exists(path)) File.Delete(temp);   // another run kept the same pieces meanwhile
                    else File.Move(temp, path);
                }
                catch (IOException)
                {
                    File.Delete(temp);
                }

                var files = new DirectoryInfo(dir).GetFiles("*.bin");
                if (files.Length > DiskFiles)
                    foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length / 2)) old.Delete();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // not kept: cut again next time
            }
        }
    }
}
