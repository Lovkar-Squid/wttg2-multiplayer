using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Modes.Versus;
using VersusSide = WTTG2MP.Game.Modes.Versus.VersusSide;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "versus" part 1 (plan M8 + M9 step 2; two instances, TCP loopback, both with -mp-mode=versus, the host with -mp-nosave and
    /// -mp-versus-knockout=20): the race without attacks. The guest's world is no mirror; the same web on both sides (run id and site
    /// flags); the start hold and the 3-2-1 countdown, both released together; the rival panel (a key found on one side shows on the
    /// other); the pause both ways (the game's pause events, the menu hidden, the race clocks stand, only the pauser resumes); a death
    /// under "Death loses" (the rival wins, the end card on both); a second race under "Knocked out": a death during a hitman visit, the
    /// out-time card, the world reloaded from its copy with the penalty and no threat left over, then the host's ending wins; both saves
    /// untouched. The host drives: "smoke:vs:&lt;command&gt;" to the guest, "smoke:vsack:&lt;command&gt;:&lt;detail&gt;" back.
    /// Screenshots BepInEx/wttg2mp/smoke-versus-*.png.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator VersusHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            plugin.VersusDeathOverride = VersusDeath.DeathLoses;
            GameBridge.SaveFileState save0 = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            w = Wait(() => s.Host.Versus != null && s.Host.Versus.Death == VersusDeath.DeathLoses, 10f, r => { });
            while (w.MoveNext()) yield return null;
            report.Add("hosting_versus_mode", ok && s.Mode == ModeId.Versus && s.Versus && s.Host.Versus != null && !s.Host.Cheats,
                s.StatusText + ", mode " + s.Mode + ", settings " + (s.Host != null && s.Host.Versus != null ? s.Host.Versus.Describe() : "-"));
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            report.Add("versus_saves_guarded_on_host", SaveGuard.Blocked && SaveGuard.VersusSession(), "blocked " + SaveGuard.Blocked);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;

            // ---- race 1: "Death loses"
            IEnumerator race = VersusHostRace(1);
            while (race.MoveNext()) yield return null;
            if (!vs.GoSeen) yield break;
            IEnumerator d0 = Delay(2f); // both sides past GO
            while (d0.MoveNext()) yield return null;
            Dictionary<string, string> g = null, h;
            IEnumerator a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            h = VsParse(VsFacts());
            if (g != null)
            {
                report.Add("guest_world_not_a_mirror", g["mirror"] == "False" && g["killswitch"] == "0" && g["snapshots"] == "0",
                    "mirror " + g["mirror"] + ", kill-switch skips " + g["killswitch"] + ", world snapshots received " + g["snapshots"]);
                report.Add("same_web_run_id", h["runid"].Length > 0 && h["runid"] == g["runid"], "host " + h["runid"] + ", guest " + g["runid"]);
                report.Add("same_web_sites_and_flags", h["web"].Length > 0 && h["web"] == g["web"] && g["siteflags"] == "0",
                    "host " + h["web"] + ", guest " + g["web"] + " (site flags from the pages); guest sites whose flag differs from its pages " + g["siteflags"]
                    + " (host's own data " + h["siteflags"] + ", the game's tapSites bug, R119); guest note " + g["webnote"]);
                report.Add("same_wifi_networks", h["wifi"] == g["wifi"] && h["wifi"] != "0", "host " + h["wifi"] + ", guest " + g["wifi"]);
                double hostRt = vs.RaceTime - s.RttMs / 2000.0;
                double gRt = double.Parse(g["rt"], CultureInfo.InvariantCulture);
                report.Add("released_together", Math.Abs(hostRt - gRt) < 0.3, "host race time " + hostRt.ToString("0.00") + " (minus half the RTT), guest " + gRt.ToString("0.00"));
                report.Add("guest_clock_runs_on_its_own", g["clock"].Length > 0 && g["ts"] == "1", "guest clock " + g["clock"] + ", time scale " + g["ts"]);
            }

            // ---- the panel: a key found here shows on the guest's panel
            string detail;
            bool revealed = CheatActions.Run(Core.Cheats.CheatId.RevealKey, 1, out detail);
            IEnumerator d1 = Delay(1.5f);
            while (d1.MoveNext()) yield return null;
            a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            report.Add("panel_keys_follow", revealed && g != null && g["rivalkeys"] == "1" && g["panel"].Contains("Keys 1/8"),
                "reveal " + revealed + " " + detail + "; guest panel: " + (g != null ? g["panel"] : "-"));
            a = VsAsk("shot:smoke-versus-panel-720.png:1280:720", 30f, d => { });
            while (a.MoveNext()) yield return null;
            a = VsAsk("shot:smoke-versus-panel-1080.png:1920:1080", 30f, d => { });
            while (a.MoveNext()) yield return null;
            a = VsAsk("res:960:540", 30f, d => { });
            while (a.MoveNext()) yield return null;

            // ---- the pause, host -> guest
            VsGamePause(true);
            d1 = Delay(1.5f);
            while (d1.MoveNext()) yield return null;
            a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            report.Add("pause_host_holds_guest", g != null && g["hold"] == "Remote" && g["ts"] == "0" && g["card"] == "True" && g["menualpha"] == "0" && g["gamestate"] == "PAUSED" && g["blockpause"] == "True",
                g != null ? "hold " + g["hold"] + ", time scale " + g["ts"] + ", card " + g["card"] + ", menu alpha " + g["menualpha"] + ", game state " + g["gamestate"] + ", Esc blocked " + g["blockpause"] + ", card: " + g["cardtext"] : "-");
            string grt1 = g != null ? g["rt"] : "?";
            double hrt1 = vs.RaceTime;
            d1 = Delay(2f);
            while (d1.MoveNext()) yield return null;
            a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            report.Add("race_clocks_stand_in_pause", g != null && g["rt"] == grt1 && Math.Abs(vs.RaceTime - hrt1) < 0.001, "guest " + grt1 + " -> " + (g != null ? g["rt"] : "-") + ", host " + hrt1.ToString("0.000") + " -> " + vs.RaceTime.ToString("0.000"));
            a = VsAsk("shot:smoke-versus-pause-guest.png", 30f, d => { });
            while (a.MoveNext()) yield return null;
            string tr = null;
            a = VsAsk("tryresume", 20f, d => tr = d);
            while (a.MoveNext()) yield return null;
            report.Add("only_the_pauser_resumes", tr == "False" && vs.Hold.Paused, "guest's resume taken: " + tr);
            VsGamePause(false);
            d1 = Delay(1.5f);
            while (d1.MoveNext()) yield return null;
            a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            report.Add("resume_releases_guest", g != null && g["hold"] == "None" && g["ts"] == "1" && g["gamestate"] == "LIVE", g != null ? "hold " + g["hold"] + ", time scale " + g["ts"] + ", state " + g["gamestate"] : "-");

            // ---- the pause, guest -> host
            a = VsAsk("pause", 20f, d => { });
            while (a.MoveNext()) yield return null;
            d1 = Delay(1.5f);
            while (d1.MoveNext()) yield return null;
            h = VsParse(VsFacts());
            report.Add("pause_guest_holds_host", h["hold"] == "Remote" && h["ts"] == "0" && h["card"] == "True" && h["menualpha"] == "0" && h["blockpause"] == "True",
                "hold " + h["hold"] + ", time scale " + h["ts"] + ", card " + h["card"] + ", menu alpha " + h["menualpha"] + ", Esc blocked " + h["blockpause"]);
            IEnumerator shot = Screenshot(0, 0, "smoke-versus-pause-host.png");
            while (shot.MoveNext()) yield return null;
            a = VsAsk("resume", 20f, d => { });
            while (a.MoveNext()) yield return null;
            d1 = Delay(1.5f);
            while (d1.MoveNext()) yield return null;
            h = VsParse(VsFacts());
            report.Add("resume_by_guest_releases_host", h["hold"] == "None" && h["ts"] == "1", "hold " + h["hold"] + ", time scale " + h["ts"]);
            report.Fact("remote_pauses_on_host", vs.RemotePauses);

            // ---- a death under "Death loses": the guest dies, the host wins
            a = VsAsk("die:KILLED", 20f, d => { });
            while (a.MoveNext()) yield return null;
            w = Wait(() => vs.Decided, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race1_host_wins_on_the_guests_death", ok && vs.Result.VerdictFor(Core.Versus.VersusSide.Host) == VersusVerdict.YouWin && vs.Result.Decision == VersusDecision.Death,
                ok ? VersusNames.Verdict(vs.Result.VerdictFor(Core.Versus.VersusSide.Host)) + " - " + vs.Result.Cause : "not decided");
            d1 = Delay(1f);
            while (d1.MoveNext()) yield return null;
            report.Add("race1_end_card_on_host", vs.Hud.EndVisible, vs.Hud.EndText);
            shot = Screenshot(0, 0, "smoke-versus-end-host.png");
            while (shot.MoveNext()) yield return null;
            string verdict = null;
            a = VsAsk("wait:result", 40f, d => verdict = d);
            while (a.MoveNext()) yield return null;
            report.Add("race1_guest_loses_card_on_guest", verdict != null && verdict.StartsWith("YouLose|True", StringComparison.Ordinal), verdict);
            a = VsAsk("shot:smoke-versus-end-guest.png", 30f, d => { });
            while (a.MoveNext()) yield return null;
            report.Add("winner_plays_on", GameBridge.Phase == GamePhase.Live && !vs.BlocksPause && Time.timeScale == 1f, "phase " + GameBridge.Phase + ", time scale " + Time.timeScale);

            // ---- race 2: "Knocked out"
            plugin.VersusDeathOverride = VersusDeath.KnockedOut;
            GameBridge.ReturnToTitle("smoke: the next race");
            w = Wait(() => GameBridge.Phase == GamePhase.Title && s.Host.Versus != null && s.Host.Versus.Death == VersusDeath.KnockedOut, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race2_settings_knocked_out", ok, s.Host.Versus != null ? s.Host.Versus.Describe() : "-");
            race = VersusHostRace(2);
            while (race.MoveNext()) yield return null;
            if (!vs.GoSeen) yield break;
            a = VsAsk("facts", 20f, d => g = VsParse(d));
            while (a.MoveNext()) yield return null;
            report.Add("race2_guest_has_the_rule", g != null && g["death"] == "KnockedOut" && g["runid"] == VsParse(VsFacts())["runid"], g != null ? g["death"] + ", run id " + g["runid"] : "-");
            string prep = null;
            a = VsAsk("koprep", 30f, d => prep = d);
            while (a.MoveNext()) yield return null;
            report.Fact("guest_before_knockout", prep);
            string kod = null;
            a = VsAsk("kodie", 30f, d => kod = d);
            while (a.MoveNext()) yield return null;
            report.Fact("guest_death_in_a_threat", kod);
            w = Wait(() => vs.Rival != null && vs.Rival.Life == VersusLife.KnockedOut, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_sees_the_rival_knocked_out", ok && !vs.Decided, vs.Hud.PanelText);
            shot = Screenshot(0, 0, "smoke-versus-rival-ko-host.png");
            while (shot.MoveNext()) yield return null;
            a = VsAsk("shot:smoke-versus-knockout-guest.png", 30f, d => { });
            while (a.MoveNext()) yield return null;
            string back = null;
            a = VsAsk("wait:back", 240f, d => back = d);
            while (a.MoveNext()) yield return null;
            Dictionary<string, string> b = back != null && back.Contains("=") ? VsParse(back) : null;
            Dictionary<string, string> pre = prep != null && prep.Contains("=") ? VsParse(prep) : null;
            if (b != null && pre != null)
            {
                float c0 = float.Parse(pre["coins"], CultureInfo.InvariantCulture), c1 = float.Parse(b["coins"], CultureInfo.InvariantCulture);
                int n0 = int.Parse(pre["notes"]), n1 = int.Parse(b["notes"]);
                int k0 = int.Parse(pre["keys"]), k1 = int.Parse(b["keys"]);
                report.Add("knockout_penalty_applied", Math.Abs(c1 - c0 * 0.7f) < 0.05f && n1 == n0 - (int)Math.Floor(n0 * 0.5 + 0.5) && k1 == k0 - 1 && b["keydocs"] == (int.Parse(pre["keydocs"]) - 1).ToString(),
                    "coins " + c0 + " -> " + c1 + ", notes " + n0 + " -> " + n1 + ", keys " + k0 + " -> " + k1 + ", key files " + pre["keydocs"] + " -> " + b["keydocs"] + "; " + b["penalty"]);
                report.Add("knockout_every_threat_cleaned_up", b["mutex"] == "IDLE" && b["lockedout"] == "False" && b["locksave"] == "False" && b["ts"] == "1" && b["gamelock"] == "False" && b["hitman"] == "False",
                    "mutex " + b["mutex"] + ", power locked out " + b["lockedout"] + ", save lock " + b["locksave"] + ", time scale " + b["ts"] + ", game lock " + b["gamelock"] + ", hitman spawned " + b["hitman"]);
                report.Add("knockout_same_world", b["runid"] == pre["runid"] && b["life"] == "Playing" && b["phase"] == "Live", "run id " + pre["runid"] + " -> " + b["runid"] + ", life " + b["life"]);
                report.Add("knockout_out_time_on_the_race_clock", double.Parse(b["back"], CultureInfo.InvariantCulture) - double.Parse(b["kotime"], CultureInfo.InvariantCulture) >= 19.5,
                    "knocked out at race time " + b["kotime"] + ", back at " + b["back"]);
                report.Add("guest_save_untouched_after_knockout", b["savesame"] == "True", b["save"]);
            }
            else report.Add("knockout_back", false, back ?? "no answer");
            report.Add("race_not_decided_by_a_knockout", !vs.Decided, vs.Decided ? vs.Result.Cause : "running");

            // ---- the host reaches the ending first
            UIManager.TriggerLoadEnding();
            w = Wait(() => vs.Decided, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race2_host_wins_by_the_ending", ok && vs.Result.VerdictFor(Core.Versus.VersusSide.Host) == VersusVerdict.YouWin && vs.Result.Decision == VersusDecision.Ending,
                ok ? VersusNames.Verdict(vs.Result.VerdictFor(Core.Versus.VersusSide.Host)) + " - " + vs.Result.Cause : "not decided");
            shot = Screenshot(0, 0, "smoke-versus-end2-host.png");
            while (shot.MoveNext()) yield return null;
            verdict = null;
            a = VsAsk("wait:result", 40f, d => verdict = d);
            while (a.MoveNext()) yield return null;
            report.Add("race2_guest_loses", verdict != null && verdict.StartsWith("YouLose", StringComparison.Ordinal), verdict);
            a = VsAsk("shot:smoke-versus-end2-guest.png", 30f, d => { });
            while (a.MoveNext()) yield return null;
            report.Fact("end_card_host", vs.Result.Lines(Core.Versus.VersusSide.Host));

            string gs = null;
            a = VsAsk("save", 20f, d => gs = d);
            while (a.MoveNext()) yield return null;
            report.Add("guest_save_untouched", gs != null && gs.StartsWith("True", StringComparison.Ordinal), gs);
            GameBridge.SaveFileState save1 = GameBridge.ProbeSaveFile();
            report.Add("host_save_untouched", save0.SameAs(save1), save0 + " -> " + save1 + "; writes blocked " + SaveGuard.BlockedWrites + ", clears blocked " + SaveGuard.BlockedClears);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Fact("states_sent", vs.StatesSent);
            report.Fact("states_received", vs.StatesReceived);
            s.SendChat("smoke:vs:done");
            d1 = Delay(2f);
            while (d1.MoveNext()) yield return null;
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
        }

        /// <summary>One race's start on the host: New Game, the hold, the seed, both live, the countdown, GO.</summary>
        IEnumerator VersusHostRace(int n)
        {
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race" + n + "_host_new_game", ok && GameBridge.StartIsolatedNewGame(false, "smoke versus race " + n), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race" + n + "_host_live", ok, null);
            if (!ok) yield break;
            bool heldAtLive = vs.HoldKind == WorldHold.HoldKind.Start && Time.timeScale == 0f && vs.BlocksPause;
            float t0 = Time.time;
            bool rivalLive = vs.Hold.RivalLive;
            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;
            report.Add("race" + n + "_host_held_at_live", heldAtLive && (rivalLive || vs.Hold.RivalLive || Time.time == t0),
                "hold " + vs.HoldKind + ", Time.time " + t0.ToString("0.000") + " -> " + Time.time.ToString("0.000") + " (rival live " + vs.Hold.RivalLive + "), Esc blocked " + vs.BlocksPause);
            if (n == 1 && vs.Hud.CardVisible)
            {
                IEnumerator shot = Screenshot(0, 0, "smoke-versus-hold-host.png");
                while (shot.MoveNext()) yield return null;
            }
            report.Fact("race" + n + "_seed_bytes", vs.SeedBytes);
            report.Add("race" + n + "_seed_built", vs.SeedBytes > 0, vs.SeedBytes + " bytes");
            bool countdown = false;
            w = Wait(() => { if (vs.Hold.CountdownBegun && !vs.GoSeen && vs.Hud.CardText != null && vs.Hud.CardText.StartsWith("3", StringComparison.Ordinal)) countdown = true; return vs.GoSeen; }, 360f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("race" + n + "_countdown_and_go", ok && vs.HoldKind == WorldHold.HoldKind.None && Time.timeScale == 1f,
                "go " + ok + ", countdown seen " + countdown + ", race " + vs.RaceNumber + ", hold " + vs.HoldKind);
            report.Fact("race" + n + "_countdown_card_seen", countdown);
        }

        // ---------------------------------------------------------------- guest

        IEnumerator VersusGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            // the cues before the attacks on this world come from this side's own seed (review M8 L-1): the same one as the host's
            // smokes use, so the attacks smoke knows which deadly attack has a sign
            VersusSide.SmokeCueSeed = CueSeed();
            GameBridge.SaveFileState save0 = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_versus", ok && s.Mode == ModeId.Versus && s.Versus, s.StatusText);
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved");
            if (!ok) yield break;
            float koAt = -1f;
            double koRace = 0;
            float giveUp = Time.realtimeSinceStartup + 1250f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                string line = inbox.Count > 0 ? inbox.Dequeue() : null;
                if (line == null)
                {
                    yield return null;
                    continue;
                }
                if (!line.StartsWith("smoke:vs:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:vs:".Length);
                string reply = "";
                string[] p = cmd.Split(':');
                switch (p[0])
                {
                    case "done":
                        done = true;
                        break;
                    case "facts":
                        reply = VsFacts();
                        break;
                    case "tryresume":
                        reply = vs.Hold != null ? vs.Hold.Resume(Core.Versus.VersusSide.Guest).ToString() : "no hold";
                        break;
                    case "pause":
                        VsGamePause(true);
                        break;
                    case "resume":
                        VsGamePause(false);
                        break;
                    case "shot":
                    {
                        int sw = p.Length > 3 ? int.Parse(p[2]) : 0, sh = p.Length > 3 ? int.Parse(p[3]) : 0;
                        IEnumerator shot = Screenshot(sw, sh, p[1]);
                        while (shot.MoveNext()) yield return null;
                        reply = vs.Hud.PanelText + " / " + vs.Hud.CardText;
                        break;
                    }
                    case "res":
                    {
                        Screen.SetResolution(int.Parse(p[1]), int.Parse(p[2]), false);
                        IEnumerator dl = Delay(1f);
                        while (dl.MoveNext()) yield return null;
                        break;
                    }
                    case "die":
                        UIManager.TriggerGameOver(p.Length > 1 ? p[1] : "KILLED");
                        break;
                    case "wait":
                        if (p[1] == "result")
                        {
                            w = Wait(() => vs.Decided, 35f, r => ok = r);
                            while (w.MoveNext()) yield return null;
                            IEnumerator dl = Delay(0.5f);
                            while (dl.MoveNext()) yield return null;
                            reply = ok ? vs.Result.VerdictFor(Core.Versus.VersusSide.Guest) + "|" + vs.Hud.EndVisible + "|" + vs.Result.Cause : "not decided";
                            if (ok) report.Add("guest_result_" + vs.RaceNumber, true, reply);
                        }
                        else if (p[1] == "back")
                        {
                            w = Wait(() => vs.Life == VersusLife.Playing && GameBridge.Phase == GamePhase.Live && vs.HoldKind == WorldHold.HoldKind.None, 230f, r => ok = r);
                            while (w.MoveNext()) yield return null;
                            IEnumerator dl = Delay(2f);
                            while (dl.MoveNext()) yield return null;
                            reply = ok ? VsFacts() + ";kotime=" + koRace.ToString("0.00", CultureInfo.InvariantCulture) + ";back=" + vs.RaceTime.ToString("0.00", CultureInfo.InvariantCulture)
                                + ";savesame=" + save0.SameAs(GameBridge.ProbeSaveFile()) + ";save=" + GameBridge.ProbeSaveFile() + ";penalty=" + (vs.LastPenalty != null ? vs.LastPenalty.Describe("the player") : "-")
                                : "not back: life " + vs.Life + ", phase " + GameBridge.Phase + ", hold " + vs.HoldKind;
                            report.Add("guest_back_after_knockout", ok, "after " + (Time.realtimeSinceStartup - koAt).ToString("0") + " s real");
                        }
                        break;
                    case "koprep":
                    {
                        // something to lose: a second key file, four notes
                        string d;
                        CheatActions.Run(Core.Cheats.CheatId.RevealKey, 1, out d);
                        CheatActions.Run(Core.Cheats.CheatId.RevealKey, 1, out d);
                        NotesBehaviour nb = null;
                        foreach (NotesBehaviour x in Resources.FindObjectsOfTypeAll<NotesBehaviour>()) if (x != null && x.gameObject.scene.IsValid()) nb = x;
                        if (nb != null) for (int i = 0; i < 4; i++) nb.AddNote("smoke note " + i);
                        IEnumerator dl = Delay(1f);
                        while (dl.MoveNext()) yield return null;
                        reply = VsFacts();
                        break;
                    }
                    case "kodie":
                    {
                        string d;
                        bool hit = Escalation.SendHitmanNow(out d);
                        IEnumerator dl = Delay(1.5f);
                        while (dl.MoveNext()) yield return null;
                        reply = "hitman sent " + hit + (d != null ? " (" + d + ")" : "") + ", mutex " + EnemyManager.State + ", power locked out " + EnvironmentManager.PowerBehaviour.LockedOut + ", save lock " + DataManager.LockSave;
                        koAt = Time.realtimeSinceStartup;
                        koRace = vs.RaceTime;
                        UIManager.TriggerHardGameOver("ASSASSINATED");
                        report.Add("guest_knocked_out_not_game_over", vs.Life == VersusLife.KnockedOut && vs.KnockoutsTaken == 1, "life " + vs.Life + "; " + reply);
                        break;
                    }
                    case "loss":
                    {
                        // the link smoke: drop the link, wait for the resume (the answer goes out after it)
                        IEnumerator lc = VsGuestLoss(x => reply = x);
                        while (lc.MoveNext()) yield return null;
                        break;
                    }
                    case "leave":
                    {
                        IEnumerator lv = VsGuestLeave();
                        while (lv.MoveNext()) yield return null;
                        done = true;
                        break;
                    }
                    case "x":
                    {
                        // part 2 (the attacks): a command of the symmetric set (SmokeRunner.VersusAttacks.cs) on this side
                        IEnumerator xc = VsX(cmd.Substring(2), r => reply = r);
                        while (xc.MoveNext()) yield return null;
                        break;
                    }
                    case "save":
                        reply = save0.SameAs(GameBridge.ProbeSaveFile()) + " " + save0 + " -> " + GameBridge.ProbeSaveFile() + "; writes blocked " + SaveGuard.BlockedWrites + ", clears blocked " + SaveGuard.BlockedClears;
                        break;
                }
                if (!done) s.SendChat("smoke:vsack:" + p[0] + ":" + reply);
            }
            report.Add("host_finished_its_steps", done, null);
            report.Add("guest_saves_guarded", SaveGuard.Blocked, "writes blocked " + SaveGuard.BlockedWrites + ", clears blocked " + SaveGuard.BlockedClears);
            report.Add("guest_save_untouched", save0.SameAs(GameBridge.ProbeSaveFile()), save0 + " -> " + GameBridge.ProbeSaveFile());
            report.Add("guest_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped (a versus guest runs its own night)");
            report.Fact("guest_remote_pauses", vs.RemotePauses);
            report.Fact("guest_knockouts", vs.KnockoutsTaken + " taken, " + vs.KnockoutsBack + " back");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
        }

        // ---------------------------------------------------------------- shared

        /// <summary>Sends a command to the guest and waits for its answer (other lines are dropped).</summary>
        IEnumerator VsAsk(string cmd, float timeout, Action<string> answer)
        {
            string name = cmd.Split(':')[0];
            plugin.Session.SendChat("smoke:vs:" + cmd);
            float end = Time.realtimeSinceStartup + timeout;
            string prefix = "smoke:vsack:" + name + ":";
            while (Time.realtimeSinceStartup < end)
            {
                while (inbox.Count > 0)
                {
                    string l = inbox.Dequeue();
                    if (!l.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    answer(l.Substring(prefix.Length));
                    yield break;
                }
                yield return null;
            }
            report.Fact("no_answer_" + name, cmd);
            answer(null);
        }

        static Dictionary<string, string> VsParse(string s)
        {
            var d = new Dictionary<string, string>();
            if (s == null) return d;
            foreach (string part in s.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
            foreach (string k in new[] { "mirror", "killswitch", "snapshots", "runid", "web", "wifi", "rt", "clock", "ts", "rivalkeys", "panel", "hold", "card", "cardtext", "menualpha",
                "gamestate", "blockpause", "death", "siteflags", "coins", "notes", "keys", "keydocs", "mutex", "lockedout", "locksave", "gamelock", "hitman", "life", "phase", "webnote" })
                if (!d.ContainsKey(k)) d[k] = "";
            return d;
        }

        /// <summary>This side's facts as "key=value;..." (no ';' in the values).</summary>
        string VsFacts()
        {
            VersusSide vs = plugin.Versus;
            var sb = new StringBuilder();
            Action<string, object> add = (k, v) => sb.Append(k).Append('=').Append(Convert.ToString(v, CultureInfo.InvariantCulture).Replace(';', ',')).Append(';');
            add("phase", GameBridge.Phase);
            add("mirror", plugin.GuestMirror.MirrorWorld);
            add("killswitch", GuestSchedulers.TotalBlocked);
            add("snapshots", vs.WorldMessagesReceived);
            add("runid", plugin.AssistantData.RunId ?? "");
            add("web", VsWebHash());
            add("wifi", VsWifiHash());
            add("siteflags", VsSiteFlagMismatches());
            add("rt", vs.RaceTime.ToString("0.000", CultureInfo.InvariantCulture));
            add("go", vs.GoSeen);
            add("life", vs.Life);
            add("death", vs.Settings.Death);
            add("clock", plugin.HostSync.Current != null && plugin.HostSync.Current.HasClock ? Core.State.WorldState.ClockText(plugin.HostSync.Current.Hour, plugin.HostSync.Current.Minute) : "");
            add("ts", Time.timeScale.ToString("0.##", CultureInfo.InvariantCulture));
            add("hold", vs.HoldKind);
            add("blockpause", vs.BlocksPause);
            add("rivalkeys", vs.Rival != null ? vs.Rival.Keys : -1);
            add("panel", vs.Hud.PanelText ?? "");
            add("card", vs.Hud.CardVisible);
            add("cardtext", (vs.Hud.CardText ?? "").Replace('\n', ' '));
            CanvasGroup menu = PauseMenuHook.Ins != null ? PauseMenuHook.Ins.GetComponent<CanvasGroup>() : null;
            add("menualpha", menu != null ? menu.alpha.ToString("0.##", CultureInfo.InvariantCulture) : "-");
            add("gamestate", StateManager.GameState);
            add("webnote", vs.WebNote ?? "");
            add("coins", CurrencyManager.CurrentCurrency.ToString("0.###", CultureInfo.InvariantCulture));
            int notes = 0;
            foreach (NotesData n in WebSeedGame.All<NotesData>((DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null))) if (n.Notes != null) notes = n.Notes.Count;
            add("notes", notes);
            add("keys", KeyWatch.Tally.Found);
            int keyDocs = 0;
            foreach (TextDocManagerData t in WebSeedGame.All<TextDocManagerData>((DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null)))
                if (t.CurrentDocs != null) foreach (TextDocIconData doc in t.CurrentDocs) if (doc != null && Core.State.KeyTally.KeyOfDocName(doc.TextDocName) > 0) keyDocs++;
            add("keydocs", keyDocs);
            add("mutex", EnemyManager.State);
            add("lockedout", EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut);
            add("locksave", DataManager.LockSave);
            add("gamelock", GameLock.Locked);
            bool hitman = false;
            foreach (HitmanBehaviour hb in Resources.FindObjectsOfTypeAll<HitmanBehaviour>()) if (hb != null && hb.gameObject.scene.IsValid() && hb.gameObject.activeInHierarchy && hb.transform.position.y > -50f && HitmanSpawned(hb)) hitman = true;
            add("hitman", hitman);
            return sb.ToString();
        }

        static bool HitmanSpawned(HitmanBehaviour hb)
        {
            try
            {
                Renderer r = hb.GetComponentInChildren<Renderer>();
                return r != null && r.enabled && r.gameObject.activeInHierarchy;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>A hash of the live world's sites: addresses, site and page tapped flags, key indexes and discovery modes.</summary>
        static string VsWebHash()
        {
            var l = (DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null);
            var sites = WebSeedGame.Find(l, typeof(WebSitesData), WebSeedGame.WebSitesId) as WebSitesData;
            if (sites == null || sites.Sites == null) return "";
            var sb = new StringBuilder();
            foreach (WebSiteData s in sites.Sites)
            {
                if (s == null) continue;
                bool any = false;
                if (s.Pages != null) foreach (WebPageData p in s.Pages) if (p != null && p.IsTapped) any = true;
                sb.Append(s.PageURL).Append(any ? '1' : '0');
                if (s.Pages != null) foreach (WebPageData p in s.Pages) if (p != null) sb.Append(p.IsTapped ? 'T' : 't').Append(p.HashIndex).Append(p.KeyDiscoveryMode);
                sb.Append('|');
            }
            return WebSeed.Hash(Encoding.UTF8.GetBytes(sb.ToString())).ToString("x8") + "/" + sites.Sites.Count;
        }

        /// <summary>Sites whose own tapped flag differs from "any page tapped" in the live data (0 in a world built from the seed).</summary>
        static int VsSiteFlagMismatches()
        {
            var l = (DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null);
            var sites = WebSeedGame.Find(l, typeof(WebSitesData), WebSeedGame.WebSitesId) as WebSitesData;
            if (sites == null || sites.Sites == null) return -1;
            int n = 0;
            foreach (WebSiteData s in sites.Sites)
            {
                if (s == null) continue;
                bool any = false;
                if (s.Pages != null) foreach (WebPageData p in s.Pages) if (p != null && p.IsTapped) any = true;
                if (any != s.IsTapped) n++;
            }
            return n;
        }

        static string VsWifiHash()
        {
            var l = (DataLookUp)AccessTools.Field(typeof(DataManager), "_dataLookUp").GetValue(null);
            List<WifiNetworkData> nets = WebSeedGame.All<WifiNetworkData>(l);
            var ids = new List<int>();
            foreach (WifiNetworkData n in nets) ids.Add(n.ID);
            ids.Sort();
            var sb = new StringBuilder();
            foreach (int id in ids)
            {
                var n = (WifiNetworkData)WebSeedGame.Find(l, typeof(WifiNetworkData), id);
                sb.Append(id).Append(':').Append(n.NetworkBSSID).Append(n.NetworkPassword).Append('|');
            }
            return nets.Count == 0 ? "0" : WebSeed.Hash(Encoding.UTF8.GetBytes(sb.ToString())).ToString("x8") + "/" + nets.Count;
        }

        /// <summary>The game's own pause, as PauseManager.Update does it on Esc (the smoke cannot press keys).</summary>
        static void VsGamePause(bool on)
        {
            PauseManager pm = GameManager.PauseManager;
            if (pm == null || pm.Paused == on) return;
            AccessTools.Field(typeof(PauseManager), "paused").SetValue(pm, on);
            StateManager.GameState = on ? GAME_STATE.PAUSED : GAME_STATE.LIVE;
            var d = AccessTools.Field(typeof(PauseManager), on ? "GamePaused" : "GameUnPaused").GetValue(pm) as PauseManager.PauseEvents;
            if (d != null) d();
            Time.timeScale = on ? 0f : 1f;
        }
    }
}
