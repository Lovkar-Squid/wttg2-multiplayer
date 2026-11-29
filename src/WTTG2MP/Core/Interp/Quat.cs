using System;

namespace WTTG2MP.Core.Interp
{
    /// <summary>Minimal rotation quaternion so Core needs no UnityEngine (same component order as Unity: x, y, z, w).</summary>
    public struct Quat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public static readonly Quat Identity = new Quat(0f, 0f, 0f, 1f);

        public Quat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        /// <summary>A rotation of <paramref name="degrees"/> around the vertical axis (the yaw of an actor).</summary>
        public static Quat FromYaw(float degrees)
        {
            double h = degrees * Math.PI / 360.0;
            return new Quat(0f, (float)Math.Sin(h), 0f, (float)Math.Cos(h));
        }

        public static float Dot(Quat a, Quat b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        }

        public Quat Normalized()
        {
            float n = (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
            if (n < 1e-6f) return Identity;
            return new Quat(X / n, Y / n, Z / n, W / n);
        }

        /// <summary>Normalised linear interpolation along the shorter arc (good enough between 10 Hz samples).</summary>
        public static Quat Nlerp(Quat a, Quat b, float t)
        {
            if (Dot(a, b) < 0f) b = new Quat(-b.X, -b.Y, -b.Z, -b.W);
            return new Quat(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t).Normalized();
        }

        /// <summary>The angle in degrees between two rotations (0..180).</summary>
        public static float Angle(Quat a, Quat b)
        {
            float d = Math.Abs(Dot(a.Normalized(), b.Normalized()));
            if (d >= 1f) return 0f;
            return (float)(2.0 * Math.Acos(d) * 180.0 / Math.PI);
        }

        public static Quat operator *(Quat a, Quat b)
        {
            return new Quat(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
        }

        /// <summary>The inverse of a unit quaternion (its conjugate).</summary>
        public Quat Inverse() { return new Quat(-X, -Y, -Z, W); }

        /// <summary><paramref name="v"/> rotated by this (unit) rotation.</summary>
        public Vec3 Rotate(Vec3 v)
        {
            // v' = v + 2w (q x v) + 2 q x (q x v)
            float cx = Y * v.Z - Z * v.Y, cy = Z * v.X - X * v.Z, cz = X * v.Y - Y * v.X;
            float ccx = Y * cz - Z * cy, ccy = Z * cx - X * cz, ccz = X * cy - Y * cx;
            return new Vec3(v.X + 2f * (W * cx + ccx), v.Y + 2f * (W * cy + ccy), v.Z + 2f * (W * cz + ccz));
        }

        /// <summary>A rotation of <paramref name="degrees"/> around <paramref name="axis"/> (normalised here).</summary>
        public static Quat AngleAxis(float degrees, Vec3 axis)
        {
            Vec3 n = axis.Normalized();
            double h = degrees * Math.PI / 360.0;
            float s = (float)Math.Sin(h);
            return new Quat(n.X * s, n.Y * s, n.Z * s, (float)Math.Cos(h));
        }

        /// <summary>Unity's Euler order (z, then x, then y): pitch (x, down positive), yaw (y), roll (z).</summary>
        public static Quat Euler(float pitch, float yaw, float roll)
        {
            return FromYaw(yaw) * AngleAxis(pitch, new Vec3(1f, 0f, 0f)) * AngleAxis(roll, new Vec3(0f, 0f, 1f));
        }

        /// <summary>The shortest rotation that turns direction <paramref name="from"/> into <paramref name="to"/>.</summary>
        public static Quat FromTo(Vec3 from, Vec3 to)
        {
            Vec3 a = from.Normalized(), b = to.Normalized();
            float d = Vec3.Dot(a, b);
            if (d > 0.999999f) return Identity;
            if (d < -0.999999f)
            {
                Vec3 axis = Vec3.Cross(new Vec3(1f, 0f, 0f), a);
                if (axis.Length() < 1e-4f) axis = Vec3.Cross(new Vec3(0f, 1f, 0f), a);
                return AngleAxis(180f, axis);
            }
            Vec3 c = Vec3.Cross(a, b);
            return new Quat(c.X, c.Y, c.Z, 1f + d).Normalized();
        }

        public override string ToString()
        {
            return "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ", " + Z.ToString("0.###") + ", " + W.ToString("0.###") + ")";
        }
    }
}
