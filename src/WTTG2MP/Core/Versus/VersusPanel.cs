using System;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Versus
{
    /// <summary>What the rival panel is built from (the rival's last VersusState, the link, this side's own traps and result).</summary>
    public struct VersusPanelInput
    {
        public string RivalName;
        /// <summary>A VersusState of the rival has arrived.</summary>
        public bool HasState;
        public VersusLife Life;
        public int Keys;
        /// <summary>The rival's game clock ("1:12 AM").</summary>
        public string Clock;
        /// <summary>Race seconds until a knocked-out rival is back.</summary>
        public double KnockoutLeft;
        public bool Connected;
        public int RttMs;
        /// <summary>Seconds left of the rival's resume window while the link is lost (&lt; 0: none).</summary>
        public double ResumeLeft;
        /// <summary>The rival is gone for good.</summary>
        public bool Gone;
        /// <summary>This player's own armed traps against the rival (own information, never the rival's).</summary>
        public int OwnTraps;
        public VersusVerdict Verdict;
    }

    /// <summary>The panel's lines (top right; F7 hides it).</summary>
    public sealed class VersusPanelView
    {
        public string Title = "";
        public string Link = "";
        public string Keys = "";
        public string Clock = "";
        public string State = "";
        /// <summary>The line under the panel ("1 trap armed"); empty when none.</summary>
        public string Own = "";
        /// <summary>The race's result once decided ("YOU WIN"); empty before.</summary>
        public string Result = "";
        /// <summary>Draw the state line in the alert colour (link lost, rival knocked out or out of the race).</summary>
        public bool Alert;
    }

    /// <summary>
    /// The rival panel's view-model (owner answer Q6 b, 10 Nov 2026: progress only). It shows the rival's name and link, keys found,
    /// game clock and alive / knocked out / finished / out / dead / left, nothing of the rival's room, PC, network, threats, coins
    /// or traps (VersusState does not carry them). No Unity.
    /// </summary>
    public static class VersusPanel
    {
        public static VersusPanelView Build(VersusPanelInput p)
        {
            var v = new VersusPanelView();
            v.Title = string.IsNullOrEmpty(p.RivalName) ? "Rival" : p.RivalName;
            if (p.Gone) v.Link = "left the race";
            else if (p.Connected) v.Link = "connected" + (p.RttMs > 0 ? " · " + p.RttMs + " ms" : "");
            else if (p.ResumeLeft >= 0) v.Link = "connection lost - " + DirectorText.Clock(p.ResumeLeft) + " left to come back";
            else v.Link = "connection lost";

            if (!p.HasState)
            {
                v.Keys = "Keys -/" + State.PcState.TotalKeys;
                v.Clock = "Clock -";
                v.State = p.Gone ? VersusNames.Life(VersusLife.Left) : VersusNames.Life(VersusLife.Waiting);
            }
            else
            {
                v.Keys = "Keys " + Math.Max(0, Math.Min(State.PcState.TotalKeys, p.Keys)) + "/" + State.PcState.TotalKeys;
                v.Clock = "Clock " + (string.IsNullOrEmpty(p.Clock) ? "-" : p.Clock);
                VersusLife life = p.Gone ? VersusLife.Left : p.Life;
                v.State = life == VersusLife.KnockedOut
                    ? "knocked out - back in " + DirectorText.Clock(Math.Max(0, p.KnockoutLeft))
                    : VersusNames.Life(life);
            }
            v.Alert = p.Gone || !p.Connected || p.HasState && (p.Life == VersusLife.KnockedOut || p.Life == VersusLife.Dead
                || p.Life == VersusLife.TimedOut || p.Life == VersusLife.Left);
            if (p.OwnTraps > 0) v.Own = p.OwnTraps + (p.OwnTraps == 1 ? " trap armed" : " traps armed");
            v.Result = VersusNames.Verdict(p.Verdict);
            return v;
        }
    }
}
