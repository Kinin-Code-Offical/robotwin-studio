using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using RobotTwin.CoreSim.Analysis;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RobotWin.Studio.Render
{
    internal sealed partial class GpuRenderer
    {
        // [buhar-hacim] Steam in the picture: each of the physics' steps a 3D texture (kept while it is shown), marched in a pass
        // over the view once everything see-through is drawn, up to what stands behind it. What is made here is made at the first
        // frame that shows any.

        [StructLayout(LayoutKind.Sequential)]
        private struct MediumData
        {
            public Vector4 Min0, Min1, Max0, Max1, Look, More;
        }

        private sealed class MediumTextures
        {
            public ID3D11Texture3D First = null!, Second = null!;
            public ID3D11Texture2D Map = null!;
            public ID3D11ShaderResourceView FirstView = null!, SecondView = null!, MapView = null!;
            public int LastUsed;

            public void Dispose()
            {
                FirstView.Dispose();
                SecondView.Dispose();
                MapView.Dispose();
                First.Dispose();
                Second.Dispose();
                Map.Dispose();
            }
        }

        private readonly Dictionary<Medium.Texels, MediumTextures> _media = new Dictionary<Medium.Texels, MediumTextures>();
        private ID3D11PixelShader? _psMedium;
        private System.Threading.Tasks.Task<(byte[] Code, ushort[] Eddies)>? _mediumMade;
        private ID3D11Buffer? _mediumCb;
        private ID3D11BlendState? _over;
        private ID3D11Texture3D? _eddyTex;
        private ID3D11ShaderResourceView? _eddyView;
        private ID3D11SamplerState? _eddyWrap;
        private int _mediumFrame;

        private static ushort[] Halves(float[] v)
        {
            var h = new ushort[v.Length];
            for (int i = 0; i < v.Length; i++) h[i] = BitConverter.HalfToUInt16Bits((Half)v[i]);
            return h;
        }

        private ID3D11Texture3D Volume(ushort[] texels, int nx, int ny, int nz)
        {
            var pin = GCHandle.Alloc(texels, GCHandleType.Pinned);
            try
            {
                return _device.CreateTexture3D(new Texture3DDescription(Format.R16G16B16A16_Float, (uint)nx, (uint)ny, (uint)nz, 1, BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, ResourceOptionFlags.None),
                    new SubresourceData(pin.AddrOfPinnedObject(), (uint)(8 * nx), (uint)(8 * nx * ny)));
            }
            finally
            {
                pin.Free();
            }
        }

        private MediumTextures Textures(Medium.Texels texels)
        {
            if (!_media.TryGetValue(texels, out var t))
            {
                var v = texels.Volume;
                var map = GCHandle.Alloc(texels.Map, GCHandleType.Pinned);
                try
                {
                    t = new MediumTextures
                    {
                        First = Volume(texels.First, v.Nx, v.Ny, v.Nz),
                        Second = Volume(texels.Second, v.Nx, v.Ny, v.Nz),
                        Map = _device.CreateTexture2D(new Texture2DDescription(Format.R32G32B32A32_Float, Medium.Texels.MapSize, 1, 1, 1, BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None),
                            new[] { new SubresourceData(map.AddrOfPinnedObject(), 16 * Medium.Texels.MapSize) })
                    };
                }
                finally
                {
                    map.Free();
                }

                t.FirstView = _device.CreateShaderResourceView(t.First);
                t.SecondView = _device.CreateShaderResourceView(t.Second);
                t.MapView = _device.CreateShaderResourceView(t.Map);
                _media[texels] = t;
            }

            t.LastUsed = _mediumFrame;
            return t;
        }

        private void DrawMedia(Target target, List<Medium> media, Camera camera, System.Windows.Media.Media3D.Vector3D origin)
        {
            var shown = media.Where(m => m.Now != null || m.Before != null).ToList();
            if (shown.Count == 0 || target.DepthView == null) return;
            _mediumFrame++;
            if (_psMedium == null)
            {
                // compiling it takes most of a second, the eddies a tenth: beside the interface, the steam a moment later (a picture waits for it)
                string sm = _device.FeatureLevel >= FeatureLevel.Level_11_0 ? "ps_5_0" : _device.FeatureLevel >= FeatureLevel.Level_10_1 ? "ps_4_1" : "ps_4_0";
                var making = _mediumMade ??= System.Threading.Tasks.Task.Run(() => (Compiler.Compile(Shaders.Source, "MediumPS", "render", sm, ShaderFlags.OptimizationLevel3, EffectFlags.None).ToArray(), Halves(SteamVolume.Noise)));
                if (!_waitThisFrame && App.SnapshotPath == null && !making.IsCompleted) return;   // (the window's own --snapshot shows the live frame)
                var (code, eddies) = making.GetAwaiter().GetResult();
                _psMedium = _device.CreatePixelShader(code);
                _mediumCb = _device.CreateBuffer((uint)Marshal.SizeOf<MediumData>(), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
                _over = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha));
                _eddyTex = Volume(eddies, SteamVolume.NoiseSize, SteamVolume.NoiseSize, SteamVolume.NoiseSize);
                _eddyView = _device.CreateShaderResourceView(_eddyTex);
                _eddyWrap = _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Wrap, 0, 1, ComparisonFunction.Never, 0, float.MaxValue));
            }

            bool ms = target.Samples > 1;
            _ctx.OMSetRenderTargets(target.Rtv!, (ID3D11DepthStencilView)null!);
            _ctx.OMSetBlendState(_over);
            _ctx.RSSetState(_noCull);
            _ctx.IASetInputLayout(null!);
            _ctx.VSSetShader(_vsFull);
            _ctx.PSSetShader(_psMedium);
            _ctx.PSSetShaderResource(ms ? 6u : 7u, target.DepthView);
            _ctx.PSSetShaderResource(1, _shadowSrv);
            _ctx.PSSetSampler(1, _shadowCmp);
            _ctx.PSSetSampler(4, _linearClamp);
            _ctx.PSSetSampler(5, _eddyWrap!);
            _ctx.PSSetShaderResource(19, _eddyView!);
            _ctx.PSSetConstantBuffer(4, _mediumCb!);
            Vector3 V(RobotTwin.CoreSim.Mechanics.Vec3 v) => new Vector3((float)(v.X - origin.X), (float)(v.Y - origin.Y), (float)(v.Z - origin.Z));
            float Away(Medium m)
            {
                var v = (m.Now ?? m.Before)!.Volume;
                return ((V(v.Min) + V(v.Max)) / 2 - camera.Position).LengthSquared();
            }

            foreach (var m in shown.OrderByDescending(Away))
            {
                var (a, b) = (m.Before?.Volume, m.Now?.Volume);
                var any = (b ?? a)!;
                var data = new MediumData
                {
                    Min0 = a != null ? new Vector4(V(a.Min), 1) : default, Max0 = a != null ? new Vector4(V(a.Max), 0) : Vector4.One,
                    Min1 = b != null ? new Vector4(V(b.Min), 1) : default, Max1 = b != null ? new Vector4(V(b.Max), 0) : Vector4.One,
                    Look = new Vector4((float)Math.Clamp(m.Blend, 0, 1), (float)(m.Time % 4096), any.Grain, any.Colours != null ? 1 : 0),
                    More = new Vector4(_quality switch { "low" => 24, "medium" => 48, _ => 96 }, (float)SteamVolume.Uneven, (float)SteamVolume.Carried, (float)SteamVolume.Reach)
                };
                _ctx.UpdateSubresource(in data, _mediumCb!);
                if (m.Before != null)
                {
                    var t = Textures(m.Before);
                    _ctx.PSSetShaderResource(13, t.FirstView);
                    _ctx.PSSetShaderResource(14, t.SecondView);
                    _ctx.PSSetShaderResource(17, t.MapView);
                }

                if (m.Now != null)
                {
                    var t = Textures(m.Now);
                    _ctx.PSSetShaderResource(15, t.FirstView);
                    _ctx.PSSetShaderResource(16, t.SecondView);
                    _ctx.PSSetShaderResource(18, t.MapView);
                }

                _ctx.Draw(3, 0);
            }

            for (uint s = 13; s <= 19; s++) _ctx.PSSetShaderResource(s, null!);
            _ctx.PSSetShaderResource(ms ? 6u : 7u, null!);
            _ctx.IASetInputLayout(_layout);
            _ctx.VSSetShader(_vs);
            _ctx.PSSetShader(_ps);
            _ctx.OMSetRenderTargets(target.Rtv!, target.Dsv);
            _ctx.OMSetDepthStencilState(_sceneRead, 0);
            _boundRaster = null;
            _boundMesh = null;
            _boundIndices = null;
            // the steps no view has shown for a while
            if (_media.Count > 2 * shown.Count)
                foreach (var old in _media.Where(q => _mediumFrame - q.Value.LastUsed > 6).ToList())
                {
                    old.Value.Dispose();
                    _media.Remove(old.Key);
                }
        }

        private void DisposeMedia()
        {
            foreach (var t in _media.Values) t.Dispose();
            _media.Clear();
            _psMedium?.Dispose();
            _mediumCb?.Dispose();
            _over?.Dispose();
            _eddyView?.Dispose();
            _eddyTex?.Dispose();
            _eddyWrap?.Dispose();
        }
    }
}
