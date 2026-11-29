using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Modes.Versus;
using VersusSide = WTTG2MP.Game.Modes.Versus.VersusSide;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "versus-link" (mode D, step 4: what the attack smoke did not cover), two instances, "Knocked out": a trap armed on the guest's
    /// world survives a lost link (the host's attacks are refused while the rival is offline, the coins are settled once, the trap and its
    /// cancel work after the resume); an attack on a knocked-out world is refused by that world's engine and costs nothing; the doll maker
    /// card is played once his site was visited; the guest leaves for good and the race ends without a result on both screens.
    /// The host drives like in the attack smoke (<c>smoke:vs:</c> commands, <c>VsX</c> on either side).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        IEnumerator VersusLinkHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            plugin.VersusDeathOverride = VersusDeath.KnockedOut;
            plugin.VersusThreatOverride = 0; // the game's own threat timers stand: every threat in this smoke is an attack
            VersusSide.SmokeRaceSeed = CueSeed();
            VersusSide.SmokeCueSeed = VersusSide.SmokeRaceSeed;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            w = Wait(() => s.Host.Versus != null && s.Host.Versus.Death == VersusDeath.KnockedOut, 10f, r => { });
            while (w.MoveNext()) yield return null;
            report.Add("hosting_versus_knocked_out", ok && s.Versus && s.Host.Versus != null && s.Host.Versus.Death == VersusDeath.KnockedOut, s.StatusText);
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            IEnumerator race = VersusHostRace(1);
            while (race.MoveNext()) yield return null;
            if (!vs.GoSeen) yield break;
            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;

            string r0 = null;
            Dictionary<string, string> vl = null;
            IEnumerator q;

            // ---- a trap on the guest's world, then the link is lost
            q = VsOn(true, "coins:500", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:grace", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:loc:clear", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(true, "play:Virus:AtPc", x => r0 = x);
            while (q.MoveNext()) yield return null;
            string armed = r0;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = VsOn(false, "vl", x => vl = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add("trap_armed_on_the_guest_world", armed != null && armed.StartsWith("Armed|", StringComparison.Ordinal) && armed.EndsWith("500->480", StringComparison.Ordinal) && VsInt(vl, "traps") == 1,
                armed + "; guest engine traps " + VsInt(vl, "traps"));

            s.SendChat("smoke:vs:loss");
            w = Wait(() => !s.PeerConnected, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string refusal = vs.AttackRefusal();
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            string panelLost = vs.Hud.PanelText;
            q = VsX("play:Knock:Now", x => r0 = x);
            while (q.MoveNext()) yield return null;
            string offlinePlay = r0;
            report.Add("offline_refuses_attacks_and_costs_nothing", ok && refusal == "the rival is offline" && offlinePlay != null && offlinePlay.StartsWith("notsent|", StringComparison.Ordinal) && Coins1() == "480",
                "link lost seen " + ok + ", refusal '" + refusal + "', play " + offlinePlay + ", coins " + Coins1());
            report.Add("host_panel_says_the_link_is_lost", panelLost != null && panelLost.IndexOf("lost", StringComparison.OrdinalIgnoreCase) >= 0, panelLost);
            report.Add("host_world_runs_on_while_offline", GameBridge.Phase == GamePhase.Live && Time.timeScale == 1f && !vs.Decided, "phase " + GameBridge.Phase + ", time scale " + Time.timeScale + ", decided " + vs.Decided);
            w = Wait(() => s.PeerConnected, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string lossAck = null;
            float end = Time.realtimeSinceStartup + 40f;
            while (Time.realtimeSinceStartup < end && lossAck == null)
            {
                while (inbox.Count > 0)
                {
                    string l = inbox.Dequeue();
                    if (l.StartsWith("smoke:vsack:loss:", StringComparison.Ordinal)) lossAck = l.Substring("smoke:vsack:loss:".Length);
                }
                yield return null;
            }
            report.Add("link_resumed", ok && lossAck != null && lossAck.Contains("resumed=True"), "host side " + ok + ", guest said " + lossAck);
            d = Delay(3f); // the states after the resume
            while (d.MoveNext()) yield return null;
            q = VsOn(false, "vl", x => vl = VsMap(x));
            while (q.MoveNext()) yield return null;
            Dictionary<string, string> hl = null;
            q = VsOn(true, "vl", x => hl = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add("trap_and_coins_survive_the_resume", VsInt(vl, "traps") == 1 && VsInt(hl, "board") == 1 && hl["coins"] == "480" && vl["refusal"] == "" && hl["refusal"] == "",
                "guest engine traps " + vl["traps"] + ", host's board traps " + hl["board"] + ", host coins " + hl["coins"] + " (paid once), refusals '" + hl["refusal"] + "'/'" + vl["refusal"] + "'");
            q = VsOn(true, "f5", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(true, "click:cancel0", x => r0 = x);
            while (q.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = VsOn(false, "vl", x => vl = VsMap(x));
            while (q.MoveNext()) yield return null;
            q = VsOn(true, "vl", x => hl = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add("cancel_after_the_resume_refunds_all", r0 == "True" && VsInt(vl, "traps") == 0 && hl["coins"] == "500", "click " + r0 + ", guest traps " + vl["traps"] + ", host coins " + hl["coins"]);
            q = VsOn(true, "f5", x => r0 = x);
            while (q.MoveNext()) yield return null;

            // ---- an attack on a knocked-out world is refused by that world and costs nothing
            string kod = null;
            IEnumerator a = VsAsk("kodie", 30f, x => kod = x);
            while (a.MoveNext()) yield return null;
            report.Fact("guest_death_in_a_threat", kod);
            w = Wait(() => vs.Rival != null && vs.Rival.Life == VersusLife.KnockedOut, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_sees_the_rival_knocked_out", ok && !vs.Decided, vs.Hud.PanelText);
            q = VsOn(true, "play:Knock:Now", x => r0 = x);
            while (q.MoveNext()) yield return null;
            report.Add("attack_on_a_knocked_out_world_refused_free", r0 != null && r0.StartsWith("Refused|KnockedOut", StringComparison.Ordinal) && VsSameCoins(r0), r0);
            string back = null;
            a = VsAsk("wait:back", 240f, x => back = x);
            while (a.MoveNext()) yield return null;
            report.Add("guest_back_after_knockout", back != null && back.Contains("life=") && back.Contains("phase=Live"), back == null ? "no answer" : "back");
            report.Add("race_not_decided_by_the_knockout", !vs.Decided, vs.Decided ? vs.Result.Cause : "running");

            // ---- the doll maker card, played once the guest visited his site (the page's event is faked by its flag)
            q = VsOn(true, "coins:500", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:grace", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:respite", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:cooldowns", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(true, "play:Wake:Now", x => r0 = x);
            while (q.MoveNext()) yield return null;
            string wake = r0;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            // the wake made the game's threatsActivated copy the data's flag over the field: the page's event is run after it
            q = VsOn(false, "dollrelease", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:respite", x => r0 = x);
            while (q.MoveNext()) yield return null;
            q = VsOn(false, "vc:sitpc", x => r0 = x); // he comes to the PC: the guest sits there
            while (q.MoveNext()) yield return null;
            q = VsOn(true, "play:DollMaker:Now", x => r0 = x);
            while (q.MoveNext()) yield return null;
            string doll = r0;
            string came = null;
            q = VsOn(false, "dollcame:20", x => came = x);
            while (q.MoveNext()) yield return null;
            report.Add("doll_maker_card_played", wake != null && wake.StartsWith("Sent|", StringComparison.Ordinal) && doll != null && doll.StartsWith("Sent|", StringComparison.Ordinal) && doll.EndsWith("460->380", StringComparison.Ordinal) && came != null && came.StartsWith("True", StringComparison.Ordinal),
                "wake " + wake + "; doll maker " + doll + "; the guest's world: " + came);

            // ---- the guest leaves for good: no result, on both screens
            s.SendChat("smoke:vs:leave");
            w = Wait(() => vs.Decided, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            VersusSummary sum = vs.Result;
            report.Add("gone_for_good_is_no_result", ok && sum != null && sum.Outcome == VersusOutcome.NoResult && sum.Cause.Contains("left the race"), sum != null ? sum.Outcome + ": " + sum.Cause : "no result");
            report.Add("no_result_card_keeps_the_hosts_own_attack_numbers", sum != null && sum.Host.AttacksSent >= 2 && sum.Host.CoinsSpent >= 120,
                sum != null ? "sent " + sum.Host.AttacksSent + ", coins spent " + sum.Host.CoinsSpent + "/" + sum.Host.CoinsRefunded : "no result");
            report.Add("host_world_plays_on_after_no_result", GameBridge.Phase == GamePhase.Live && Time.timeScale == 1f && vs.Hud.EndVisible, "phase " + GameBridge.Phase + ", time scale " + Time.timeScale + ", card " + vs.Hud.EndVisible);
            report.Add("engine_stopped_at_no_result", vs.Engine.Run == null || vs.Engine.Run.Ended, vs.Engine.Run == null ? "dropped" : "ended " + vs.Engine.Run.Ended);
            report.Fact("end_card_host", (vs.Hud.EndText ?? "").Replace('\n', '/'));
            IEnumerator shot = Screenshot(0, 0, "smoke-versus-link-noresult-host.png");
            while (shot.MoveNext()) yield return null;
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
        }

        /// <summary>Guest side of the link smoke: drop the link and wait for the resume.</summary>
        IEnumerator VsGuestLoss(Action<string> done)
        {
            MpSession s = plugin.Session;
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            s.SimulateLoss("smoke: versus link loss");
            IEnumerator w = Wait(() => !s.PeerConnected, 5f, r => { });
            while (w.MoveNext()) yield return null;
            w = Wait(() => s.PeerConnected, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            bool resumed = ok && s.Guest != null && s.Guest.Welcome != null && s.Guest.Welcome.Resumed;
            report.Add("guest_resumed_in_the_race", resumed && plugin.Versus.Life == VersusLife.Playing, "resumed " + resumed + " after " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s, life " + plugin.Versus.Life);
            done("resumed=" + resumed + ";gap=" + (Time.realtimeSinceStartup - t0).ToString("0.0", CultureInfo.InvariantCulture));
        }

        /// <summary>Guest side: leaves the session for good and checks its own card.</summary>
        IEnumerator VsGuestLeave()
        {
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            bool ok = false;
            s.Stop("smoke: leaving the race");
            IEnumerator w = Wait(() => vs.Decided, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            IEnumerator dl = Delay(1f);
            while (dl.MoveNext()) yield return null;
            VersusSummary sum = vs.Result;
            report.Add("guest_no_result_after_leaving", ok && sum != null && sum.Outcome == VersusOutcome.NoResult, sum != null ? sum.Outcome + ": " + sum.Cause : "no result");
            report.Add("guest_world_plays_on_after_leaving", GameBridge.Phase == GamePhase.Live && Time.timeScale == 1f, "phase " + GameBridge.Phase + ", time scale " + Time.timeScale);
        }

        /// <summary>Link smoke facts of this side: the engine's armed traps, the deck's, the coins, why this side could not attack.</summary>
        string VsLinkFacts()
        {
            VersusSide vs = plugin.Versus;
            int traps = 0;
            if (vs.Engine.Run != null) foreach (DirectorTrap t in vs.Engine.Run.Traps) if (t.IsTrap) traps++;
            DirectorStateMsg st = vs.Deck.Board.State;
            return "traps=" + traps + ";board=" + (st != null ? st.Traps.Count : -1) + ";coins=" + Coins1() + ";refusal=" + (vs.AttackRefusal() ?? "");
        }

        /// <summary>The doll maker's visit began (the mutex) or the game's patch deferred it until the hacker sits at the PC.</summary>
        IEnumerator VsDollCame(float seconds, Action<string> done)
        {
            bool ok = false;
            IEnumerator w = Wait(() => EnemyManager.State == ENEMY_STATE.DOLL_MAKER || Patches.Threats.DollMakerPatches.Deferred > 0, seconds, r => ok = r);
            while (w.MoveNext()) yield return null;
            done(ok + ": mutex " + EnemyManager.State + ", deferred for the PC " + Patches.Threats.DollMakerPatches.Deferred + "x (" + StateManager.PlayerState + ")");
        }

        /// <summary>The end card's text (rows joined by '/'): keys, race time, game time and coins hold a number in both columns.</summary>
        static bool VsCardColumnsFilled(string flat)
        {
            if (string.IsNullOrEmpty(flat)) return false;
            int rows = 0;
            foreach (string seg in flat.Split('/'))
                foreach (string prefix in new[] { "Keys found: ", "Race time: ", "Game time: ", "Coins: " })
                    if (seg.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        rows++;
                        foreach (string v in seg.Substring(prefix.Length).Split('|')) if (v.Trim() == "-") return false;
                    }
            return rows == 4;
        }

        void VsDollRelease()
        {
            EnemyManager.DollMakerManager.ReleaseTheDollMaker(); // what the doll maker's page event does
        }
    }
}
