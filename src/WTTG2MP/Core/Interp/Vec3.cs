using System;

namespace WTTG2MP.Core.Interp
{
    /// <summary>Minimal float vector so Core needs no UnityEngine.</summary>
    public struct Vec3
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 Lerp(Vec3 a, Vec3 b, float t)
        {
            return new Vec3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        }

        public static float Distance(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, float s) { return new Vec3(a.X * s, a.Y * s, a.Z * s); }
        public static float Dot(Vec3 a, Vec3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static Vec3 Cross(Vec3 a, Vec3 b) { return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public float Length() { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }

        public Vec3 Normalized()
        {
            float n = Length();
            return n < 1e-6f ? new Vec3(0f, 0f, 0f) : new Vec3(X / n, Y / n, Z / n);
        }

        public override string ToString()
        {
            return "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ", " + Z.ToString("0.###") + ")";
        }
    }

    public static class Angles
    {
        /// <summary>Wraps an angle in degrees to (-180, 180].</summary>
        public static float Wrap180(float deg)
        {
            deg = deg % 360f;
            if (deg > 180f) deg -= 360f;
            else if (deg <= -180f) deg += 360f;
            return deg;
        }

        /// <summary>Interpolates along the shortest arc; the result is in [0, 360).</summary>
        public static float LerpDegrees(float a, float b, float t)
        {
            float delta = Wrap180(b - a);
            float r = (a + delta * t) % 360f;
            if (r < 0f) r += 360f;
            return r;
        }
    }
}
