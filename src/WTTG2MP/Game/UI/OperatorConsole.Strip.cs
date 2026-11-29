using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>The strip of camera feeds at the bottom and its page tabs.</summary>
    internal sealed partial class OperatorConsole
    {
        sealed class ThumbView
        {
            public RectTransform Rt;
            public Image Glow, Frame;
            public RawImage Feed;
            public NoSignal Static;
            public UBadge Ir, OnAir;
            public Text Number, Name, Waiting;
            public UTip Tip;
            public int Camera = -1;
        }

        readonly List<ThumbView> thumbs = new List<ThumbView>();
        RectTransform stripRoot, tabsRoot;
        UTabBar pageTabs;
        int pageTabCount = -1;

        void BuildStrip()
        {
            ConsoleLayout l = layout;
            stripRoot = Ui.Place(Ui.Rect(mainLayer, "Strip"), 0f, 0f, l.Width, l.Height);
            tabsRoot = Ui.Place(Ui.Rect(mainLayer, "PageTabs"), l.PageTabs);
            for (int k = 0; k < ConsoleLayout.MaxThumbs; k++)
            {
                int slot = k;
                UiRect r = l.Thumb(k);
                var v = new ThumbView();
                v.Glow = Ui.Image(stripRoot, "Glow" + k, UiTheme.Glow(), UiTheme.C(Palette.Selected, 0.55f));
                Ui.Place(v.Glow.rectTransform, r.X - 16f, r.Y - 16f, r.W + 32f, r.H + 32f);
                Image bg = Ui.Image(stripRoot, "Thumb" + k, UiTheme.Panel(4), new Color(0f, 0f, 0f, 0.9f), true);
                v.Rt = Ui.Place(bg.rectTransform, r);
                v.Feed = Ui.Raw(v.Rt, "Feed", null, Color.white);
                Ui.Fill(v.Feed.rectTransform, 2f, 2f, 2f, 2f);
                v.Static = new NoSignal(v.Rt, "Static", 14, false);
                Ui.Fill(v.Static.Rt, 2f, 2f, 2f, 2f);
                v.Waiting = Ui.Text(v.Rt, "Waiting", "…", 18, UiTheme.C(Palette.TextDim), TextAnchor.MiddleCenter, FontRole.Mono);
                Ui.Fill(v.Waiting.rectTransform);
                var scan = Ui.Raw(v.Rt, "Scan", UiTheme.Scanlines, new Color(0f, 0f, 0f, 0.18f));
                Ui.Fill(scan.rectTransform, 2f, 2f, 2f, 2f);
                scan.uvRect = new Rect(0f, 0f, 1f, r.H / 2f);
                v.Frame = Ui.Image(v.Rt, "Frame", UiTheme.Outline(4, 1.5f), UiTheme.C(Palette.Edge));
                Ui.Fill(v.Frame.rectTransform);
                v.Number = Ui.Text(v.Rt, "Key", (k + 1).ToString(), 12, UiTheme.C(Palette.Osd), TextAnchor.UpperLeft, FontRole.Osd, true);
                v.Number.fontStyle = FontStyle.Bold;
                Ui.Place(v.Number.rectTransform, 6f, 3f, 30f, 16f);
                v.Ir = new UBadge(v.Rt, "IR", Palette.Infrared, r.W - 28f, 4f, 24f, 15f);
                v.OnAir = new UBadge(v.Rt, "ON AIR", Palette.Selected, r.W * 0.5f - 27f, r.H - 19f, 54f, 15f);
                v.Name = Ui.Text(stripRoot, "Name" + k, "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Body, true);
                v.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(v.Name.rectTransform, l.ThumbLabelRect(k));
                Button b = v.Rt.gameObject.AddComponent<Button>();
                b.targetGraphic = v.Frame;
                b.colors = Ui.Tints();
                b.navigation = new Navigation { mode = Navigation.Mode.None };
                b.onClick.AddListener(() => ClickThumb(slot));
                v.Tip = UTip.On(v.Rt.gameObject, "");
                thumbs.Add(v);
            }
        }

        void ClickThumb(int slot)
        {
            IList<int> cams = op.Board.Visible;
            if (slot < cams.Count) op.Select(cams[slot]);
        }

        void BuildPageTabs()
        {
            CameraBoard b = op.Board;
            if (pageTabs != null) Object.Destroy(pageTabs.Rt.gameObject);
            var names = new string[b.PageCount];
            for (int p = 0; p < names.Length; p++) names[p] = b.PageName(p).ToUpperInvariant() + "  " + b.PageCameras(p).Count;
            float w = Mathf.Min(170f, (layout.PageTabs.W * 0.6f) / Mathf.Max(1, names.Length));
            pageTabs = new UTabBar(tabsRoot, names, null, p => op.ShowPage(p), 0f, 0f, names.Length * (w + 4f), layout.PageTabs.H, w);
            for (int p = 0; p < names.Length; p++) pageTabs.Tab(p).Tip("Page " + (p + 1) + ": " + b.PageName(p) + " (PageUp/PageDown or [ ])");
            pageTabCount = names.Length;
        }

        void TickStrip(bool texts)
        {
            CameraBoard b = op.Board;
            if (pageTabCount != b.PageCount) BuildPageTabs();
            pageTabs.Show(b.Page);
            IList<int> cams = b.Visible;
            float t = Time.unscaledTime;
            for (int k = 0; k < thumbs.Count; k++)
            {
                ThumbView v = thumbs[k];
                bool used = k < cams.Count;
                Ui.SetActive(v.Rt, used);
                Ui.SetActive(v.Name, used);
                if (!used)
                {
                    Ui.SetActive(v.Glow, false);
                    continue;
                }
                int i = cams[k];
                FeedSignal sig = op.SignalOf(i);
                RenderTexture rt = op.Feeds.Texture(i);
                bool sel = i == op.Selected;
                bool none = sig == FeedSignal.NoSignal;
                // anomalies: a static camera fault, or the short burst when an anomaly on this camera was cleared
                bool fault = op.Anomalies.On && (op.Anomalies.Stage.Static(i) || (op.Anomalies.BurstCamera == i && t - op.Anomalies.BurstAt < BurstSeconds));
                v.Static.SetActive(none || (fault && !sel));
                v.Static.SetLabel(none);
                v.Static.Tick();
                if (v.Feed.texture != rt) v.Feed.texture = rt;
                // The camera on the big screen is not rendered as a thumbnail (decisions R38): say so instead of a stale picture.
                Ui.SetActive(v.Feed, !none && rt != null && !sel);
                Ui.SetActive(v.Waiting, !none && (rt == null || sel));
                Ui.Set(v.Waiting, sel ? "LIVE ON THE\nBIG SCREEN" : "…");
                v.Waiting.fontSize = sel ? 12 : 18;
                v.Ir.SetActive(sig == FeedSignal.Infrared);
                v.OnAir.SetActive(sel);
                Ui.SetActive(v.Glow, sel);
                if (sel) Ui.Tint(v.Glow, UiTheme.C(Palette.Selected, 0.3f + 0.3f * UiMotion.Pulse(t, 0.7f)));
                Ui.Tint(v.Frame, sel ? UiTheme.C(Palette.Selected) : none ? UiTheme.C(Palette.Danger, 0.6f) : UiTheme.C(Palette.Edge));
                if (!texts && v.Camera == i) continue;
                v.Camera = i;
                AnchorSpec a = op.Anchors[i];
                Ui.Set(v.Name, (k + 1) + "  " + a.Name);
                Ui.Tint(v.Name, UiTheme.C(sel ? Palette.Selected : Palette.TextDim));
                v.Tip.Text = VhsClock.CamTag(i) + "  " + a.Name + " (" + FloorText(a.Floor).ToLowerInvariant() + ")"
                    + (sig == FeedSignal.Infrared ? ", infrared" : none ? ", no signal" : "") + (sel ? "\non the big screen" : "\nclick or press " + (k + 1) + " to watch");
            }
        }

        /// <summary>The screen point of thumbnail <paramref name="slot"/>'s centre (smoke: click path check).</summary>
        public Vector2 ThumbScreenPoint(int slot)
        {
            if (slot < 0 || slot >= thumbs.Count) return Vector2.zero;
            return CenterOnScreen(thumbs[slot].Rt);
        }

        static Vector2 CenterOnScreen(RectTransform rt)
        {
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return new Vector2((corners[0].x + corners[2].x) * 0.5f, (corners[0].y + corners[2].y) * 0.5f);
        }
    }
}
