using System;
using System.Collections.Generic;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.Avatar
{
    /// <summary>A rectangle of pixels; X, Y from the bottom-left corner (as a render texture is sampled).</summary>
    public struct PixelRect
    {
        public int X, Y, W, H;

        public PixelRect(int x, int y, int w, int h)
        {
            X = x;
            Y = y;
            W = w;
            H = h;
        }

        public bool Empty { get { return W <= 0 || H <= 0; } }

        public override string ToString() { return X + "," + Y + " " + W + "x" + H; }
    }

    /// <summary>
    /// A pinhole camera in Core terms (position, rotation, vertical field of view, aspect and a lens shift in frame units),
    /// projecting like Unity's Camera.WorldToViewportPoint: x, y in 0..1 from the bottom-left, z the depth in metres in
    /// front of the lens. The game projects with the real camera; this one is for the tests and the smoke's cross-check.
    /// </summary>
    public struct Pinhole
    {
        public Vec3 Position;
        public Quat Rotation;
        public float FovY;
        public float Aspect;
        public float ShiftX, ShiftY;

        public Vec3 ToViewport(Vec3 world)
        {
            Vec3 c = Rotation.Inverse().Rotate(world - Position);
            if (Math.Abs(c.Z) < 1e-6f) c.Z = 1e-6f;
            float t = (float)Math.Tan(FovY * Math.PI / 360.0);
            float x = c.X / (c.Z * t * Aspect);
            float y = c.Y / (c.Z * t);
            return new Vec3(0.5f + 0.5f * x + ShiftX, 0.5f + 0.5f * y + ShiftY, c.Z);
        }
    }

    /// <summary>
    /// The CCTV privacy blur over a player's face on a security camera's picture (decisions R86): the head's box is projected
    /// with that camera, the box's screen rectangle (plus a margin) is clamped to the picture, and the patch is drawn as a
    /// coarse mosaic of a few blocks across the face. Pure geometry here; the game side projects and draws.
    /// </summary>
    public static class FaceBlur
    {
        /// <summary>Extra margin around the head's projected box, as a share of its larger side.</summary>
        public const float Margin = 0.18f;
        /// <summary>A face patch is never smaller than this (pixels of the target), so a far head still reads as blurred.</summary>
        public const int MinPixels = 4;
        /// <summary>Mosaic blocks across the larger side of the patch, and the smallest block in pixels.</summary>
        public const int MaxBlocks = 7, MinBlockPixels = 2;
        /// <summary>Anything closer than this to the lens is behind the near plane (the camera is inside the head).</summary>
        public const float Near = 0.05f;

        /// <summary>The 8 corners of a head box (centre, rotation, half sizes along the head's own axes).</summary>
        public static void BoxCorners(Vec3 center, Quat rotation, Vec3 half, Vec3[] into)
        {
            int n = 0;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        into[n++] = center + rotation.Rotate(new Vec3(half.X * sx, half.Y * sy, half.Z * sz));
        }

        /// <summary>
        /// The pixel rectangle that covers viewport points <paramref name="viewport"/> (x, y 0..1 from the bottom-left, z depth)
        /// on a <paramref name="width"/> x <paramref name="height"/> target: their bounds plus <see cref="Margin"/>, at least
        /// <see cref="MinPixels"/> square, clamped to the target. False when the head is wholly behind the camera or off the
        /// picture. A head the near plane cuts (some corners behind the lens) covers the whole picture side it reaches into,
        /// so a camera an inch from a face blurs all of it.
        /// </summary>
        public static bool RectFromViewport(IList<Vec3> viewport, int width, int height, out PixelRect rect)
        {
            rect = default(PixelRect);
            if (viewport == null || viewport.Count == 0 || width <= 0 || height <= 0) return false;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            int front = 0, behind = 0;
            foreach (Vec3 v in viewport)
            {
                if (v.Z < Near)
                {
                    behind++;
                    continue;
                }
                front++;
                minX = Math.Min(minX, v.X);
                maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y);
                maxY = Math.Max(maxY, v.Y);
            }
            if (front == 0) return false;
            if (behind > 0)
            {
                // the box crosses the lens plane: it reaches past the picture's edges in every direction it extends
                minX = Math.Min(minX, 0f);
                minY = Math.Min(minY, 0f);
                maxX = Math.Max(maxX, 1f);
                maxY = Math.Max(maxY, 1f);
            }
            float x0 = minX * width, x1 = maxX * width, y0 = minY * height, y1 = maxY * height;
            float m = Math.Max(x1 - x0, y1 - y0) * Margin;
            x0 -= m; x1 += m; y0 -= m; y1 += m;
            float cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f;
            if (x1 - x0 < MinPixels) { x0 = cx - MinPixels * 0.5f; x1 = cx + MinPixels * 0.5f; }
            if (y1 - y0 < MinPixels) { y0 = cy - MinPixels * 0.5f; y1 = cy + MinPixels * 0.5f; }
            if (x1 <= 0f || y1 <= 0f || x0 >= width || y0 >= height) return false;
            int ix0 = Math.Max(0, (int)Math.Floor(x0));
            int iy0 = Math.Max(0, (int)Math.Floor(y0));
            int ix1 = Math.Min(width, (int)Math.Ceiling(x1));
            int iy1 = Math.Min(height, (int)Math.Ceiling(y1));
            rect = new PixelRect(ix0, iy0, ix1 - ix0, iy1 - iy0);
            return !rect.Empty;
        }

        /// <summary>
        /// The mosaic's grid for a patch: <see cref="MaxBlocks"/> blocks across its larger side, fewer when the blocks would be
        /// under <see cref="MinBlockPixels"/> (only a tiny, far face gets two or three blocks),
        /// square-ish blocks on the other side.
        /// </summary>
        public static void Grid(PixelRect r, out int cols, out int rows)
        {
            int big = Math.Max(r.W, r.H);
            int blocks = Math.Max(1, Math.Min(MaxBlocks, big / MinBlockPixels));
            float block = Math.Max(1f, big / (float)blocks);
            cols = Math.Max(1, (int)Math.Round(r.W / block));
            rows = Math.Max(1, (int)Math.Round(r.H / block));
            cols = Math.Min(cols, Math.Max(1, r.W));
            rows = Math.Min(rows, Math.Max(1, r.H));
        }
    }
}
