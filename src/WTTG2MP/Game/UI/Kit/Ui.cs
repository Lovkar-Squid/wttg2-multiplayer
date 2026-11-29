using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>
    /// Building blocks for the mod's uGUI screens. Positions are in canvas units from the parent's top-left corner, y
    /// down (like the Core layouts); <see cref="Place"/> converts them to anchors. Every element is a plain uGUI object
    /// (Image, RawImage, Text, Button, InputField, ScrollRect), styled from <see cref="UiTheme"/>.
    /// </summary>
    internal static class Ui
    {
        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Top-left anchored rectangle at (x, y) with size (w, h) inside its parent.</summary>
        public static RectTransform Place(RectTransform rt, float x, float y, float w, float h)
        {
            var corner = new Vector2(0f, 1f);
            var pos = new Vector2(x, -y);
            var size = new Vector2(w, h);
            // Unchanged rectangles are not written again (a write dirties the canvas even with the same value).
            if (rt.anchorMin == corner && rt.anchorMax == corner && rt.pivot == corner && rt.anchoredPosition == pos && rt.sizeDelta == size) return rt;
            rt.anchorMin = rt.anchorMax = corner;
            rt.pivot = corner;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Place(RectTransform rt, UiRect r) { return Place(rt, r.X, r.Y, r.W, r.H); }

        /// <summary>Stretch over the whole parent, inset by the given margins.</summary>
        public static RectTransform Fill(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Image(Transform parent, string name, Sprite sprite, Color color, bool raycast = false)
        {
            RectTransform rt = Rect(parent, name);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.type = sprite != null && sprite.border != Vector4.zero ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        public static Image Icon(Transform parent, UiIcon icon, Color color)
        {
            Image img = Image(parent, "Icon_" + icon, UiTheme.Icon(icon), color);
            img.preserveAspect = true;
            return img;
        }

        public static RawImage Raw(Transform parent, string name, Texture tex, Color color)
        {
            RectTransform rt = Rect(parent, name);
            var raw = rt.gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.color = color;
            raw.raycastTarget = false;
            return raw;
        }

        public static Text Text(Transform parent, string name, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft, FontRole role = FontRole.Body, bool shadow = false)
        {
            RectTransform rt = Rect(parent, name);
            var t = rt.gameObject.AddComponent<Text>();
            UiTheme.Track(t, role);
            t.fontSize = TextSize.Floor(size, role == FontRole.Mono || role == FontRole.Osd);
            t.color = color;
            t.alignment = align;
            t.text = text ?? "";
            t.raycastTarget = false;
            t.supportRichText = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow; // a line taller than its box still shows (Truncate would drop it)
            t.lineSpacing = 1f;
            if (shadow)
            {
                var s = rt.gameObject.AddComponent<Shadow>();
                s.effectColor = UiTheme.C(Palette.Shadow);
                s.effectDistance = new Vector2(1.5f, -1.5f);
            }
            return t;
        }

        /// <summary>A dark-glass panel: translucent body, faint shine at the top and a cyan outline.</summary>
        public static RectTransform Glass(Transform parent, string name, int radius = 10, bool raycast = true, UiColor? body = null)
        {
            Image bg = Image(parent, name, UiTheme.Panel(radius), UiTheme.C(body ?? Palette.Glass), raycast);
            RectTransform rt = bg.rectTransform;
            RawImage shine = Raw(rt, "Shine", UiTheme.Shine, new Color(0.55f, 0.85f, 1f, 0.06f));
            Fill(shine.rectTransform, 2f, 2f, 2f, 0f);
            shine.rectTransform.anchorMin = new Vector2(0f, 0.72f);
            Image edge = Image(rt, "Edge", UiTheme.Outline(radius, 1.4f), UiTheme.C(Palette.Edge));
            Fill(edge.rectTransform);
            return rt;
        }

        /// <summary>A small section header: an accent tick, the title in capitals and a hairline to the right.</summary>
        public static Text Header(Transform parent, string title, float x, float y, float w, UiIcon? icon = null)
        {
            RectTransform row = Place(Rect(parent, "Header_" + title), x, y, w, 20f);
            float tx = 0f;
            if (icon.HasValue)
            {
                Image ic = Icon(row, icon.Value, UiTheme.C(Palette.Accent));
                Place(ic.rectTransform, 0f, 2f, 16f, 16f);
                tx = 22f;
            }
            else
            {
                Image tick = Image(row, "Tick", UiTheme.White, UiTheme.C(Palette.Accent));
                Place(tick.rectTransform, 0f, 4f, 3f, 12f);
                tx = 9f;
            }
            Text t = Text(row, "Title", title.ToUpperInvariant(), 13, UiTheme.C(Palette.Accent), TextAnchor.MiddleLeft, FontRole.Os);
            t.fontStyle = FontStyle.Bold;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            Place(t.rectTransform, tx, 0f, w - tx, 20f);
            Image line = Image(row, "Line", UiTheme.White, UiTheme.C(Palette.Edge, 0.25f));
            Place(line.rectTransform, tx + t.preferredWidth + 8f, 10f, Math.Max(0f, w - tx - t.preferredWidth - 8f), 1f);
            return t;
        }

        /// <summary>Hover/press/disabled tints of the mod's buttons (tint multiplies the face colour).</summary>
        public static ColorBlock Tints()
        {
            ColorBlock c = ColorBlock.defaultColorBlock;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
            c.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            c.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.55f);
            c.colorMultiplier = 1.4f;
            c.fadeDuration = 0.08f;
            return c;
        }

        public static UButton Button(Transform parent, string label, UnityAction onClick, UiIcon? icon = null, UiColor? face = null, int fontSize = 13)
        {
            return new UButton(parent, label, onClick, icon, face ?? Palette.ButtonFace, fontSize);
        }

        /// <summary>A single-line text field (password when <paramref name="password"/>).</summary>
        public static InputField Input(Transform parent, string name, string value, int limit, bool password = false, string placeholder = null)
        {
            Image bg = Image(parent, name, UiTheme.Panel(5), UiTheme.C(Palette.GlassDeep), true);
            Image edge = Image(bg.rectTransform, "Edge", UiTheme.Outline(5, 1f), UiTheme.C(Palette.Edge, 0.5f));
            Fill(edge.rectTransform);
            Text text = Text(bg.rectTransform, "Text", "", 14, UiTheme.C(Palette.Text));
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            Fill(text.rectTransform, 8f, 2f, 8f, 2f);
            Text ph = Text(bg.rectTransform, "Placeholder", placeholder ?? "", 14, UiTheme.C(Palette.TextFaint));
            ph.fontStyle = FontStyle.Italic;
            Fill(ph.rectTransform, 8f, 2f, 8f, 2f);
            var f = bg.gameObject.AddComponent<InputField>();
            f.targetGraphic = bg;
            f.textComponent = text;
            f.placeholder = ph;
            f.characterLimit = limit;
            f.lineType = InputField.LineType.SingleLine;
            f.contentType = password ? InputField.ContentType.Password : InputField.ContentType.Standard;
            if (password) f.asteriskChar = '*';
            f.caretColor = UiTheme.C(Palette.Accent);
            f.customCaretColor = true;
            f.selectionColor = UiTheme.C(Palette.Accent, 0.35f);
            f.colors = Tints();
            f.text = value ?? "";
            return f;
        }

        /// <summary>A vertical scroll view; returns the content rectangle (anchored top, its height set by the caller).</summary>
        public static RectTransform Scroll(Transform parent, string name, out ScrollRect scroll)
        {
            RectTransform view = Rect(parent, name);
            view.gameObject.AddComponent<RectMask2D>();
            Image hit = view.gameObject.AddComponent<Image>(); // the wheel needs a raycast target over the whole view
            hit.color = new Color(0f, 0f, 0f, 0f);
            RectTransform content = Rect(view, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 10f);
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;
            scroll.inertia = false;
            return content;
        }

        public static void SetActive(Component c, bool on)
        {
            if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        /// <summary>Sets a text only when it differs (uGUI also checks, this skips the string compare of the caller's work).</summary>
        public static void Set(Text t, string s)
        {
            if (t != null && t.text != s) t.text = s ?? "";
        }

        static readonly System.Collections.Generic.Dictionary<int, string> fitSource = new System.Collections.Generic.Dictionary<int, string>();

        /// <summary>
        /// Sets a one-line text cut with a trailing "…" so it fits <paramref name="width"/> canvas units, measured with the
        /// text's own font and size (a URL or a title no longer ends hard at a panel edge).
        /// </summary>
        public static void SetFit(Text t, string s, float width)
        {
            if (t == null) return;
            s = s ?? "";
            int id = t.GetInstanceID();
            // The scale is part of the key: glyphs are set at the pixel size, so a fit measured at 720p can be too wide at 1080p.
            string key = s + "\n" + Mathf.RoundToInt(width) + "\n" + UiRoot.Get().Scale, last;
            if (fitSource.TryGetValue(id, out last) && last == key) return; // same text, same room, same scale: already fitted
            width -= 2f; // a little slack for the rounding of glyph advances
            fitSource[id] = key;
            if (Measure(t, s) <= width)
            {
                Set(t, s);
                return;
            }
            int lo = 0, hi = s.Length - 1; // the longest prefix that fits with the ellipsis
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(t, s.Substring(0, mid) + "…") <= width) lo = mid;
                else hi = mid - 1;
            }
            Set(t, s.Substring(0, lo).TrimEnd() + "…");
        }

        /// <summary>The width of <paramref name="s"/> on one line in <paramref name="t"/>'s font and size, in canvas units.</summary>
        public static float Measure(Text t, string s)
        {
            return t.cachedTextGeneratorForLayout.GetPreferredWidth(s, t.GetGenerationSettings(Vector2.zero)) / t.pixelsPerUnit;
        }

        public static void Tint(Graphic g, Color c)
        {
            if (g != null && g.color != c) g.color = c;
        }
    }
}
