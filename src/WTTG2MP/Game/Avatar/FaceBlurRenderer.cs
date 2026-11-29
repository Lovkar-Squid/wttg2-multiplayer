using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// The CCTV privacy blur (decisions R86): every player avatar's face on every security camera picture is covered by a
    /// coarse mosaic of what the camera saw there. Per picture: each visible avatar's face box is projected with that very
    /// camera (its real projection, so the big view's lens shift counts), clamped (Core <see cref="FaceBlur"/>), skipped only
    /// when an opaque wall stands between the lens and the face (glass and invisible blockers do not count), and the patch is drawn as a few big blocks: the picture's rect is scaled
    /// down to the grid on the GPU (two bilinear steps, so a block is the face's average colour) and drawn back with point
    /// filtering. A handful of tiny blits per picture; no shader of ours, no screen grab.
    /// </summary>
    internal static class FaceBlurRenderer
    {
        static readonly List<IAvatarView> avatars = new List<IAvatarView>();
        static readonly Vec3[] corners = new Vec3[8];
        static readonly List<Vec3> viewport = new List<Vec3>(8);
        static Material blit;

        /// <summary>Layers that never hide a face: the avatars' own, the player's capsule, interaction and trigger volumes, UI.</summary>
        internal static readonly int Occluders = ~((1 << 2) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16));

        public static bool Enabled = true;
        public static int Patches { get; private set; }
        /// <summary>CPU milliseconds spent projecting and drawing the blur so far (smoke: the cost per picture).</summary>
        public static double CpuMs { get; private set; }
        /// <summary>Pictures the blur looked at (every feed render and every big-view frame).</summary>
        public static int Pictures { get; private set; }
        public static int Occluded { get; private set; }
        /// <summary>The last patch drawn (smoke checks): the picture's size and the rect.</summary>
        public static PixelRect LastRect { get; private set; }
        public static int LastWidth { get; private set; }
        public static int LastHeight { get; private set; }

        /// <summary>Unity's own null test (a destroyed avatar is not null through the interface).</summary>
        static bool Alive(IAvatarView v)
        {
            return (v as Object) != null;
        }

        public static void Register(IAvatarView v)
        {
            if (v != null && !avatars.Contains(v)) avatars.Add(v);
        }

        public static void Unregister(IAvatarView v)
        {
            avatars.Remove(v);
        }

        static int cctv;

        /// <summary>A security camera renders from here to <see cref="EndCctv"/>: no name tags in its picture.</summary>
        public static void BeginCctv()
        {
            if (cctv++ > 0) return;
            foreach (IAvatarView v in avatars) if (Alive(v)) v.SetLabelHidden(true);
        }

        public static void EndCctv()
        {
            if (cctv == 0 || --cctv > 0) return;
            foreach (IAvatarView v in avatars) if (Alive(v)) v.SetLabelHidden(LabelsHidden);
        }

        /// <summary>Name tags off for every view (the operator's console: each of its pictures is a security camera).</summary>
        public static bool LabelsHidden;

        /// <summary>
        /// The face rects (pixels of a <paramref name="width"/> x <paramref name="height"/> picture) the camera
        /// <paramref name="cam"/> sees, as it is set up now; empty when blurring is off or no face is in view.
        /// </summary>
        public static void Collect(Camera cam, int width, int height, List<PixelRect> into)
        {
            into.Clear();
            if (!Enabled || cam == null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Pictures++;
            try
            {
                CollectInto(cam, width, height, into);
            }
            finally
            {
                CpuMs += watch.Elapsed.TotalMilliseconds;
            }
        }

        static void CollectInto(Camera cam, int width, int height, List<PixelRect> into)
        {
            for (int a = avatars.Count - 1; a >= 0; a--)
            {
                IAvatarView v = avatars[a];
                if (!Alive(v))
                {
                    avatars.RemoveAt(a);
                    continue;
                }
                Vector3 c, half;
                Quaternion rot;
                if (!v.FaceBox(out c, out rot, out half)) continue;
                FaceBlur.BoxCorners(new Vec3(c.x, c.y, c.z), new Quat(rot.x, rot.y, rot.z, rot.w), new Vec3(half.x, half.y, half.z), corners);
                viewport.Clear();
                foreach (Vec3 p in corners)
                {
                    Vector3 vp = cam.WorldToViewportPoint(new Vector3(p.X, p.Y, p.Z));
                    viewport.Add(new Vec3(vp.x, vp.y, vp.z));
                }
                PixelRect r;
                if (!FaceBlur.RectFromViewport(viewport, width, height, out r)) continue;
                if (Hidden(cam.transform.position, c, half.y))
                {
                    Occluded++;
                    continue;
                }
                into.Add(r);
            }
        }

        /// <summary>A wall the camera cannot see through (<see cref="Opaque"/>) between the lens and both the face's centre and its top.</summary>
        static bool Hidden(Vector3 eye, Vector3 face, float up)
        {
            return Blocked(eye, face) && Blocked(eye, face + Vector3.up * up);
        }

        static readonly RaycastHit[] hits = new RaycastHit[24];

        static bool Blocked(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.3f) return false;
            int count = Physics.RaycastNonAlloc(from, d / len, hits, len - 0.25f, Occluders, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (Opaque(hits[i].collider, hits[i].point)) return true;
            return false;
        }

        /// <summary>
        /// Fails closed (review M1): a collider hides a face only when it is the collider of a mesh drawn opaque right there:
        /// an enabled mesh renderer on the collider's own object, every material in the opaque queue (no transparent, fading
        /// or cutout glass, grille or foliage), casting more than a shadow, its bounds around the hit. A collider without such
        /// a mesh (an invisible blocker, a glass pane, a collider on an empty object) never hides a face; at worst the
        /// mosaic is drawn over a wall.
        /// </summary>
        internal static bool Opaque(Collider c, Vector3 point)
        {
            return WhyNotOpaque(c, point) == null;
        }

        /// <summary>Why a collider does not hide what is behind it (null: it does; see <see cref="Opaque"/>).</summary>
        internal static string WhyNotOpaque(Collider c, Vector3 point)
        {
            if (c == null || c.isTrigger) return "trigger";
            Renderer r = c.GetComponent<Renderer>();
            if (r == null || !(r is MeshRenderer || r is SkinnedMeshRenderer)) return "no mesh";
            if (!r.enabled || !r.gameObject.activeInHierarchy) return "mesh off";
            if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) return "shadow only";
            Bounds b = r.bounds;
            b.Expand(0.1f);
            if (!b.Contains(point)) return "mesh elsewhere";
            Material[] mats = r.sharedMaterials;
            if (mats.Length == 0) return "no material";
            foreach (Material m in mats)
            {
                if (m == null) return "no material";
                if (m.renderQueue >= 2450) return "queue " + m.renderQueue; // AlphaTest (2450) and Transparent (3000) see through
                if (m.IsKeywordEnabled("_ALPHABLEND_ON") || m.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") || m.IsKeywordEnabled("_ALPHATEST_ON")) return "alpha keyword";
                string s = m.shader != null ? m.shader.name : "";
                if (s.IndexOf("Transparent", System.StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Fade", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || s.IndexOf("Cutout", System.StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) >= 0) return "shader " + s;
            }
            return null;
        }

        /// <summary>Draws the mosaic of every rect into <paramref name="target"/> (it is read and written).</summary>
        public static void Pixelate(RenderTexture target, List<PixelRect> rects)
        {
            if (target == null || rects.Count == 0) return;
            if (blit == null)
            {
                Shader ui = Shader.Find("UI/Default");
                if (ui == null) return;
                blit = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
                blit.SetColor("_Color", Color.white);
                blit.SetVector("_TextureSampleAdd", new Vector4(0f, 0f, 0f, 1f)); // opaque: the deferred picture's alpha is 0
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Draw(target, rects);
            }
            finally
            {
                CpuMs += watch.Elapsed.TotalMilliseconds;
            }
        }

        static void Draw(RenderTexture target, List<PixelRect> rects)
        {
            float w = target.width, h = target.height;
            foreach (PixelRect r in rects)
            {
                int cols, rows;
                FaceBlur.Grid(r, out cols, out rows);
                RenderTexture mid = RenderTexture.GetTemporary(cols * 4, rows * 4, 0, target.format);
                RenderTexture tiny = RenderTexture.GetTemporary(cols, rows, 0, target.format);
                mid.filterMode = FilterMode.Bilinear;
                tiny.filterMode = FilterMode.Point;
                try
                {
                    Graphics.Blit(target, mid, new Vector2(r.W / w, r.H / h), new Vector2(r.X / w, r.Y / h));
                    Graphics.Blit(mid, tiny);
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = target;
                    GL.PushMatrix();
                    GL.LoadOrtho();
                    blit.mainTexture = tiny;
                    blit.SetPass(0);
                    float x0 = r.X / w, y0 = r.Y / h, x1 = (r.X + r.W) / w, y1 = (r.Y + r.H) / h;
                    GL.Begin(GL.QUADS);
                    GL.TexCoord2(0f, 0f); GL.Vertex3(x0, y0, 0f);
                    GL.TexCoord2(0f, 1f); GL.Vertex3(x0, y1, 0f);
                    GL.TexCoord2(1f, 1f); GL.Vertex3(x1, y1, 0f);
                    GL.TexCoord2(1f, 0f); GL.Vertex3(x1, y0, 0f);
                    GL.End();
                    GL.PopMatrix();
                    RenderTexture.active = prev;
                    Patches++;
                    LastRect = r;
                    LastWidth = target.width;
                    LastHeight = target.height;
                }
                finally
                {
                    RenderTexture.ReleaseTemporary(mid);
                    RenderTexture.ReleaseTemporary(tiny);
                }
            }
        }

        static readonly List<PixelRect> scratch = new List<PixelRect>();

        /// <summary>Collect and pixelate in one go, for a camera that rendered into <paramref name="target"/>.</summary>
        public static int Apply(Camera cam, RenderTexture target)
        {
            if (target == null) return 0;
            Collect(cam, target.width, target.height, scratch);
            Pixelate(target, scratch);
            return scratch.Count;
        }
    }

    /// <summary>
    /// The blur on the operator's big view (the main camera standing at the selected security camera): an image effect
    /// added after the night-vision one, so it covers the final picture. The big view is a security camera picture, so
    /// every render of it also hides the name tags (owner answers 12 Oct 2026: tags only in the world), whatever frame the
    /// console was switched on in.
    /// </summary>
    internal sealed class FaceBlurEffect : MonoBehaviour
    {
        readonly List<PixelRect> rects = new List<PixelRect>();
        Camera cam;
        bool cctv;

        public int LastCount { get; private set; }

        void Awake()
        {
            cam = GetComponent<Camera>();
        }

        void OnPreCull()
        {
            if (cctv) return;
            cctv = true;
            FaceBlurRenderer.BeginCctv();
        }

        void OnPostRender()
        {
            EndTags();
        }

        void OnDisable()
        {
            EndTags();
        }

        void EndTags()
        {
            if (!cctv) return;
            cctv = false;
            FaceBlurRenderer.EndCctv();
        }

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            FaceBlurRenderer.Collect(cam, source.width, source.height, rects);
            LastCount = rects.Count;
            if (rects.Count > 0) FaceBlurRenderer.Pixelate(source, rects);
            Graphics.Blit(source, destination);
        }
    }
}
