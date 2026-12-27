namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [render] The GPU renderer's shaders (HLSL, compiled once at start): physically based shading (GGX microfacets,
    /// Smith shadowing, Schlick Fresnel, energy-conserving diffuse), a hemisphere of sky and ground light, the sun's shadow
    /// filtered over 3 × 3 taps, and filmic tone mapping (ACES) to sRGB. Matrices are row-major, multiplied as row
    /// vectors (v·M), the same convention as WPF's Matrix3D and System.Numerics.
    /// </summary>
    internal static class Shaders
    {
        public const string Source = @"
cbuffer Frame : register(b0)
{
    row_major float4x4 ViewProj;
    row_major float4x4 LightViewProj[3];   // the sun's shadow, one map per cascade along the view
    float3 CameraPos;   float Exposure;
    float3 SunDir;      float ShadowTexel;      // SunDir: the way the light travels
    float3 SunColor;    float ShadowsOn;
    float3 SkyColor;    float AmbientScale;
    float3 GroundColor; float FillCount;
    float4 FillDir[3];
    float4 FillColor[3];
    float4 Cascades;      // xyz: where each cascade ends along the view; w: how many
    float4 CascadeBias;   // xyz: a shadow texel in each map's depth units
    float4 CameraDir;     // xyz: the way the camera looks; w: the see-through layers' distance scale (10 / focus)
    row_major float4x4 InvViewProj;   // a pixel's depth back to where it is
    float4 Ao;            // x: on, y: the radius looked around (m), z: the view's pictures have samples, w: strength
    float4 AoSize;        // the view's size in pixels (xy) and its inverse (zw)
};

cbuffer CascadePass : register(b3)
{
    uint CascadeIndex;   // the map the shadow pass draws now
    uint3 CascadePad;
};

// Every object of the frame in one buffer, written once a frame; a draw names its object through the instance number.
struct ObjectData
{
    row_major float4x4 World;
    row_major float4x4 NormalMatrix;
    float4 BaseColor;
    float3 Emissive;    float Roughness;
    float  Metallic;    float HasTexture;   float Unlit;   float Mark;   // Mark: an annotation (no occlusion on it)
    float4 UvTransform;   // uv * xy + zw: the brush's own mapping (its viewport, or the texture coordinates' bounds)
    float4 Overlay;       // diffuse layers over the first (charring, a tint): their colour and coverage
    float4 GlowUv;        // the glowing picture's own mapping
    float4 GlowTint;      // its tint; w: there is one
    float4 Optics;        // x: refractive index (0: light goes through unbent), y: how far light goes through it (m)
    float4 Relief;        // x: has a relief map, y: how strongly it tilts the light, z: how much the roughness follows its height
};

StructuredBuffer<ObjectData> Objects : register(t3);

cbuffer Lamps : register(b2)
{
    float4 LampInfo;        // x: how many
    float4 LampPos[16];     // xyz: where, w: range
    float4 LampColor[16];   // rgb: radiance, w: 1 for a spot
    float4 LampAtten[16];   // constant, linear, quadratic; w: cos of half the inner cone
    float4 LampDir[16];     // xyz: the way a spot points, w: cos of half the outer cone
};

Texture2D    Albedo    : register(t0);
Texture2DArray ShadowMap : register(t1);
Texture2D    GlowMap   : register(t2);
Texture2D    Behind    : register(t4);   // the scene behind the see-through things, for refraction
SamplerState Linear    : register(s0);
SamplerState GlowSampler : register(s2);
SamplerState BehindSampler : register(s3);
Texture2D<float>   AoMap        : register(t5);   // how open each pixel is to the sky (1: wholly)
Texture2DMS<float> SceneDepthMs : register(t6);   // the opaque things' depth, multisampled
Texture2D<float>   SceneDepth1  : register(t7);   // … or not
SamplerState LinearClamp : register(s4);
Texture2D    ReliefMap : register(t8);   // rgb: the surface's tilt (tangent space), a: its height; mapped as the picture
SamplerComparisonState ShadowCmp : register(s1);

struct VSIn  { float3 Pos : POSITION; float3 Nrm : NORMAL; float2 Uv : TEXCOORD0; uint Object : OBJECT; uint Number : SV_VertexID; };
struct PSIn  { float4 Pos : SV_POSITION; float3 WorldPos : TEXCOORD0; float3 Nrm : TEXCOORD1; float2 Uv : TEXCOORD2; float2 GlowUv : TEXCOORD4; nointerpolation uint Object : OBJECT; };

// [gpu-cizgi] An edge of a mesh (Render/LineSet.cs): Pos one of its ends, Nrm the way to the other, Uv the two faces' normals packed.
float3 Unfolded(float packed)
{
    float2 p = float2(floor(packed / 1024), fmod(packed, 1024)) / 1023 * 2 - 1;
    float3 n = float3(p, 1 - abs(p.x) - abs(p.y));
    if (n.z < 0) n.xy = (1 - abs(n.yx)) * (n.xy >= 0 ? 1 : -1);
    return normalize(n);
}

PSIn EdgeVertex(VSIn v, ObjectData ob)
{
    PSIn o = (PSIn)0;
    o.Object = v.Object;
    o.Pos = float4(0, 0, -1, 1);   // (not drawn)
    float3 here = mul(float4(v.Pos, 1), ob.World).xyz, there = mul(float4(v.Pos + v.Nrm, 1), ob.World).xyz;
    bool second = (v.Number & 2) != 0;
    bool side = ((v.Number ^ (v.Number >> 1)) & 1) != 0;
    if (dot(v.Nrm, v.Nrm) == 0)
    {
        // a point: a square round it, unless its next one would touch it
        float4 at = mul(float4(here, 1), ViewProj);
        if (at.w <= 0) return o;
        float unit = length(mul(float4(1, 0, 0, 0), ob.World).xyz) * length(float3(ViewProj._11, ViewProj._21, ViewProj._31)) * AoSize.x / 2 / at.w;
        if (v.Uv.x * unit < 2 * ob.Optics.y) return o;
        at.xy += float2(second ? 1 : -1, side ? 1 : -1) * ob.Optics.y / AoSize.xy * at.w;
        at.z = min(at.w, at.z * 1.002);
        o.Pos = at;
        o.WorldPos = here;
        o.Nrm = float3(0, 0, 1);
        return o;
    }

    if (ob.Optics.w > 0.5 && v.Uv.y < 1.5e6)
    {
        float3 look = (here + there) / 2 - CameraPos;
        float3 one = mul(float4(Unfolded(v.Uv.x), 0), ob.NormalMatrix).xyz, two = mul(float4(Unfolded(v.Uv.y), 0), ob.NormalMatrix).xyz;
        if (dot(one, look) < 0 == dot(two, look) < 0) return o;
    }

    float4 a = mul(float4(here, 1), ViewProj), b = mul(float4(there, 1), ViewProj);
    float near = 1e-4 * max(abs(a.w), abs(b.w));
    if (a.w <= near && b.w <= near) return o;
    if (a.w < near) a = lerp(a, b, (near - a.w) / (b.w - a.w));   // the part of it before the eye
    if (b.w < near) b = lerp(b, a, (near - b.w) / (a.w - b.w));
    float2 along = (b.xy / b.w - a.xy / a.w) * AoSize.xy / 2;
    float length2 = dot(along, along);
    if (length2 < 0.6) return o;   // (under a pixel: a fine mesh seen from afar is not a black one)
    float2 across = float2(-along.y, along.x) / sqrt(length2) * (second ? -1 : 1) * (side ? 1 : -1);
    a.xy += across * ob.Optics.y / AoSize.xy * a.w;
    a.z = min(a.w, a.z * 1.0015);   // over the faces it lies between
    o.Pos = a;
    o.WorldPos = here;
    o.Nrm = float3(0, 0, 1);
    return o;
}

PSIn VS(VSIn v)
{
    ObjectData ob = Objects[v.Object];
    if (ob.Optics.z > 0.5) return EdgeVertex(v, ob);
    PSIn o;
    float4 wp = mul(float4(v.Pos, 1), ob.World);
    o.WorldPos = wp.xyz;
    o.Pos = mul(wp, ViewProj);
    o.Nrm = mul(float4(v.Nrm, 0), ob.NormalMatrix).xyz;
    o.Uv = v.Uv * ob.UvTransform.xy + ob.UvTransform.zw;
    o.GlowUv = v.Uv * ob.GlowUv.xy + ob.GlowUv.zw;
    o.Object = v.Object;
    return o;
}

float4 VSDepth(VSIn v) : SV_POSITION
{
    return mul(mul(float4(v.Pos, 1), Objects[v.Object].World), LightViewProj[CascadeIndex]);
}

static const float PI = 3.14159265;

float D_GGX(float nh, float a)
{
    float a2 = a * a;
    float d = nh * nh * (a2 - 1) + 1;
    return a2 / (PI * d * d);
}

float G_Smith(float nv, float nl, float a)
{
    float k = (a + 1) * (a + 1) / 8;
    return (nv / (nv * (1 - k) + k)) * (nl / (nl * (1 - k) + k));
}

float3 F_Schlick(float vh, float3 f0)
{
    return f0 + (1 - f0) * pow(1 - vh, 5);
}

float3 Light(float3 n, float3 v, float3 l, float3 radiance, float3 albedo, float3 f0, float a, float metal)
{
    float nl = saturate(dot(n, l));
    if (nl <= 0) return 0;
    float3 h = normalize(v + l);
    float nv = max(dot(n, v), 1e-4), nh = saturate(dot(n, h)), vh = saturate(dot(v, h));
    float3 f = F_Schlick(vh, f0);
    float3 spec = D_GGX(nh, a) * G_Smith(nv, nl, a) * f / (4 * nv * nl + 1e-4);
    float3 diff = (1 - f) * (1 - metal) * albedo / PI;
    return (diff + spec) * radiance * nl;
}

float ShadowIn(float3 wp, float3 n, int k)
{
    // [golge-sac] a face the light grazes is asked a texel and a half off itself: over the taps' width its own depth
    // changes by more than any bias, and it threw stripes of shadow on itself
    float nl = saturate(dot(n, -SunDir));
    float texel = 2 * ShadowTexel / max(1e-9, length(float3(LightViewProj[k]._11, LightViewProj[k]._21, LightViewProj[k]._31)));
    float4 lp = mul(float4(wp + n * (1.6 * texel * sqrt(1 - nl * nl)), 1), LightViewProj[k]);
    float3 p = lp.xyz / lp.w;
    float2 uv = float2(p.x * 0.5 + 0.5, 0.5 - p.y * 0.5);
    if (uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1 || p.z > 1) return 1;
    float bias = CascadeBias[k] * 1.5 * (1 + 2 * (1 - saturate(dot(n, -SunDir))));
    float sum = 0;
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
        sum += ShadowMap.SampleCmpLevelZero(ShadowCmp, float3(uv + float2(x, y) * ShadowTexel, k), p.z - bias);
    return sum / 9;
}

// The sun's shadow from the cascade that covers this depth along the view; over the last 15 % of a cascade it fades
// into the next one (the last one fades out), so no seam shows where one map hands over to the next.
float Shadow(float3 wp, float3 n)
{
    if (ShadowsOn < 0.5) return 1;
    float depth = dot(wp - CameraPos, CameraDir.xyz);
    int count = (int)Cascades.w;
    float start = 0;
    for (int k = 0; k < count; k++)
    {
        float end = Cascades[k];
        if (depth <= end)
        {
            float s = ShadowIn(wp, n, k);
            float blend = lerp(start, end, 0.85);
            float t = saturate((depth - blend) / max(end - blend, 1e-6));
            if (t > 0) s = lerp(s, k + 1 < count ? ShadowIn(wp, n, k + 1) : 1, t);
            return s;
        }

        start = end;
    }

    return 1;
}

float3 Aces(float3 x)
{
    return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
}

float3 ToSrgb(float3 c)
{
    return c <= 0.0031308 ? 12.92 * c : 1.055 * pow(c, 1 / 2.4) - 0.055;
}

float3 ToLinear(float3 c)
{
    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
}

// ---- [ao] ambient occlusion: from the opaque things' depth, how much of a pixel's hemisphere the scene closes off

float DepthAt(int2 px)
{
    px = clamp(px, int2(0, 0), int2(AoSize.xy) - 1);
    return Ao.z > 0.5 ? SceneDepthMs.Load(px, 0) : SceneDepth1.Load(int3(px, 0));
}

float3 WorldAt(float2 px, float depth)
{
    float2 ndc = float2(px.x * AoSize.z * 2 - 1, 1 - px.y * AoSize.w * 2);
    float4 w = mul(float4(ndc, depth, 1), InvViewProj);
    return w.xyz / w.w;
}

float4 FullscreenVS(uint id : SV_VertexID) : SV_POSITION
{
    float2 t = float2((id << 1) & 2, id & 2);
    return float4(t * float2(2, -2) + float2(-1, 1), 0, 1);
}

// The step to the nearer of a pixel's two neighbours along one way (across an edge the other one is far off).
float3 Step(float2 px, float3 p, float2 d)
{
    float da = DepthAt(int2(px + d)), db = DepthAt(int2(px - d));
    float3 a = da > 0 ? WorldAt(px + d, da) - p : float3(1e9, 1e9, 1e9);
    float3 b = db > 0 ? p - WorldAt(px - d, db) : float3(1e9, 1e9, 1e9);
    return dot(a, a) < dot(b, b) ? a : b;
}

float AoPS(float4 pos : SV_POSITION) : SV_TARGET
{
    float2 px = pos.xy;
    float d = DepthAt(int2(px));
    if (d <= 0) return 1;   // nothing drawn here (reversed depth: 0 is infinitely far)
    float3 p = WorldAt(px, d);
    float3 toEye = CameraPos - p;
    float3 n = cross(Step(px, p, float2(1, 0)), Step(px, p, float2(0, 1)));
    n = dot(n, n) > 1e-20 ? normalize(n) : normalize(toEye);
    if (dot(n, toEye) < 0) n = -n;
    float radius = Ao.y;
    float lin = dot(p - CameraPos, CameraDir.xyz);
    // the samples turn from pixel to pixel (interleaved gradient noise), so twelve of them leave no pattern once smoothed
    float turn = 6.2831853 * frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
    float3 t = normalize(abs(n.z) < 0.99 ? cross(n, float3(0, 0, 1)) : cross(n, float3(1, 0, 0)));
    float3 b = cross(n, t);
    float closed = 0;
    [loop] for (int k = 0; k < 12; k++)
    {
        // cosine-weighted over the hemisphere, each reaching its own way out to the radius
        float u = (k + 0.5) / 12;
        float a = k * 2.3999632 + turn;
        float r = sqrt(u);
        float3 dir = t * (r * cos(a)) + b * (r * sin(a)) + n * sqrt(1 - u);
        float reach = radius * lerp(0.2, 1.0, frac(u * 7.0 + turn * 0.159));
        float3 s = p + n * (radius * 0.02) + dir * reach;
        float4 c = mul(float4(s, 1), ViewProj);
        if (c.w <= 1e-6) continue;
        float2 spx = float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5) * AoSize.xy;
        if (any(spx < 0) || any(spx >= AoSize.xy)) continue;
        float sd = DepthAt(int2(spx));
        if (sd <= 0) continue;
        float sceneLin = dot(WorldAt(spx, sd) - CameraPos, CameraDir.xyz);
        float behind = dot(s - CameraPos, CameraDir.xyz) - sceneLin;   // > 0: the scene's surface is in front of the sample
        if (behind > radius * 0.02)
            closed += smoothstep(0, 1, radius / max(abs(lin - sceneLin), 1e-6));   // far in front: another thing, no shade
    }

    return saturate(1 - Ao.w * closed / 12);
}

// The occlusion at a pixel, smoothed over 4 × 4 pixels (four filtered taps) so the samples' turn does not show.
float Occlusion(float2 px)
{
    float2 q = px * AoSize.zw;
    float2 e = AoSize.zw;
    return 0.25 * (AoMap.SampleLevel(LinearClamp, q + float2(-0.5, -0.5) * e, 0) + AoMap.SampleLevel(LinearClamp, q + float2(1.5, -0.5) * e, 0)
                 + AoMap.SampleLevel(LinearClamp, q + float2(-0.5, 1.5) * e, 0) + AoMap.SampleLevel(LinearClamp, q + float2(1.5, 1.5) * e, 0));
}

// [kurulum-arm64] A face whose picture coordinates do not change across it (one colour of a palette picture) has no
// gradient: it reads the sharpest level, not whatever a rasterizer makes of 0/0 (ARM64's WARP took the smallest, the
// picture's average colour)
float4 Picture(Texture2D map, float2 uv, float2 d1, float2 d2)
{
    return any(d1) || any(d2) ? map.SampleGrad(Linear, uv, d1, d2) : map.SampleLevel(Linear, uv, 0);
}

// The light a surface sends to the eye: the sun's, the fills', the lamps' and the surroundings' (open: how much of these reaches it).
float3 Lit(float3 wp, float3 n, float3 v, float3 albedo, float rough, float metal, float open)
{
    float a = max(rough * rough, 0.002);
    float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metal);

    float3 c = Light(n, v, -SunDir, SunColor, albedo, f0, a, metal) * Shadow(wp, n);
    for (int k = 0; k < (int)FillCount; k++)
        c += Light(n, v, -FillDir[k].xyz, FillColor[k].rgb, albedo, f0, a, metal);

    // Lamps and LEDs, lit per pixel (WPF lights per vertex): a real pool of light on the floor.
    for (int j = 0; j < (int)LampInfo.x; j++)
    {
        float3 d = LampPos[j].xyz - wp;
        float dist = length(d);
        if (dist > LampPos[j].w) continue;
        float3 l = d / max(dist, 1e-6);
        float att = 1 / max(LampAtten[j].x + LampAtten[j].y * dist + LampAtten[j].z * dist * dist, 1e-4);
        if (LampColor[j].w > 0.5)
            att *= smoothstep(LampDir[j].w, max(LampAtten[j].w, LampDir[j].w + 1e-4), dot(-l, LampDir[j].xyz));
        c += Light(n, v, l, LampColor[j].rgb * att, albedo, f0, a, metal);
    }

    // Light from the sky above and the ground below: diffusely, and mirrored in the reflected direction, weighted by the
    // split-sum environment BRDF (Karis' analytic fit), so a rough plastic is not lit up like a mirror at grazing angles.
    float nv = saturate(dot(n, v));
    float3 hemi = lerp(GroundColor, SkyColor, n.z * 0.5 + 0.5) * AmbientScale;
    float3 r = reflect(-v, n);
    float3 hemiSpec = lerp(GroundColor, SkyColor, saturate(lerp(r.z, n.z, rough) * 0.5 + 0.5)) * AmbientScale;
    float4 q = rough * float4(-1, -0.0275, -0.572, 0.022) + float4(1, 0.0425, 1.04, -0.04);
    float a004 = min(q.x * q.x, exp2(-9.28 * nv)) * q.x + q.y;
    float2 ab = float2(-1.04, 1.04) * a004 + q.zw;
    float3 envSpec = f0 * ab.x + ab.y;
    // The workshop around the scene is dim (dark walls, a few lamps): what a glossy surface mirrors is darker than the
    // light that reaches it from all sides, so the mirrored part is weighed down (a red wire stays red, not pink).
    return c + (hemi * albedo * (1 - metal) * (1 - envSpec) + hemiSpec * envSpec * lerp(0.4, 1.0, metal)) * open;
}

float4 PS(PSIn i, bool front : SV_IsFrontFace) : SV_TARGET
{
    ObjectData ob = Objects[i.Object];
    float4 base = ob.BaseColor;
    float2 duv1 = ddx(i.Uv), duv2 = ddy(i.Uv);
    if (ob.HasTexture > 0.5)
    {
        float4 t = Picture(Albedo, i.Uv, duv1, duv2);
        base.rgb *= ToLinear(t.rgb);
        base.a *= t.a;
    }

    base.rgb = lerp(base.rgb, ob.Overlay.rgb, ob.Overlay.a);
    base.a = base.a + ob.Overlay.a * (1 - base.a);

    // Light of its own only: its colour as chosen, added to what is behind (blended One + One).
    if (ob.Unlit > 0.5) return float4(ToSrgb(saturate(base.rgb)) * base.a, 0);

    float3 n = normalize(i.Nrm);
    if (!front) n = -n;
    float3 v = normalize(CameraPos - i.WorldPos);
    float rough = ob.Roughness;
    // [pbr] The surface's relief (a print's layer grooves, a brush's scratches, wood's rings) tilts the normal: its frame
    // comes from how the picture's coordinates run across the face (the mesh has no tangents: the picture is projected
    // per face), and the roughness follows the height.
    float3 dp1 = ddx(i.WorldPos), dp2 = ddy(i.WorldPos);
    if (ob.Relief.x > 0.5)
    {
        float4 rm = Picture(ReliefMap, i.Uv, duv1, duv2);
        float3 dp2perp = cross(dp2, n), dp1perp = cross(n, dp1);
        float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
        float3 B = dp2perp * duv1.y + dp1perp * duv2.y;
        float m2 = max(dot(T, T), dot(B, B));
        if (m2 > 1e-30)
        {
            float s = rsqrt(m2);
            float3 tn = float3((rm.xy * 2 - 1) * ob.Relief.y, 1);
            float3 bent = normalize(tn.x * T * s + tn.y * B * s + tn.z * n);
            if (dot(bent, v) > 0) n = bent;   // never turned away from the eye
        }

        rough = saturate(rough * lerp(1 + ob.Relief.z, 1 - ob.Relief.z, rm.a));
    }

    // [ao] what the scene around closes off of the sky dims the sky's and the ground's light (opaque things only: they
    // alone are in the depth the occlusion was found from)
    float open = Ao.x > 0.5 && base.a > 0.99 && ob.Mark < 0.5 ? Occlusion(i.Pos.xy) : 1;
    float3 c = Lit(i.WorldPos, n, v, base.rgb, rough, ob.Metallic, open);
    c += ob.Emissive;
    if (ob.GlowTint.w > 0.5)
    {
        float4 g = GlowMap.Sample(GlowSampler, i.GlowUv);
        c += ToLinear(g.rgb) * g.a * ob.GlowTint.rgb;
    }
    float3 shaded = ToSrgb(Aces(c * Exposure));
    if (ob.Optics.x > 1)
    {
        // Water and glass bend the light by Snell's law: from the air into it on its near side, out of it on its far side
        // (where a ray inside meets the surface too steeply it is reflected whole). What shows through is the scene where
        // the bent ray is once it has crossed the thing, seen through its own colour as much as it lets light through.
        float eta = front ? 1 / ob.Optics.x : ob.Optics.x;
        float3 t = refract(-v, n, eta);
        if (dot(t, t) < 1e-6) t = reflect(-v, n);
        float w, h;
        Behind.GetDimensions(w, h);
        float2 here = i.Pos.xy / float2(w, h);
        float4 p = mul(float4(i.WorldPos + t * ob.Optics.y, 1), ViewProj);
        float2 uv = p.w > 1e-6 ? float2(p.x / p.w * 0.5 + 0.5, 0.5 - p.y / p.w * 0.5) : here;
        if (any(uv < 0) || any(uv > 1)) uv = here;
        float4 behind = Behind.SampleLevel(BehindSampler, uv, 0);
        // As the alpha blend would put it over the picture (premultiplied), with the bent picture in place of the straight one.
        return float4(lerp(behind.rgb, shaded, base.a), lerp(behind.a, 1, base.a));
    }

    return float4(shaded, base.a);
}

// ---- [sonsuz-taban] the ground: a level plane from under the eye to the horizon (Render/GpuRenderer.Ground.cs)

cbuffer Ground : register(b5)
{
    float4 GroundRay0;    // xyz: the way the view looks; w: the plane's height from the eye (negative: under it)
    float4 GroundRayX;    // xyz: to the view's right edge; w: 1 for an orthographic view
    float4 GroundRayY;    // xyz: to its upper edge; w: the ground's roughness
    float4 GroundDepth;   // its depth at a place of the screen: x across, y up, z in the middle
    float4 GroundTurn;    // xy: the grid's turn (cos, sin); z: how strongly its lines show; w: 1 for an endless floor
    float4 GroundStep;    // xy: the fine lines' spacing; zw: the eye on the grid, within a thousand of them
    float4 GroundCoarse;  // xy: the eye on the grid, within a million; z: metalness
    float4 GroundBox;     // xy: the floor's middle from the eye; zw: half its size
    float4 GroundFloor;   // rgb: the bare floor; w: 1 when it has a picture
    float4 GroundFine;    // rgb: the fine lines; w: the picture's brightness
    float4 GroundBold;    // rgb: every tenth line; w: the background's coverage
    float4 GroundMap;     // xy: the eye on the picture; z: pictures a metre; w: 1 when its repeat is to be hidden
    float4 GroundMap2;    // xy: the eye on its turned, larger copy; zw: the eye within 1024 m (for the noise)
    float4 GroundFar;     // rgb: the colour behind the scene; w: the slope under the horizon where the ground begins to fade into it
};

float4 GroundVS(uint id : SV_VertexID) : SV_POSITION
{
    float2 at = float2((id << 1) & 2, id & 2) * float2(2, -2) + float2(-1, 1);
    return float4(at, dot(GroundDepth.xyz, float3(at, 1)), 1);
}

// How much of a pixel the lines every 'cell' cover, each 'wide' pixels across whatever the distance; per is a pixel's
// size on the ground. Lines closer than ten pixels fade, gone at two: they would only shimmer.
float GridLines(float2 p, float2 cell, float2 per, float wide)
{
    float2 d = max(per / cell, 1e-7);
    float2 off = abs(frac(p / cell + 0.5) - 0.5) / d;
    float2 c = saturate(wide * 0.5 + 0.5 - off) * (1 - smoothstep(0.1, 0.45, d));
    return c.x + c.y - c.x * c.y;
}

float GroundHash(int2 c)
{
    uint h = (uint)c.x * 374761393u + (uint)c.y * 668265263u;
    h = (h ^ (h >> 13)) * 1274126177u;
    return (h ^ (h >> 16)) / 4294967295.0;
}

// A slow noise (0 … 1) that repeats every 1024 m: cells of a power of two metres.
float GroundNoise(float2 p, float cell)
{
    int wrap = (int)(1024 / cell) - 1;
    float2 q = p / cell, c = floor(q), f = q - c;
    f = f * f * (3 - 2 * f);
    int2 i = (int2)c;
    return lerp(lerp(GroundHash(i & wrap), GroundHash((i + int2(1, 0)) & wrap), f.x),
                lerp(GroundHash((i + int2(0, 1)) & wrap), GroundHash((i + int2(1, 1)) & wrap), f.x), f.y);
}

float4 GroundPS(float4 pos : SV_POSITION) : SV_TARGET
{
    float4 behind = float4(GroundFar.rgb, GroundBold.w);
    float2 ndc = float2(pos.x * AoSize.z * 2 - 1, 1 - pos.y * AoSize.w * 2);
    float3 across = ndc.x * GroundRayX.xyz + ndc.y * GroundRayY.xyz;
    bool flat = GroundRayX.w > 0.5;
    float3 from = flat ? across : 0, way = flat ? GroundRay0.xyz : GroundRay0.xyz + across;
    float t = (GroundRay0.w - from.z) / min(way.z, -1e-7);
    float2 rel = from.xy + way.xy * t;                     // from under the eye
    float2 dx = ddx(rel), dy = ddy(rel);
    float3 toEye = flat ? -way : -float3(rel, GroundRay0.w);
    float far = length(toEye);
    float slope = flat ? 1 : -GroundRay0.w / far;
    float fade = saturate(1 - slope / GroundFar.w);
    if (way.z >= -1e-7 || fade >= 0.999) return behind;

    // the grid: its fine lines at a spacing six pixels or more across (ten times wider as often as it takes), one spacing
    // handing over to the next without a step
    float2 gdx = float2(dot(dx, GroundTurn.xy), dot(dx, float2(-GroundTurn.y, GroundTurn.x)));
    float2 gdy = float2(dot(dy, GroundTurn.xy), dot(dy, float2(-GroundTurn.y, GroundTurn.x)));
    float2 per = float2(length(float2(gdx.x, gdy.x)), length(float2(gdx.y, gdy.y)));
    float2 g = float2(dot(rel, GroundTurn.xy), dot(rel, float2(-GroundTurn.y, GroundTurn.x)));
    float level = clamp(log10(max(sqrt(per.x / GroundStep.x * per.y / GroundStep.y) * 6, 1)), 0, 4);
    float k = floor(level), part = level - k;
    g += k < 0.5 ? GroundStep.zw : GroundCoarse.xy;
    float2 cell = GroundStep.xy * pow(10, k);
    float3 lines = float3(GridLines(g, cell, per, 1.0), GridLines(g, cell * 10, per, 1.2), GridLines(g, cell * 100, per, 1.2)) * GroundTurn.z;
    lines.x *= 1 - part;

    // the floor: its material (or bare), and beyond its edge the bare floor, darker
    float2 wide = float2(length(float2(dx.x, dy.x)), length(float2(dx.y, dy.y)));
    float2 edge = (abs(rel - GroundBox.xy) - GroundBox.zw) / max(wide, 1e-9);
    float out_ = max(edge.x, edge.y);                      // pixels beyond the edge
    float inside = GroundTurn.w > 0.5 ? 1 : saturate(0.5 - out_);
    float3 bare = GroundFloor.rgb;
    bare = lerp(bare, GroundFine.rgb, lines.x);
    bare = lerp(bare, lerp(GroundBold.rgb, GroundFine.rgb, part), lines.y);
    bare = lerp(bare, GroundBold.rgb, lines.z);
    float3 albedo = bare;
    if (GroundFloor.w > 0.5)
    {
        float2 down = float2(1, -1) * GroundMap.z;
        float3 look = ToLinear(Albedo.SampleGrad(Linear, GroundMap.xy + rel * down, dx * down, dy * down).rgb);
        if (GroundMap.w > 0.5)
        {
            float s = GroundMap.z / 2.7;
            float2x2 turned = float2x2(0.6 * s, -0.8 * s, 0.8 * s, 0.6 * s);
            float3 other = ToLinear(Albedo.SampleGrad(Linear, GroundMap2.xy + mul(rel, turned), mul(dx, turned), mul(dy, turned)).rgb);
            float2 p = GroundMap2.zw + rel;
            look = lerp(look, other, smoothstep(0.25, 0.75, GroundNoise(p, 1)));
            look *= 0.86 + 0.16 * GroundNoise(p, 4) + 0.12 * GroundNoise(p, 32);
        }

        look *= GroundFine.w * (1 - 0.10 * lines.x) * (1 - lerp(0.22, 0.10, part) * lines.y) * (1 - 0.22 * lines.z);
        albedo = inside > 0 ? look : bare;
    }

    if (GroundTurn.w < 0.5)
    {
        albedo = lerp(bare * 0.6, albedo, inside);
        albedo = lerp(albedo, GroundBold.rgb * 1.6, saturate(1.1 - abs(out_)) * (1 - smoothstep(0.1, 0.45, max(wide.x / GroundBox.z, wide.y / GroundBox.w) * 0.5)));
    }

    // [ao] where a pixel covers more ground than the occlusion looks around, what it finds is the pixel's own ground
    float open = Ao.x > 0.5 ? lerp(Occlusion(pos.xy), 1, saturate(4 * max(length(dx), length(dy)) / Ao.y - 1)) : 1;
    float3 c = Lit(CameraPos + float3(rel, GroundRay0.w), float3(0, 0, 1), toEye / far, albedo, GroundRayY.w, GroundCoarse.z * inside, open);
    float4 shaded = float4(ToSrgb(Aces(c * Exposure)), 1);
    return lerp(shaded, behind, fade * fade);
}

// ---- [oit] see-through things in any order: weighted and blended (McGuire and Bavoil, 2013)

struct OitOut
{
    float4 Accum : SV_TARGET0;    // the layers' colour times coverage times weight, and coverage times weight
    float4 Reveal : SV_TARGET1;   // r: how much of what is behind still shows (multiplied down)
};

OitOut PSOit(PSIn i, bool front : SV_IsFrontFace)
{
    float4 c = PS(i, front);
    float a = saturate(c.a);
    // a nearer layer weighs more (their eq. 7, distances in tenths of the view's focus): where layers overlap, the
    // nearest shows most, as if it were drawn last
    float z = length(i.WorldPos - CameraPos) * CameraDir.w;
    float w = clamp(10 / (1e-5 + pow(z / 5, 2) + pow(z / 200, 6)), 1e-2, 3e3);
    OitOut o;
    o.Accum = float4(c.rgb * a, a) * w;
    o.Reveal = float4(a, a, a, a);
    return o;
}

Texture2DMS<float4> OitAccumMs  : register(t9);
Texture2DMS<float>  OitRevealMs : register(t10);
Texture2D<float4>   OitAccum1   : register(t11);
Texture2D<float>    OitReveal1  : register(t12);

// Per sample (the edges keep their anti-aliasing): the layers' weighted mean colour, covering as much as they let through.
float4 OitCompositePS(float4 pos : SV_POSITION, uint s : SV_SampleIndex) : SV_TARGET
{
    int2 px = int2(pos.xy);
    float4 acc;
    float rev;
    if (Ao.z > 0.5)
    {
        acc = OitAccumMs.Load(px, s);
        rev = OitRevealMs.Load(px, s);
    }
    else
    {
        acc = OitAccum1.Load(int3(px, 0));
        rev = OitReveal1.Load(int3(px, 0));
    }

    if (rev >= 0.999) discard;
    return float4(acc.rgb / clamp(acc.a, 1e-5, 5e4), 1 - rev);
}

// ---- [buhar-hacim] steam: the air's own volume, marched from the eye to what stands behind it. Two of the physics' steps
// blended; what is finer than its cells from eddies carried along by the flow (two sets handing over to each other), the
// same as the headless camera's (CoreSim's Analysis/SteamVolume.cs).

cbuffer Medium : register(b4)
{
    float4 VolMin[2];    // each step's box; w: it has something
    float4 VolMax[2];
    float4 VolLook;      // x: from the first step to the second, y: time (s), z: the largest eddies (m), w: drawn in its own colours
    float4 VolMore;      // x: steps, y: how uneven the eddies make it, z: how long they are carried (s), w: how far an eddy of 1 m/s carries (s)
};

Texture3D<float4> VolFirst0  : register(t13);   // extinction (1/m), the sun's share, the sky's share, the eddies' speed
Texture3D<float4> VolSecond0 : register(t14);   // the air's velocity and how far the nearest surface is (m), or the volume's own colour and extinction
Texture3D<float4> VolFirst1  : register(t15);
Texture3D<float4> VolSecond1 : register(t16);
Texture2D<float4> VolMap0    : register(t17);   // where in the box to where among the cells
Texture2D<float4> VolMap1    : register(t18);
Texture3D<float4> Eddies     : register(t19);
SamplerState      EddyWrap   : register(s5);

bool VolAt(int s, float3 p, out float3 uv)
{
    float3 f = (p - VolMin[s].xyz) / (VolMax[s].xyz - VolMin[s].xyz);
    uv = f;
    if (VolMin[s].w < 0.5 || any(f < 0) || any(f > 1)) return false;
    const float n = 512;
    f = (f * (n - 1) + 0.5) / n;
    if (s == 0) uv = float3(VolMap0.SampleLevel(LinearClamp, float2(f.x, 0.5), 0).x, VolMap0.SampleLevel(LinearClamp, float2(f.y, 0.5), 0).y, VolMap0.SampleLevel(LinearClamp, float2(f.z, 0.5), 0).z);
    else        uv = float3(VolMap1.SampleLevel(LinearClamp, float2(f.x, 0.5), 0).x, VolMap1.SampleLevel(LinearClamp, float2(f.y, 0.5), 0).y, VolMap1.SampleLevel(LinearClamp, float2(f.z, 0.5), 0).z);
    return true;
}

void VolRead(float3 p, out float4 first, out float4 second)
{
    float3 uv;
    float4 a0 = float4(0, 1, 1, 0), b0 = 0, a1 = float4(0, 1, 1, 0), b1 = 0;
    if (VolLook.x < 1 && VolAt(0, p, uv)) { a0 = VolFirst0.SampleLevel(LinearClamp, uv, 0); b0 = VolSecond0.SampleLevel(LinearClamp, uv, 0); }
    if (VolLook.x > 0 && VolAt(1, p, uv)) { a1 = VolFirst1.SampleLevel(LinearClamp, uv, 0); b1 = VolSecond1.SampleLevel(LinearClamp, uv, 0); }
    first = lerp(a0, a1, VolLook.x);
    second = lerp(b0, b1, VolLook.x);
}

float VolExtinction(float3 p)
{
    float3 uv;
    float a = 0, b = 0;
    if (VolLook.x < 1 && VolAt(0, p, uv)) a = VolFirst0.SampleLevel(LinearClamp, uv, 0).x;
    if (VolLook.x > 0 && VolAt(1, p, uv)) b = VolFirst1.SampleLevel(LinearClamp, uv, 0).x;
    return lerp(a, b, VolLook.x);
}

// The sun's shadow at a place in the air: one tap (the march itself softens it).
float ShadowInAir(float3 wp)
{
    if (ShadowsOn < 0.5) return 1;
    float depth = dot(wp - CameraPos, CameraDir.xyz);
    int count = (int)Cascades.w;
    for (int k = 0; k < count; k++)
    {
        if (depth > Cascades[k]) continue;
        float4 lp = mul(float4(wp, 1), LightViewProj[k]);
        float3 p = lp.xyz / lp.w;
        float2 uv = float2(p.x * 0.5 + 0.5, 0.5 - p.y * 0.5);
        if (any(uv < 0) || any(uv > 1) || p.z > 1) return 1;
        return ShadowMap.SampleCmpLevelZero(ShadowCmp, float3(uv, k), p.z - CascadeBias[k] * 1.5);
    }

    return 1;
}

// Henyey and Greenstein's share of light thrown on at an angle.
float Ahead(float c, float g)
{
    return (1 - g * g) / (4 * PI * pow(max(1e-6, 1 + g * g - 2 * g * c), 1.5));
}

float4 MediumPS(float4 pos : SV_POSITION) : SV_TARGET
{
    float2 ndc = float2(pos.x * AoSize.z * 2 - 1, 1 - pos.y * AoSize.w * 2);
    float d = Ao.z > 0.5 ? SceneDepthMs.Load(int2(pos.xy), 0) : SceneDepth1.Load(int3(pos.xy, 0));
    float4 a = mul(float4(ndc, 1, 1), InvViewProj), b = mul(float4(ndc, 0.5, 1), InvViewProj);   // (depth runs from 1 near to 0 far)
    float3 eye = a.xyz / a.w, dir = normalize(b.xyz / b.w - eye);
    float far = 1e6;
    if (d > 0)
    {
        float4 h = mul(float4(ndc, d, 1), InvViewProj);
        far = dot(h.xyz / h.w - eye, dir);
    }

    // the two steps' boxes together
    float3 lo = VolMin[0].w > 0.5 ? (VolMin[1].w > 0.5 ? min(VolMin[0].xyz, VolMin[1].xyz) : VolMin[0].xyz) : VolMin[1].xyz;
    float3 hi = VolMin[0].w > 0.5 ? (VolMin[1].w > 0.5 ? max(VolMax[0].xyz, VolMax[1].xyz) : VolMax[0].xyz) : VolMax[1].xyz;
    float3 inv = 1 / (abs(dir) < 1e-7 ? 1e-7 : dir);
    float3 t0 = (lo - eye) * inv, t1 = (hi - eye) * inv;
    float from = max(0, max(max(min(t0.x, t1.x), min(t0.y, t1.y)), min(t0.z, t1.z)));
    float to = min(far, min(min(max(t0.x, t1.x), max(t0.y, t1.y)), max(t0.z, t1.z)));
    if (to <= from) discard;

    float grain = VolLook.z;
    int steps = (int)clamp(ceil((to - from) / (0.12 * grain)), 8, VolMore.x);
    float piece = (to - from) / steps;
    // each pixel starts a little further on than the next: what the steps miss is fine grain, not bands
    float off = frac(52.9829189 * frac(dot(pos.xy, float2(0.06711056, 0.00583715))));
    float turn = VolLook.y / VolMore.z, p0 = frac(turn), p1 = frac(p0 + 0.5), w0 = 1 - abs(2 * p0 - 1), even = sqrt(w0 * w0 + (1 - w0) * (1 - w0));
    float j0 = 0.37 * floor(turn), j1 = 0.37 * floor(turn + 0.5) + 0.5, tile = 1 / (grain * 4);
    float c = dot(dir, -SunDir);
    float3 sky = (SkyColor + GroundColor) * 0.5 * AmbientScale;
    float3 sent = 0;
    float left = 1;
    [loop] for (int i = 0; i < steps; i++)
    {
        if (left < 0.01) break;
        float3 p = eye + dir * (from + (i + off) * piece);
        float4 first, second;
        VolRead(p, first, second);
        if (VolLook.w > 0.5)
        {
            float own = 1 - exp(-second.w * piece);
            sent += second.rgb * own * left;
            left *= 1 - own;
            continue;
        }

        if (first.x < 1e-3 && first.w < 0.02) continue;
        float3 q0 = (p - second.xyz * ((p0 - 0.5) * VolMore.z)) * tile + float3(1, 1.7, 2.3) * j0;
        float3 q1 = (p - second.xyz * ((p1 - 0.5) * VolMore.z)) * tile + float3(1, 1.7, 2.3) * j1;
        float4 e = Eddies.SampleLevel(EddyWrap, q0, 0) * w0 + Eddies.SampleLevel(EddyWrap, q1, 0) * (1 - w0);
        float spread = VolMore.y * min(1, first.w / 0.08);
        float3 shift = e.xyz * (VolMore.w * first.w / even);
        shift *= min(1, 0.55 * second.w / max(1e-6, length(shift)));   // (no farther than the nearest surface: it would go through it)
        float x = VolExtinction(p + shift) * exp(e.w * spread / even - 0.5 * spread * spread);
        if (x < 1e-3) continue;
        float own = 1 - exp(-x * piece);
        // light thrown on once, and many times in a thick cloud: three orders, each half as strong, as deep and as one-sided as the last
        float deep = -log(max(1e-6, first.y));
        float lit = exp(-deep) * (0.8 * Ahead(c, 0.85) + 0.2 / (4 * PI)) + 0.5 * exp(-0.5 * deep) * Ahead(c, 0.425) + 0.25 * exp(-0.25 * deep) * Ahead(c, 0.2125);
        float3 l = SunColor * lit * ShadowInAir(p) + sky * (0.35 + 0.65 * first.z);
        int lamps = min(4, (int)LampInfo.x);
        for (int k = 0; k < lamps; k++)
        {
            float3 v = LampPos[k].xyz - p;
            float r = length(v);
            if (r > LampPos[k].w) continue;
            float fall = 1 / max(1e-4, LampAtten[k].x + LampAtten[k].y * r + LampAtten[k].z * r * r);
            if (LampColor[k].w > 0.5) fall *= smoothstep(LampDir[k].w, max(LampAtten[k].w, LampDir[k].w + 1e-4), dot(-v / r, LampDir[k].xyz));
            l += LampColor[k].rgb * fall / (4 * PI);
        }

        sent += l * own * left;
        left *= 1 - own;
    }

    float cover = 1 - left;
    if (cover < 0.002) discard;
    float3 colour = sent / cover;
    colour = VolLook.w > 0.5 ? ToSrgb(colour) : ToSrgb(Aces(colour * Exposure));
    return float4(colour * cover, cover);
}
";
    }
}
