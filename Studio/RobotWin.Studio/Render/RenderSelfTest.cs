using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [render] <c>--render-test file</c>: checks our renderer end to end. First how <see cref="SceneMirror"/> reads WPF
    /// scenes (layered materials, glows, gradients, nested transforms, lamps); then small scenes drawn by
    /// <see cref="GpuRenderer"/> offscreen and read back pixel by pixel: a lit colour, the sun's shadow, a glow added to
    /// what is behind, a see-through layer, a picture's orientation. On a machine without a GPU the drawing runs on WARP.
    /// </summary>
    internal static partial class RenderSelfTest
    {
        /// <summary>
        /// [per-gpu] The core's GPU (Render/GpuComputeDevice.cs): a kernel computing y = a·x + y over 10 000 floats gives what the
        /// CPU gives, to the float's last bits (one fused or unfused multiply–add each), on the GPU or, without one, on WARP.
        /// </summary>
        private static void ComputeChecks(Action<string, bool, string> check)
        {
            var device = GpuComputeDevice.TryCreate() ?? GpuComputeDevice.TryCreate(warp: true);
            if (device == null)
            {
                check("GPU hesabı", false, "Direct3D 11 hesap aygıtı ne ekran kartında ne WARP'ta açıldı");
                return;
            }

            using (device)
            {
                const string source = @"
cbuffer P : register(b0) { float A; uint N; float2 Pad; };
RWStructuredBuffer<float> X : register(u0);
RWStructuredBuffer<float> Y : register(u1);
[numthreads(64, 1, 1)]
void Saxpy(uint3 id : SV_DispatchThreadID) { if (id.x < N) Y[id.x] = A * X[id.x] + Y[id.x]; }";
                const int n = 10000;
                var x = new float[n];
                var y = new float[n];
                for (int i = 0; i < n; i++)
                {
                    x[i] = (float)Math.Sin(i * 0.01);
                    y[i] = (float)Math.Cos(i * 0.013);
                }

                using var kernel = device.CreateKernel(source, "Saxpy");
                using var bx = device.CreateBuffer(n, 4);
                using var by = device.CreateBuffer(n, 4);
                device.Upload<float>(bx, x);
                device.Upload<float>(by, y);
                var constants = new byte[16];
                BitConverter.GetBytes(2.5f).CopyTo(constants, 0);
                BitConverter.GetBytes((uint)n).CopyTo(constants, 4);
                device.Dispatch(kernel, (n + 63) / 64, 1, 1, constants, bx, by);
                var back = new float[n];
                device.Download<float>(by, back);
                double worst = 0;
                for (int i = 0; i < n; i++) worst = Math.Max(worst, Math.Abs(back[i] - (2.5f * x[i] + y[i])));
                check("GPU hesabı", worst < 1e-6, $"{device.Name}: y = a·x + y, 10 000 sayı, en büyük fark {worst:G3}");

                // [per-gpu] the airflow: a sphere in a wind tunnel, 120 steps on the CPU and on the GPU
                RobotTwin.CoreSim.Analysis.Cfd.Lbm3D Tunnel()
                {
                    var l = new RobotTwin.CoreSim.Analysis.Cfd.Lbm3D(40, 20, 20, 0.6, 0.05) { Sponge = 3, SpongeViscosity = 0.05 };
                    for (int z = 0; z < l.Nz; z++)
                    for (int yy = 0; yy < l.Ny; yy++)
                    for (int xx = 0; xx < l.Nx; xx++)
                        l.Solid[l.Index(xx, yy, z)] = (xx - 12) * (xx - 12) + (yy - 10) * (yy - 10) + (z - 10) * (z - 10) < 16;
                    return l;
                }

                var cpu = Tunnel();
                var gpu = Tunnel();
                if (!gpu.UseGpu(device))
                {
                    check("GPU hava akışı", false, gpu.GpuProblem);
                    return;
                }

                cpu.Step(120);
                gpu.Step(120);
                gpu.LeaveGpu();
                double top = 0, field = 0;
                for (int i = 0; i < cpu.Ux.Length; i++)
                {
                    top = Math.Max(top, Math.Abs(cpu.Ux[i]));
                    field = Math.Max(field, Math.Max(Math.Abs(cpu.Ux[i] - gpu.Ux[i]), Math.Max(Math.Abs(cpu.Uy[i] - gpu.Uy[i]), Math.Abs(cpu.Uz[i] - gpu.Uz[i]))));
                }

                double drag = Math.Abs(gpu.BodyFx - cpu.BodyFx) / Math.Max(1e-12, Math.Abs(cpu.BodyFx));
                check("GPU hava akışı", field / top < 1e-3 && drag < 5e-3,
                    $"{device.Name}: 40×20×20 tünelde küre, 120 adım; hız farkı en hızlı havanın %{100 * field / top:0.####}'i, sürükleme farkı %{100 * drag:0.####}");
            }
        }

        public static int Run(string outPath)
        {
            var log = new StringBuilder();
            int failures = 0;
            void Check(string name, bool ok, string detail)
            {
                log.AppendLine((ok ? "ok    " : "HATA  ") + name + ": " + detail);
                if (!ok) failures++;
            }

            MirrorChecks(Check);
            ComputeChecks(Check);   // [per-gpu]
            var renderer = GpuRenderer.CreateOffscreen(out string driver);
            log.AppendLine("sürücü: " + driver);
            if (renderer == null)
            {
                Check("GPU", false, "Direct3D 11 ne ekran kartında ne WARP'ta açıldı");
            }
            else
            {
                using (renderer)
                {
                    DrawChecks(renderer, Check);
                    GroundChecks(renderer, Check);   // [sonsuz-taban] Render/RenderSelfTest.Ground.cs
                    renderer.CreateTarget().Resize(64, 64);   // a view's own, left with it
                }

                Check("aygıt bırakıldı", GpuRenderer.LeftOnDevice == 0, $"{GpuRenderer.LeftOnDevice} şey aygıtı tutuyor");   // [cikis-karti]
            }

            ThreadChecks(Check);   // [per-render]

            // [sense] The camera sensors' offscreen world draws on the GPU too: a red box under a sun, seen from above, fills
            // the middle of a 160 × 120 frame in its colour.
            var world = new RobotWin.Studio.World.OffscreenWorld();
            var scene = new Model3DGroup();
            scene.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));   // slanting: no mirror highlight in the middle
            scene.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x50)));
            world.Sync(scene, new[] { ((Model3D)Model(Box(0, 0, 0, 0.3, 0.3, 0.01), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))), Matrix3D.Identity) }, 1);
            var frame = world.Render(160, 120, new Point3D(0, 0, 0.5), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 60);
            int mid = (60 * 160 + 80) * 4;
            Check("kamera algılayıcısı (ekran dışı)", world.LastRenderer == "GPU" && frame[mid + 2] > 90 && frame[mid + 2] > 2 * frame[mid + 1],
                $"{world.LastRenderer}, orta ({frame[mid + 2]},{frame[mid + 1]},{frame[mid]})");

            // [kapak] a world template's cover: its scene off screen, drawn on the GPU
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var coverScene = new RobotWin.Studio.World.WorldScene { Library = RobotTwin.CoreSim.Design.PartLibrary.Default };
                log.AppendLine("kapak: sahne kuruldu " + sw.ElapsedMilliseconds + " ms");
                File.WriteAllText(outPath, log.ToString());
                coverScene.Load(RobotWin.Studio.Examples.WorldTemplates.Find("servo-arm")!.Build());
                log.AppendLine("kapak: dünya yüklendi " + sw.ElapsedMilliseconds + " ms");
                File.WriteAllText(outPath, log.ToString());
                var cover = coverScene.RenderCover(480, 270, Color.FromRgb(0x16, 0x16, 0x1A));
                Check("şablon kapağı", cover is { PixelWidth: 480 }, $"{cover?.PixelWidth}×{cover?.PixelHeight}, {sw.ElapsedMilliseconds} ms");
            }

            log.AppendLine(failures == 0 ? "sonuç: geçti" : $"sonuç: {failures} hata");
            File.WriteAllText(outPath, log.ToString());
            return failures == 0 ? 0 : 1;
        }

        // ================================================================ the scene mirror

        private static void MirrorChecks(Action<string, bool, string> check)
        {
            var mirror = new SceneMirror();

            // A part's body: its colour, then an empty charring layer (WPF draws the layers over each other).
            var body = Layers(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x2E, 0x6F, 0xD8))), new DiffuseMaterial(new SolidColorBrush(Colors.Transparent)));
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), body)));
            var m = mirror.Items.Single().Material;
            check("katmanlı gövde", !m.Transparent && m.Overlay.W == 0 && m.BaseColor.Z > m.BaseColor.X, $"saydam={m.Transparent}, örtü={m.Overlay.W:0.00}, renk={m.BaseColor}");

            // Half charred: a black layer at half cover over white.
            var charred = Layers(new DiffuseMaterial(Brushes.White), new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0))));
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), charred)));
            m = mirror.Items.Single().Material;
            check("yarı kömürleşmiş katman", Math.Abs(m.Overlay.W - 0x80 / 255f) < 0.01 && m.Overlay.X < 0.01, $"örtü={m.Overlay}");

            // Only light of its own: added to what is behind, in the colour chosen.
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(255, 128, 0))))));
            m = mirror.Items.Single().Material;
            check("yalnız ışıyan", m.Unlit && Math.Abs(m.BaseColor.X - 1) < 1e-3 && Math.Abs(m.BaseColor.Y - Linear(128)) < 1e-3, $"ışıksız={m.Unlit}, renk={m.BaseColor}");

            // A fully clear pick target draws nothing.
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), new DiffuseMaterial(new SolidColorBrush(Colors.Transparent)))));
            check("tam saydam hedef", mirror.Items.Count == 0, $"{mirror.Items.Count} öğe");

            // A frozen gradient becomes a picture over its own square; one that changes stays a colour.
            var gradient = new LinearGradientBrush(Colors.Red, Colors.Blue, 0);
            gradient.Freeze();
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), new DiffuseMaterial(gradient))));
            m = mirror.Items.Single().Material;
            check("donmuş geçiş → resim", m.Albedo is { Relative: true } && m.Albedo.Value.Image is BitmapSource { PixelWidth: 256 }, $"resim={m.Albedo?.Image?.GetType().Name ?? "yok"}");
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), new DiffuseMaterial(new LinearGradientBrush(Colors.Red, Colors.Blue, 0)))));
            m = mirror.Items.Single().Material;
            check("değişen geçiş → ortalama renk", m.Albedo == null && m.BaseColor.X > 0.1 && m.BaseColor.Z > 0.1, $"renk={m.BaseColor}");

            // Transforms: the visual's after the model's, the group's after its child's.
            var inner = Model(Box(0, 0, 0, 0.1, 0.1, 0.1), new DiffuseMaterial(Brushes.White));
            inner.Transform = new ScaleTransform3D(2, 2, 2);
            var group = new Model3DGroup { Transform = new TranslateTransform3D(0, 1, 0) };
            group.Children.Add(inner);
            var visual = new ModelVisual3D { Content = group, Transform = new TranslateTransform3D(1, 0, 0) };
            var view = new Viewport3D();
            view.Children.Add(visual);
            mirror.Read(view);
            var p = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(1, 0, 0), mirror.Items.Single().World);
            check("iç içe dönüşümler", (p - new System.Numerics.Vector3(3, 1, 0)).Length() < 1e-5, $"(1,0,0) → {p}");

            // [pbr] A finish's measured roughness and metalness pass through as given, not read off the highlight.
            var brushed = Layers(new DiffuseMaterial(Brushes.Silver), new SpecularMaterial(Brushes.White, 10));
            Pbr.SetRoughness(brushed, 0.38);
            Pbr.SetMetallic(brushed, 1);
            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), brushed)));
            m = mirror.Items.Single().Material;
            check("ölçülmüş pürüzlülük ve metallik", Math.Abs(m.Roughness - 0.38f) < 1e-4 && m.Metallic == 1, $"pürüzlülük {m.Roughness:0.00}, metallik {m.Metallic:0.00}");

            // [r-esdeger] The iso-surface of a ball's field |p| at 0.5 lies on the sphere of radius 0.5 (to within a lattice
            // cell), and a tetrahedron's field at its centre is the mean of its corners'.
            var sphere = RobotWin.Studio.Analysis.RenderWindow.IsoSurface(q => q.Length, new RobotTwin.CoreSim.Mechanics.Vec3(-1, -1, -1), new RobotTwin.CoreSim.Mechanics.Vec3(1, 1, 1), 0.5);
            double worst = sphere.Positions.Count == 0 ? double.NaN : sphere.Positions.Max(q => Math.Abs(((Vector3D)q).Length - 0.5));
            var tet = new RobotTwin.CoreSim.Analysis.StressResult { Method = "tet", Order = 1, Nodes = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1 }, Elements = new[] { 0, 1, 2, 3 } };
            var index = new RobotWin.Studio.Analysis.RenderWindow.TetIndex(tet);
            double mid = index.At(new RobotTwin.CoreSim.Mechanics.Vec3(0.25, 0.25, 0.25), new float[] { 10, 20, 30, 40 });
            double outside = index.At(new RobotTwin.CoreSim.Mechanics.Vec3(0.6, 0.6, 0.6), new float[] { 10, 20, 30, 40 });
            check("eş değer yüzeyi ve dört yüzlü alanı", sphere.TriangleIndices.Count > 300 && worst < 2.0 / 48 && Math.Abs(mid - 25) < 1e-9 && double.IsNaN(outside),
                $"{sphere.TriangleIndices.Count / 3} üçgen, küreden en çok {worst:0.0000} sapma; dört yüzlünün ortası {mid:0.##}, dışı {outside}");

            // Lights: the sun, a lamp moved with its group, a spot's cone.
            var lights = new Model3DGroup();
            lights.Children.Add(new DirectionalLight(Colors.White, new Vector3D(0, 0, -1)));
            var lampGroup = new Model3DGroup { Transform = new TranslateTransform3D(0, 0, 2) };
            lampGroup.Children.Add(new PointLight(Colors.Orange, new Point3D(0.5, 0, 0)) { Range = 3, QuadraticAttenuation = 1 });
            lampGroup.Children.Add(new SpotLight(Colors.White, new Point3D(), new Vector3D(0, 0, -1), 60, 30));
            lights.Children.Add(lampGroup);
            mirror.Read(View(lights));
            var lamp = mirror.Lamps.FirstOrDefault(l => !l.Spot);
            var spot = mirror.Lamps.FirstOrDefault(l => l.Spot);
            check("ışıklar", mirror.Suns.Count == 1 && mirror.Lamps.Count == 2 && Math.Abs(lamp.Position.Z - 2) < 1e-6 && Math.Abs(spot.CosOuter - Math.Cos(Math.PI / 6)) < 1e-4,
                $"güneş {mirror.Suns.Count}, lamba {mirror.Lamps.Count}, lamba z={lamp.Position.Z}, spot dış cos={spot.CosOuter:0.000}");
        }

        // ================================================================ drawn and read back

        private const int Size = 256;

        /// <summary>
        /// [per-render] A window's renderer draws its views' frames on its render thread: the same scene drawn there
        /// (<see cref="GpuRenderer.Queue"/>, cache-only on the thread) and inline gives the same picture, byte for byte.
        /// </summary>
        private static void ThreadChecks(Action<string, bool, string> check)
        {
            var window = new System.Windows.Window { Width = 1, Height = 1, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None, ShowActivated = false };
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            GpuRenderer? r = null;
            foreach (var kind in new[] { Vortice.Direct3D.DriverType.Hardware, Vortice.Direct3D.DriverType.Warp })
            {
                try
                {
                    r = GpuRenderer.CreateOn(null, kind, new[] { Vortice.Direct3D.FeatureLevel.Level_11_0, Vortice.Direct3D.FeatureLevel.Level_10_1 }, hwnd);
                    break;
                }
                catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException || ex is System.Runtime.InteropServices.COMException)
                {
                }
            }

            if (r == null)
            {
                check("çizim iş parçacığı", true, "pencereli Direct3D yok: atlandı");
                window.Close();
                return;
            }

            using (r)
            {
                var scene = new Model3DGroup();
                scene.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
                scene.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x50)));
                scene.Children.Add(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))));
                scene.Children.Add(Model(Box(0.08, 0, 0, 0.04, 0.04, 0.2), Plastic(Color.FromArgb(0x80, 0x20, 0x60, 0xD0))));   // see-through
                var mirror = new SceneMirror();
                mirror.Read(View(scene));
                var camera = new GpuRenderer.Camera(new Point3D(0.4, -0.4, 0.3), new Vector3D(-0.4, 0.4, -0.3), new Vector3D(0, 0, 1), 40, 0.01, 10);
                var background = Color.FromRgb(0x0B, 0x0B, 0x0D);
                using var target = r.CreateTarget();
                target.Resize(Size, Size);
                r.Render(target, mirror, camera, background);
                var inline = r.ReadPixels(target);
                var job = r.Queue(target, mirror, camera, background, 0);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!job.Done && clock.ElapsedMilliseconds < 10000) System.Threading.Thread.Sleep(1);
                r.Finish(job);
                int differ = -1;
                if (job.Done && job.Error == null)
                {
                    var threaded = r.ReadPixels(target);
                    differ = 0;
                    for (int i = 0; i < inline.Length; i += 4)
                        if (inline[i] != threaded[i] || inline[i + 1] != threaded[i + 1] || inline[i + 2] != threaded[i + 2] || inline[i + 3] != threaded[i + 3])
                            differ++;
                }

                check("çizim iş parçacığı", differ == 0,
                    job.Error?.Message ?? (job.Done ? $"{r.CardName}: {differ} piksel farklı, iş parçacığında {job.ThreadMs:0.0} ms" : "10 s'de bitmedi"));
            }

            window.Close();
        }

        internal static void DrawChecks(GpuRenderer renderer, Action<string, bool, string> check)
        {
            var target = renderer.CreateTarget();
            target.Resize(Size, Size);
            var mirror = new SceneMirror();
            var top = new GpuRenderer.Camera(new Point3D(0, 0, 1), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 30, 0.01, 10);
            int drawn = 0;
            byte[] Draw(Model3D scene, GpuRenderer.Camera camera, Color background)
            {
                mirror.Read(View(scene));
                renderer.Render(target, mirror, camera, background);
                var pixels = renderer.ReadPixels(target);
                // RW_RENDER_TEST_PNG=<folder>: each drawn scene as a picture, to look at when a check fails.
                if (Environment.GetEnvironmentVariable("RW_RENDER_TEST_PNG") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                    var bmp = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, pixels, Size * 4);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using var file = File.Create(Path.Combine(folder, $"sahne-{++drawn}.png"));
                    png.Save(file);
                }

                return pixels;
            }

            // 1) A red box lit by the sun, on the studio's dark ground colour.
            var red = new Model3DGroup();
            red.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
            red.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x50)));
            red.Children.Add(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))));
            var px = Draw(red, new GpuRenderer.Camera(new Point3D(0.4, -0.4, 0.3), new Vector3D(-0.4, 0.4, -0.3), new Vector3D(0, 0, 1), 40, 0.01, 10), Color.FromRgb(0x0B, 0x0B, 0x0D));
            var (r, g, b) = At(px, Size / 2, Size / 2);
            var corner = At(px, 2, 2);
            check("ışıklı renk", r > 90 && r > 2 * g && r > 2 * b, $"orta ({r},{g},{b})");
            check("zemin rengi", Near(corner, (0x0B, 0x0B, 0x0D), 2), $"köşe {corner}");

            // 2) The sun's shadow: a box over a white floor, the light slanting along +x; seen from straight above.
            var shadow = new Model3DGroup();
            shadow.Children.Add(Sun(new Vector3D(0.5, 0, -1)));
            shadow.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            shadow.Children.Add(Model(Box(0, 0, 0, 1, 1, 0.002), Plastic(Colors.White)));
            shadow.Children.Add(Model(Box(0, 0, 0.1, 0.04, 0.04, 0.04), Plastic(Colors.Gray)));
            px = Draw(shadow, top, Colors.Black);
            double inShadow = Luma(At(px, PixelX(0.05, 1), Size / 2)), inLight = Luma(At(px, PixelX(-0.1, 1), Size / 2));
            check("güneş gölgesi", inShadow < 0.6 * inLight, $"gölgede {inShadow:0}, ışıkta {inLight:0}");

            // 3) Light of its own over black: exactly its colour.
            var glow = new Model3DGroup();
            glow.Children.Add(Model(Box(0, 0, 0, 0.4, 0.4, 0.002), new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0, 128, 255)))));
            px = Draw(glow, top, Colors.Black);
            var gc = At(px, Size / 2, Size / 2);
            check("kendi ışığı eklenir", Near(gc, (0, 128, 255), 3), $"orta {gc}");

            // 4) A half see-through blue layer over a lit white floor: both show.
            var clear = new Model3DGroup();
            clear.Children.Add(Sun(new Vector3D(0, 0, -1)));
            clear.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            clear.Children.Add(Model(Box(0, 0, 0, 1, 1, 0.002), Plastic(Colors.White)));
            clear.Children.Add(Model(Box(0, 0, 0.05, 0.3, 0.3, 0.002), new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x80, 0x20, 0x40, 0xE0)))));
            px = Draw(clear, top, Colors.Black);
            var cc = At(px, Size / 2, Size / 2);
            check("yarı saydam katman", cc.B > cc.R + 20 && cc.R > 40, $"orta {cc}");

            // 5) A picture's orientation: red on the left half, green on the right.
            var bmp = new WriteableBitmap(2, 1, 96, 96, PixelFormats.Bgra32, null);
            bmp.WritePixels(new System.Windows.Int32Rect(0, 0, 2, 1), new byte[] { 0, 0, 255, 255, 0, 255, 0, 255 }, 8, 0);
            bmp.Freeze();
            var picture = new Model3DGroup();
            picture.Children.Add(Sun(new Vector3D(0, 0, -1)));
            picture.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            var quad = new MeshGeometry3D
            {
                Positions = new Point3DCollection { new Point3D(-0.2, -0.2, 0), new Point3D(0.2, -0.2, 0), new Point3D(0.2, 0.2, 0), new Point3D(-0.2, 0.2, 0) },
                TextureCoordinates = new PointCollection { new System.Windows.Point(0, 1), new System.Windows.Point(1, 1), new System.Windows.Point(1, 0), new System.Windows.Point(0, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
            };
            picture.Children.Add(new GeometryModel3D(quad, new DiffuseMaterial(new ImageBrush(bmp))));
            px = Draw(picture, top, Colors.Black);
            var left = At(px, PixelX(-0.1, 1), Size / 2);
            var right = At(px, PixelX(0.1, 1), Size / 2);
            check("resmin yönü", left.R > 2 * left.G && right.G > 2 * right.R, $"sol {left}, sağ {right}");

            // 6) An orthographic camera (the modeller's side views) with WPF's infinite far plane, on a clear background:
            //    a red square 0.2 wide in a view 1 wide; around it the panel behind shows through (alpha 0).
            // (The sun slants: straight down, a glossy face seen straight down by an orthographic camera mirrors it everywhere.)
            var square = new Model3DGroup();
            square.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
            square.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            square.Children.Add(Model(Box(0, 0, 0, 0.2, 0.2, 0.01), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))));
            var ortho = GpuRenderer.Camera.Ortho(new Point3D(0, 0, 5), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 1, 0.1, double.PositiveInfinity);
            px = Draw(square, ortho, Colors.Transparent);
            var mid = At(px, Size / 2, Size / 2);
            int inside = (int)(Size / 2 + 0.08 * Size), outside = (int)(Size / 2 + 0.15 * Size);
            check("dik kamera", mid.R > 90 && mid.R > 2 * mid.G && At(px, inside, Size / 2).R > 90 && Alpha(px, outside, Size / 2) == 0,
                $"orta {mid}, kenar içi {At(px, inside, Size / 2)}, dışı alfa {Alpha(px, outside, Size / 2)}");

            // 7) A perspective camera with WPF's infinite far plane still draws (depth near / distance).
            px = Draw(red, new GpuRenderer.Camera(new Point3D(0.4, -0.4, 0.3), new Vector3D(-0.4, 0.4, -0.3), new Vector3D(0, 0, 1), 40, 0.01, double.PositiveInfinity), Colors.Transparent);
            var far = At(px, Size / 2, Size / 2);
            check("sonsuz uzak düzlem", far.R > 90 && far.R > 2 * far.G && Alpha(px, 2, 2) == 0, $"orta {far}, köşe alfa {Alpha(px, 2, 2)}");

            // 8) Cascades: from 6 m up over a long floor, a box 12 m ahead and a big one 40 m ahead both cast their shadow
            //    (one map fitted around the near one would miss the far one; one over 40 m would blur the near one).
            var field = new Model3DGroup();
            field.Children.Add(Sun(new Vector3D(0, 0.6, -0.8)));
            field.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            field.Children.Add(Model(Box(100, 0, -0.01, 200, 40, 0.02), Plastic(Colors.White)));
            field.Children.Add(Model(Box(12, 0, 0.25, 0.5, 0.5, 0.5), Plastic(Colors.Gray)));
            field.Children.Add(Model(Box(40, 0, 2, 4, 4, 4), Plastic(Colors.Gray)));
            var ahead = new Vector3D(1, 0, -0.2);
            ahead.Normalize();
            var walker = new GpuRenderer.Camera(new Point3D(0, 0, 6), ahead, new Vector3D(0, 0, 1), 40, 0.05, 500) { Focus = 12 };
            px = Draw(field, walker, Colors.Black);
            double nearShadow = Luma(At(px, Project(walker, 12, 0.45, 0))), nearLit = Luma(At(px, Project(walker, 12, -0.6, 0)));
            double farShadow = Luma(At(px, Project(walker, 40, 3.5, 0))), farLit = Luma(At(px, Project(walker, 40, -3.5, 0)));
            check("kademeli gölge", nearShadow < 0.6 * nearLit && farShadow < 0.6 * farLit,
                $"12 m: gölgede {nearShadow:0}, ışıkta {nearLit:0}; 40 m: gölgede {farShadow:0}, ışıkta {farLit:0}");

            // 9) [lod] 64 heavy balls (65 000 triangles each) 20 m away are drawn from their coarser versions: far fewer
            //    triangles and less GPU time, the same picture.
            var ball = Sphere(0.15, 256, 128);
            ball.Freeze();
            var balls = new Model3DGroup();
            balls.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
            balls.Children.Add(new AmbientLight(Color.FromRgb(0x40, 0x40, 0x40)));
            for (int bx = 0; bx < 8; bx++)
            for (int by = 0; by < 8; by++)
                balls.Children.Add(new GeometryModel3D(ball, Plastic(Color.FromRgb(0x30, 0x90, 0xD0))) { Transform = new TranslateTransform3D(20, (bx - 3.5) * 0.4, 0.3 + by * 0.4) });
            var watcher = new GpuRenderer.Camera(new Point3D(0, 0, 1.7), new Vector3D(1, 0, 0), new Vector3D(0, 0, 1), 20, 0.05, 100);
            (byte[] Pixels, int Triangles, double Ms) Balls(bool lod)
            {
                GpuRenderer.LodEnabled = lod;
                var pixels = Draw(balls, watcher, Colors.Black);
                int triangles = renderer.LastTriangles;
                double ms = 0;
                for (int f = 0; f < 12; f++)
                {
                    renderer.Render(target, mirror, watcher, Colors.Black);
                    if (f >= 4) ms += renderer.LastGpuMs / 8;
                }

                return (pixels, triangles, ms);
            }

            var full = Balls(false);
            var coarse = Balls(true);
            GpuRenderer.LodEnabled = true;
            double diff = 0;
            for (int q = 0; q < full.Pixels.Length; q += 4)
                diff += (Math.Abs(full.Pixels[q] - coarse.Pixels[q]) + Math.Abs(full.Pixels[q + 1] - coarse.Pixels[q + 1]) + Math.Abs(full.Pixels[q + 2] - coarse.Pixels[q + 2])) / 3.0;
            diff /= full.Pixels.Length / 4;
            check("uzak ağır modeller (LOD)", coarse.Triangles * 4 < full.Triangles && diff < 1.5,
                $"üçgen {full.Triangles} → {coarse.Triangles}, GPU {full.Ms:0.00} → {coarse.Ms:0.00} ms, piksel farkı ort. {diff:0.00}");

            // 9b) [oit] One mesh, two see-through sheets: a red one 20 cm above a blue one, the near one first among its
            //     triangles. Drawn one after another the far blue lands over the near red; blended in any order the near
            //     red shows most, as it does in front.
            var halves = new WriteableBitmap(2, 1, 96, 96, PixelFormats.Bgra32, null);
            halves.WritePixels(new System.Windows.Int32Rect(0, 0, 2, 1), new byte[] { 0, 0, 255, 0x80, 255, 0, 0, 0x80 }, 8, 0);
            halves.Freeze();
            var sheets = new MeshGeometry3D
            {
                Positions = new Point3DCollection
                {
                    new Point3D(-0.05, -0.05, 0.2), new Point3D(0.05, -0.05, 0.2), new Point3D(0.05, 0.05, 0.2), new Point3D(-0.05, 0.05, 0.2),
                    new Point3D(-0.05, -0.05, 0), new Point3D(0.05, -0.05, 0), new Point3D(0.05, 0.05, 0), new Point3D(-0.05, 0.05, 0),
                },
                // [kurulum-arm64] each sheet at its texel's centre: on the texture's edge (u = 0, 1) a filtering sampler reads half
                // the other texel on one rasterizer (ARM64's WARP) and none on another, and both sheets came out purple
                TextureCoordinates = new PointCollection
                {
                    new System.Windows.Point(0.25, 0.5), new System.Windows.Point(0.25, 0.5), new System.Windows.Point(0.25, 0.5), new System.Windows.Point(0.25, 0.5),
                    new System.Windows.Point(0.75, 0.5), new System.Windows.Point(0.75, 0.5), new System.Windows.Point(0.75, 0.5), new System.Windows.Point(0.75, 0.5),
                },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
            };
            var layered = new Model3DGroup();
            layered.Children.Add(Sun(new Vector3D(0, 0, -1)));
            layered.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x60, 0x60)));
            layered.Children.Add(new GeometryModel3D(sheets, new DiffuseMaterial(new ImageBrush(halves))));
            var above = new GpuRenderer.Camera(new Point3D(0, 0, 0.4), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 30, 0.01, 10);
            GpuRenderer.OitEnabled = false;
            var inOrder = At(Draw(layered, above, Colors.Black), Size / 2, Size / 2);
            GpuRenderer.OitEnabled = true;
            var anyOrder = At(Draw(layered, above, Colors.Black), Size / 2, Size / 2);
            check("saydam katmanlar sırasız (OIT)", inOrder.B > inOrder.R && anyOrder.R > 1.5 * anyOrder.B,
                $"sırayla {inOrder}, sırasız {anyOrder}");

            // 10) [instancing] The same 64 balls, each its own draw and then copies of one mesh in one draw: far fewer
            //     draw calls, the very same picture.
            GpuRenderer.InstancingEnabled = false;
            var alone = Draw(balls, watcher, Colors.Black);
            int aloneCalls = renderer.LastDrawCalls;
            GpuRenderer.InstancingEnabled = true;
            var together = Draw(balls, watcher, Colors.Black);
            int togetherCalls = renderer.LastDrawCalls;
            double same = 0;
            for (int q = 0; q < alone.Length; q += 4)
                same += (Math.Abs(alone[q] - together[q]) + Math.Abs(alone[q + 1] - together[q + 1]) + Math.Abs(alone[q + 2] - together[q + 2])) / 3.0;
            same /= alone.Length / 4;
            check("aynı ağın kopyaları (instancing)", aloneCalls >= 64 && togetherCalls * 8 <= aloneCalls && same < 0.01,
                $"çizim çağrısı {aloneCalls} → {togetherCalls}, piksel farkı ort. {same:0.000}");

            // 11) [optics] A 10 cm slab of water over a floor red far off and blue near, seen at 45°: the light bent at
            //     its surface reaches the floor nearer than the straight line, so the blue reaches higher up the picture
            //     than through a slab that does not bend light (the floor looks raised, as under water).
            var cam45 = new GpuRenderer.Camera(new Point3D(0.5, 0, 0.5), new Vector3D(-1, 0, -1), new Vector3D(0, 0, 1), 40, 0.01, 10);
            int Edge(double ior)
            {
                var pool = new Model3DGroup();
                pool.Children.Add(Sun(new Vector3D(-0.3, 0.4, -0.85)));
                pool.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x50)));
                pool.Children.Add(Model(Box(-0.25, 0, 0, 0.5, 1, 0.002), Plastic(Color.FromRgb(0xD0, 0x20, 0x20))));
                pool.Children.Add(Model(Box(0.25, 0, 0, 0.5, 1, 0.002), Plastic(Color.FromRgb(0x20, 0x40, 0xD0))));
                var water = Layers(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x30, 0x3F, 0x8F, 0xC9))), new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0xE0, 255, 255, 255)), 80));
                if (ior > 0) Optics.SetIor(water, ior);
                pool.Children.Add(Model(Box(0, 0, 0.06, 0.6, 0.6, 0.1), water));
                var pixels = Draw(pool, cam45, Colors.Black);
                for (int y = 0; y < Size; y++)
                {
                    var c = At(pixels, Size / 2, y);
                    if (c.B > c.R + 20) return y;
                }

                return Size;
            }

            // 12) [pbr] A printed part's layer lines under a slanting sun: with its relief the grooves catch the light
            //     differently from the crests, so the picture varies across the lines far more than the colour alone.
            double Ripple(bool relief)
            {
                var print = new Model3DGroup();
                print.Children.Add(Sun(new Vector3D(0.6, 0, -0.8)));
                print.Children.Add(new AmbientLight(Color.FromRgb(0x30, 0x30, 0x30)));
                var tile = RobotWin.Studio.World.SurfaceLook.Tile("baski", Colors.White)!;
                var ib = new ImageBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new System.Windows.Rect(0, 0, 0.02, 0.02) };
                ib.Freeze();
                var picture = new DiffuseMaterial(ib);
                if (relief)
                {
                    Pbr.SetRelief(picture, RobotWin.Studio.World.SurfaceLook.Relief("baski"));
                    Pbr.SetReliefAmount(picture, new System.Windows.Point(1, 0.3));
                }

                var plate = new MeshGeometry3D
                {
                    Positions = new Point3DCollection { new Point3D(-0.02, -0.02, 0), new Point3D(0.02, -0.02, 0), new Point3D(0.02, 0.02, 0), new Point3D(-0.02, 0.02, 0) },
                    TextureCoordinates = new PointCollection { new System.Windows.Point(0, 0.04), new System.Windows.Point(0.04, 0.04), new System.Windows.Point(0.04, 0), new System.Windows.Point(0, 0) },
                    TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
                };
                print.Children.Add(new GeometryModel3D(plate, Layers(picture, new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), 25))));
                var pixels = Draw(print, new GpuRenderer.Camera(new Point3D(0, 0, 0.06), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 30, 0.001, 1), Colors.Black);
                double sum = 0, sum2 = 0;
                int nn = 0;
                for (int y = Size / 4; y < 3 * Size / 4; y++)
                for (int x = Size / 4; x < 3 * Size / 4; x++)
                {
                    double l = Luma(At(pixels, x, y));
                    sum += l;
                    sum2 += l * l;
                    nn++;
                }

                return Math.Sqrt(Math.Max(0, sum2 / nn - sum * sum / nn / nn));
            }

            double flatRipple = Ripple(false), reliefRipple = Ripple(true);
            check("yüzey kabartması (normal haritası)", reliefRipple > 1.5 * flatRipple, $"parlaklık sapması: düz {flatRipple:0.0}, kabartmalı {reliefRipple:0.0}");

            // 13) [ao] A 10 cm box on a white floor lit mostly by the sky, seen at a slant: the floor at its foot gets less of
            //     the sky than the open floor beside it (6 mm from it 5 % darker or more, fading out over 2 cm), and only
            //     with ambient occlusion on.
            var foot = new Model3DGroup();
            foot.Children.Add(new DirectionalLight(Color.FromRgb(0x40, 0x40, 0x40), new Vector3D(0, 0, -1)));
            foot.Children.Add(new AmbientLight(Color.FromRgb(0x90, 0x90, 0x90)));
            foot.Children.Add(Model(Box(0, 0, 0, 1, 1, 0.002), Plastic(Colors.White)));
            foot.Children.Add(Model(Box(0, 0, 0.051, 0.1, 0.1, 0.1), Plastic(Colors.Gray)));
            var slant = new GpuRenderer.Camera(new Point3D(0.45, 0, 0.3), new Vector3D(-0.4, 0, -0.3), new Vector3D(0, 0, 1), 40, 0.01, 10);
            (double Foot, double Open) Floor(bool on)
            {
                GpuRenderer.AoEnabled = on;
                var pixels = Draw(foot, slant, Colors.Black);
                return (Luma(At(pixels, Project(slant, 0.056, 0, 0.001))), Luma(At(pixels, Project(slant, 0.056, 0.16, 0.001))));
            }

            string Probe()
            {
                GpuRenderer.AoEnabled = true;
                var on = Draw(foot, slant, Colors.Black);
                GpuRenderer.AoEnabled = false;
                var off = Draw(foot, slant, Colors.Black);
                var sb = new StringBuilder(" |");
                foreach (double x in new[] { 0.052, 0.056, 0.06, 0.07, 0.08, 0.1, 0.13 })
                    sb.Append($" {x * 1000:0}mm {Luma(At(on, Project(slant, x, 0, 0.001))):0}/{Luma(At(off, Project(slant, x, 0, 0.001))):0}");
                return sb.ToString();
            }

            var shaded = Floor(true);
            var flat = Floor(false);
            GpuRenderer.AoEnabled = true;
            check("ortam perdelemesi (AO)", shaded.Foot < 0.95 * shaded.Open && Math.Abs(flat.Foot - flat.Open) <= 0.02 * flat.Open,
                $"açık: dibinde {shaded.Foot:0}, açıkta {shaded.Open:0}; kapalı: dibinde {flat.Foot:0}, açıkta {flat.Open:0}" + Probe());

            mirror.Read(View(Model(Box(0, 0, 0, 0.1, 0.1, 0.1), LiquidLookMaterial())));
            float ior0 = mirror.Items.Count > 0 ? mirror.Items[0].Material.Ior : 0;
            int straight = Edge(0), bent = Edge(1.333);
            check("suda kırılma", Math.Abs(ior0 - 1.333f) < 1e-3 && straight < Size && bent < straight - 3,
                $"sıvının kırılma indisi {ior0:0.000}; mavinin başladığı satır: düz {straight}, kırılmış {bent}");

            target.Dispose();
        }

        // ================================================================ helpers

        /// <summary>[optics] Water's look as the world draws it (its refractive index from the core's liquid).</summary>
        private static Material LiquidLookMaterial() => RobotWin.Studio.World.LiquidLook.Material(RobotTwin.CoreSim.Mechanics.LiquidKind.Water, 0.5);

        private static Viewport3D View(Model3D content)
        {
            var view = new Viewport3D();
            view.Children.Add(new ModelVisual3D { Content = content });
            return view;
        }

        private static GeometryModel3D Model(MeshGeometry3D mesh, Material material) => new GeometryModel3D(mesh, material);

        /// <summary>A ball of <paramref name="seg"/> × <paramref name="rings"/> quads (two triangles each), smooth normals.</summary>
        private static MeshGeometry3D Sphere(double radius, int seg, int rings)
        {
            var m = new MeshGeometry3D();
            for (int r = 0; r <= rings; r++)
            {
                double th = Math.PI * r / rings;
                for (int s = 0; s <= seg; s++)
                {
                    double ph = 2 * Math.PI * s / seg;
                    var n = new Vector3D(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), Math.Cos(th));
                    m.Positions.Add((Point3D)(n * radius));
                    m.Normals.Add(n);
                }
            }

            for (int r = 0; r < rings; r++)
            for (int s = 0; s < seg; s++)
            {
                int a = r * (seg + 1) + s, b = a + seg + 1;
                m.TriangleIndices.Add(a);
                m.TriangleIndices.Add(b);
                m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(b);
                m.TriangleIndices.Add(b + 1);
            }

            return m;
        }

        private static MaterialGroup Layers(params Material[] layers)
        {
            var g = new MaterialGroup();
            foreach (var l in layers) g.Children.Add(l);
            return g;
        }

        private static Material Plastic(Color c) => Layers(new DiffuseMaterial(new SolidColorBrush(c)), new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), 30));

        private static DirectionalLight Sun(Vector3D direction) => new DirectionalLight(Color.FromRgb(0xC0, 0xC0, 0xC0), direction);

        /// <summary>A box centred at (x, y, z), its faces wound counter-clockwise seen from outside (WPF's front).</summary>
        private static MeshGeometry3D Box(double x, double y, double z, double sx, double sy, double sz)
        {
            var mesh = new MeshGeometry3D();
            var c = new Vector3D(x, y, z);
            void Face(Vector3D n, Vector3D u, Vector3D v)
            {
                int i = mesh.Positions.Count;
                foreach (var (a, b) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                {
                    mesh.Positions.Add((Point3D)(c + n + a * u + b * v));
                    mesh.Normals.Add(n);
                }

                foreach (int k in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(i + k);
            }

            double hx = sx / 2, hy = sy / 2, hz = sz / 2;
            Face(new Vector3D(hx, 0, 0), new Vector3D(0, hy, 0), new Vector3D(0, 0, hz));
            Face(new Vector3D(-hx, 0, 0), new Vector3D(0, 0, hz), new Vector3D(0, hy, 0));
            Face(new Vector3D(0, hy, 0), new Vector3D(0, 0, hz), new Vector3D(hx, 0, 0));
            Face(new Vector3D(0, -hy, 0), new Vector3D(hx, 0, 0), new Vector3D(0, 0, hz));
            Face(new Vector3D(0, 0, hz), new Vector3D(hx, 0, 0), new Vector3D(0, hy, 0));
            Face(new Vector3D(0, 0, -hz), new Vector3D(0, hy, 0), new Vector3D(hx, 0, 0));
            // The normals were the half extents: make them unit.
            for (int i = 0; i < mesh.Normals.Count; i++)
            {
                var n = mesh.Normals[i];
                n.Normalize();
                mesh.Normals[i] = n;
            }

            return mesh;
        }

        /// <summary>The column where a point at x on the floor (z = 0) shows, for the camera straight above at <paramref name="height"/> (30° wide).</summary>
        private static int PixelX(double x, double height) => (int)Math.Round(Size / 2.0 + x / (height * Math.Tan(15 * Math.PI / 180)) * Size / 2);

        private static (int R, int G, int B) At(byte[] px, int x, int y)
        {
            int i = (y * Size + x) * 4;
            return (px[i + 2], px[i + 1], px[i]);
        }

        /// <summary>The pixel where a world point shows, for a square target and a perspective camera.</summary>
        private static (int X, int Y) Project(GpuRenderer.Camera camera, double x, double y, double z)
        {
            var view = System.Numerics.Matrix4x4.CreateLookAt(camera.Position, camera.Position + camera.Look, camera.Up);
            var proj = System.Numerics.Matrix4x4.CreatePerspectiveFieldOfView(camera.HorizontalFov, 1, 0.01f, 1000);
            var p = System.Numerics.Vector4.Transform(new System.Numerics.Vector4((float)x, (float)y, (float)z, 1), view * proj);
            return ((int)Math.Round((p.X / p.W * 0.5 + 0.5) * Size), (int)Math.Round((0.5 - p.Y / p.W * 0.5) * Size));
        }

        private static (int R, int G, int B) At(byte[] px, (int X, int Y) at) => At(px, Math.Clamp(at.X, 0, Size - 1), Math.Clamp(at.Y, 0, Size - 1));

        private static int Alpha(byte[] px, int x, int y) => px[(y * Size + x) * 4 + 3];

        private static bool Near((int R, int G, int B) c, (int R, int G, int B) want, int tolerance) =>
            Math.Abs(c.R - want.R) <= tolerance && Math.Abs(c.G - want.G) <= tolerance && Math.Abs(c.B - want.B) <= tolerance;

        private static double Luma((int R, int G, int B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

        private static float Linear(byte v)
        {
            double c = v / 255.0;
            return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
        }
    }
}
