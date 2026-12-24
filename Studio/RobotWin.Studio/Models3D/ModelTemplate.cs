using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Models3D;

namespace RobotWin.Studio.Models3D
{
    internal sealed class MovingTemplate
    {
        public MovingTemplate(string name, Model3DGroup content, Point3D pivot, Vector3D axis, Point3D tip)
        {
            Name = name;
            Content = content;
            Pivot = pivot;
            Axis = axis;
            Tip = tip;
        }

        public string Name { get; }
        public Model3DGroup Content { get; }
        public Point3D Pivot { get; }
        public Vector3D Axis { get; }
        public Point3D Tip { get; }
    }

    /// <summary>Cached, frozen geometry of one model; <see cref="Instantiate"/> adds the per-instance materials.</summary>
    internal sealed class ModelTemplate
    {
        public Model3DGroup Opaque = null!;
        public Model3DGroup Clear = null!;
        public MeshGeometry3D? Body;
        public Brush BodyBrush = Brushes.Gray;
        public Color BodyColor;
        public double BodySpec;
        public bool BodyMetal;
        public IReadOnlyList<PartLamp> Lamps = Array.Empty<PartLamp>();
        public readonly List<MeshGeometry3D> LampFaces = new List<MeshGeometry3D>();
        public Rect3D? Solid;
        public MeshGeometry3D? Lens;
        public MeshGeometry3D? Halo;
        public Color LensColor;
        public Color LightColor;
        public MeshGeometry3D? Screen;
        public string ScreenKind = string.Empty;
        public string ScreenStyle = string.Empty;
        public Color ScreenOff;
        public readonly List<MovingTemplate> Moving = new List<MovingTemplate>();
        public readonly List<(string Pad, Point3D Position, Vector3D Direction)> Anchors = new List<(string, Point3D, Vector3D)>();
        public Rect3D Bounds;
        public Point3D HeatCentre;

        private static readonly ConditionalWeakTable<PartModel, ModelTemplate> Made = new ConditionalWeakTable<PartModel, ModelTemplate>();

        /// <summary>The scene's geometry of a part model, made once.</summary>
        public static ModelTemplate Of(PartModel model) => Made.GetValue(model, Make);

        /// <summary>Frozen geometry, split into opaque and translucent groups (translucent must be drawn last).</summary>
        private static (Model3DGroup Opaque, Model3DGroup Clear) Static(IReadOnlyList<PartFace> faces)
        {
            var opaque = new Model3DGroup();
            var clear = new Model3DGroup();
            foreach (var f in faces)
            {
                var model = new GeometryModel3D(f.Mesh.ToGeometry(), f.Material.ToWpf());
                model.Freeze();
                (f.Material.Clear ? clear : opaque).Children.Add(model);
            }

            opaque.Freeze();
            clear.Freeze();
            return (opaque, clear);
        }

        private static ModelTemplate Make(PartModel m)
        {
            var (opaque, clear) = Static(m.Faces);
            Brush body;
            if (m.BodyPicture != null) body = WpfModels.PictureBrush(m.BodyPicture);
            else
            {
                var c = m.BodyColor.ToWpf();
                body = new SolidColorBrush(m.BodyMetal ? Dimmed(c, 0.78) : c);   // (as any metal of a model: WpfModels.ToWpf)
                body.Freeze();
            }

            var t = new ModelTemplate
            {
                Opaque = opaque, Clear = clear,
                Body = m.Body?.ToGeometry(), BodyBrush = body, BodyColor = m.BodyColor.ToWpf(), BodySpec = m.BodySpec, BodyMetal = m.BodyMetal, Solid = m.Solid?.ToWpf(),
                Lens = m.Lens?.ToGeometry(), LensColor = m.LensColor.ToWpf(), LightColor = m.LightColor.ToWpf(), Halo = m.Halo?.ToGeometry(),
                Screen = m.Screen?.ToGeometry(), ScreenKind = m.ScreenKind, ScreenStyle = m.ScreenStyle, ScreenOff = m.ScreenOff.ToWpf(),
                Bounds = m.Bounds.ToWpf(), HeatCentre = m.HeatCentre.ToWpf()
            };
            t.Lamps = m.Lamps;
            t.LampFaces.AddRange(m.Lamps.Select(l => l.Mesh.ToGeometry()));
            foreach (var part in m.Moving)
            {
                var (mo, mc) = Static(part.Faces);
                var content = new Model3DGroup();
                content.Children.Add(mo);
                content.Children.Add(mc);
                content.Freeze();
                t.Moving.Add(new MovingTemplate(part.Name, content, part.Pivot.ToWpf(), part.Axis.ToWpf(), part.Tip.ToWpf()));
            }

            t.Anchors.AddRange(m.Anchors.Select(a => (a.Pad, a.Position.ToWpf(), a.Direction.ToWpf())));
            return t;
        }

        private static Color Dimmed(Color c, double by) => Color.FromRgb((byte)(c.R * by), (byte)(c.G * by), (byte)(c.B * by));

        private static Brush Painted(Color c) => new SolidColorBrush(c);

        public ComponentInstance Instantiate()
        {
            var root = new Model3DGroup();
            // Draw order: opaque geometry, then everything that may sit inside a
            // translucent shell, then the translucent shells themselves.
            root.Children.Add(Opaque);
            DiffuseMaterial? overlay = null;
            EmissiveMaterial? glow = null;
            if (Body != null)
            {
                overlay = new DiffuseMaterial(Painted(Colors.Transparent));
                glow = new EmissiveMaterial(Painted(Colors.Black));
                var g = new MaterialGroup();
                g.Children.Add(new DiffuseMaterial(BodyBrush));
                g.Children.Add(overlay);
                g.Children.Add(glow);
                if (BodyMetal) g.Children.Add(new EmissiveMaterial(Painted(Dimmed(BodyColor, 0.10))));
                if (BodySpec > 0) g.Children.Add(new SpecularMaterial(Painted(Color.FromArgb((byte)Math.Min(255, BodySpec * 255), 255, 255, 255)), 30));
                root.Children.Add(new GeometryModel3D(Body, g));
            }

            var moving = new MovingPart[Moving.Count];
            for (int i = 0; i < Moving.Count; i++)
            {
                var m = Moving[i];
                var rot = new AxisAngleRotation3D(m.Axis, 0);
                var group = new Model3DGroup { Transform = new RotateTransform3D(rot, m.Pivot) };
                group.Children.Add(m.Content);
                ComponentModels.SetPartName(group, m.Name);
                root.Children.Add(group);
                moving[i] = new MovingPart(m.Name, group, rot, m.Pivot, m.Axis, m.Tip);
            }

            DiffuseMaterial? screen = null;
            if (Screen != null)
            {
                screen = new DiffuseMaterial(Painted(ScreenOff));
                var g = new MaterialGroup();
                g.Children.Add(screen);
                g.Children.Add(new EmissiveMaterial(Painted(Color.FromRgb(0x30, 0x30, 0x30))));
                root.Children.Add(new GeometryModel3D(Screen, g));
            }

            // [bas-isik] lamps of a colour of their own (a light bar, a strip's LEDs), black until the world runs
            var shines = Lamps.Count == 0 ? Array.Empty<SolidColorBrush>() : new SolidColorBrush[Lamps.Count];
            for (int i = 0; i < shines.Length; i++)
            {
                var shine = shines[i] = new SolidColorBrush(Colors.Black);
                var g = new MaterialGroup();
                g.Children.Add(new DiffuseMaterial(Painted(PartLamp.Off.ToWpf())));
                g.Children.Add(new EmissiveMaterial(shine));
                g.Children.Add(new SpecularMaterial(Painted(Color.FromArgb(0x80, 255, 255, 255)), 60));
                root.Children.Add(new GeometryModel3D(LampFaces[i], g));
            }

            if (Clear.Children.Count > 0) root.Children.Add(Clear);

            EmissiveMaterial? light = null, halo = null;
            GeometryModel3D? haloModel = null;
            if (Lens != null)
            {
                light = new EmissiveMaterial(Painted(Colors.Black));
                var lensOverlay = new DiffuseMaterial(Painted(Colors.Transparent));
                var lensGlow = new EmissiveMaterial(Painted(Colors.Black));
                var g = new MaterialGroup();
                g.Children.Add(new DiffuseMaterial(Painted(LensColor)));
                g.Children.Add(lensOverlay);
                g.Children.Add(light);
                g.Children.Add(lensGlow);
                g.Children.Add(new SpecularMaterial(Painted(Color.FromArgb(230, 255, 255, 255)), 80));
                root.Children.Add(new GeometryModel3D(Lens, g));
                if (glow == null)
                {
                    overlay = lensOverlay;
                    glow = lensGlow;
                }

                if (Halo != null)
                {
                    halo = new EmissiveMaterial(Painted(Colors.Black));
                    var hg = new MaterialGroup();
                    hg.Children.Add(new DiffuseMaterial(Painted(Colors.Transparent)));
                    hg.Children.Add(halo);
                    haloModel = new GeometryModel3D(Halo, hg);
                }
            }

            return new ComponentInstance(root, overlay, glow, light, halo, LightColor, screen, ScreenKind, ScreenStyle, moving, Bounds, HeatCentre, Anchors)
            {
                HaloModel = haloModel, Lamps = Lamps, LampShine = shines, Solid = Solid
            };
        }
    }

    /// <summary>A rotating sub-part of a model instance (servo horn, motor shaft, pot knob).</summary>
    public sealed class MovingPart
    {
        internal MovingPart(string name, Model3DGroup group, AxisAngleRotation3D rotation, Point3D pivot, Vector3D axis, Point3D tip)
        {
            Name = name;
            Group = group;
            Rotation = rotation;
            Pivot = pivot;
            Axis = axis;
            Tip = tip;
        }

        /// <summary>"horn", "shaft", "knob", "rotor" …</summary>
        public string Name { get; }

        /// <summary>The sub-model; its Transform is the rotation about <see cref="Pivot"/>.</summary>
        public Model3DGroup Group { get; }

        public AxisAngleRotation3D Rotation { get; }

        /// <summary>Rotation centre and axis in the model frame (mm).</summary>
        public Point3D Pivot { get; }

        public Vector3D Axis { get; }

        /// <summary>End of the shaft / horn hub: where a wheel, propeller or arm attaches.</summary>
        public Point3D Tip { get; }

        /// <summary>Rotation in degrees (right-hand rule about <see cref="Axis"/>).</summary>
        public double Angle
        {
            get => Rotation.Angle;
            set => Rotation.Angle = value;
        }
    }

    /// <summary>
    /// One placed model: the scene graph plus the per-instance hooks used for live
    /// simulation feedback (heat glow and charring of the body, LED light, display content,
    /// moving parts). Static geometry inside is frozen and shared between instances.
    /// </summary>
    public sealed class ComponentInstance
    {
        internal ComponentInstance(Model3DGroup root, DiffuseMaterial? body, EmissiveMaterial? glow, EmissiveMaterial? light, EmissiveMaterial? halo,
            Color lightColor, DiffuseMaterial? screen, string screenKind, string screenStyle, IReadOnlyList<MovingPart> moving, Rect3D bounds, Point3D heatCentre,
            IReadOnlyList<(string Pad, Point3D Position, Vector3D Direction)> anchors)
        {
            Root = root;
            Body = body;
            Glow = glow;
            Light = light;
            Halo = halo;
            LightColor = lightColor;
            Screen = screen;
            ScreenKind = screenKind;
            ScreenStyle = screenStyle;
            Moving = moving;
            Bounds = bounds;
            HeatCentre = heatCentre;
            PadAnchors = anchors;
        }

        public Model3DGroup Root { get; }

        /// <summary>
        /// Char overlay of the body: a solid brush that is transparent (= <see cref="BaseColor"/>)
        /// normally; set it to a dark opaque colour to show a burnt part. Null without a body.
        /// </summary>
        public DiffuseMaterial? Body { get; }

        /// <summary>Heat glow of the body (black when cool).</summary>
        public EmissiveMaterial? Glow { get; }

        /// <summary>Colour of <see cref="Body"/>'s brush when the part is intact (transparent).</summary>
        public Color BaseColor => Colors.Transparent;

        /// <summary>LED / lamp emission; set with <see cref="SetBrightness"/>.</summary>
        public EmissiveMaterial? Light { get; }

        private EmissiveMaterial? Halo { get; }

        internal GeometryModel3D? HaloModel { get; set; }

        public Color LightColor { get; }

        /// <summary>[bas-isik] Lamps lit in a colour of their own as the part runs (<see cref="PartModel.Lamps"/>), set with <see cref="ShowLamps"/>.</summary>
        public IReadOnlyList<PartLamp> Lamps { get; internal init; } = Array.Empty<PartLamp>();

        private string[]? _lampNames;

        /// <summary>The names of <see cref="Lamps"/>, in their order.</summary>
        public IReadOnlyList<string> LampNames => _lampNames ??= Lamps.Select(l => l.Name).ToArray();

        internal SolidColorBrush[] LampShine { get; init; } = Array.Empty<SolidColorBrush>();

        private (byte R, byte G, byte B)[]? _shown;

        /// <summary>What colour each lamp shines in now, black for dark; one that shines as it did is left alone.</summary>
        public void ShowLamps((byte R, byte G, byte B)[] colours)
        {
            _shown ??= new (byte, byte, byte)[LampShine.Length];
            for (int i = 0; i < _shown.Length && i < colours.Length; i++)
            {
                if (_shown[i] == colours[i]) continue;
                _shown[i] = colours[i];
                LampShine[i].Color = Color.FromRgb(colours[i].R, colours[i].G, colours[i].B);
            }
        }

        /// <summary>[bas-isik] The box the physics holds it by (mm), where its main shell does not say it.</summary>
        public Rect3D? Solid { get; internal init; }

        /// <summary>Display surface whose brush shows the live OLED/LCD picture.</summary>
        public DiffuseMaterial? Screen { get; }

        /// <summary>"OLED" or "LCD" when <see cref="Screen"/> is set.</summary>
        public string ScreenKind { get; }

        /// <summary>Pixel colour (OLED) or backlight (LCD) for the display renderer.</summary>
        public string ScreenStyle { get; }

        public IReadOnlyList<MovingPart> Moving { get; }

        /// <summary>Model bounds in the model frame (mm).</summary>
        public Rect3D Bounds { get; }

        /// <summary>Where smoke and fire come out (model frame).</summary>
        public Point3D HeatCentre { get; }

        /// <summary>Cable attachment points by footprint pad name (model frame).</summary>
        public IReadOnlyList<(string Pad, Point3D Position, Vector3D Direction)> PadAnchors { get; }

        public MovingPart? Find(string name)
        {
            foreach (var m in Moving)
            {
                if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return m;
            }

            return null;
        }

        /// <summary>Heat glow colour (black = cool).</summary>
        public void SetHeat(Color c)
        {
            if (Glow != null) ((SolidColorBrush)Glow.Brush).Color = c;
        }

        /// <summary>Shows or clears the burnt look.</summary>
        public void SetCharred(bool charred)
        {
            if (Body != null) ((SolidColorBrush)Body.Brush).Color = charred ? Color.FromArgb(235, 0x18, 0x14, 0x10) : Colors.Transparent;
        }

        /// <summary>LED / lamp brightness 0..1.</summary>
        public void SetBrightness(double b)
        {
            if (Light == null) return;
            b = Math.Max(0, Math.Min(1, b));
            ((SolidColorBrush)Light.Brush).Color = Color.FromRgb((byte)(LightColor.R * b), (byte)(LightColor.G * b), (byte)(LightColor.B * b));
            if (Halo == null || HaloModel == null) return;
            ((SolidColorBrush)Halo.Brush).Color = Color.FromRgb((byte)(LightColor.R * b * 0.28), (byte)(LightColor.G * b * 0.28), (byte)(LightColor.B * b * 0.28));
            // The glow shell is only in the scene while lit (an unlit shell would still hide what is behind it).
            bool shown = Root.Children.Contains(HaloModel);
            if (b > 0.03 && !shown) Root.Children.Add(HaloModel);
            else if (b <= 0.03 && shown) Root.Children.Remove(HaloModel);
        }
    }
}
