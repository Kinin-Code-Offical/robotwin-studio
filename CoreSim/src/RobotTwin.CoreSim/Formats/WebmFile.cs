using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [video-cikti] A WebM film (Matroska with one VP8 video track, a key picture every two seconds), written as it is made: the header, then a cluster of pictures a
    /// second and at every key picture; no picture is kept past its cluster. Where the stream can go back, the end writes its length,
    /// the segment's size and an index of where its key pictures are (Cues, found through a SeekHead at its start: a player seeks
    /// by them); else they are left out, as a live stream has them.
    /// </summary>
    public sealed class WebmFile : IFilmWriter
    {
        private readonly Vp8Encoder _encoder;
        private readonly Stream _out;
        private readonly bool _own;
        private readonly double _fps;
        private readonly List<(long Ms, byte[] Frame, bool Key)> _cluster = new List<(long, byte[], bool)>();
        private long _segmentData = -1, _durationAt = -1, _clusterMs, _seekAt = -1, _infoAt = -1, _tracksAt = -1;
        private readonly List<(long Ms, long At)> _cues = new List<(long, long)>();

        /// <summary>The room kept at the segment's start for its SeekHead (a Void until the end).</summary>
        private const int SeekRoom = 96;
        private int _frames;
        private bool _done;

        public WebmFile(string path, int width, int height, double fps, int quality = 70) : this(File.Create(path), width, height, fps, quality) => _own = true;

        public WebmFile(Stream stream, int width, int height, double fps, int quality = 70)
        {
            if (!(fps >= 0.1) || fps > 240) throw new ArgumentOutOfRangeException(nameof(fps), "0.1 … 240");
            _out = stream;
            _fps = fps;
            _encoder = new Vp8Encoder(width, height, quality, Math.Max(1, (int)Math.Round(fps * 2)));   // a place to start from every two seconds
            Header(width, height);
        }

        public int Frames => _frames;

        /// <summary>The encoder, for a test of what a decoder makes of the film.</summary>
        internal Vp8Encoder Encoder => _encoder;

        /// <summary>Adds a picture (rgb8, row by row).</summary>
        public void Add(byte[] rgb)
        {
            if (_done) throw new InvalidOperationException("the file is closed");
            long ms = (long)Math.Round(_frames * 1000 / _fps);
            var frame = _encoder.Encode(rgb, out bool key);
            if (_cluster.Count > 0 && (ms - _clusterMs >= 1000 || key)) Flush();
            if (_cluster.Count == 0) _clusterMs = ms;
            _cluster.Add((ms, frame, key));
            _frames++;
        }

        /// <summary>Writes what is left and the film's length.</summary>
        public void Close()
        {
            if (_done) return;
            _done = true;
            Flush();
            if (_out.CanSeek && _segmentData >= 0)
            {
                // the index of the clusters a key picture begins, and where the parts are, in the room kept for it
                long cuesAt = _out.Position - _segmentData;
                Write(_out, 0x1C53BB6B, Element(cues =>
                {
                    foreach (var (ms, at) in _cues)
                        Write(cues, 0xBB, Element(point =>
                        {
                            Uint(point, 0xB3, (ulong)ms);
                            Write(point, 0xB7, Element(where =>
                            {
                                Uint(where, 0xF7, 1);
                                Uint(where, 0xF1, (ulong)at);
                            }));
                        }));
                }));
                long end = _out.Position;
                var seek = Element(s => Write(s, 0x114D9B74, Element(head =>
                {
                    foreach (var (id, at) in new[] { (0x1549A966u, _infoAt), (0x1654AE6Bu, _tracksAt), (0x1C53BB6Bu, cuesAt) })
                        Write(head, 0x4DBB, Element(one =>
                        {
                            Id(one, 0x53AB);
                            Size(one, 4, 0);
                            for (int i = 3; i >= 0; i--) one.WriteByte((byte)(id >> (8 * i)));
                            Uint(one, 0x53AC, (ulong)at);
                        }));
                })));
                int left = SeekRoom - (int)seek.Length;
                if (left >= 2)
                {
                    _out.Position = _seekAt;
                    seek.Position = 0;
                    seek.CopyTo(_out);
                    Void(_out, left);
                }

                _out.Position = _segmentData - 8;
                Size(_out, end - _segmentData, 8);
                _out.Position = _durationAt;
                var length = BitConverter.GetBytes(_frames * 1000 / _fps);
                if (BitConverter.IsLittleEndian) Array.Reverse(length);
                _out.Write(length, 0, 8);
                _out.Position = end;
            }

            _out.Flush();
        }

        public void Dispose()
        {
            Close();
            if (_own) _out.Dispose();
        }

        // ------------------------------------------------------------------ the parts of the file

        private void Header(int width, int height)
        {
            Write(_out, 0x1A45DFA3, Element(w =>
            {
                Uint(w, 0x4286, 1);          // EBML version
                Uint(w, 0x42F7, 1);          // read version
                Uint(w, 0x42F2, 4);          // longest ID
                Uint(w, 0x42F3, 8);          // longest size
                Text(w, 0x4282, "webm");
                Uint(w, 0x4287, 2);          // doc type version
                Uint(w, 0x4285, 2);          // doc type read version
            }));
            Id(_out, 0x18538067);            // the segment: its size once known
            Size(_out, -1, 8);
            _segmentData = _out.CanSeek ? _out.Position : -1;
            if (_out.CanSeek)
            {
                _seekAt = _out.Position;      // room for the SeekHead, written at the end
                Void(_out, SeekRoom);
            }
            var info = new MemoryStream();
            Uint(info, 0x2AD7B1, 1000000);    // times in milliseconds
            Id(info, 0x4489);                 // its length (ms), a double, once known
            Size(info, 8, 1);
            long durationInInfo = info.Position;
            info.Write(new byte[8], 0, 8);
            Text(info, 0x4D80, "RobotWin Studio");
            Text(info, 0x5741, "RobotWin Studio");
            if (_out.CanSeek) _infoAt = _out.Position - _segmentData;
            Id(_out, 0x1549A966);
            Size(_out, info.Length, 8);
            if (_out.CanSeek) _durationAt = _out.Position + durationInInfo;
            info.Position = 0;
            info.CopyTo(_out);
            if (_out.CanSeek) _tracksAt = _out.Position - _segmentData;
            Write(_out, 0x1654AE6B, Element(tracks => Write(tracks, 0xAE, Element(t =>
            {
                Uint(t, 0xD7, 1);            // track number
                Uint(t, 0x73C5, 1);          // its UID
                Uint(t, 0x83, 1);            // video
                Uint(t, 0x9C, 0);            // no lacing
                Text(t, 0x86, "V_VP8");
                Uint(t, 0x23E383, (ulong)Math.Round(1e9 / _fps));   // a picture's time (ns)
                Write(t, 0xE0, Element(v =>
                {
                    Uint(v, 0xB0, (ulong)width);
                    Uint(v, 0xBA, (ulong)height);
                }));
            }))));
        }

        /// <summary>The pictures gathered: a cluster at the first one's time, each picture a block at its own after that.</summary>
        private void Flush()
        {
            if (_cluster.Count == 0) return;
            if (_out.CanSeek && _cluster[0].Key) _cues.Add((_clusterMs, _out.Position - _segmentData));
            Write(_out, 0x1F43B675, Element(c =>
            {
                Uint(c, 0xE7, (ulong)_clusterMs);
                foreach (var (ms, frame, key) in _cluster)
                {
                    Id(c, 0xA3);
                    Size(c, 4 + frame.Length, 0);
                    c.WriteByte(0x81);                    // track 1
                    short at = (short)(ms - _clusterMs);
                    c.WriteByte((byte)(at >> 8));
                    c.WriteByte((byte)at);
                    c.WriteByte((byte)(key ? 0x80 : 0x00));   // a key picture or not
                    c.Write(frame, 0, frame.Length);
                }
            }));
            _cluster.Clear();
        }

        // ------------------------------------------------------------------ EBML

        /// <summary>A Void element of <paramref name="bytes"/> in all (≥ 2), its body zeros.</summary>
        private static void Void(Stream s, int bytes)
        {
            s.WriteByte(0xEC);
            int body = bytes - 2;
            if (body > 126)
            {
                body = bytes - 3;
                s.WriteByte((byte)(0x40 | body >> 8));
                s.WriteByte((byte)body);
            }
            else s.WriteByte((byte)(0x80 | body));

            for (int i = 0; i < body; i++) s.WriteByte(0);
        }

        private static MemoryStream Element(Action<MemoryStream> fill)
        {
            var ms = new MemoryStream();
            fill(ms);
            return ms;
        }

        private static void Write(Stream s, uint id, MemoryStream body)
        {
            Id(s, id);
            Size(s, body.Length, 0);
            body.Position = 0;
            body.CopyTo(s);
        }

        private static void Id(Stream s, uint id)
        {
            int bytes = id > 0xFFFFFF ? 4 : id > 0xFFFF ? 3 : id > 0xFF ? 2 : 1;
            for (int i = bytes - 1; i >= 0; i--) s.WriteByte((byte)(id >> (8 * i)));
        }

        /// <summary>A size as EBML writes it: in the fewest bytes, or in <paramref name="width"/> of them; −1 is "unknown".</summary>
        private static void Size(Stream s, long size, int width)
        {
            if (size < 0)
            {
                s.WriteByte(0x01);
                for (int i = 0; i < 7; i++) s.WriteByte(0xFF);
                return;
            }

            int n = width;
            if (n == 0)
            {
                n = 1;
                while (n < 8 && size >= (1L << (7 * n)) - 1) n++;
            }

            ulong v = (ulong)size | (1UL << (7 * n));
            for (int i = n - 1; i >= 0; i--) s.WriteByte((byte)(v >> (8 * i)));
        }

        private static void Uint(Stream s, uint id, ulong value)
        {
            int n = 1;
            while (n < 8 && value >> (8 * n) != 0) n++;
            Id(s, id);
            Size(s, n, 0);
            for (int i = n - 1; i >= 0; i--) s.WriteByte((byte)(value >> (8 * i)));
        }

        private static void Text(Stream s, uint id, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Id(s, id);
            Size(s, bytes.Length, 0);
            s.Write(bytes, 0, bytes.Length);
        }
    }
}
