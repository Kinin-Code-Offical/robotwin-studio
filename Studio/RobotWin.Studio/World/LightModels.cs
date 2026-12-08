using System;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [isik] A scene light as the view draws it (docs/gelistirici/tasarim/dunya-duzenleme.md): the light itself, inside the
    /// object's model so it moves and turns with it (a point, a spot, a directional or an area light, along the object's −Z),
    /// and a small fixture to see and pick it by: a bulb, a spot's cone, the sun's arrow, a panel. Its brightness is the
    /// physical light through one exposure: 60 lx is full white (a point light of 800 lm, 64 cd, at a metre), 50 000 lx for
    /// a directional one; it falls with the square of the distance and fades out at its reach, as the sensors take it.
    /// </summary>
    internal static class LightModels
    {
        private const double FullLux = 60, FullSunLux = 50000;

        public static void AddTo(ObjectModel model, WorldObject o)
        {
            var l = WorldLights.Read(o);
            bool on = WorldLights.IsSceneLight(o);
            var lin = WorldLights.Kelvin(l.Kelvin);
            byte S(double c) => (byte)Math.Round(255 * (c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055));
            var hue = Color.FromRgb(S(lin.R), S(lin.G), S(lin.B));
            Color Scaled(double k) => Color.FromRgb((byte)(hue.R * k), (byte)(hue.G * k), (byte)(hue.B * k));
            var fixture = new EmissiveMaterial(new SolidColorBrush(on ? hue : Color.FromRgb(0x60, 0x60, 0x66)));
            fixture.Freeze();
            var dark = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x30)));
            dark.Freeze();
            var down = new Vector3D(0, 0, -1);
            double range = l.Range > 0 ? l.Range : 1000;
            switch (l.Kind)
            {
                case SceneKind.Spot:
                {
                    model.Body.Children.Add(M.Model(M.Cylinder(0.018, 0.03, 2, 20, 0, 0, 0.015), dark));
                    model.Body.Children.Add(M.Model(M.Disc(0.016, -0.0005, 20), fixture));
                    double omega = 2 * Math.PI * (1 - Math.Cos(l.Angle / 2 * Math.PI / 180));
                    if (on)
                        model.Body.Children.Add(new SpotLight(Scaled(Math.Min(1, l.Flux / omega / FullLux)), new Point3D(), down, l.Angle, l.Angle * l.Inner / 100)
                        {
                            ConstantAttenuation = 0.01, LinearAttenuation = 0, QuadraticAttenuation = 1, Range = range
                        });
                    break;
                }

                case SceneKind.Directional:
                {
                    model.Body.Children.Add(M.Model(M.Cylinder(0.004, 0.09, 2, 12, 0, 0, 0.03), fixture));
                    model.Body.Children.Add(M.Model(M.Sphere(0.018, 0, 0, 0.09, 16), fixture));
                    if (on) model.Body.Children.Add(new DirectionalLight(Scaled(Math.Min(1, l.Flux / FullSunLux)), down));
                    break;
                }

                case SceneKind.Area:
                {
                    model.Body.Children.Add(M.Model(M.Box(0, 0, 0.004, 0.2, 0.2, 0.008), dark));
                    model.Body.Children.Add(M.Model(M.Box(0, 0, -0.0005, 0.19, 0.19, 0.001), fixture));
                    // a panel lights the half-space under it, most straight down (Lambertian): a wide spot stands for it
                    if (on)
                        model.Body.Children.Add(new SpotLight(Scaled(Math.Min(1, l.Flux / Math.PI / FullLux)), new Point3D(), down, 170, 60)
                        {
                            ConstantAttenuation = 0.01, LinearAttenuation = 0, QuadraticAttenuation = 1, Range = range
                        });
                    break;
                }

                default:
                {
                    model.Body.Children.Add(M.Model(M.Sphere(0.015, 0, 0, 0, 16), fixture));
                    if (on)
                        model.Body.Children.Add(new PointLight(Scaled(Math.Min(1, l.Flux / (4 * Math.PI) / FullLux)), new Point3D())
                        {
                            ConstantAttenuation = 0.01, LinearAttenuation = 0, QuadraticAttenuation = 1, Range = range
                        });
                    break;
                }
            }

            model.Bounds = model.Body.Bounds;
        }
    }
}
