using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kayit-engel] A document is saved while others read it.</summary>
    public sealed class DocumentFileTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-belge-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        private readonly ITestOutputHelper _out;

        public DocumentFileTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private static WorldDocument World(string title) => new WorldDocument { Title = title };

        [Fact]
        public void ASaveIsNotStoppedByWhatTheAppReads()
        {
            string path = Path.Combine(_dir, "dünya" + RobotWinFormats.WorldExtension);
            World("0").Save(path);
            var faults = new ConcurrentQueue<Exception>();
            using var stop = new CancellationTokenSource();
            int read = 0;
            var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        Assert.False(string.IsNullOrEmpty(WorldDocument.Load(path).Title));   // a whole one, old or new
                        Interlocked.Increment(ref read);
                    }
                    catch (Exception ex)
                    {
                        faults.Enqueue(ex);
                    }
                }
            })).ToArray();
            var clock = Stopwatch.StartNew();
            for (int i = 1; i <= 200; i++)
            {
                World(i.ToString()).Save(path);
                Thread.Sleep(2);
            }

            double took = clock.Elapsed.TotalSeconds;
            stop.Cancel();
            Task.WaitAll(readers);
            _out.WriteLine($"200 saves in {took:F2} s, {read} reads, {faults.Count} faults: {faults.FirstOrDefault()?.Message}");
            Assert.Empty(faults);
            Assert.Equal("200", WorldDocument.Load(path).Title);
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        }

        [Fact]
        public void TwoThatSaveTheSameDocumentLeaveOneWhole()
        {
            string path = Path.Combine(_dir, "dünya" + RobotWinFormats.WorldExtension);
            Parallel.For(0, 4, k =>
            {
                for (int i = 0; i < 40; i++) World(k + "-" + i).Save(path);
            });
            Assert.EndsWith("-39", WorldDocument.Load(path).Title);
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        }

        [Fact]
        public void AFileThatIsNotThereIsSaidAtOnce()
        {
            var clock = Stopwatch.StartNew();
            Assert.Throws<FileNotFoundException>(() => WorldDocument.Load(Path.Combine(_dir, "yok" + RobotWinFormats.WorldExtension)));
            Assert.True(clock.Elapsed.TotalSeconds < DocumentFile.Patience / 2, "waited " + clock.Elapsed);
        }

        [Fact]
        public void ASaveWaitsAMomentForAnotherProgram()
        {
            string path = Path.Combine(_dir, "dünya" + RobotWinFormats.WorldExtension);
            World("önce").Save(path);
            var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);   // as a scanner has it
            // a thread of its own: on a busy machine a pool's may start after the save has given up
            var letGo = new Thread(() =>
            {
                Thread.Sleep(150);
                held.Dispose();
            });
            letGo.Start();
            try
            {
                World("sonra").Save(path);
            }
            finally
            {
                letGo.Join();
            }

            Assert.Equal("sonra", WorldDocument.Load(path).Title);
        }

        [Fact]
        public void AFileThatStaysTakenIsLeftAsItWas()
        {
            if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can be replaced
            string path = Path.Combine(_dir, "dünya" + RobotWinFormats.WorldExtension);
            World("önce").Save(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<IOException>(() => World("sonra").Save(path));
            Assert.Equal("önce", WorldDocument.Load(path).Title);
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        }
    }
}
