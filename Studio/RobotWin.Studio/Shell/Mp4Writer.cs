using System;
using System.Runtime.InteropServices;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [r-disari] An H.264 MP4 file written frame by frame with Windows' own encoder (Media Foundation's sink writer): no
    /// download, no codec to install. Frames are 32-bit BGRA, top row first, all of the size given; the sink writer turns
    /// them into the encoder's colour format. Where Windows has no Media Foundation (some server editions) the constructor
    /// throws <see cref="NotSupportedException"/> with the reason.
    /// </summary>
    public sealed class Mp4Writer : IDisposable
    {
        private readonly IMFSinkWriter _writer;
        private readonly int _stream;
        private readonly int _width, _height;
        private readonly long _frameTicks;
        private long _time;
        private bool _done;

        public Mp4Writer(string path, int width, int height, double fps, int bitrate = 0)
        {
            if (width < 2 || height < 2 || width % 2 != 0 || height % 2 != 0) throw new ArgumentException("width and height must be even", nameof(width));
            _width = width;
            _height = height;
            _frameTicks = (long)Math.Round(10_000_000 / fps);
            int hr = MFStartup(MfVersion, 0);
            if (hr < 0) throw new NotSupportedException("Media Foundation yok (0x" + hr.ToString("X8") + ")");
            try
            {
                Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out _writer));
                Check(MFCreateMediaType(out var output));
                output.SetGUID(MT_MAJOR_TYPE, MediaTypeVideo);
                output.SetGUID(MT_SUBTYPE, VideoFormatH264);
                output.SetUINT32(MT_AVG_BITRATE, bitrate > 0 ? bitrate : Math.Max(2_000_000, width * height * 6));
                output.SetUINT32(MT_INTERLACE_MODE, 2);   // progressive
                output.SetUINT64(MT_FRAME_SIZE, Pack(width, height));
                output.SetUINT64(MT_FRAME_RATE, Pack((int)Math.Round(fps * 1000), 1000));
                output.SetUINT64(MT_PIXEL_ASPECT_RATIO, Pack(1, 1));
                Check(_writer.AddStream(output, out _stream));
                Marshal.ReleaseComObject(output);

                Check(MFCreateMediaType(out var input));
                input.SetGUID(MT_MAJOR_TYPE, MediaTypeVideo);
                input.SetGUID(MT_SUBTYPE, VideoFormatRgb32);
                input.SetUINT32(MT_INTERLACE_MODE, 2);
                input.SetUINT64(MT_FRAME_SIZE, Pack(width, height));
                input.SetUINT64(MT_FRAME_RATE, Pack((int)Math.Round(fps * 1000), 1000));
                input.SetUINT64(MT_PIXEL_ASPECT_RATIO, Pack(1, 1));
                input.SetUINT32(MT_DEFAULT_STRIDE, width * 4);   // positive: the top row first
                Check(_writer.SetInputMediaType(_stream, input, IntPtr.Zero));
                Marshal.ReleaseComObject(input);
                Check(_writer.BeginWriting());
            }
            catch
            {
                if (_writer != null) Marshal.ReleaseComObject(_writer);
                MFShutdown();
                throw;
            }
        }

        public int Width => _width;
        public int Height => _height;

        /// <summary>One frame: <see cref="Width"/> × <see cref="Height"/> BGRA pixels, the top row first.</summary>
        public void Write(byte[] bgra)
        {
            int length = _width * _height * 4;
            if (bgra.Length < length) throw new ArgumentException("frame too small", nameof(bgra));
            Check(MFCreateMemoryBuffer(length, out var buffer));
            try
            {
                Check(buffer.Lock(out IntPtr data, out _, out _));
                Marshal.Copy(bgra, 0, data, length);
                Check(buffer.Unlock());
                Check(buffer.SetCurrentLength(length));
                Check(MFCreateSample(out var sample));
                try
                {
                    Check(sample.AddBuffer(buffer));
                    Check(sample.SetSampleTime(_time));
                    Check(sample.SetSampleDuration(_frameTicks));
                    Check(_writer.WriteSample(_stream, sample));
                }
                finally
                {
                    Marshal.ReleaseComObject(sample);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(buffer);
            }

            _time += _frameTicks;
        }

        /// <summary>Finishes the file (the moov box is written here).</summary>
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            try
            {
                _writer.Finalize_();
            }
            finally
            {
                Marshal.ReleaseComObject(_writer);
                MFShutdown();
            }
        }

        private static long Pack(int high, int low) => ((long)high << 32) | (uint)low;

        private static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        // ---------------------------------------------------------------- Media Foundation

        private const int MfVersion = 0x00020070;
        private static readonly Guid MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid MediaTypeVideo = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid VideoFormatH264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        private static readonly Guid VideoFormatRgb32 = new Guid("00000016-0000-0010-8000-00AA00389B71");

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(int version, int flags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType type);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMemoryBuffer(int maxLength, out IMFMediaBuffer buffer);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateSample(out IMFSample sample);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IMFSinkWriter writer);

        // The interfaces in their vtable order; the slots this writer never calls are placeholders (their order is what counts).
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09(); void A10();
            void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18();

            [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
            [PreserveSig] int SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, long value);
            void A21();
            [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
            void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29(); void A30();
            void M01(); void M02(); void M03(); void M04(); void M05();
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09(); void A10();
            void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19(); void A20();
            void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29(); void A30();
            void S01(); void S02(); void S03();
            [PreserveSig] int SetSampleTime(long time);
            void S05();
            [PreserveSig] int SetSampleDuration(long duration);
            void S07(); void S08(); void S09();
            [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
            void S11(); void S12(); void S13(); void S14();
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
            [PreserveSig] int Unlock();
            void B03();
            [PreserveSig] int SetCurrentLength(int length);
            void B05();
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSinkWriter
        {
            [PreserveSig] int AddStream(IMFMediaType targetType, out int streamIndex);
            [PreserveSig] int SetInputMediaType(int streamIndex, IMFMediaType inputType, IntPtr encodingParameters);
            [PreserveSig] int BeginWriting();
            [PreserveSig] int WriteSample(int streamIndex, IMFSample sample);
            void W05(); void W06(); void W07(); void W08();
            [PreserveSig] int Finalize_();
            void W10(); void W11();
        }
    }
}
