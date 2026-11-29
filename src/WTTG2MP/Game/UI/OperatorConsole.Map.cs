using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>The left panel: its tabs, and the building map (drawing only; BuildingMapLayout lays it out).</summary>
    internal sealed partial class OperatorConsole
    {
        const float PanelPad = 12f, LeftTabsH = 28f;

        sealed class CamIconView
        {
            public int Camera;
            public Image Icon, Ring;
            public UTip Tip;
            public RectTransform Rt;
        }

        sealed class MarkerView
        {
            public RectTransform Rt;
            public Image Dot, LabelBack;
            public Text Letter, Label;
            public UTip Tip;
        }

        /// <summary>An area's name on the map and where it may go (map units, best first, none under a camera icon).</summary>
        sealed class AreaLabelView
        {
            public Text Text;
            public readonly List<UiRect> Spots = new List<UiRect>();
        }

        const float AreaLabelH = 16f, MarkerLabelH = 17f;

        RectTransform leftRoot, mapRoot, pcRoot, cheatsRoot;
        UTabBar leftTabs;
        CheatView cheatView;
        readonly List<CamIconView> mapCamIcons = new List<CamIconView>();
        readonly List<MarkerView> markerViews = new List<MarkerView>();
        readonly List<AreaLabelView> areaLabels = new List<AreaLabelView>();
        readonly List<UiRect> markerRects = new List<UiRect>();
        RectTransform markerLayer;
        List<MapMarker> shownMarkers;
        Text legendThreats;
        Image legendThreatIcon;

        void BuildLeft()
        {
            leftRoot = Ui.Glass(mainLayer, "LeftPanel");
            Ui.Place(leftRoot, layout.Left);
            float w = layout.Left.W - 2 * PanelPad;
            // With cheats on a third tab joins; the labels get shorter so three fit the panel.
            leftTabs = builtCheats
                ? new UTabBar(leftRoot, new[] { "MAP", "PC", "CHEATS" }, new UiIcon?[] { UiIcon.Map, UiIcon.Monitor, UiIcon.Gear }, SelectLeftTab, PanelPad, PanelPad, w - 56f, LeftTabsH)
                : new UTabBar(leftRoot, new[] { "BUILDING MAP", "HACKER'S PC" }, new UiIcon?[] { UiIcon.Map, UiIcon.Monitor }, SelectLeftTab, PanelPad, PanelPad, w - 56f, LeftTabsH);
            // "hide"/"show" folds the PC tab's body (as in 0.6/0.7), shown next to the tabs on that tab.
            foldButton = Ui.Button(leftRoot, "hide", () =>
            {
                pcFolded = !pcFolded;
                foldButton.SetText(pcFolded ? "show" : "hide");
                TickPc();
            }, null, null, 12).At(PanelPad + w - 52f, PanelPad + 3f, 52f, LeftTabsH - 6f);
            foldButton.Tip("fold the hacker's PC panel");
            leftTabs.Tab(0).Tip("The building as a side section, floor by floor (key M)");
            leftTabs.Tab(1).Tip("What the hacker's PC shows: the browser, the wifi and police trace, the timed sites (key M)");
            if (builtCheats) leftTabs.Tab(2).Tip("Cheats: the host allows them in this session; the host runs each one and both of you see it in the log (key " + Plugin.Instance.Cfg.CheatsKey.Value + ")");
            float top = PanelPad + LeftTabsH + 8f;
            mapRoot = Ui.Place(Ui.Rect(leftRoot, "Map"), PanelPad, top, w, layout.Left.H - top - PanelPad);
            pcRoot = Ui.Place(Ui.Rect(leftRoot, "Pc"), PanelPad, top, w, layout.Left.H - top - PanelPad);
            cheatsRoot = Ui.Place(Ui.Rect(leftRoot, "Cheats"), PanelPad, top, w, layout.Left.H - top - PanelPad);
            BuildMap();
            BuildPc();
            if (builtCheats) cheatView = new CheatView(cheatsRoot, w, Plugin.Instance.Cheats, () => op.Pc != null ? op.Pc.Coins.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " DOS" : null);
            ApplyLeftTab();
        }

        void SelectLeftTab(int i)
        {
            leftTab = i;
            ApplyLeftTab();
        }

        void ApplyLeftTab()
        {
            if (leftTab == 2 && cheatView == null) leftTab = 0;
            leftTabs.Show(leftTab);
            Ui.SetActive(mapRoot, leftTab == 0);
            Ui.SetActive(pcRoot, leftTab == 1);
            Ui.SetActive(cheatsRoot, leftTab == 2);
            foldButton.SetActive(leftTab == 1);
        }

        void TickLeft(bool texts)
        {
            if (leftTab == 0) TickMap(texts);
            else if (leftTab == 1 && texts) TickPc();
            else if (leftTab == 2 && texts && cheatView != null) cheatView.Refresh();
        }

        // ------------------------------------------------------------ the map

        void BuildMap()
        {
            BuildingMapLayout map = op.Map;
            float mw = OperatorGuest.MapWidth, mh = OperatorGuest.MapHeight;
            float ox = Mathf.Max(0f, (mapRoot.rect.width - mw) * 0.5f);
            if (mapRoot.rect.width <= 0f) ox = Mathf.Max(0f, (layout.Left.W - 2 * PanelPad - mw) * 0.5f);
            Image bg = Ui.Image(mapRoot, "MapBg", UiTheme.Panel(6), UiTheme.C(UiColor.Hex("#03070BE6")));
            RectTransform canvas = Ui.Place(bg.rectTransform, ox, 0f, mw, mh);
            // A faint grid, like a blueprint.
            for (float gy = 0f; gy < mh; gy += 26f)
            {
                Image line = Ui.Image(canvas, "Grid", UiTheme.White, UiTheme.C(Palette.Accent, 0.05f));
                Ui.Place(line.rectTransform, 0f, gy, mw, 1f);
            }
            foreach (MapRow row in map.Rows)
            {
                MapRect rr = row.Rect;
                // A floor the game never built is a dim row; its number (dimmer) already says which floor it is.
                Text label = Ui.Text(canvas, "Row" + row.Floor, row.Label, 12, UiTheme.C(row.Built ? Palette.TextDim : Palette.TextFaint), TextAnchor.MiddleCenter, FontRole.Mono);
                Ui.Place(label.rectTransform, 0f, rr.Y, BuildingMapLayout.LabelWidth - 2f, rr.H);
                if (!row.Built)
                {
                    Image none = Ui.Image(canvas, "Unbuilt", UiTheme.White, UiTheme.C(UiColor.Hex("#1A1A1A80")));
                    Ui.Place(none.rectTransform, rr.X, rr.Y + 1f, rr.W, Mathf.Max(1f, rr.H - 2f));
                }
            }
            // Camera icons sit above the middle of their lane; area names keep out of their way.
            var iconRects = new List<UiRect>();
            foreach (MapCameraIcon ic in op.CameraIcons) iconRects.Add(new UiRect(ic.U - 9f, ic.V - 18f, 18f, 18f));
            areaLabels.Clear();
            foreach (MapAreaBox box in map.Boxes)
            {
                MapRect r = box.Rect;
                Image fill = Ui.Image(canvas, "Area", UiTheme.Panel(2), UiTheme.C(Palette.Area(box.Area.Lane, box.Area.Floor)), true);
                Ui.Place(fill.rectTransform, r.X + 0.5f, r.Y + 0.5f, r.W - 1f, r.H - 1f);
                fill.name = "Area_" + box.Area.Id;
                // with the report card open, a click on a room reports that room (the camera icons above still pick cameras)
                string areaId = box.Area.Id;
                Button ab = fill.gameObject.AddComponent<Button>();
                ab.targetGraphic = fill;
                ab.transition = Selectable.Transition.None;
                ab.navigation = new Navigation { mode = Navigation.Mode.None };
                ab.onClick.AddListener(() => PickRoom(areaId));
                Image edge = Ui.Image(fill.rectTransform, "Edge", UiTheme.Outline(2, 1f), UiTheme.C(Palette.Accent, 0.14f));
                Ui.Fill(edge.rectTransform);
                if (box.Area.Lane == MapLane.Full) StairsLabel(canvas, r, map, iconRects);
                else if (r.W > 40f) AreaLabel(canvas, box, iconRects);
            }

            // Cameras: a camera icon in the signal colour, a tick for the side it looks at; click shows it on the big screen.
            foreach (MapCameraIcon ic in op.CameraIcons)
            {
                int cam = ic.Camera;
                var v = new CamIconView { Camera = cam };
                v.Rt = Ui.Place(Ui.Rect(canvas, "Cam" + (cam + 1)), ic.U - 8f, ic.V - 9f - 8f, 16f, 16f);
                v.Ring = Ui.Image(v.Rt, "Ring", UiTheme.Circle, new Color(0f, 0f, 0f, 0.75f), true);
                Ui.Fill(v.Ring.rectTransform);
                v.Icon = Ui.Icon(v.Rt, UiIcon.Camera, Color.white);
                Ui.Fill(v.Icon.rectTransform, 2f, 2f, 2f, 2f);
                if (ic.FacesLeft) v.Icon.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
                Button b = v.Rt.gameObject.AddComponent<Button>();
                b.targetGraphic = v.Ring;
                b.colors = Ui.Tints();
                b.navigation = new Navigation { mode = Navigation.Mode.None };
                b.onClick.AddListener(() =>
                {
                    UiRoot.Unfocus();
                    op.Select(cam);
                });
                v.Tip = UTip.On(v.Ring.gameObject, "");
                mapCamIcons.Add(v);
            }
            markerLayer = Ui.Rect(canvas, "Markers");
            Ui.Fill(markerLayer);
            PlaceAreaLabels();

            // Legend under the map.
            float ly = mh + 8f, w = mapRoot.rect.width > 0f ? mapRoot.rect.width : layout.Left.W - 2 * PanelPad;
            LegendIcon(UiIcon.Camera, Palette.Selected, "on screen", 0f, ly);
            LegendIcon(UiIcon.Camera, Palette.Infrared, "infrared", 108f, ly);
            LegendIcon(UiIcon.Camera, Palette.Danger, "no signal", 208f, ly);
            float my = ly + 22f, mx = 0f;
            foreach (MarkerKind k in new[] { MarkerKind.Hacker, MarkerKind.Sensor, MarkerKind.Hitman, MarkerKind.Police, MarkerKind.Cult, MarkerKind.DollMaker, MarkerKind.Breather })
            {
                string name = k == MarkerKind.DollMaker ? "doll maker" : MapMarkers.KindName(k).ToLowerInvariant();
                RectTransform item = LegendMarker(k, name);
                float iw = item.sizeDelta.x;
                if (mx > 0f && mx + iw > w)
                {
                    mx = 0f;
                    my += 21f;
                }
                Ui.Place(item, mx, my, iw, 18f);
                mx += iw + 10f;
            }
            legendThreatIcon = Ui.Icon(mapRoot, UiIcon.Warning, UiTheme.C(Palette.Danger));
            Ui.Place(legendThreatIcon.rectTransform, 0f, my + 25f, 16f, 16f);
            legendThreats = Ui.Text(mapRoot, "Threats", "", 13, UiTheme.C(Palette.Ok), TextAnchor.MiddleLeft, FontRole.Body);
            Ui.Place(legendThreats.rectTransform, 22f, my + 23f, w - 22f, 20f);
        }

        void LegendIcon(UiIcon icon, UiColor c, string text, float x, float y)
        {
            Image i = Ui.Icon(mapRoot, icon, UiTheme.C(c));
            Ui.Place(i.rectTransform, x, y, 16f, 16f);
            Text t = Ui.Text(mapRoot, "Legend", text, 12, UiTheme.C(Palette.TextDim));
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(t.rectTransform, x + 20f, y - 2f, 80f, 20f);
        }

        /// <summary>A marker dot and its name, as one item sized to its text (the caller places it).</summary>
        RectTransform LegendMarker(MarkerKind k, string text)
        {
            RectTransform item = Ui.Rect(mapRoot, "Legend_" + k);
            Image dot = Ui.Image(item, "LegendDot", UiTheme.Circle, UiTheme.C(Palette.Marker(k)));
            Ui.Place(dot.rectTransform, 0f, 2f, 14f, 14f);
            Text letter = Ui.Text(dot.rectTransform, "L", Palette.MarkerLetter(k), 11, Color.black, TextAnchor.MiddleCenter, FontRole.Mono);
            letter.fontStyle = FontStyle.Bold;
            letter.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Fill(letter.rectTransform);
            Text t = Ui.Text(item, "Legend", text, 12, UiTheme.C(Palette.TextDim));
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            float tw = Mathf.Ceil(t.preferredWidth);
            Ui.Place(t.rectTransform, 18f, -1f, tw + 2f, 20f);
            item.sizeDelta = new Vector2(18f + tw + 2f, 18f);
            return item;
        }

        /// <summary>
        /// An area's name: one line, its spots are the box's bottom (tall boxes) or top, left- or right-aligned, minus any
        /// spot under a camera icon. A name with no free spot is not drawn (the review found it under the icons).
        /// </summary>
        void AreaLabel(RectTransform canvas, MapAreaBox box, List<UiRect> iconRects)
        {
            MapRect r = box.Rect;
            Text t = Ui.Text(canvas, "AreaLabel", box.Area.Label, 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            float tw = Mathf.Ceil(t.preferredWidth) + 2f;
            var v = new AreaLabelView { Text = t };
            var ys = new List<float>();
            if (r.H >= 32f) ys.Add(r.Bottom - AreaLabelH);
            ys.Add(r.Y);
            foreach (float y in ys)
                foreach (float x in new[] { r.X + 3f, r.Right - 3f - tw })
                {
                    if (x < r.X + 2f) continue; // wider than its box: left-aligned only (it may run past the box end)
                    var spot = new UiRect(x, y, tw, Mathf.Min(r.H, AreaLabelH));
                    bool free = true;
                    foreach (UiRect ic in iconRects) if (spot.Overlaps(ic)) free = false;
                    if (free) v.Spots.Add(spot);
                }
            Ui.SetActive(t, v.Spots.Count > 0);
            if (v.Spots.Count > 0) areaLabels.Add(v);
        }

        /// <summary>"STAIRS", centred in the stairwell column at the top of the first floor row there with no camera icon.</summary>
        void StairsLabel(RectTransform canvas, MapRect r, BuildingMapLayout map, List<UiRect> iconRects)
        {
            Text t = Ui.Text(canvas, "Stairs", "STAIRS", 11, UiTheme.C(Palette.TextDim), TextAnchor.MiddleCenter, FontRole.Mono);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            float tw = Mathf.Ceil(t.preferredWidth) + 2f;
            var v = new AreaLabelView { Text = t };
            foreach (MapRow row in map.Rows)
            {
                if (row.Floor < 1 || row.Rect.Y < r.Y || row.Rect.Y + 14f > r.Bottom) continue;
                var spot = new UiRect(r.CenterX - tw * 0.5f, row.Rect.Y + 1f, tw, 14f);
                bool free = true;
                foreach (UiRect ic in iconRects) if (spot.Overlaps(ic)) free = false;
                if (free) v.Spots.Add(spot);
            }
            Ui.SetActive(t, v.Spots.Count > 0);
            if (v.Spots.Count > 0) areaLabels.Add(v);
        }

        /// <summary>Each area name goes to its first spot no marker (dot or name tag) covers; hidden while all are covered.</summary>
        void PlaceAreaLabels()
        {
            foreach (AreaLabelView v in areaLabels)
            {
                bool shown = false;
                foreach (UiRect spot in v.Spots)
                {
                    bool free = true;
                    foreach (UiRect m in markerRects) if (spot.Overlaps(m)) free = false;
                    if (!free) continue;
                    Ui.Place(v.Text.rectTransform, spot);
                    shown = true;
                    break;
                }
                Ui.SetActive(v.Text, shown);
            }
        }

        /// <summary>The screen point of a camera's map icon (smoke: click path check); zero when the map is not built.</summary>
        public Vector2 MapIconScreenPoint(int camera)
        {
            foreach (CamIconView v in mapCamIcons)
                if (v.Camera == camera) return CenterOnScreen(v.Rt);
            return Vector2.zero;
        }

        MarkerView NewMarker()
        {
            var v = new MarkerView();
            v.Rt = Ui.Rect(markerLayer, "Marker");
            v.LabelBack = Ui.Image(v.Rt, "LabelBack", UiTheme.Panel(3), new Color(0f, 0f, 0f, 0.85f));
            v.Label = Ui.Text(v.LabelBack.rectTransform, "Label", "", 12, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft);
            v.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Fill(v.Label.rectTransform, 4f, 0f, 2f, 0f);
            Image ring = Ui.Image(v.Rt, "Ring", UiTheme.Circle, Color.black);
            Ui.Place(ring.rectTransform, -1f, -1f, 16f, 16f);
            v.Dot = Ui.Image(v.Rt, "Dot", UiTheme.Circle, Color.white, true);
            Ui.Place(v.Dot.rectTransform, 0f, 0f, 14f, 14f);
            v.Letter = Ui.Text(v.Dot.rectTransform, "Letter", "", 11, Color.black, TextAnchor.MiddleCenter, FontRole.Mono);
            v.Letter.fontStyle = FontStyle.Bold;
            v.Letter.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Fill(v.Letter.rectTransform);
            v.Tip = UTip.On(v.Dot.gameObject, "");
            markerViews.Add(v);
            return v;
        }

        void TickMap(bool texts)
        {
            // Camera icon colours follow the signals and the selection every frame (cheap: colour only).
            foreach (CamIconView v in mapCamIcons)
            {
                FeedSignal sig = op.SignalOf(v.Camera);
                bool sel = v.Camera == op.Selected;
                UiColor c = sel ? Palette.Selected : sig == FeedSignal.NoSignal ? Palette.Danger : sig == FeedSignal.Infrared ? Palette.Infrared : Palette.Text;
                Ui.Tint(v.Icon, UiTheme.C(c, sig == FeedSignal.NoSignal && !sel ? 0.8f : 1f));
                Ui.Tint(v.Ring, sel ? UiTheme.C(Palette.Selected, 0.35f) : new Color(0f, 0f, 0f, 0.75f));
                if (texts)
                {
                    AnchorSpec a = op.Anchors[v.Camera];
                    v.Tip.Text = VhsClock.CamTag(v.Camera) + "  " + a.Name + " (" + FloorText(a.Floor).ToLowerInvariant() + ", page " + op.Board.PageName(op.Board.PageOf(v.Camera)) + ")"
                        + (sig == FeedSignal.Infrared ? ", infrared" : sig == FeedSignal.NoSignal ? ", no signal" : "") + "\nclick to watch it";
                }
            }

            // Markers: re-laid out when the view-model rebuilt its list (5 per second); threats blink.
            List<MapMarker> ms = op.Markers;
            bool blink = UiMotion.Blink(Time.unscaledTime, 1.5f);
            if (ms != shownMarkers)
            {
                shownMarkers = ms;
                markerRects.Clear();
                while (markerViews.Count < ms.Count) NewMarker();
                for (int i = 0; i < markerViews.Count; i++)
                {
                    MarkerView v = markerViews[i];
                    bool on = i < ms.Count;
                    Ui.SetActive(v.Rt, on);
                    if (!on) continue;
                    MapMarker m = ms[i];
                    float x = m.U, y = m.V + (m.Kind == MarkerKind.Sensor ? 6f : 3f);
                    Ui.Place(v.Rt, x - 7f, y - 7f, 14f, 14f);
                    Ui.Set(v.Letter, Palette.MarkerLetter(m.Kind));
                    markerRects.Add(new UiRect(x - 8f, y - 8f, 16f, 16f));
                    bool label = m.Kind != MarkerKind.Sensor;
                    Ui.SetActive(v.LabelBack, label);
                    if (label)
                    {
                        // the director's armed traps ride on the hacker's marker (review L-8)
                        string note = m.Kind == MarkerKind.Hacker && op.DirectorView && Plugin.Instance.DirectorGuest != null
                            && Plugin.Instance.DirectorGuest.Board.State != null
                            ? DirectorBoard.MapTrapNote(Plugin.Instance.DirectorGuest.Board.State.Traps) : "";
                        Ui.Set(v.Label, note.Length > 0 ? m.Label + "  · " + note : m.Label);
                        Ui.Tint(v.Label, UiTheme.C(note.Length > 0 ? Palette.Caution : Palette.Text));
                        float lw = v.Label.preferredWidth + 8f;
                        Ui.Place(v.LabelBack.rectTransform, 16f, -1.5f, lw, MarkerLabelH);
                        markerRects.Add(new UiRect(x + 9f, y - 8.5f, lw, MarkerLabelH));
                    }
                    v.Tip.Text = m.Label;
                }
                PlaceAreaLabels();
            }
            for (int i = 0; i < ms.Count && i < markerViews.Count; i++)
            {
                MapMarker m = ms[i];
                Ui.Tint(markerViews[i].Dot, m.IsThreat && blink ? Color.white : UiTheme.C(Palette.Marker(m.Kind)));
            }
            if (!texts) return;
            int threats = 0;
            foreach (MapMarker m in ms) if (m.IsThreat) threats += m.Count;
            Ui.Set(legendThreats, threats == 0 ? "No threat in sight." : threats + " threat" + (threats == 1 ? "" : "s") + " on the map");
            Ui.Tint(legendThreats, UiTheme.C(threats == 0 ? Palette.Ok : Palette.Danger));
            Ui.SetActive(legendThreatIcon, threats > 0);
            legendThreats.rectTransform.anchoredPosition = new Vector2(threats > 0 ? 22f : 0f, legendThreats.rectTransform.anchoredPosition.y);
        }
    }
}
