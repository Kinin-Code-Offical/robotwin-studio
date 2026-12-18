using System;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>[video-cikti] A film coded as its pictures come (an MP4 of H.264, a WebM of VP8): pictures in, the file at the end.</summary>
    public interface IFilmWriter : IDisposable
    {
        int Frames { get; }

        /// <summary>Adds a picture (rgb8, row by row).</summary>
        void Add(byte[] rgb);

        /// <summary>Writes what is left.</summary>
        void Close();
    }
}
