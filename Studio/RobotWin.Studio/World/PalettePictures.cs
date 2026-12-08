using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [parca-gorsel] The world palette's pictures: what a row adds, put into an empty world of its own and drawn with the
    /// models the view draws it with (<see cref="ObjectModels"/>), from the Part page library's corner and light
    /// (<see cref="LibraryPicture.DrawModel"/>); kept for the session by the row's key.
    /// </summary>
    internal static class PalettePictures
    {
        private static readonly Dictionary<string, BitmapSource?> Drawn = new Dictionary<string, BitmapSource?>(StringComparer.Ordinal);

        public static bool TryGet(string key, out BitmapSource? picture) => Drawn.TryGetValue(key, out picture);

        /// <summary>The row's picture: <paramref name="make"/> puts its things into the world it is given; null, the row keeps its name.</summary>
        public static BitmapSource? Draw(string key, Func<WorldDocument, WorldObject?> make, PartLibrary library)
        {
            if (Drawn.TryGetValue(key, out var done)) return done;
            BitmapSource? picture = null;
            try
            {
                var world = new WorldDocument();
                if (make(world) != null && world.Objects.Count > 0)
                {
                    // every object the row puts in (a shell and its lid, a glass and its water), each where it was put
                    var all = new Model3DGroup();
                    foreach (var o in world.Objects)
                    {
                        var model = ObjectModels.Build(o, world, library);
                        var placed = new Model3DGroup { Transform = new MatrixTransform3D(WorldScene.PoseMatrix(o.Pose)) };
                        placed.Children.Add(model.Body);
                        if (model.Moving != null) placed.Children.Add(model.Moving);
                        all.Children.Add(placed);
                    }

                    picture = LibraryPicture.DrawModel(all);
                }
            }
            catch (Exception)
            {
                picture = null;   // a picture that cannot be drawn leaves the row its name; the row still adds its part
            }

            Drawn[key] = picture;
            return picture;
        }
    }
}
