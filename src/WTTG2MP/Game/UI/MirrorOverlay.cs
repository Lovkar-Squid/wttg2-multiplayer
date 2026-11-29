using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// Debug overlay for the mirror (F9 by default): what the host sends or the guest applies, pending parts, the
    /// kill-switch counters and errors. Read-only; nothing here changes the game.
    /// </summary>
    internal sealed class MirrorOverlay
    {
        readonly Plugin plugin;
        readonly StringBuilder sb = new StringBuilder(512);
        float nextText;
        RectTransform layer;
        Text text;

        public bool Visible;

        public MirrorOverlay(Plugin plugin)
        {
            this.plugin = plugin;
        }

        public void Update()
        {
            if (Input.GetKeyDown(plugin.Cfg.MirrorOverlayKey.Value)) Visible = !Visible;
        }

        public void Tick()
        {
            bool show = Visible && GameBridge.Phase == GamePhase.Live;
            if (!show)
            {
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (layer == null)
            {
                layer = UiRoot.Get().Layer("Debug", 40);
                RectTransform box = Ui.Glass(layer, "Mirror", 6, false, Palette.GlassDeep);
                Ui.Place(box, 12f, 56f, 620f, 236f);
                text = Ui.Text(box, "Text", "", 12, UiTheme.C(Palette.Ok), TextAnchor.UpperLeft, FontRole.Mono);
                Ui.Fill(text.rectTransform, 10f, 8f, 10f, 8f);
            }
            if (!layer.gameObject.activeSelf) layer.gameObject.SetActive(true);
            if (Time.realtimeSinceStartup >= nextText)
            {
                nextText = Time.realtimeSinceStartup + 0.25f;
                Ui.Set(text, BuildText());
            }
        }

        string BuildText()
        {
            sb.Length = 0;
            MpSession s = plugin.Session;
            sb.Append("Mirror (").Append(plugin.Cfg.MirrorOverlayKey.Value).Append(")  role ").Append(s.Role);
            if (s.Role == Role.Host)
            {
                HostWorldSync h = plugin.HostSync;
                sb.Append(h.Sending ? "  sending" : "  not sending (guest not in a live world)").Append('\n');
                sb.Append("host world: ").Append(h.Current.Summary()).Append('\n');
                sb.Append("snapshots sent ").Append(h.Sender.SnapshotsSent).Append(", deltas sent ").Append(h.Sender.DeltasSent)
                  .Append(", objects ").Append(h.Objects.Doors.Count).Append(" doors / ").Append(h.Objects.Lights.Count).Append(" switches\n");
            }
            else
            {
                GuestMirror g = plugin.GuestMirror;
                sb.Append(g.MirrorWorld ? "  mirror world" : "  (not a mirror world)").Append('\n');
                sb.Append("host:  ").Append(g.Mirror.HasSnapshot ? g.Mirror.Target.Summary() : "no snapshot yet").Append('\n');
                sb.Append("local: ").Append(g.Actual.Summary()).Append('\n');
                sb.Append("pending ").Append(g.Mirror.Pending.Count).Append(", snapshots ").Append(g.Mirror.SnapshotsReceived)
                  .Append(", deltas ").Append(g.Mirror.DeltasReceived).Append(", actions ").Append(g.ActionsDone)
                  .Append(", errors ").Append(g.ActionErrors).Append(", enemy corrections ").Append(g.EnemyCorrections).Append('\n');
                sb.Append("last: ").Append(string.Join(", ", new List<string>(g.RecentActions).ToArray())).Append('\n');
            }
            sb.Append("kill-switch skipped ").Append(GuestSchedulers.TotalBlocked).Append(" calls");
            foreach (KeyValuePair<string, int> kv in GuestSchedulers.Blocked) sb.Append(", ").Append(kv.Key).Append(' ').Append(kv.Value);
            sb.Append("\nexceptions in this process: ").Append(Dev.LogWatch.Exceptions);
            sb.Append("\nui: ").Append(UiTheme.FontSummary);
            return sb.ToString();
        }
    }
}
