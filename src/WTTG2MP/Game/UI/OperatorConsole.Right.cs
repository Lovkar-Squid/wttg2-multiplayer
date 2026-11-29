using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>The right panel: the hacker's status, the remote actions, the motion sensors and the event log.</summary>
    internal sealed partial class OperatorConsole
    {
        sealed class LightRow
        {
            public int Id;
            public RectTransform Rt;
            public Image Bulb;
            public Text Label;
            public UBadge State;
            public UButton Button;
        }

        sealed class LogRow
        {
            public RectTransform Rt;
            public Text Clock, Text;
        }

        /// <summary>The event log's time column (fits "10:59 PM" at the text floor).</summary>
        const float LogClockW = 62f;

        readonly List<LightRow> lightRows = new List<LightRow>();
        readonly List<LogRow> logRows = new List<LogRow>();
        RawImage logFade;
        int lightRowCount = -1;
        RectTransform rightRoot, actionsRoot, afterLights;
        Text hackerName, hackerStatus, offWarning, sensorsText, footer;
        UBadge hackedBadge, powerBadge, doorBadge;
        UButton lockButton, closeButton, cutButton, breakerButton, knockButton, pingButton;
        InputField pingField;
        RectTransform logContent;
        ScrollRect logScroll;
        int logShownCount = -1;
        string logShownLast;
        float logShownScale;
        readonly StringBuilder sb = new StringBuilder(4096);

        /// <summary>Where the light switches start in the right panel (below the hacker block and the actions header).</summary>
        const float ActionsTop = 152f;

        float RightW { get { return layout.Right.W - 2 * PanelPad; } }

        void BuildRight()
        {
            rightRoot = Ui.Glass(mainLayer, "RightPanel");
            Ui.Place(rightRoot, layout.Right);
            float w = RightW, x = PanelPad;

            // The header's rule stops short of the hacker's name, which sits right-aligned in its own room.
            Ui.Header(rightRoot, "Hacker", x, 12f, w - 136f, UiIcon.Person);
            hackerName = Ui.Text(rightRoot, "Name", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight);
            hackerName.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(hackerName.rectTransform, x + w - 128f, 12f, 128f, 20f);
            hackerStatus = Ui.Text(rightRoot, "Status", "", 14, UiTheme.C(Palette.Text), TextAnchor.UpperLeft);
            Ui.Place(hackerStatus.rectTransform, x, 36f, w, 38f);
            powerBadge = new UBadge(rightRoot, "POWER ON", Palette.Ok, x, 80f, 92f, 18f);
            doorBadge = new UBadge(rightRoot, "DOOR", Palette.Accent, x + 98f, 80f, 150f, 18f);
            hackedBadge = new UBadge(rightRoot, "BEING HACKED", Palette.Danger, x + 254f, 80f, w - 254f, 18f);

            Text actionsHeader = Ui.Header(rightRoot, "Remote actions", x, 110f, w, UiIcon.Gear);
            offWarning = Ui.Text(rightRoot, "Off", "The host turned remote actions off.", 12, UiTheme.C(Palette.Warn));
            Ui.Place(offWarning.rectTransform, x, 132f, w, 18f);
            actionsRoot = Ui.Place(Ui.Rect(rightRoot, "Lights"), x, ActionsTop, w, 10f);
            afterLights = Ui.Place(Ui.Rect(rightRoot, "Actions"), x, ActionsTop + 10f, w, 10f);

            float bw = (w - 8f) / 3f;
            lockButton = Ui.Button(afterLights, "Lock main door", () => Act(lockAction, 0), UiIcon.Lock).At(0f, 0f, w - 108f, 26f);
            closeButton = Ui.Button(afterLights, "Close it", () => Act(RemoteAction.CloseMainDoor, 0), UiIcon.Door).At(w - 104f, 0f, 104f, 26f);
            cutButton = Ui.Button(afterLights, "Cut power", () => Act(RemoteAction.BreakerOff, 0), UiIcon.Power, Palette.ButtonDanger).At(0f, 32f, bw, 26f);
            breakerButton = Ui.Button(afterLights, "Breaker on", () => Act(RemoteAction.BreakerOn, 0), UiIcon.Power).At(bw + 4f, 32f, bw, 26f);
            knockButton = Ui.Button(afterLights, "Knock", () => Act(RemoteAction.FakeKnock, 0), UiIcon.Knock).At(2 * (bw + 4f), 32f, bw, 26f);
            cutButton.Tip("A real blackout in the hacker's world (60 s cooldown)");
            knockButton.Tip("Three loud bangs on the apartment's main door (20 s cooldown)");
            pingField = Ui.Input(afterLights, "Ping", pingText, 80, false, "message for the hacker");
            Ui.Place((RectTransform)pingField.transform, 0f, 64f, w - 90f, 26f);
            pingField.onValueChanged.AddListener(s => pingText = s);
            pingField.onEndEdit.AddListener(s => UiRoot.Unfocus());
            pingButton = Ui.Button(afterLights, "Ping", () => Act(RemoteAction.PingHacker, 0), UiIcon.Bell).At(w - 86f, 64f, 86f, 26f);
            pingButton.Tip("A blinking warning with this text on the hacker's screen (5 s cooldown)");

            Ui.Header(afterLights, "Motion sensors", 0f, 102f, w, UiIcon.Sensor);
            sensorsText = Ui.Text(afterLights, "Sensors", "", 12, UiTheme.C(Palette.Text), TextAnchor.UpperLeft);
            Ui.Place(sensorsText.rectTransform, 0f, 124f, w, 34f);
            Ui.Header(afterLights, "Event log", 0f, 162f, w, UiIcon.Clock);
            logContent = Ui.Scroll(afterLights, "Log", out logScroll);
            // A short fade at the bottom edge: the half line the scroll view cuts reads as "more below", not as a bug.
            logFade = Ui.Raw(afterLights, "LogFade", UiTheme.Shine, UiTheme.C(Palette.Glass, 0.95f));
            logFade.uvRect = new Rect(0f, 1f, 1f, -1f); // the shine upside down: clear at the top, the panel colour at the bottom
            // The console's one key-hint row, on the glass where it stays readable (the strip's copy on the raw picture is gone).
            footer = Ui.Text(rightRoot, "Footer", (op.Anomalies.On ? "1-9 cam  PgUp/Dn  M map/PC  R report  Tab ref  " : op.DirectorView ? "1-9 cam  PgUp/Dn  M map/PC  Q-P card  Bksp trap  A auto  " : "1-9 cameras   PgUp/PgDn pages   M map/PC   ") + Plugin.Instance.Cfg.MenuKey.Value + " menu", 11, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleCenter, FontRole.Mono);
            footer.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(footer.rectTransform, x, layout.Right.H - 26f, w, 18f);
            if (!op.DirectorView) return;
            // mode B: the deck takes the remote actions' place (the director never helps the hacker); sensors and the log below it
            Ui.SetActive((RectTransform)actionsHeader.transform.parent, false);
            Ui.SetActive(offWarning, false);
            Ui.SetActive(actionsRoot, false);
            foreach (UButton bt in new[] { lockButton, closeButton, cutButton, breakerButton, knockButton, pingButton }) Ui.SetActive(bt.Rt, false);
            Ui.SetActive((RectTransform)pingField.transform, false);
            deckBottom = BuildDeck(x, 110f, w);
            PlaceLowerForDirector();
        }

        /// <summary>Mode B: the sensors header right below the deck, the log down to the footer.</summary>
        void PlaceLowerForDirector()
        {
            float w = RightW;
            float top = deckBottom + 4f - 102f; // the sensors header sits at 102 inside the actions block
            Ui.Place(afterLights, PanelPad, top, w, layout.Right.H - top - 34f);
            // whole one-line entries (16 px and a 3 px gap) and 6 px of the next under a short fade: the short log above the
            // footer no longer ends in half a line (review L-9)
            float room = afterLights.sizeDelta.y - 186f;
            float logH = Mathf.Max(1f, Mathf.Floor((room - 3f) / 19f)) * 19f + 3f;
            Ui.Place((RectTransform)logScroll.transform, 0f, 186f, w, logH);
            Ui.Place(logFade.rectTransform, 0f, 186f + logH - 8f, w, 8f);
            lightRowCount = op.LightOrder.Count;
        }

        RemoteAction lockAction = RemoteAction.LockMainDoor;

        void Act(RemoteAction a, int light)
        {
            op.Request(session, a, light, a == RemoteAction.PingHacker ? pingText : null);
        }

        /// <summary>One row per light switch (built when the switch labels are known), then the other actions below.</summary>
        void BuildLightRows()
        {
            foreach (LightRow r in lightRows) Object.Destroy(r.Rt.gameObject);
            lightRows.Clear();
            float w = RightW, y = 0f;
            foreach (int id in op.LightOrder)
            {
                int light = id;
                var r = new LightRow { Id = id };
                r.Rt = Ui.Place(Ui.Rect(actionsRoot, "Light" + id), 0f, y, w, 26f);
                Image back = Ui.Image(r.Rt, "Back", UiTheme.Panel(4), UiTheme.C(Palette.GlassLight, 0.5f));
                Ui.Fill(back.rectTransform);
                r.Bulb = Ui.Icon(r.Rt, UiIcon.Bulb, UiTheme.C(Palette.TextFaint));
                Ui.Place(r.Bulb.rectTransform, 6f, 4f, 18f, 18f);
                // One line per switch: long names ("Main room, by the balcony door (2)") shrink a little instead of wrapping.
                r.Label = Ui.Text(r.Rt, "Label", op.LabelOf(id), 13, UiTheme.C(Palette.Text));
                r.Label.horizontalOverflow = HorizontalWrapMode.Wrap;
                r.Label.resizeTextForBestFit = true;
                r.Label.resizeTextMinSize = TextSize.Min;
                r.Label.resizeTextMaxSize = 13;
                Ui.Place(r.Label.rectTransform, 30f, 3f, w - 30f - 98f - 4f, 20f);
                r.State = new UBadge(r.Rt, "OFF", Palette.TextFaint, w - 98f, 5f, 32f, 16f);
                r.Button = Ui.Button(r.Rt, "On", () => Act(RemoteAction.ToggleLight, light), null, null, 12).At(w - 62f, 2f, 60f, 22f);
                lightRows.Add(r);
                y += 30f;
            }
            actionsRoot.sizeDelta = new Vector2(w, y);
            float top = ActionsTop + y + 4f;
            Ui.Place(afterLights, PanelPad, top, w, layout.Right.H - top - 34f);
            float logH = Mathf.Max(60f, afterLights.sizeDelta.y - 186f);
            Ui.Place((RectTransform)logScroll.transform, 0f, 186f, w, logH);
            Ui.Place(logFade.rectTransform, 0f, 186f + logH - 16f, w, 16f);
            lightRowCount = op.LightOrder.Count;
        }

        void TickRight(bool texts)
        {
            if (lightRowCount != op.LightOrder.Count)
            {
                if (op.DirectorView) PlaceLowerForDirector();
                else BuildLightRows();
            }
            if (!texts) return;
            OperatorState hs = op.HostState;
            WorldState world = op.HostWorld;

            Ui.Set(hackerName, session.PeerName ?? "");
            if (op.HostAvatar != null)
                Ui.Set(hackerStatus, Rooms.Name(op.HostAvatar.Location) + "\n" + Rooms.StateName(op.HostAvatar.PlayerState) + (op.HostAvatar.FlashlightOn ? ", flashlight on" : ""));
            else
                Ui.Set(hackerStatus, "no news from the hacker yet");
            hackedBadge.SetActive(hs != null && hs.BeingHacked);
            DoorState md = default(DoorState);
            bool haveDoor = world != null && world.Doors.TryGetValue(RequestValidator.MainDoor, out md);
            if (world != null)
            {
                powerBadge.SetActive(true);
                powerBadge.Set(world.PowerOn ? "POWER ON" : "POWER OFF", world.PowerOn ? Palette.Ok : Palette.Danger);
                doorBadge.SetActive(haveDoor);
                if (haveDoor) doorBadge.Set("DOOR " + (md.Open ? "OPEN" : "CLOSED") + (md.Locked ? " · LOCKED" : ""), md.Open ? Palette.Warn : md.Locked ? Palette.Ok : Palette.Accent);
            }
            else
            {
                powerBadge.SetActive(false);
                doorBadge.SetActive(false);
            }

            bool allowed = hs == null || hs.RemoteActionsEnabled;
            Ui.SetActive(offWarning, !allowed && !op.DirectorView);
            bool can = allowed && op.Connected && world != null && !op.GuardDownView; // the guard down only watches (M6)
            foreach (LightRow r in lightRows)
            {
                bool on;
                bool known = world != null && world.Lights.TryGetValue(r.Id, out on);
                on = known && world.Lights[r.Id];
                Ui.Set(r.Label, op.LabelOf(r.Id));
                Ui.Tint(r.Bulb, UiTheme.C(on ? Palette.Caution : Palette.TextFaint));
                r.State.SetActive(known);
                r.State.Set(on ? "ON" : "OFF", on ? Palette.Caution : Palette.TextFaint);
                Btn(r.Button, on ? "Off" : "On", can && known && world.PowerOn, RemoteAction.ToggleLight);
            }
            if (haveDoor && md.Locked)
            {
                lockAction = RemoteAction.UnlockMainDoor;
                lockButton.SetIcon(UiIcon.Unlock);
                Btn(lockButton, "Unlock main door", can && !md.Open, RemoteAction.UnlockMainDoor);
            }
            else
            {
                lockAction = RemoteAction.LockMainDoor;
                lockButton.SetIcon(UiIcon.Lock);
                Btn(lockButton, "Lock main door", can && haveDoor && !md.Open, RemoteAction.LockMainDoor);
            }
            Btn(closeButton, "Close it", can && haveDoor && md.Open, RemoteAction.CloseMainDoor);
            Btn(cutButton, "Cut power", can && world.PowerOn, RemoteAction.BreakerOff);
            Btn(breakerButton, "Breaker on", can && !world.PowerOn, RemoteAction.BreakerOn);
            Btn(knockButton, "Knock", can, RemoteAction.FakeKnock);
            Btn(pingButton, "Ping", can, RemoteAction.PingHacker);

            if (hs == null || hs.Sensors.Count == 0) Ui.Set(sensorsText, "none placed");
            else
            {
                sb.Length = 0;
                for (int i = 0; i < hs.Sensors.Count; i++)
                {
                    if (i > 0) sb.Append(i % 2 == 0 ? "\n" : "     ");
                    sb.Append("S").Append(i + 1).Append("  ").Append(Rooms.Name(hs.Sensors[i].Location));
                }
                Ui.Set(sensorsText, sb.ToString());
            }
            Log();
        }

        void Btn(UButton b, string text, bool enabled, RemoteAction a)
        {
            bool waiting = op.Tracker.IsOpen(a);
            b.Interactable = enabled && !waiting;
            b.SetText(waiting ? "…" : text);
        }

        /// <summary>
        /// The event log, newest first, one row per entry: the time in its own column and the text wrapping beside it (a
        /// hanging indent, so a continuation line never looks like an entry without a time). Rebuilt only when a line was added.
        /// </summary>
        void Log()
        {
            List<OperatorGuest.LogLine> lines = op.Log;
            string last = lines.Count > 0 ? lines[lines.Count - 1].Text : null;
            // Also re-measured when the canvas scale changes: a 16:9 window keeps its 1600x900 canvas (no rebuild), but text
            // is set at the new pixel size and a line that just fitted at 720p can wrap at 1080p.
            float scale = UiRoot.Get().Scale;
            if (lines.Count == logShownCount && last == logShownLast && scale == logShownScale) return;
            logShownCount = lines.Count;
            logShownLast = last;
            logShownScale = scale;
            float w = RightW - 6f, y = 0f;
            while (logRows.Count < lines.Count) logRows.Add(NewLogRow());
            for (int k = 0; k < logRows.Count; k++)
            {
                LogRow row = logRows[k];
                bool on = k < lines.Count;
                Ui.SetActive(row.Rt, on);
                if (!on) continue;
                OperatorGuest.LogLine l = lines[lines.Count - 1 - k];
                Ui.Set(row.Clock, l.Clock);
                Ui.Set(row.Text, l.Alert ? "▲ " + l.Text : l.Text);
                Ui.Tint(row.Text, UiTheme.C(l.Alert ? Palette.Danger : Palette.Text));
                Ui.Place(row.Text.rectTransform, LogClockW, 0f, w - LogClockW, 16f);
                float h = Mathf.Max(16f, row.Text.preferredHeight);
                Ui.Place(row.Rt, 0f, y, w, h);
                Ui.Place(row.Text.rectTransform, LogClockW, 0f, w - LogClockW, h);
                y += h + 3f;
            }
            logContent.sizeDelta = new Vector2(logContent.sizeDelta.x, Mathf.Max(y + 6f, 20f));
        }

        LogRow NewLogRow()
        {
            var r = new LogRow { Rt = Ui.Rect(logContent, "Entry") };
            r.Clock = Ui.Text(r.Rt, "Clock", "", 12, UiTheme.C(Palette.TextFaint), TextAnchor.UpperLeft);
            r.Clock.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(r.Clock.rectTransform, 0f, 0f, LogClockW - 4f, 16f);
            r.Text = Ui.Text(r.Rt, "Text", "", 12, UiTheme.C(Palette.Text), TextAnchor.UpperLeft);
            return r;
        }
    }
}
