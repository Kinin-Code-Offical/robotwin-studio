using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Media3D;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;

namespace RobotWin.Studio.Render
{
    internal sealed partial class GpuRenderer
    {
        // [sonsuz-taban] The ground to the horizon (Render/GroundSheet.cs). A level plane's depth is linear over the screen,
        // seen in perspective (near / distance) or not: one triangle over the view with that depth is the whole plane, cut by
        // the depth range exactly at the horizon. Its pixels find their place on it from the eye (GroundPS).

        [StructLayout(LayoutKind.Sequential)]
        private struct GroundData
        {
            public Vector4 Ray0, RayX, RayY, Depth, Turn, Step, Coarse, Box, Floor, Fine, Bold, Map, Map2, Far;
        }

        private ID3D11VertexShader? _vsGround;
        private ID3D11PixelShader? _psGround;
        private ID3D11Buffer? _groundCb;
        private ID3D11ShaderResourceView? _groundPicture;
        private bool _groundOn;

        /// <summary>The place in <paramref name="period"/> steps, as a float that keeps its last digits however far out it is.</summary>
        private static float Within(double v, double period) => (float)(v - Math.Floor(v / period) * period);

        private static Vector3 Linear(System.Windows.Media.Color c)
        {
            static float L(byte v) => (float)(v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4));
            return new Vector3(L(c.R), L(c.G), L(c.B));
        }

        /// <summary>
        /// The frame's ground: where the plane lies on the screen, and where the eye is on its grid and on its picture (worked
        /// out in double precision: the lines stand still a hundred kilometres out). False when the view does not see it: from
        /// under it (the floor has no underside), or along it.
        /// </summary>
        private bool PrepareGround(SceneMirror scene, Camera camera, float aspect, float near, float far, System.Windows.Media.Color background)
        {
            _groundOn = false;
            if (scene.Ground is not { } g) return false;
            var fwd = Vector3.Normalize(camera.Look);
            var right = Vector3.Cross(fwd, camera.Up);
            if (right.LengthSquared() < 1e-12f) return false;
            right = Vector3.Normalize(right);
            var up = Vector3.Cross(right, fwd);
            double eyeX = scene.Origin.X + camera.Position.X, eyeY = scene.Origin.Y + camera.Position.Y;
            float below = (float)(g.Z - scene.Origin.Z - camera.Position.Z);   // the plane from the eye: negative under it
            float halfW = camera.Orthographic ? camera.Width / 2 : MathF.Tan(camera.HorizontalFov / 2), halfH = halfW / aspect;
            right *= halfW;
            up *= halfH;
            Vector4 depth;
            if (camera.Orthographic)
            {
                if (fwd.Z > -1e-4f) return false;
                // how far ahead: (below − x·right.z − y·up.z) / fwd.z; its depth: (far − that) / (far − near)
                float range = far - near;
                depth = new Vector4(right.Z / fwd.Z / range, up.Z / fwd.Z / range, (far - below / fwd.Z) / range, 0);
            }
            else
            {
                if (below >= 0) return false;
                float s = near / below;
                depth = new Vector4(right.Z * s, up.Z * s, fwd.Z * s, 0);
            }

            double turn = g.AngleDeg * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn);
            double dx = eyeX - g.OriginX, dy = eyeY - g.OriginY;
            double gx = dx * cos + dy * sin, gy = -dx * sin + dy * cos;   // the eye in the grid's turned frame
            double stepX = Math.Max(1e-4, g.StepX), stepY = Math.Max(1e-4, g.StepY), size = Math.Max(1e-3, g.PictureSize);
            _groundPicture = g.Picture != null ? Texture(g.Picture)?.View : null;
            float ca = background.A / 255f;
            var data = new GroundData
            {
                Ray0 = new Vector4(fwd, below),
                RayX = new Vector4(right, camera.Orthographic ? 1 : 0),
                RayY = new Vector4(up, (float)g.Roughness),
                Depth = depth,
                Turn = new Vector4((float)cos, (float)sin, (float)Math.Clamp(g.GridOpacity, 0, 1), g.Endless ? 1 : 0),
                Step = new Vector4((float)stepX, (float)stepY, Within(gx, stepX * 1e3), Within(gy, stepY * 1e3)),
                Coarse = new Vector4(Within(gx, stepX * 1e6), Within(gy, stepY * 1e6), (float)g.Metallic, 0),
                Box = new Vector4((float)(g.CenterX - eyeX), (float)(g.CenterY - eyeY), (float)g.HalfX, (float)g.HalfY),
                Floor = new Vector4(Linear(g.Floor), _groundPicture != null ? 1 : 0),
                Fine = new Vector4(Linear(g.Fine), (float)g.Tone),
                Bold = new Vector4(Linear(g.Bold), ca),
                // on the picture: right along +x, down along −y; the second time turned by 53.13° and 2.7 times as large
                Map = new Vector4(Within((eyeX - g.PictureX) / size, 1), Within((g.PictureY - eyeY) / size, 1), (float)(1 / size), g.Varied ? 1 : 0),
                Map2 = new Vector4(Within((0.6 * eyeX + 0.8 * eyeY) / (2.7 * size), 1), Within((-0.8 * eyeX + 0.6 * eyeY) / (2.7 * size), 1), Within(eyeX, 1024), Within(eyeY, 1024)),
                Far = new Vector4(background.R / 255f * ca, background.G / 255f * ca, background.B / 255f * ca, (float)Math.Max(1e-4, g.Haze))
            };
            if (_groundCb == null)
            {
                _vsGround = _device.CreateVertexShader(Code("GroundVS", "vs_" + _shaderModel));
                _psGround = _device.CreatePixelShader(Code("GroundPS", "ps_" + _shaderModel));
                _groundCb = _device.CreateBuffer((uint)Marshal.SizeOf<GroundData>(), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
            }

            _ctx.UpdateSubresource(in data, _groundCb);
            return _groundOn = true;
        }

        /// <summary>Draws the ground: its depth alone (before the ambient occlusion), or as it looks.</summary>
        private void DrawGround(bool depthOnly)
        {
            if (!_groundOn) return;
            _ctx.IASetInputLayout(null!);
            _ctx.VSSetShader(_vsGround);
            _ctx.VSSetConstantBuffer(5, _groundCb!);
            _ctx.RSSetState(_noCull);
            if (!depthOnly)
            {
                _ctx.PSSetShader(_psGround);
                _ctx.PSSetConstantBuffer(5, _groundCb!);
                _ctx.PSSetShaderResource(0, _groundPicture ?? _white);
                _ctx.PSSetSampler(0, _wrap);
            }

            _ctx.Draw(3, 0);
            if (!depthOnly) _ctx.PSSetShader(_ps);
            _ctx.IASetInputLayout(_layout);
            _ctx.VSSetShader(_vs);
            ResetFilter();
        }

        /// <summary>
        /// The box round the scene, with where its shadow falls on the ground (no further than six times its height: a sun at
        /// the horizon would stretch the shadow's map over a kilometre).
        /// </summary>
        private static void WithShadow(float ground, Vector3 sun, ref Vector3 min, ref Vector3 max)
        {
            if (sun.Z > -1e-3f || max.Z <= ground) return;
            float height = max.Z - ground;
            var flat = new Vector3(sun.X, sun.Y, 0) / -sun.Z * height;
            float length = flat.Length();
            if (length > 6 * height) flat *= 6 * height / length;
            min = Vector3.Min(min, new Vector3(min.X + flat.X, min.Y + flat.Y, ground));
            max = Vector3.Max(max, new Vector3(max.X + flat.X, max.Y + flat.Y, ground));
        }

        private void DisposeGround()
        {
            _vsGround?.Dispose();
            _psGround?.Dispose();
            _groundCb?.Dispose();
        }

        // ---------------------------------------------------------------- the shaders' code

        private static readonly ConcurrentDictionary<(string Entry, string Profile), Lazy<byte[]>> Compiled = new ConcurrentDictionary<(string, string), Lazy<byte[]>>();

        /// <summary>A shader's code: compiled once for all the renderers of the program.</summary>
        private static byte[] Code(string entry, string profile) =>
            Compiled.GetOrAdd((entry, profile), k => new Lazy<byte[]>(() => Compiler.Compile(Shaders.Source, k.Entry, "render", k.Profile, ShaderFlags.OptimizationLevel3, EffectFlags.None).ToArray(), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
}
