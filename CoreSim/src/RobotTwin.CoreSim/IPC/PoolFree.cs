using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace RobotTwin.CoreSim.IPC
{
    /// <summary>
    /// Waits with a time limit that do not hang on the thread pool. An asynchronous connect or pipe read finishes there, and a
    /// running world's physics (or a test run's) can keep every pool thread busy past the limit even when the answer has
    /// long arrived: a PLC on this machine "did not answer in 1 s", a script's process "did not finish its step in 5 s".
    /// </summary>
    public static class PoolFree
    {
        /// <summary>A TCP connection made on a thread of its own; a refusal is thrown as it was, no answer as a timeout.</summary>
        public static TcpClient Connect(string host, int port, int timeoutMs, Action<TcpClient>? configure = null)
        {
            var client = new TcpClient { NoDelay = true };
            configure?.Invoke(client);
            Exception? failed = null;
            var connecting = new Thread(() =>
            {
                try { client.Connect(host, port); }
                catch (Exception ex) { failed = ex; }
            }) { IsBackground = true, Name = "TCP connect " + host + ":" + port };
            connecting.Start();
            bool done = connecting.Join(timeoutMs);
            if (done && failed == null && client.Connected) return client;
            client.Dispose();
            if (done && failed != null) ExceptionDispatchInfo.Capture(failed).Throw();
            throw new TimeoutException(host + ":" + port + " did not answer in " + timeoutMs + " ms");
        }
    }

    /// <summary>[sessiz-karsi] What a socket's read throws when nothing came in its time, told apart from a line that broke.</summary>
    public static class SocketSilence
    {
        /// <summary>Nothing came in the time given. Windows names it a time-out, others may name it a read that would wait.</summary>
        public static bool Is(Exception ex) =>
            ex.InnerException is SocketException s && (s.SocketErrorCode == SocketError.TimedOut || s.SocketErrorCode == SocketError.WouldBlock);
    }

    /// <summary>
    /// The lines another process writes, read on a thread of their own as they come, so waiting for the next one with a time
    /// limit needs nothing from the thread pool.
    /// </summary>
    public sealed class LineReader
    {
        private readonly BlockingCollection<string> _lines = new BlockingCollection<string>();
        private Exception? _failed;

        public LineReader(TextReader reader, string name)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    string? line;
                    while ((line = reader.ReadLine()) != null) _lines.Add(line);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                    _failed = ex;
                }
                finally
                {
                    _lines.CompleteAdding();
                }
            }) { IsBackground = true, Name = name };
            thread.Start();
        }

        /// <summary>
        /// Hands every line to <paramref name="line"/> as it comes, and null when the stream ends, on a thread of its own: a stream read by the
        /// pool waits for a free thread, which on a busy computer was half a minute.
        /// </summary>
        public static void Each(TextReader reader, string name, Action<string?> line)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    string? next;
                    while ((next = reader.ReadLine()) != null) line(next);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                }

                line(null);
            }) { IsBackground = true, Name = name };
            thread.Start();
        }

        /// <summary>
        /// The next line: false when none came within <paramref name="timeoutMs"/>, true with null when the stream has ended. A
        /// broken pipe is thrown as the <see cref="IOException"/> it was.
        /// </summary>
        public bool TryRead(int timeoutMs, out string? line)
        {
            if (_lines.TryTake(out var taken, Math.Max(0, timeoutMs)))
            {
                line = taken;
                return true;
            }

            line = null;
            if (!_lines.IsCompleted) return false;
            if (_failed is IOException io) throw new IOException(io.Message, io);
            return true;
        }
    }
}
