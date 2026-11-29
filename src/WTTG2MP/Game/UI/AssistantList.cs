using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Assistant;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// A scrolling list of <see cref="PanelLine"/>s in the console's style (the Assistant's Wifi, Tenants and Threats pages).
    /// The lines are laid out again only when the list changed (its signature), the text objects are pooled per kind.
    /// </summary>
    internal sealed class AssistantList
    {
        readonly RectTransform host;
        readonly RectTransform content;
        readonly Dictionary<LineKind, List<Text>> pools = new Dictionary<LineKind, List<Text>>();
        readonly Dictionary<LineKind, int> used = new Dictionary<LineKind, int>();
        readonly List<PanelLine> shown = new List<PanelLine>();
        int signature;
        bool has;
        float width;
        float lastScale = -1f;

        public AssistantList(RectTransform parent, string name)
        {
            ScrollRect sr;
            content = Ui.Scroll(parent, name, out sr);
            host = (RectTransform)sr.transform;
            foreach (LineKind k in System.Enum.GetValues(typeof(LineKind)))
            {
                pools[k] = new List<Text>();
                used[k] = 0;
            }
        }

        public RectTransform Host { get { return host; } }

        public void Place(float x, float y, float w, float h)
        {
            if (Mathf.Abs(width - w) > 0.5f) has = false; // another width wraps differently
            width = w;
            Ui.Place(host, x, y, w, h);
        }

        public void SetActive(bool on) { Ui.SetActive(host, on); }

        /// <summary>The lines now on the page (the smoke reads them).</summary>
        public IList<PanelLine> Shown { get { return shown; } }

        public int Count(LineKind kind)
        {
            int n = 0;
            foreach (PanelLine l in shown) if (l.Kind == kind) n++;
            return n;
        }

        public string Nth(LineKind kind, int i)
        {
            foreach (PanelLine l in shown)
                if (l.Kind == kind && i-- == 0) return l.Text;
            return null;
        }

        public bool Contains(string text)
        {
            foreach (PanelLine l in shown) if (l.Text.Contains(text)) return true;
            return false;
        }

        /// <summary>Shows the list; nothing is touched when it equals the one already shown at the same width and scale.</summary>
        public void Set(IList<PanelLine> lines)
        {
            int sig = PanelLines.Signature(lines);
            float scale = UiRoot.Get().Scale;
            if (has && sig == signature && Mathf.Approximately(scale, lastScale)) return;
            has = true;
            signature = sig;
            lastScale = scale;
            shown.Clear();
            shown.AddRange(lines);
            foreach (LineKind k in System.Enum.GetValues(typeof(LineKind))) used[k] = 0;

            float inner = Mathf.Max(40f, width - 12f);
            float y = 2f;
            for (int i = 0; i < lines.Count; i++)
            {
                PanelLine l = lines[i];
                if (l.Kind == LineKind.Gap)
                {
                    y += 8f;
                    continue;
                }
                if (l.Kind == LineKind.Heading && y > 4f) y += 4f;
                Text t = Next(l.Kind);
                t.text = l.Kind == LineKind.Heading ? l.Text.ToUpperInvariant() : l.Text;
                Ui.Place(t.rectTransform, 4f, y, inner, 20f); // the width first: the wrapped height depends on it
                float h = Mathf.Max(l.Kind == LineKind.Heading ? 20f : 16f, t.preferredHeight);
                Ui.Place(t.rectTransform, 4f, y, inner, h);
                y += h + (l.Kind == LineKind.Title ? 1f : 2f);
            }
            foreach (KeyValuePair<LineKind, List<Text>> p in pools)
                for (int i = used[p.Key]; i < p.Value.Count; i++) Ui.SetActive(p.Value[i], false);
            content.sizeDelta = new Vector2(content.sizeDelta.x, y + 6f);
        }

        Text Next(LineKind kind)
        {
            List<Text> pool = pools[kind];
            int n = used[kind]++;
            if (n < pool.Count)
            {
                Ui.SetActive(pool[n], true);
                return pool[n];
            }
            Text t = Make(kind);
            pool.Add(t);
            return t;
        }

        Text Make(LineKind kind)
        {
            int size = 13;
            FontRole role = FontRole.Body;
            UiColor color = Palette.Text;
            bool bold = false;
            switch (kind)
            {
                case LineKind.Heading: size = 13; role = FontRole.Os; color = Palette.Accent; bold = true; break;
                case LineKind.Title: size = 15; bold = true; break;
                case LineKind.Body: size = 13; break;
                case LineKind.Dim: size = 12; color = Palette.TextDim; break;
                case LineKind.Mono: size = 13; role = FontRole.Mono; break;
                case LineKind.Good: size = 13; color = Palette.Ok; break;
                case LineKind.Warn: size = 13; color = Palette.Warn; break;
                case LineKind.Cracked: size = 14; role = FontRole.Mono; color = Palette.Ok; break;
            }
            Text t = Ui.Text(content, "Line_" + kind, "", size, UiTheme.C(color), TextAnchor.UpperLeft, role);
            if (bold) t.fontStyle = FontStyle.Bold;
            if (role == FontRole.Mono) t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return t;
        }
    }
}
