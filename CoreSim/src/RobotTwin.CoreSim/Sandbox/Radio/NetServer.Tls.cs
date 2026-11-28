using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [netsrv-tls] TLS in front of a server session (MQTT on 8883, HTTP on 443): the board's own TLS stack (mbedTLS in a
    /// real-chip build) handshakes with .NET's TLS server and the plain session runs inside. The TLS engine runs on a
    /// thread of its own but in lockstep: each time bytes come from the board they are handed over and the engine is let run
    /// until it waits for more, so what it answers, and when (in world time), depends only on what came. The server's
    /// certificate is self-signed (RSA 2048, its name in it): a sketch connects with setInsecure(), or with the
    /// certificate the server gives as its CA.
    /// </summary>
    internal sealed class TlsSession : INetSession
    {
        private static readonly object CertGate = new object();
        private static X509Certificate2? _cert;

        /// <summary>The server's certificate (one for the process, made on first use; its key goes with the process).</summary>
        internal static X509Certificate2 Certificate(string name)
        {
            lock (CertGate)
            {
                if (_cert != null) return _cert;
                using var rsa = RSA.Create(2048);
                var req = new CertificateRequest("CN=" + name + ", O=RobotWin", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                san.AddDnsName(name);
                req.CertificateExtensions.Add(san.Build());
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
                // Windows' TLS needs the key in a key container: through a PFX, held only while the process runs
                _cert = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? Reload(made.Export(X509ContentType.Pfx)) : made;
                var keep = _cert;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => keep.Dispose();
                return _cert;
            }
        }

        private static X509Certificate2 Reload(byte[] pfx) =>
#if NET9_0_OR_GREATER
            X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
#else
            new X509Certificate2(pfx, (string?)null, X509KeyStorageFlags.UserKeySet);
#endif

        /// <summary>The certificate as PEM (what setCACert() takes).</summary>
        internal static string CertificatePem(string name) =>
            "-----BEGIN CERTIFICATE-----\n" + Convert.ToBase64String(Certificate(name).RawData, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n") + "\n-----END CERTIFICATE-----\n";

        private readonly INetSession _inner;
        private readonly double _latency;
        private readonly object _gate = new object();
        private readonly Queue<byte> _in = new Queue<byte>();
        private readonly Thread _thread;
        private SslStream? _ssl;
        private bool _waiting, _ended, _closed, _handshaken;
        private long _waits;
        private double _now;

        public TlsSession(INetSession inner, string serverName, double latency)
        {
            _inner = inner;
            _latency = latency;
            var cert = Certificate(serverName);
            _thread = new Thread(() => Run(cert)) { IsBackground = true, Name = "RobotWin TLS sunucusu" };
            _thread.Start();
            Settle();   // until the engine waits for the ClientHello
        }

        public Queue<(byte[] Data, double At)> Outbox { get; } = new Queue<(byte[], double)>();

        public bool Closing { get; private set; }

        /// <summary>TLS failures (a handshake the board's stack refused, an alert) for the server's log.</summary>
        public string? Failure { get; private set; }

        public bool Handshaken => _handshaken;

        public void Receive(byte[] data, double t)
        {
            lock (_gate)
            {
                _now = t;
                foreach (byte b in data) _in.Enqueue(b);
                Monitor.PulseAll(_gate);
            }

            Settle();
        }

        /// <summary>What the plain session has to say of its own (an MQTT publish to this subscriber) goes out encrypted.</summary>
        public void Poll(double t)
        {
            _inner.Poll(t);
            if (!_handshaken || _ssl == null || _inner.Outbox.Count == 0 || _ended) return;
            lock (_gate) _now = t;
            try
            {
                while (_inner.Outbox.Count > 0)
                {
                    var (data, at) = _inner.Outbox.Dequeue();
                    lock (_gate) _now = Math.Max(at - _latency, t);
                    _ssl.Write(data, 0, data.Length);
                }

                _ssl.Flush();
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                Failure = ex.Message;
                Closing = true;
            }
        }

        public void Closed(double t)
        {
            lock (_gate)
            {
                _closed = true;
                Monitor.PulseAll(_gate);
            }

            _inner.Closed(t);
        }

        /// <summary>Lets the engine run until it has taken every byte and waits for more (or has ended).</summary>
        private void Settle()
        {
            lock (_gate)
            {
                long w0 = _waits;
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (!_ended && !(_waiting && _in.Count == 0 && _waits > w0))
                {
                    if (!Monitor.Wait(_gate, deadline - DateTime.UtcNow > TimeSpan.Zero ? deadline - DateTime.UtcNow : TimeSpan.Zero) && DateTime.UtcNow >= deadline) break;
                }
            }
        }

        private int PipeRead(byte[] buffer, int offset, int count)
        {
            lock (_gate)
            {
                while (_in.Count == 0 && !_closed)
                {
                    _waiting = true;
                    _waits++;
                    Monitor.PulseAll(_gate);
                    Monitor.Wait(_gate);
                }

                _waiting = false;
                int n = 0;
                while (n < count && _in.Count > 0) buffer[offset + n++] = _in.Dequeue();
                return n;
            }
        }

        private void PipeWrite(byte[] buffer, int offset, int count)
        {
            var copy = new byte[count];
            Array.Copy(buffer, offset, copy, 0, count);
            double at;
            lock (_gate) at = _now + _latency;
            lock (Outbox) Outbox.Enqueue((copy, at));
        }

        private void Run(X509Certificate2 cert)
        {
            try
            {
                _ssl = new SslStream(new Pipe(this), false);
                _ssl.AuthenticateAsServer(cert, false, SslProtocols.None, false);   // the system's versions (TLS 1.2, 1.3)
                _handshaken = true;
                var buf = new byte[4096];
                while (true)
                {
                    int n = _ssl.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    var plain = new byte[n];
                    Array.Copy(buf, plain, n);
                    double t;
                    lock (_gate) t = _now;
                    _inner.Receive(plain, t);
                    while (_inner.Outbox.Count > 0)
                    {
                        var (data, at) = _inner.Outbox.Dequeue();
                        lock (_gate) _now = at - _latency;
                        _ssl.Write(data, 0, data.Length);
                    }

                    _ssl.Flush();
                    if (_inner.Closing)
                    {
                        try
                        {
                            _ssl.ShutdownAsync().Wait(1000);
                        }
                        catch (AggregateException)
                        {
                        }

                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is AuthenticationException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is CryptographicException)
            {
                Failure = ex.Message;
            }
            finally
            {
                lock (_gate)
                {
                    _ended = true;
                    Closing = true;
                    Monitor.PulseAll(_gate);
                }
            }
        }

        /// <summary>The engine's side of the connection: reads what the board sent, writes what goes back to it.</summary>
        private sealed class Pipe : Stream
        {
            private readonly TlsSession _s;

            public Pipe(TlsSession s) => _s = s;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) => _s.PipeRead(buffer, offset, count);

            public override void Write(byte[] buffer, int offset, int count) => _s.PipeWrite(buffer, offset, count);

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
