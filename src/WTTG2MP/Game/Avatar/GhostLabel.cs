using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// The ghost's name tag: a tiny world-space uGUI canvas (dark-glass pill, cyan edge, a person icon and the name) that
    /// the ghost turns towards the local camera. No raycaster, so it never takes a click.
    /// </summary>
    internal sealed class GhostLabel : MonoBehaviour
    {
        const float UnitsPerMetre = 250f;

        Canvas canvas;
        Text text;
        RectTransform pill;

        public static GhostLabel Build(Transform parent, string playerName)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<GhostLabel>();
            l.canvas = go.AddComponent<Canvas>();
            l.canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(320f, 56f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.localScale = Vector3.one / UnitsPerMetre;
            l.pill = Ui.Glass(rt, "Pill", 14, false, Palette.GlassDeep);
            Image icon = Ui.Icon(l.pill, UiIcon.Person, UiTheme.C(Palette.Accent));
            Ui.Place(icon.rectTransform, 10f, 8f, 24f, 24f);
            l.text = Ui.Text(l.pill, "Name", "", 26, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Os);
            l.text.fontStyle = FontStyle.Bold;
            l.text.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(l.text.rectTransform, 40f, 0f, 260f, 40f);
            l.SetName(playerName);
            return l;
        }

        public string Name { get { return text != null ? text.text : null; } }

        public void SetName(string playerName)
        {
            string n = playerName ?? "";
            if (text.text == n) return;
            text.text = n;
            float w = Mathf.Clamp(text.preferredWidth + 56f, 90f, 320f);
            Ui.Place(pill, (320f - w) * 0.5f, 8f, w, 40f);
        }

        public void SetVisible(bool v)
        {
            if (canvas != null && canvas.enabled != v) canvas.enabled = v;
        }
    }
}
