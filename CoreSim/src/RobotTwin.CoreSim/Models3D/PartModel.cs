using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// A part model under construction. Generators work in footprint coordinates (millimetres, x right, y down the board as in
    /// the layout editor, z up away from the board surface); the builder converts to the right-handed model frame (x, −y, z)
    /// used by every consumer. Geometry is grouped by material.
    /// </summary>
    public sealed class PartBuilder
    {
        private readonly List<Material> _order = new List<Material>();
        private readonly Dictionary<Material, MeshBuilder> _meshes = new Dictionary<Material, MeshBuilder>();

        public PartBuilder()
        {
            F = new Frame();
            F.Push(Mx.S(1, -1, 1));
        }

        private PartBuilder(Frame shared) => F = shared;

        public Frame F { get; }

        public MeshBuilder this[Material m]
        {
            get
            {
                if (!_meshes.TryGetValue(m, out var mb))
                {
                    _meshes[m] = mb = new MeshBuilder(F);
                    _order.Add(m);
                }

                return mb;
            }
        }

        public Frame.Scope At(Matrix3D local) => F.At(local);
        public Frame.Scope At(double x, double y, double z) => F.At(Mx.T(x, y, z));

        // ------------------------------------------------------------------ what changes while it runs

        public MeshBuilder? BodyMesh { get; private set; }
        public ModelPicture? BodyPicture { get; private set; }
        public Color BodyColor { get; private set; }
        public double BodySpec { get; private set; }

        /// <summary>The main body: its look is per instance (heat glow, charring).</summary>
        public MeshBuilder Body(Color c, double spec = 0.15)
        {
            (BodyPicture, BodyColor, BodySpec, BodyMetal) = (null, c, spec, false);
            return BodyMesh ??= new MeshBuilder(F);
        }

        public bool BodyMetal { get; private set; }

        /// <summary>[bas-isik] A main body of bare metal (a motor's can): it mirrors what is round it.</summary>
        public MeshBuilder MetalBody(uint rgb, double spec = 0.75)
        {
            (BodyPicture, BodyColor, BodySpec, BodyMetal) = (null, Mat.C(rgb), spec, true);
            return BodyMesh ??= new MeshBuilder(F);
        }

        public MeshBuilder Body(uint rgb, double spec = 0.15) => Body(Mat.C(rgb), spec);

        /// <summary>A printed main body (a sleeve, a label's wrap); u/v as the primitive emits them.</summary>
        public MeshBuilder Body(ModelPicture image, Color average, double spec = 0.15)
        {
            (BodyPicture, BodyColor, BodySpec, BodyMetal) = (image, average, spec, false);
            return BodyMesh ??= new MeshBuilder(F);
        }

        public MeshBuilder? LensMesh { get; private set; }
        public Color LensColor { get; private set; }
        public Color LightColor { get; private set; }

        /// <summary>Translucent light-emitting part (LED dome, bulb).</summary>
        public MeshBuilder Lens(Color tint, Color light)
        {
            (LensColor, LightColor) = (tint, light);
            return LensMesh ??= new MeshBuilder(F);
        }

        public MeshBuilder? HaloMesh { get; private set; }

        /// <summary>Glow shell around a light (only in the scene while lit).</summary>
        public MeshBuilder Halo() => HaloMesh ??= new MeshBuilder(F);

        public MeshBuilder? ScreenMesh { get; private set; }
        public string ScreenKind { get; private set; } = string.Empty;
        public string ScreenStyle { get; private set; } = string.Empty;
        public Color ScreenOff { get; private set; }

        /// <summary>Live display surface (OLED / LCD); u/v as <see cref="MeshBuilder.TopQuad"/>.</summary>
        public MeshBuilder Screen(string kind, string style, Color off)
        {
            (ScreenKind, ScreenStyle, ScreenOff) = (kind, style, off);
            return ScreenMesh ??= new MeshBuilder(F);
        }

        public List<PartLamp> LampList { get; } = new List<PartLamp>();

        /// <summary>
        /// [bas-isik] A lamp lit in its own colour as the part runs, dark until then (<see cref="RobotTwin.CoreSim.Sandbox.PartLamps"/> says in
        /// which): a gamepad's light bar, a machine's state, each LED of an addressable strip.
        /// </summary>
        public MeshBuilder Lamp(string name)
        {
            foreach (var l in LampList)
                if (l.Name == name) return l.Mesh;
            LampList.Add(new PartLamp(name, new MeshBuilder(F)));
            return LampList[LampList.Count - 1].Mesh;
        }

        public Rect3D? SolidBox { get; private set; }

        /// <summary>[bas-isik] The box the physics holds the part by, where its main shell does not say it (pins, tabs and cables left out); corners in the current frame.</summary>
        public void Solid(double x0, double y0, double z0, double x1, double y1, double z1)
        {
            var box = Rect3D.Empty;
            foreach (double x in new[] { x0, x1 })
                foreach (double y in new[] { y0, y1 })
                    foreach (double z in new[] { z0, z1 }) box.Union(F.M.Transform(new Point3D(x, y, z)));
            SolidBox = box;
        }

        // ------------------------------------------------------------------ moving parts, anchors

        public List<(string Name, PartBuilder Builder, Point3D Pivot, Vector3D Axis, Point3D Tip)> Moving { get; } =
            new List<(string, PartBuilder, Point3D, Vector3D, Point3D)>();

        /// <summary>A rotating sub-part (servo horn, motor shaft, knob); pivot and axis in the current frame.</summary>
        public PartBuilder Rotating(string name, Point3D pivot, Vector3D axis, Point3D? tip = null)
        {
            var child = new PartBuilder(F);
            var m = F.M;
            var a = m.Transform(axis);
            a.Normalize();
            Moving.Add((name, child, m.Transform(pivot), a, m.Transform(tip ?? pivot)));
            return child;
        }

        public List<(string Pad, Point3D Position, Vector3D Direction)> Anchors { get; } = new List<(string, Point3D, Vector3D)>();

        /// <summary>Where a cable attaches to a pad/pin (current frame); direction points away from the part.</summary>
        public void Anchor(string pad, Point3D p, Vector3D dir)
        {
            var m = F.M;
            var d = m.Transform(dir);
            if (d.LengthSquared > 1e-18) d.Normalize();
            Anchors.RemoveAll(a => string.Equals(a.Pad, pad, StringComparison.OrdinalIgnoreCase));
            Anchors.Add((pad, m.Transform(p), d));
        }

        public Point3D? HeatCentre { get; private set; }

        public void Heat(Point3D p) => HeatCentre = F.M.Transform(p);

        // ------------------------------------------------------------------ output

        private List<PartFace> Faces()
        {
            var faces = new List<PartFace>();
            foreach (var m in _order)
                if (!_meshes[m].IsEmpty) faces.Add(new PartFace(_meshes[m], m));
            return faces;
        }

        public PartModel Build()
        {
            static MeshBuilder? Some(MeshBuilder? m) => m == null || m.IsEmpty ? null : m;
            var t = new PartModel
            {
                Faces = Faces(),
                Body = Some(BodyMesh), BodyPicture = BodyPicture, BodyColor = BodyColor, BodySpec = BodySpec, BodyMetal = BodyMetal,
                Lens = Some(LensMesh), LensColor = LensColor, LightColor = LightColor,
                Halo = Some(LensMesh) != null ? Some(HaloMesh) : null,
                Screen = Some(ScreenMesh), ScreenKind = ScreenKind, ScreenStyle = ScreenStyle, ScreenOff = ScreenOff,
                Lamps = LampList, Solid = SolidBox
            };
            foreach (var (name, b, pivot, axis, tip) in Moving) t.Moving.Add(new PartMoving(name, b.Faces(), pivot, axis, tip));
            t.Anchors.AddRange(Anchors);
            var bounds = Rect3D.Empty;
            foreach (var f in t.Faces) bounds.Union(f.Mesh.Bounds());
            foreach (var m in new[] { t.Body, t.Lens, t.Screen }.Concat(t.Lamps.Select(l => l.Mesh)))
                if (m != null) bounds.Union(m.Bounds());
            foreach (var m in t.Moving)
                foreach (var f in m.Faces) bounds.Union(f.Mesh.Bounds());
            t.Bounds = bounds.IsEmpty ? new Rect3D(0, 0, 0, 0.1, 0.1, 0.1) : bounds;
            t.HeatCentre = HeatCentre ?? new Point3D(t.Bounds.X + t.Bounds.SizeX / 2, t.Bounds.Y + t.Bounds.SizeY / 2, t.Bounds.Z + t.Bounds.SizeZ);
            return t;
        }
    }

    /// <summary>One material's triangles of a part.</summary>
    public readonly struct PartFace
    {
        public PartFace(MeshBuilder mesh, Material material) => (Mesh, Material) = (mesh, material);

        public MeshBuilder Mesh { get; }
        public Material Material { get; }
    }

    /// <summary>A sub-part that turns about its pivot (servo horn, motor shaft, pot knob).</summary>
    public sealed class PartLamp
    {
        public PartLamp(string name, MeshBuilder mesh) => (Name, Mesh) = (name, mesh);

        public string Name { get; }

        public MeshBuilder Mesh { get; }

        /// <summary>Its lens while it is dark.</summary>
        public static readonly Color Off = Color.FromRgb(0x34, 0x34, 0x38);
    }

    public sealed class PartMoving
    {
        public PartMoving(string name, IReadOnlyList<PartFace> faces, Point3D pivot, Vector3D axis, Point3D tip) => (Name, Faces, Pivot, Axis, Tip) = (name, faces, pivot, axis, tip);

        public string Name { get; }
        public IReadOnlyList<PartFace> Faces { get; }
        public Point3D Pivot { get; }
        public Vector3D Axis { get; }

        /// <summary>End of the shaft / horn hub: where a wheel, propeller or arm attaches.</summary>
        public Point3D Tip { get; }
    }

    /// <summary>
    /// [model-cekirdek] A part's finished model (millimetres, right-handed, z up): what the app's scene draws and what a picture
    /// made without a window draws. Shared by every place the part stands in; not changed once built.
    /// </summary>
    public sealed class PartModel
    {
        public IReadOnlyList<PartFace> Faces { get; init; } = Array.Empty<PartFace>();
        public MeshBuilder? Body { get; init; }
        public ModelPicture? BodyPicture { get; init; }
        public Color BodyColor { get; init; }
        public double BodySpec { get; init; }
        public bool BodyMetal { get; init; }
        public MeshBuilder? Lens { get; init; }
        public Color LensColor { get; init; }
        public Color LightColor { get; init; }
        public MeshBuilder? Halo { get; init; }
        public MeshBuilder? Screen { get; init; }
        public string ScreenKind { get; init; } = string.Empty;
        public string ScreenStyle { get; init; } = string.Empty;
        public Color ScreenOff { get; init; }

        /// <summary>[bas-isik] The lamps lit in a colour of their own as it runs; an addressable strip's one by one, the one nearest DIN first.</summary>
        public IReadOnlyList<PartLamp> Lamps { get; init; } = Array.Empty<PartLamp>();

        /// <summary>[bas-isik] The box the physics holds it by, where it is not its main shell's.</summary>
        public Rect3D? Solid { get; init; }
        public List<PartMoving> Moving { get; } = new List<PartMoving>();
        public List<(string Pad, Point3D Position, Vector3D Direction)> Anchors { get; } = new List<(string, Point3D, Vector3D)>();
        public Rect3D Bounds { get; internal set; }

        /// <summary>Where smoke and fire come out.</summary>
        public Point3D HeatCentre { get; internal set; }
    }
}
