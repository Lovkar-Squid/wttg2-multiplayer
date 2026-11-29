using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>A themed button: rounded face, optional icon, label; hover and press tints from uGUI.</summary>
    internal sealed class UButton
    {
        public readonly RectTransform Rt;
        public readonly Button Button;
        public readonly Image Face;
        public readonly Text Label;
        public readonly Image IconImage;
        UiColor face;

        public UButton(Transform parent, string label, UnityAction onClick, UiIcon? icon, UiColor face, int fontSize)
        {
            this.face = face;
            Face = Ui.Image(parent, "Button_" + label, UiTheme.Panel(5), UiTheme.C(face), true);
            Rt = Face.rectTransform;
            Image edge = Ui.Image(Rt, "Edge", UiTheme.Outline(5, 1f), UiTheme.C(Palette.Edge, 0.55f));
            Ui.Fill(edge.rectTransform);
            float left = 8f;
            if (icon.HasValue)
            {
                IconImage = Ui.Icon(Rt, icon.Value, UiTheme.C(Palette.Accent));
                IconImage.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                IconImage.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                IconImage.rectTransform.pivot = new Vector2(0f, 0.5f);
                IconImage.rectTransform.anchoredPosition = new Vector2(7f, 0f);
                IconImage.rectTransform.sizeDelta = new Vector2(16f, 16f);
                left = 27f;
            }
            Label = Ui.Text(Rt, "Label", label, fontSize, UiTheme.C(Palette.Text), icon.HasValue ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
            Label.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Fill(Label.rectTransform, icon.HasValue ? left : 6f, 0f, 6f, 0f);
            Button = Rt.gameObject.AddComponent<Button>();
            Button.targetGraphic = Face;
            Button.colors = Ui.Tints();
            Button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (onClick != null) Button.onClick.AddListener(onClick);
            Button.onClick.AddListener(UiRoot.Unfocus);
        }

        public UButton At(float x, float y, float w, float h)
        {
            Ui.Place(Rt, x, y, w, h);
            return this;
        }

        public bool Interactable
        {
            get { return Button.interactable; }
            set
            {
                if (Button.interactable == value) return;
                Button.interactable = value;
                Ui.Tint(Label, UiTheme.C(value ? Palette.Text : Palette.TextFaint));
                if (IconImage != null) Ui.Tint(IconImage, UiTheme.C(value ? Palette.Accent : Palette.TextFaint));
            }
        }

        public void SetText(string s) { Ui.Set(Label, s); }

        public void SetFace(UiColor c)
        {
            face = c;
            Ui.Tint(Face, UiTheme.C(c));
        }

        public void SetIcon(UiIcon icon)
        {
            if (IconImage != null && IconImage.sprite != UiTheme.Icon(icon)) IconImage.sprite = UiTheme.Icon(icon);
        }

        public void SetActive(bool on) { Ui.SetActive(Rt, on); }

        public void Tip(string text) { UTip.On(Rt.gameObject, text); }
    }

    /// <summary>
    /// A row of tabs in the style of the game's OS: the selected tab is lit with an accent underline, the others dim.
    /// </summary>
    internal sealed class UTabBar
    {
        public readonly RectTransform Rt;
        readonly List<UButton> tabs = new List<UButton>();
        readonly List<Image> lines = new List<Image>();
        readonly Action<int> changed;
        public int Selected { get; private set; }

        public UTabBar(Transform parent, string[] labels, UiIcon?[] icons, Action<int> changed, float x, float y, float w, float h, float tabWidth = 0f)
        {
            this.changed = changed;
            Rt = Ui.Place(Ui.Rect(parent, "Tabs"), x, y, w, h);
            float tw = tabWidth > 0f ? tabWidth : (w - (labels.Length - 1) * 4f) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                int k = i;
                UButton b = new UButton(Rt, labels[i], () => Select(k, true), icons != null ? icons[i] : null, Palette.GlassDeep, 12).At(i * (tw + 4f), 0f, tw, h);
                b.Label.fontStyle = FontStyle.Bold;
                Image line = Ui.Image(b.Rt, "Underline", UiTheme.White, UiTheme.C(Palette.Accent));
                line.rectTransform.anchorMin = new Vector2(0f, 0f);
                line.rectTransform.anchorMax = new Vector2(1f, 0f);
                line.rectTransform.pivot = new Vector2(0.5f, 0f);
                line.rectTransform.offsetMin = new Vector2(4f, 1f);
                line.rectTransform.offsetMax = new Vector2(-4f, 3f);
                tabs.Add(b);
                lines.Add(line);
            }
            Select(0, false);
        }

        public UButton Tab(int i) { return tabs[i]; }

        public void Select(int i, bool notify)
        {
            if (i < 0 || i >= tabs.Count) return;
            Selected = i;
            for (int k = 0; k < tabs.Count; k++)
            {
                bool on = k == i;
                tabs[k].SetFace(on ? Palette.ButtonFace : Palette.GlassDeep);
                Ui.Tint(tabs[k].Label, UiTheme.C(on ? Palette.Text : Palette.TextDim));
                Ui.SetActive(lines[k], on);
            }
            if (notify && changed != null) changed(i);
        }

        /// <summary>Shows the selection without calling back (state set from outside, e.g. key M).</summary>
        public void Show(int i)
        {
            if (i != Selected) Select(i, false);
        }

        public void SetLabel(int i, string s) { tabs[i].SetText(s); }

        public void SetInteractable(bool on)
        {
            foreach (UButton b in tabs) b.Button.interactable = on;
        }
    }

    /// <summary>A switch: a pill with a sliding knob (on = accent), and its label.</summary>
    internal sealed class UToggle
    {
        public readonly RectTransform Rt;
        readonly Image track, knob;
        readonly Text label;
        readonly Button button;
        bool on;
        public Action<bool> Changed;

        public UToggle(Transform parent, string text, bool value, float x, float y, float w)
        {
            Rt = Ui.Place(Ui.Rect(parent, "Toggle_" + text), x, y, w, 22f);
            track = Ui.Image(Rt, "Track", UiTheme.Panel(9), UiTheme.C(Palette.GlassDeep), true);
            Ui.Place(track.rectTransform, 0f, 2f, 36f, 18f);
            knob = Ui.Image(track.rectTransform, "Knob", UiTheme.Circle, UiTheme.C(Palette.TextDim));
            label = Ui.Text(Rt, "Label", text, 13, UiTheme.C(Palette.Text));
            Ui.Place(label.rectTransform, 44f, 0f, w - 44f, 22f);
            button = Rt.gameObject.AddComponent<Button>();
            button.targetGraphic = track;
            button.colors = Ui.Tints();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                Set(!on);
                if (Changed != null) Changed(on);
            });
            on = !value;
            Set(value);
        }

        public bool Value { get { return on; } }

        public void Set(bool v)
        {
            if (v == on) return;
            on = v;
            Ui.Place(knob.rectTransform, v ? 20f : 2f, 2f, 14f, 14f);
            Ui.Tint(knob, UiTheme.C(v ? Palette.Text : Palette.TextDim));
            Ui.Tint(track, UiTheme.C(v ? Palette.AccentDim : Palette.GlassDeep));
        }

        public void SetText(string s) { Ui.Set(label, s); }

        public bool Interactable
        {
            get { return button.interactable; }
            set
            {
                if (button.interactable == value) return;
                button.interactable = value;
                Ui.Tint(label, UiTheme.C(value ? Palette.Text : Palette.TextFaint));
            }
        }
    }

    /// <summary>A progress bar: track, fill (colour by state), an optional label on top.</summary>
    internal sealed class UMeter
    {
        public readonly RectTransform Rt;
        readonly Image fill;
        readonly RectTransform fillRt;
        public readonly Text Label;

        public UMeter(Transform parent, float x, float y, float w, float h, bool label)
        {
            Image track = Ui.Image(parent, "Meter", UiTheme.Panel(3), UiTheme.C(Palette.GlassDeep));
            Rt = Ui.Place(track.rectTransform, x, y, w, h);
            Image edge = Ui.Image(Rt, "Edge", UiTheme.Outline(3, 1f), UiTheme.C(Palette.Edge, 0.4f));
            Ui.Fill(edge.rectTransform);
            fill = Ui.Image(Rt, "Fill", UiTheme.Panel(3), UiTheme.C(Palette.Accent));
            fillRt = fill.rectTransform;
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.pivot = new Vector2(0f, 0.5f);
            fillRt.offsetMin = new Vector2(1.5f, 1.5f);
            fillRt.offsetMax = new Vector2(1.5f, -1.5f);
            if (label)
            {
                Label = Ui.Text(Rt, "Label", "", 11, UiTheme.C(Palette.Text), TextAnchor.MiddleCenter, FontRole.Mono, true);
                Ui.Fill(Label.rectTransform);
            }
        }

        float shown = -1f;

        /// <summary>Fill 0..1 (the width animates towards the value).</summary>
        public void Set(float value, Color color)
        {
            value = Mathf.Clamp01(value);
            shown = shown < 0f ? value : Mathf.Lerp(shown, value, Mathf.Clamp01(Time.unscaledDeltaTime * 10f));
            float w = Mathf.Max(0f, (Rt.rect.width - 3f) * shown);
            if (Mathf.Abs(fillRt.sizeDelta.x - w) > 0.25f) fillRt.sizeDelta = new Vector2(w, fillRt.sizeDelta.y);
            Ui.Tint(fill, color);
        }
    }

    /// <summary>A small pill with a word in it ("IR", "LIVE", "OPEN").</summary>
    internal sealed class UBadge
    {
        public readonly RectTransform Rt;
        readonly Image bg;
        readonly Text text;

        public UBadge(Transform parent, string word, UiColor color, float x, float y, float w, float h, int fontSize = 11)
        {
            bg = Ui.Image(parent, "Badge_" + word, UiTheme.Panel(Mathf.Max(2, (int)(h * 0.5f) - 1)), UiTheme.C(color));
            Rt = Ui.Place(bg.rectTransform, x, y, w, h);
            text = Ui.Text(Rt, "Text", word, fontSize, new Color(0.02f, 0.04f, 0.05f, 1f), TextAnchor.MiddleCenter, FontRole.Mono);
            text.fontStyle = FontStyle.Bold;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Fill(text.rectTransform);
        }

        public void Set(string word, UiColor color)
        {
            Ui.Set(text, word);
            Ui.Tint(bg, UiTheme.C(color));
        }

        public void SetActive(bool on) { Ui.SetActive(Rt, on); }
    }

    /// <summary>A window in the style of the game's computer OS: a title bar with an icon, the program name and the
    /// minimise/close glyphs, a dark body. The title bar drags the window.</summary>
    internal sealed class UWindow
    {
        public readonly RectTransform Rt;
        public readonly RectTransform Body;
        public readonly Text Title;
        public const float TitleHeight = 30f;

        public UWindow(Transform parent, string title, UiIcon icon, float x, float y, float w, float h, UnityAction onClose)
        {
            Rt = Ui.Glass(parent, "Window_" + title, 8, true, Palette.Window);
            Ui.Place(Rt, x, y, w, h);
            Image bar = Ui.Image(Rt, "TitleBar", UiTheme.Panel(8), UiTheme.C(Palette.WindowTitle), true);
            RectTransform br = bar.rectTransform;
            br.anchorMin = new Vector2(0f, 1f);
            br.anchorMax = new Vector2(1f, 1f);
            br.pivot = new Vector2(0.5f, 1f);
            br.offsetMin = new Vector2(1f, -TitleHeight);
            br.offsetMax = new Vector2(-1f, -1f);
            Image accent = Ui.Image(br, "Accent", UiTheme.White, UiTheme.C(Palette.Accent, 0.8f));
            accent.rectTransform.anchorMin = new Vector2(0f, 0f);
            accent.rectTransform.anchorMax = new Vector2(1f, 0f);
            accent.rectTransform.offsetMin = new Vector2(0f, 0f);
            accent.rectTransform.offsetMax = new Vector2(0f, 1.5f);
            Image ic = Ui.Icon(br, icon, UiTheme.C(Palette.Accent));
            ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            ic.rectTransform.pivot = new Vector2(0f, 0.5f);
            ic.rectTransform.anchoredPosition = new Vector2(9f, 0f);
            ic.rectTransform.sizeDelta = new Vector2(16f, 16f);
            Title = Ui.Text(br, "Title", title, 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Os);
            Title.fontStyle = FontStyle.Bold;
            Ui.Fill(Title.rectTransform, 32f, 0f, 70f, 0f);
            // Minimise and close glyphs like the game's windows (close is live, minimise only decorative).
            Image min = Ui.Icon(br, UiIcon.Minimize, UiTheme.C(Palette.TextDim));
            min.rectTransform.anchorMin = min.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            min.rectTransform.pivot = new Vector2(1f, 0.5f);
            min.rectTransform.anchoredPosition = new Vector2(-36f, 0f);
            min.rectTransform.sizeDelta = new Vector2(16f, 16f);
            if (onClose != null)
            {
                UButton close = new UButton(br, "", onClose, null, Palette.ButtonDanger, 12);
                close.Rt.anchorMin = close.Rt.anchorMax = new Vector2(1f, 0.5f);
                close.Rt.pivot = new Vector2(1f, 0.5f);
                close.Rt.anchoredPosition = new Vector2(-6f, 0f);
                close.Rt.sizeDelta = new Vector2(24f, 20f);
                Image cross = Ui.Icon(close.Rt, UiIcon.Close, UiTheme.C(Palette.Text));
                Ui.Fill(cross.rectTransform, 5f, 3f, 5f, 3f);
            }
            bar.gameObject.AddComponent<UDrag>().Target = Rt;
            Body = Ui.Rect(Rt, "Body");
            Ui.Fill(Body, 12f, TitleHeight + 8f, 12f, 10f);
        }

        public void SetTitle(string s) { Ui.Set(Title, s); }
    }

    /// <summary>Drags a window by its title bar (kept inside the canvas).</summary>
    internal sealed class UDrag : MonoBehaviour, IDragHandler
    {
        public RectTransform Target;

        public void OnDrag(PointerEventData e)
        {
            if (Target == null) return;
            float s = UiRoot.Get().Scale;
            Vector2 p = Target.anchoredPosition + e.delta / Mathf.Max(0.01f, s);
            float w = UiRoot.Get().Width, h = UiRoot.Get().Height;
            p.x = Mathf.Clamp(p.x, -Target.sizeDelta.x + 60f, w - 60f);
            p.y = Mathf.Clamp(p.y, -h + 30f, 0f);
            Target.anchoredPosition = p;
        }
    }

    /// <summary>Hover text of an element (shown by the root's tooltip after a short delay).</summary>
    internal sealed class UTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string Text;

        public static UTip On(GameObject go, string text)
        {
            UTip t = go.GetComponent<UTip>() ?? go.AddComponent<UTip>();
            t.Text = text;
            Graphic g = go.GetComponent<Graphic>();
            if (g != null) g.raycastTarget = true;
            return t;
        }

        public void OnPointerEnter(PointerEventData e) { UiRoot.Get().Tooltip.Show(this); }
        public void OnPointerExit(PointerEventData e) { UiRoot.Get().Tooltip.Hide(this); }
        void OnDisable() { if (UiRoot.Get().Tooltip != null) UiRoot.Get().Tooltip.Hide(this); }
    }

    /// <summary>The one tooltip box: follows the mouse, wraps at 380 units, stays on screen.</summary>
    internal sealed class UTooltip : MonoBehaviour
    {
        RectTransform box;
        Text text;
        UTip current;
        float since;

        public static UTooltip Build(RectTransform layer)
        {
            var t = layer.gameObject.AddComponent<UTooltip>();
            t.box = Ui.Glass(layer, "Tooltip", 6, false, Palette.GlassDeep);
            t.text = Ui.Text(t.box, "Text", "", 13, UiTheme.C(Palette.Text), TextAnchor.UpperLeft);
            Ui.Fill(t.text.rectTransform, 9f, 7f, 9f, 7f);
            t.box.gameObject.SetActive(false);
            return t;
        }

        public void Show(UTip tip)
        {
            current = tip;
            since = Time.unscaledTime;
        }

        public void Hide(UTip tip)
        {
            if (current == tip) current = null;
        }

        public string Shown { get { return box != null && box.gameObject.activeSelf ? text.text : null; } }

        void LateUpdate()
        {
            bool show = current != null && current.isActiveAndEnabled && !string.IsNullOrEmpty(current.Text) && Time.unscaledTime - since > 0.35f;
            if (box.gameObject.activeSelf != show) box.gameObject.SetActive(show);
            if (!show) return;
            Ui.Set(text, current.Text);
            const float w = 380f;
            if (Mathf.Abs(box.sizeDelta.x - w) > 0.5f) box.sizeDelta = new Vector2(w, box.sizeDelta.y);
            float h = Mathf.Min(320f, text.preferredHeight + 16f);
            UiRoot root = UiRoot.Get();
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root.Rect, Input.mousePosition, null, out local);
            float x = local.x + root.Width * 0.5f + 16f, y = root.Height * 0.5f - local.y + 18f;
            x = Mathf.Min(x, root.Width - w - 4f);
            y = Mathf.Min(y, root.Height - h - 4f);
            Ui.Place(box, x, y, w, h);
        }
    }
}
