using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D;
using Vortice.DXGI;
using D3D9 = Vortice.Direct3D9;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [d15-1] <c>--render-compat report.md</c>: our renderer on every graphics card this computer has (Windows' software
    /// card too), at each Direct3D feature level from 11.1 down to 10.0. For each: whether the device opens, the self-test's
    /// pixel checks, a world template's cover (saved beside the report, compared with the first card's) and how long it
    /// took, and whether the picture can be shared with the Direct3D 9 device WPF shows it through (the app's views).
    /// </summary>
    internal static class RenderCompat
    {
        private static readonly FeatureLevel[] Levels = { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };

        public static int Run(string outPath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".";
            var md = new StringBuilder();
            md.AppendLine("# Çizicinin ekran kartı uyumluluğu");
            md.AppendLine();
            md.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm} · Windows {Environment.OSVersion.Version}");
            md.AppendLine();

            // WPF shows our pictures through a Direct3D 9 device on its first card: which cards Direct3D 9 sees.
            var d9Cards = new List<(uint Index, string Name, long Luid)>();
            try
            {
                using var d3d9 = D3D9.D3D9.Direct3DCreate9Ex();
                for (uint i = 0; i < d3d9.AdapterCount; i++)
                    d9Cards.Add((i, d3d9.GetAdapterIdentifier(i).Description.Trim(), Pack(d3d9.GetAdapterLuid(i))));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                md.AppendLine("Direct3D 9 açılmadı: " + First(ex));
            }

            md.AppendLine("Direct3D 9'un kartları (WPF resmi 0 numaradakinde gösterir): " + (d9Cards.Count == 0 ? "yok" : string.Join(" · ", d9Cards.Select(c => $"{c.Index}: {c.Name}"))));
            md.AppendLine();
            md.AppendLine("| Kart | Sürücü | Düzey | Aygıt | Denetimler | Kapak | Kapak farkı | WPF ile paylaşım |");
            md.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");

            var cover = new World.WorldScene { Library = RobotTwin.CoreSim.Design.PartLibrary.Default };
            cover.Load(Examples.WorldTemplates.Find("servo-arm")!.Build());
            var background = Color.FromRgb(0x16, 0x16, 0x1A);
            byte[]? reference = null;
            int working = 0;

            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            var cards = new List<(IDXGIAdapter1? Adapter, string Name, string Driver, long Luid)>();
            for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            {
                var desc = adapter.Description1;
                cards.Add((adapter, desc.Description.Trim() + ((desc.Flags & AdapterFlags.Software) != 0 ? " (yazılım)" : string.Empty), DriverVersion(adapter), Pack(desc.Luid)));
            }

            cards.Add((null, "WARP", "Windows", 0));
            int n = 0;
            foreach (var card in cards)
            {
                n++;
                string share = Share(card.Adapter, card.Luid, d9Cards);
                foreach (var level in Levels)
                {
                    string opened, checks = "—", picture = "—", diff = "—";
                    try
                    {
                        using var r = GpuRenderer.CreateOn(card.Adapter, card.Adapter == null ? DriverType.Warp : DriverType.Unknown, new[] { level });
                        opened = "açıldı";
                        int ok = 0;
                        var failed = new List<string>();
                        RenderSelfTest.DrawChecks(r, (name, pass, _) =>
                        {
                            if (pass) ok++;
                            else failed.Add(name);
                        });
                        checks = failed.Count == 0 ? $"{ok} geçti" : $"{ok} geçti, {failed.Count} kaldı ({string.Join(", ", failed)})";
                        cover.RenderCoverWith(r, 480, 270, background);   // warm: the first draw loads every mesh
                        var sw = Stopwatch.StartNew();
                        var bmp = cover.RenderCoverWith(r, 480, 270, background);
                        double ms = sw.Elapsed.TotalMilliseconds;
                        if (bmp != null)
                        {
                            string file = $"kapak-{n}-{Name(level)}.png";
                            Save(bmp, Path.Combine(dir, file));
                            picture = $"[{ms:F0} ms]({file})";
                            var px = Pixels(bmp);
                            if (reference == null) reference = px;
                            diff = Difference(reference, px);
                        }

                        if (failed.Count == 0) working++;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        opened = "açılmadı: " + First(ex);
                    }

                    md.AppendLine($"| {card.Name} | {card.Driver} | {Name(level)} | {opened} | {checks} | {picture} | {diff} | {(level == Levels[0] ? share : "")} |");
                }
            }

            md.AppendLine();
            md.AppendLine("Uygulamanın seçimi (görünümlerin çizicisi): " + AppChoice());
            md.AppendLine();
            md.AppendLine("Kapak farkı: ilk çizilen kapağa göre piksel başına ortalama renk farkı (0–255) ve 16'dan çok farklı piksellerin payı.");
            File.WriteAllText(outPath, md.ToString());
            return working > 0 ? 0 : 1;
        }

        /// <summary>
        /// Whether a picture this card draws can be shared with WPF's Direct3D 9 device, as the app's views share it: the
        /// device on Direct3D 9's first card (the app's choice), and on this card's own if Direct3D 9 sees it.
        /// </summary>
        private static string Share(IDXGIAdapter1? adapter, long luid, List<(uint Index, string Name, long Luid)> d9Cards)
        {
            if (adapter == null) return "—";
            var parts = new List<string>();
            var source = new HwndSource(new HwndSourceParameters("RobotWin uyumluluk") { Width = 1, Height = 1, WindowStyle = 0 });
            try
            {
                using var r = GpuRenderer.CreateOn(adapter, DriverType.Unknown, new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 }, source.Handle);
                using var target = r.CreateTarget();
                target.Resize(64, 64);
                parts.Add(target.Surface != IntPtr.Zero ? "paylaşıldı" : "yüzey yok");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                parts.Add("paylaşılamadı: " + First(ex));
            }
            finally
            {
                source.Dispose();
            }

            int own = d9Cards.FindIndex(c => c.Luid == luid);
            parts.Add(own == 0 ? "WPF'nin kartı" : own > 0 ? $"Direct3D 9 kartı {own}" : "Direct3D 9 bu kartı görmüyor");
            return string.Join(" · ", parts);
        }

        /// <summary>The renderer the app's views get (the same choice of card and levels), and whether it shares its pictures.</summary>
        private static string AppChoice()
        {
            var source = new HwndSource(new HwndSourceParameters("RobotWin uyumluluk") { Width = 1, Height = 1, WindowStyle = 0 });
            try
            {
                using var r = GpuRenderer.CreateOn(null, DriverType.Hardware, new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 }, source.Handle);
                using var target = r.CreateTarget();
                target.Resize(64, 64);
                return $"{r.CardName}, {Name(r.Level)}, " + (target.Surface != IntPtr.Zero ? "paylaşıldı" : "yüzey yok");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return "açılmadı: " + First(ex);
            }
            finally
            {
                source.Dispose();
            }
        }

        private static long Pack(Vortice.Luid luid) => ((long)luid.HighPart << 32) | luid.LowPart;

        private static long Pack(D3D9.Luid luid) => ((long)luid.HighPart << 32) | luid.LowPart;

        private static string DriverVersion(IDXGIAdapter adapter)
        {
            try
            {
                adapter.CheckInterfaceSupport(typeof(IDXGIDevice).GUID, out long v).CheckError();
                return $"{(v >> 48) & 0xFFFF}.{(v >> 32) & 0xFFFF}.{(v >> 16) & 0xFFFF}.{v & 0xFFFF}";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return "?";
            }
        }

        private static string Name(FeatureLevel level) => level switch
        {
            FeatureLevel.Level_11_1 => "11.1",
            FeatureLevel.Level_11_0 => "11.0",
            FeatureLevel.Level_10_1 => "10.1",
            FeatureLevel.Level_10_0 => "10.0",
            _ => level.ToString()
        };

        // the message's first error line (a shader compiler lists its warnings first), its path cut to the file's name
        private static string First(Exception ex)
        {
            var lines = ex.Message.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            string m = lines.FirstOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? lines.FirstOrDefault() ?? ex.GetType().Name;
            int render = m.IndexOf("render(", StringComparison.Ordinal);
            if (render > 0) m = m.Substring(render);
            return m.Replace("|", "/");
        }

        private static byte[] Pixels(BitmapSource bmp)
        {
            var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
            return px;
        }

        private static string Difference(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return "boyut farklı";
            long sum = 0;
            int far = 0, count = a.Length / 4;
            for (int i = 0; i < a.Length; i += 4)
            {
                int d = (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2])) / 3;
                sum += d;
                if (d > 16) far++;
            }

            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F2} · %{1:F2}", sum / (double)count, 100.0 * far / count);
        }

        private static void Save(BitmapSource bmp, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
    }
}
