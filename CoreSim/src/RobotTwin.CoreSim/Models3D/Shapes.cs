using System;
using System.Globalization;

namespace RobotTwin.CoreSim.Models3D.Shapes
{
    /// <summary>
    /// [model-cekirdek] The numbers the part models are drawn with: points, directions, placements and colours, with the
    /// arithmetic of the app's drawing library (row vectors: <c>a * b</c> applies a first), so a generator gives the same
    /// vertices in the app and in a run without a window.
    /// </summary>
    public struct Vector3D
    {
        public Vector3D(double x, double y, double z) => (X, Y, Z) = (x, y, z);

        public double X { readonly get; set; }
        public double Y { readonly get; set; }
        public double Z { readonly get; set; }

        public readonly double LengthSquared => X * X + Y * Y + Z * Z;
        public readonly double Length => Math.Sqrt(LengthSquared);

        /// <summary>Makes it one long.</summary>
        public void Normalize()
        {
            double m = Math.Max(Math.Abs(X), Math.Max(Math.Abs(Y), Math.Abs(Z)));
            X /= m;
            Y /= m;
            Z /= m;
            this /= Math.Sqrt(X * X + Y * Y + Z * Z);
        }

        public static double DotProduct(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vector3D CrossProduct(Vector3D a, Vector3D b) => new Vector3D(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public static double AngleBetween(Vector3D a, Vector3D b)
        {
            a.Normalize();
            b.Normalize();
            double r = DotProduct(a, b) < 0 ? Math.PI - 2 * Math.Asin(Math.Min(1, (-a - b).Length / 2)) : 2 * Math.Asin(Math.Min(1, (a - b).Length / 2));
            return r * (180 / Math.PI);
        }

        public static Vector3D operator +(Vector3D a, Vector3D b) => new Vector3D(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3D operator -(Vector3D a, Vector3D b) => new Vector3D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3D operator -(Vector3D a) => new Vector3D(-a.X, -a.Y, -a.Z);
        public static Vector3D operator *(Vector3D a, double k) => new Vector3D(a.X * k, a.Y * k, a.Z * k);
        public static Vector3D operator *(double k, Vector3D a) => a * k;
        public static Vector3D operator /(Vector3D a, double k) => a * (1.0 / k);
        public static Point3D operator +(Vector3D a, Point3D p) => p + a;
        public static explicit operator Point3D(Vector3D a) => new Point3D(a.X, a.Y, a.Z);
    }

    /// <summary>A place (mm in a part's model).</summary>
    public struct Point3D
    {
        public Point3D(double x, double y, double z) => (X, Y, Z) = (x, y, z);

        public double X { readonly get; set; }
        public double Y { readonly get; set; }
        public double Z { readonly get; set; }

        public static Point3D operator +(Point3D p, Vector3D v) => new Point3D(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
        public static Point3D operator -(Point3D p, Vector3D v) => new Point3D(p.X - v.X, p.Y - v.Y, p.Z - v.Z);
        public static Vector3D operator -(Point3D a, Point3D b) => new Vector3D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static explicit operator Vector3D(Point3D p) => new Vector3D(p.X, p.Y, p.Z);
    }

    /// <summary>A placement: rows are where the axes go, the last one where the origin goes.</summary>
    public readonly struct Matrix3D
    {
        private readonly bool _set;   // (a default one is the identity)
        private readonly double _11, _12, _13, _21, _22, _23, _31, _32, _33, _x, _y, _z;

        public Matrix3D(double m11, double m12, double m13, double m14, double m21, double m22, double m23, double m24,
            double m31, double m32, double m33, double m34, double x, double y, double z, double m44)
        {
            if (m14 != 0 || m24 != 0 || m34 != 0 || m44 != 1) throw new ArgumentException("A placement has no perspective.");
            _set = true;
            (_11, _12, _13) = (m11, m12, m13);
            (_21, _22, _23) = (m21, m22, m23);
            (_31, _32, _33) = (m31, m32, m33);
            (_x, _y, _z) = (x, y, z);
        }

        public static Matrix3D Identity => default;

        public double M11 => _set ? _11 : 1;
        public double M12 => _12;
        public double M13 => _13;
        public double M21 => _21;
        public double M22 => _set ? _22 : 1;
        public double M23 => _23;
        public double M31 => _31;
        public double M32 => _32;
        public double M33 => _set ? _33 : 1;
        public double OffsetX => _x;
        public double OffsetY => _y;
        public double OffsetZ => _z;

        public double Determinant => !_set ? 1
            : _11 * (_22 * _33 - _23 * _32) - _12 * (_21 * _33 - _23 * _31) + _13 * (_21 * _32 - _22 * _31);

        public Point3D Transform(Point3D p) => !_set ? p : new Point3D(
            p.X * _11 + p.Y * _21 + p.Z * _31 + _x,
            p.X * _12 + p.Y * _22 + p.Z * _32 + _y,
            p.X * _13 + p.Y * _23 + p.Z * _33 + _z);

        public Vector3D Transform(Vector3D v) => !_set ? v : new Vector3D(
            v.X * _11 + v.Y * _21 + v.Z * _31,
            v.X * _12 + v.Y * _22 + v.Z * _32,
            v.X * _13 + v.Y * _23 + v.Z * _33);

        public static Matrix3D operator *(Matrix3D a, Matrix3D b)
        {
            if (!a._set) return b;
            if (!b._set) return a;
            return new Matrix3D(
                a._11 * b._11 + a._12 * b._21 + a._13 * b._31, a._11 * b._12 + a._12 * b._22 + a._13 * b._32, a._11 * b._13 + a._12 * b._23 + a._13 * b._33, 0,
                a._21 * b._11 + a._22 * b._21 + a._23 * b._31, a._21 * b._12 + a._22 * b._22 + a._23 * b._32, a._21 * b._13 + a._22 * b._23 + a._23 * b._33, 0,
                a._31 * b._11 + a._32 * b._21 + a._33 * b._31, a._31 * b._12 + a._32 * b._22 + a._33 * b._32, a._31 * b._13 + a._32 * b._23 + a._33 * b._33, 0,
                a._x * b._11 + a._y * b._21 + a._z * b._31 + b._x, a._x * b._12 + a._y * b._22 + a._z * b._32 + b._y, a._x * b._13 + a._y * b._23 + a._z * b._33 + b._z, 1);
        }

        /// <summary>A turn about an axis through the origin, by the right hand.</summary>
        public static Matrix3D Turn(Vector3D axis, double degrees)
        {
            double angle = degrees % 360.0 * (Math.PI / 180.0), length = axis.Length;
            var v = axis / length * Math.Sin(0.5 * angle);
            double w = Math.Cos(0.5 * angle), x2 = v.X + v.X, y2 = v.Y + v.Y, z2 = v.Z + v.Z;
            double xx = v.X * x2, xy = v.X * y2, xz = v.X * z2, yy = v.Y * y2, yz = v.Y * z2, zz = v.Z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
            return new Matrix3D(1.0 - (yy + zz), xy + wz, xz - wy, 0, xy - wz, 1.0 - (xx + zz), yz + wx, 0, xz + wy, yz - wx, 1.0 - (xx + yy), 0, 0, 0, 0, 1);
        }
    }

    /// <summary>A box round a model.</summary>
    public struct Rect3D
    {
        private bool _some;

        public Rect3D(double x, double y, double z, double sizeX, double sizeY, double sizeZ)
        {
            (X, Y, Z, SizeX, SizeY, SizeZ) = (x, y, z, sizeX, sizeY, sizeZ);
            _some = true;
        }

        public static Rect3D Empty => default;

        public readonly bool IsEmpty => !_some;
        public double X { get; private set; }
        public double Y { get; private set; }
        public double Z { get; private set; }
        public double SizeX { get; private set; }
        public double SizeY { get; private set; }
        public double SizeZ { get; private set; }

        public void Union(Rect3D o)
        {
            if (o.IsEmpty) return;
            if (IsEmpty)
            {
                this = o;
                return;
            }

            double x = Math.Min(X, o.X), y = Math.Min(Y, o.Y), z = Math.Min(Z, o.Z);
            this = new Rect3D(x, y, z, Math.Max(X + SizeX, o.X + o.SizeX) - x, Math.Max(Y + SizeY, o.Y + o.SizeY) - y, Math.Max(Z + SizeZ, o.Z + o.SizeZ) - z);
        }

        public void Union(Point3D p) => Union(new Rect3D(p.X, p.Y, p.Z, 0, 0, 0));
    }

    /// <summary>A place on a picture or an outline.</summary>
    public struct Point
    {
        public Point(double x, double y) => (X, Y) = (x, y);

        public double X { readonly get; set; }
        public double Y { readonly get; set; }

        public static Vector operator -(Point a, Point b) => new Vector(a.X - b.X, a.Y - b.Y);
        public static Point operator +(Point p, Vector v) => new Point(p.X + v.X, p.Y + v.Y);
        public static Point operator -(Point p, Vector v) => new Point(p.X - v.X, p.Y - v.Y);
    }

    /// <summary>A way across a picture or an outline.</summary>
    public struct Vector
    {
        public Vector(double x, double y) => (X, Y) = (x, y);

        public double X { readonly get; set; }
        public double Y { readonly get; set; }
        public readonly double LengthSquared => X * X + Y * Y;
        public readonly double Length => Math.Sqrt(LengthSquared);

        public void Normalize()
        {
            double m = Math.Max(Math.Abs(X), Math.Abs(Y));
            X /= m;
            Y /= m;
            this *= 1.0 / Math.Sqrt(X * X + Y * Y);
        }

        public static double CrossProduct(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
        public static Vector operator +(Vector a, Vector b) => new Vector(a.X + b.X, a.Y + b.Y);
        public static Vector operator -(Vector a, Vector b) => new Vector(a.X - b.X, a.Y - b.Y);
        public static Vector operator -(Vector a) => new Vector(-a.X, -a.Y);
        public static Vector operator *(Vector a, double k) => new Vector(a.X * k, a.Y * k);
        public static Vector operator *(double k, Vector a) => a * k;
        public static double operator *(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;
    }

    /// <summary>A rectangle on a picture.</summary>
    public readonly struct Rect
    {
        public Rect(double x, double y, double width, double height) => (X, Y, Width, Height) = (x, y, width, height);

        public double X { get; }
        public double Y { get; }
        public double Width { get; }
        public double Height { get; }
    }

    /// <summary>A colour as a screen shows it (sRGB), with how much it covers.</summary>
    public readonly struct Color : IEquatable<Color>
    {
        private Color(byte a, byte r, byte g, byte b) => (A, R, G, B) = (a, r, g, b);

        public byte A { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public static Color FromRgb(byte r, byte g, byte b) => new Color(255, r, g, b);
        public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color(a, r, g, b);

        /// <summary>"#RRGGBB" or "#AARRGGBB"; null when it is no such colour.</summary>
        public static Color? Parse(string? text)
        {
            var t = (text ?? string.Empty).Trim();
            if (t.Length is not (7 or 9) || t[0] != '#' || !uint.TryParse(t.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return null;
            return FromArgb(t.Length == 7 ? (byte)255 : (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public bool Equals(Color o) => A == o.A && R == o.R && G == o.G && B == o.B;
        public override bool Equals(object? o) => o is Color c && Equals(c);
        public override int GetHashCode() => A << 24 | R << 16 | G << 8 | B;
        public static bool operator ==(Color a, Color b) => a.Equals(b);
        public static bool operator !=(Color a, Color b) => !a.Equals(b);
        public override string ToString() => "#" + A.ToString("X2", CultureInfo.InvariantCulture) + R.ToString("X2", CultureInfo.InvariantCulture) + G.ToString("X2", CultureInfo.InvariantCulture) + B.ToString("X2", CultureInfo.InvariantCulture);
    }

    public static class Colors
    {
        public static Color Transparent => Color.FromArgb(0, 255, 255, 255);
        public static Color White => Color.FromRgb(255, 255, 255);
        public static Color Black => Color.FromRgb(0, 0, 0);
        public static Color Gray => Color.FromRgb(128, 128, 128);
    }
}
