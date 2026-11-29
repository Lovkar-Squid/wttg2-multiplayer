using System.Collections.Generic;
using UnityEngine;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>
    /// A vertical flow for panels whose rows come and go (the lobby): each refresh places the rows it wants in order
    /// and hides every managed row it did not place. Cheaper than layout groups (nothing recomputes unless a row moves).
    /// </summary>
    internal sealed class Flow
    {
        readonly List<RectTransform> managed = new List<RectTransform>();
        readonly HashSet<RectTransform> placed = new HashSet<RectTransform>();
        float y, width;

        public float Y { get { return y; } }

        public T Manage<T>(T c) where T : Component
        {
            managed.Add((RectTransform)c.transform);
            return c;
        }

        public RectTransform Manage(RectTransform rt)
        {
            managed.Add(rt);
            return rt;
        }

        public void Begin(float top, float w)
        {
            placed.Clear();
            y = top;
            width = w;
        }

        /// <summary>Places a row at the cursor, full width (or <paramref name="w"/> from <paramref name="x"/>), then moves down.</summary>
        public void Row(Component c, float h, float gap = 4f, float x = 0f, float w = -1f)
        {
            Row((RectTransform)c.transform, h, gap, x, w);
        }

        public void Row(RectTransform rt, float h, float gap = 4f, float x = 0f, float w = -1f)
        {
            Side(rt, x, h, w);
            y += h + gap;
        }

        /// <summary>Places a row at the cursor without moving down (several items on one line).</summary>
        public void Side(RectTransform rt, float x, float h, float w = -1f)
        {
            placed.Add(rt);
            if (!rt.gameObject.activeSelf) rt.gameObject.SetActive(true);
            float ww = w < 0f ? width - x : w;
            Vector2 pos = new Vector2(x, -y), size = new Vector2(ww, h);
            if (rt.anchoredPosition != pos || rt.sizeDelta != size || rt.anchorMin != new Vector2(0f, 1f)) Ui.Place(rt, x, y, ww, h);
        }

        public void Space(float h) { y += h; }

        public void End()
        {
            foreach (RectTransform rt in managed)
                if (rt != null && !placed.Contains(rt) && rt.gameObject.activeSelf) rt.gameObject.SetActive(false);
        }
    }
}
