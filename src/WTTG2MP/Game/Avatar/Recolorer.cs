using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Avatar;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// Recoloured copies of the model's textures per look (Core <see cref="Recolor"/>, decisions R84): the game's texture is
    /// drawn into a render texture on the GPU (the original is not readable), read back, recoloured pixel by pixel and kept
    /// in memory for the rest of the process. Nothing is written to disk.
    /// </summary>
    internal static class Recolorer
    {
        public const int Size = 1024;

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        public static double LastMs { get; private set; }

        /// <summary>The recoloured copy of <paramref name="src"/>: the body rules, or the head rules when <paramref name="head"/>.</summary>
        public static Texture2D Get(Texture src, PlayerLook look, bool head)
        {
            if (src == null) return null;
            string key = src.name + "|" + src.width + "|" + look.Key() + "|" + head;
            Texture2D tex;
            if (cache.TryGetValue(key, out tex) && tex != null) return tex;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int size = Mathf.Min(Size, Mathf.Max(src.width, 64));
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = "WTTG2MP " + src.name + " " + look.Id, hideFlags = HideFlags.HideAndDontSave };
                tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
            Color32[] px = tex.GetPixels32();
            const float inv = 1f / 255f;
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    Color32 c = px[row + x];
                    float r = c.r * inv, g = c.g * inv, b = c.b * inv;
                    Recolor.Region region = head ? Recolor.ClassifyHead(r, g, b) : Recolor.ClassifyBody(r, g, b, (x + 0.5f) / size, v);
                    if (region == Recolor.Region.Keep || (region == Recolor.Region.Hair && !look.Hair.HasValue)) continue;
                    Recolor.Apply(region, look, ref r, ref g, ref b);
                    px[row + x] = new Color32((byte)(r * 255f + 0.5f), (byte)(g * 255f + 0.5f), (byte)(b * 255f + 0.5f), c.a);
                }
            }
            tex.SetPixels32(px);
            tex.wrapMode = src.wrapMode;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 2;
            tex.Apply(true, true); // no CPU copy kept
            cache[key] = tex;
            LastMs = watch.Elapsed.TotalMilliseconds;
            MpLog.Info("player model: recoloured " + src.name + " for the " + look.Id + " look (" + size + "x" + size + ", " + LastMs.ToString("0") + " ms)");
            return tex;
        }
    }
}
