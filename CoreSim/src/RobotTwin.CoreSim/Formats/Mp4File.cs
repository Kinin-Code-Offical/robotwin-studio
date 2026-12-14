using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [video-cikti] An MP4 file (ISO/IEC 14496-12 and -15) of pictures coded by <see cref="H264Encoder"/>: the pictures as they come,
    /// then the index that tells where each one is and how long it is shown. The index goes before the pictures in the file that is
    /// left, so a browser starts to play it before all of it has come.
    /// </summary>
    public sealed class Mp4File : IDisposable
    {
        private readonly H264Encoder _encoder;
        private readonly Stream _out;
        private readonly bool _own;
        private readonly MemoryStream _pictures = new MemoryStream();
        private readonly List<int> _sizes = new List<int>(), _keys = new List<int>();
        private readonly int _scale;
        private bool _done;

        /// <summary>The time a picture is shown, in a thousandth of a picture's own.</summary>
        private const int Shown = 1000;

        public Mp4File(string path, int width, int height, double fps, int quality = 70) : this(File.Create(path), width, height, fps, quality) => _own = true;

        public Mp4File(Stream stream, int width, int height, double fps, int quality = 70)
        {
            if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("width and height must be even", nameof(width));
            if (!(fps >= 0.1) || fps > 240) throw new ArgumentOutOfRangeException(nameof(fps), "0.1 … 240");
            _out = stream;
            _encoder = new H264Encoder(width, height, quality, Math.Max(1, (int)Math.Round(fps * 2)));   // a place to start from every two seconds
            _scale = Math.Max(1, (int)Math.Round(fps * Shown));
        }

        public int Frames => _sizes.Count;

        /// <summary>Adds a picture (rgb8, row by row).</summary>
        public void Add(byte[] rgb)
        {
            if (_done) throw new InvalidOperationException("the file is closed");
            var unit = _encoder.Encode(rgb, out bool key);
            Int(_pictures, unit.Length);
            _pictures.Write(unit, 0, unit.Length);
            _sizes.Add(unit.Length + 4);
            if (key) _keys.Add(_sizes.Count);
        }

        /// <summary>Writes the file.</summary>
        public void Close()
        {
            if (_done) return;
            _done = true;
            var type = Box("ftyp", w =>
            {
                Text(w, "isom");
                Int(w, 0x200);
                Text(w, "isomiso2avc1mp41");
            });
            // the index's size does not depend on what it says: once to know where the pictures begin, once to say it
            long data = type.Length + Index(0).Length + 8;
            var index = Index(data);
            _out.Write(type, 0, type.Length);
            _out.Write(index, 0, index.Length);
            Int(_out, checked((int)(_pictures.Length + 8)));
            Text(_out, "mdat");
            _pictures.Position = 0;
            _pictures.CopyTo(_out);
            _out.Flush();
        }

        public void Dispose()
        {
            Close();
            if (_own) _out.Dispose();
            _pictures.Dispose();
        }

        // ------------------------------------------------------------------ boxes

        private static void Int(Stream s, int v)
        {
            s.WriteByte((byte)(v >> 24));
            s.WriteByte((byte)(v >> 16));
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }

        private static void Short(Stream s, int v)
        {
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }

        private static void Text(Stream s, string t)
        {
            var b = Encoding.ASCII.GetBytes(t);
            s.Write(b, 0, b.Length);
        }

        private static void Ints(Stream s, params int[] v)
        {
            foreach (int x in v) Int(s, x);
        }

        private static byte[] Box(string name, Action<Stream> fill, params byte[][] inside)
        {
            using var m = new MemoryStream();
            Int(m, 0);
            Text(m, name);
            fill(m);
            foreach (var b in inside) m.Write(b, 0, b.Length);
            var all = m.ToArray();
            (all[0], all[1], all[2], all[3]) = ((byte)(all.Length >> 24), (byte)(all.Length >> 16), (byte)(all.Length >> 8), (byte)all.Length);
            return all;
        }

        private static byte[] Of(string name, params byte[][] inside) => Box(name, _ => { }, inside);

        private static readonly int[] AsItIs = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000 };

        private byte[] Index(long data)
        {
            int n = _sizes.Count, length = n * Shown, ms = (int)Math.Round(1000.0 * length / _scale), w = _encoder.Width, h = _encoder.Height;
            byte[] sps = _encoder.SequenceParameters(), pps = _encoder.PictureParameters();
            var config = Box("avcC", s =>
            {
                s.WriteByte(1);
                s.Write(sps, 1, 3);   // the profile and the level
                s.WriteByte(0xFF);    // each unit after its length in four bytes
                s.WriteByte(0xE1);
                Short(s, sps.Length);
                s.Write(sps, 0, sps.Length);
                s.WriteByte(1);
                Short(s, pps.Length);
                s.Write(pps, 0, pps.Length);
            });
            var colours = Box("colr", s =>
            {
                Text(s, "nclx");
                Short(s, 1);
                Short(s, 1);
                Short(s, 1);
                s.WriteByte(0);
            });
            var picture = Box("avc1", s =>
            {
                Ints(s, 0);
                Short(s, 0);
                Short(s, 1);
                Ints(s, 0, 0, 0, 0);
                Short(s, w);
                Short(s, h);
                Ints(s, 0x480000, 0x480000, 0);
                Short(s, 1);
                s.Write(new byte[32], 0, 32);
                Short(s, 24);
                Short(s, 0xFFFF);
            }, config, colours);
            var table = Of("stbl",
                Box("stsd", s => Ints(s, 0, 1), picture),
                Box("stts", s => Ints(s, 0, 1, n, Shown)),
                Box("stss", s =>
                {
                    Ints(s, 0, _keys.Count);
                    foreach (int k in _keys) Int(s, k);
                }),
                Box("stsc", s => Ints(s, 0, 1, 1, Math.Max(1, n), 1)),
                Box("stsz", s =>
                {
                    Ints(s, 0, 0, n);
                    foreach (int k in _sizes) Int(s, k);
                }),
                Box("stco", s => Ints(s, 0, 1, checked((int)data))));
            return Of("moov",
                Box("mvhd", s =>
                {
                    Ints(s, 0, 0, 0, 1000, ms, 0x10000);
                    Short(s, 0x100);
                    Short(s, 0);
                    Ints(s, 0, 0);
                    Ints(s, AsItIs);
                    Ints(s, 0, 0, 0, 0, 0, 0, 2);
                }),
                Of("trak",
                    Box("tkhd", s =>
                    {
                        Ints(s, 3, 0, 0, 1, 0, ms, 0, 0, 0, 0);
                        Ints(s, AsItIs);
                        Ints(s, w << 16, h << 16);
                    }),
                    Of("mdia",
                        Box("mdhd", s =>
                        {
                            Ints(s, 0, 0, 0, _scale, length);
                            Short(s, 0x55C4);   // no language
                            Short(s, 0);
                        }),
                        Box("hdlr", s =>
                        {
                            Ints(s, 0, 0);
                            Text(s, "vide");
                            Ints(s, 0, 0, 0);
                            Text(s, "Video\0");
                        }),
                        Of("minf",
                            Box("vmhd", s => Ints(s, 1, 0, 0)),
                            Of("dinf", Box("dref", s => Ints(s, 0, 1), Box("url ", s => Int(s, 1)))),
                            table))));
        }
    }
}
