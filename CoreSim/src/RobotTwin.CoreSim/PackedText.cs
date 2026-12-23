using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [gecmis-bellek] A long text kept for later (an undo step's document), a twentieth of its size: it is packed beside the
    /// caller, who waits for nothing, and unpacked when it is asked for.
    /// </summary>
    public sealed class PackedText
    {
        private readonly object _gate = new object();
        private string? _text;
        private byte[]? _packed;

        public PackedText(string text)
        {
            _text = text ?? throw new ArgumentNullException(nameof(text));
            if (text.Length < 2048) return;   // not worth it
            Packing = Task.Run(() =>
            {
                var packed = Pack(text);
                lock (_gate)
                {
                    _packed = packed;
                    _text = null;
                }
            });
        }

        /// <summary>Done once the text is packed (at once for a short one).</summary>
        public Task Packing { get; } = Task.CompletedTask;

        /// <summary>What it takes in memory now (bytes).</summary>
        public long Bytes
        {
            get
            {
                lock (_gate) return _packed?.Length ?? 2L * _text!.Length;
            }
        }

        public string Text
        {
            get
            {
                byte[] packed;
                lock (_gate)
                {
                    if (_text != null) return _text;
                    packed = _packed!;
                }

                using var from = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
                using var reader = new StreamReader(from, new UTF8Encoding(false), false);
                return reader.ReadToEnd();
            }
        }

        private static byte[] Pack(string text)
        {
            var to = new MemoryStream();
            using (var deflate = new DeflateStream(to, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new StreamWriter(deflate, new UTF8Encoding(false), 1 << 16))
                writer.Write(text);
            return to.ToArray();
        }
    }
}
