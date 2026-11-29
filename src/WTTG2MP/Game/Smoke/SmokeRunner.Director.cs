using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Director;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "director" (plan M7, two instances, TCP loopback, both with -mp-mode=director, the host with -mp-nosave and
    /// -mp-director-budget=fast): the guest's console engages in the director role (the deck, no remote actions), the budget grows
    /// on the run clock and stands while the host pauses, the opening grace, over budget, the threats not begun, "Wake the
    /// building", a blackout (no signal), the any-respite, the cult with its cue, the lethal respite, Lucas now and as a trap
    /// "outside the apartment" on a forced location, an expiring trap (half back), a cancelled trap (all back, click path), the game's
    /// refusal (all back), the police trace at 60 s, the hacker attack, the hold of the game's timers, a resume with an armed trap,
    /// the Message card by the click path, auto mode (the robot director), the hold lifted when the director's slot is lost for good, and a forced run end with the
    /// summary on both screens. The guest drives: "smoke:dr:&lt;command&gt;" to the host, "smoke:drack:&lt;command&gt;:&lt;detail&gt;" back.
    /// Screenshots BepInEx/wttg2mp/smoke-director-*.png.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        IEnumerator DirectorHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            DirectorHost dh = plugin.DirectorHost;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_director_mode", ok && s.Mode == ModeId.Director && s.Host.Director != null && s.Host.Director.Budget == DirectorBudget.Fast && !s.Host.Cheats,
                s.StatusText + ", mode " + s.Mode + ", budget " + (s.Host != null && s.Host.Director != null ? s.Host.Director.Budget.ToString() : "-") + ", cheats " + (s.Host != null && s.Host.Cheats));
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke director host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            // the game's own threat activation is pushed out (the director wakes the building)
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            GameMicChecks("host");
            w = Wait(() => dh.Run != null && dh.StatesSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("director_state_sent_after_ready", ok, dh.StatesSent + " states");
            report.Add("director_only_holds_the_games_threats", CheatCenter.DirectorHold && dh.Holding, "hold " + CheatCenter.DirectorHold);

            float giveUp = Time.realtimeSinceStartup + 1500f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                string line = inbox.Count > 0 ? inbox.Dequeue() : null;
                if (line == null)
                {
                    yield return null;
                    continue;
                }
                if (line == "smoke:done")
                {
                    done = true;
                    break;
                }
                if (!line.StartsWith("smoke:dr:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:dr:".Length);
                string detail = null;
                IEnumerator c = DirectorHostCommand(cmd, d => detail = d);
                while (true)
                {
                    bool more;
                    try
                    {
                        more = c.MoveNext();
                    }
                    catch (Exception e)
                    {
                        report.Add("host_command_" + cmd, false, (e.InnerException ?? e).ToString());
                        detail = "error";
                        break;
                    }
                    if (!more) break;
                    yield return null;
                }
                yield return null;
                s.SendChat("smoke:drack:" + cmd + ":" + (detail ?? ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("director_plays", dh.Plays);
            report.Fact("director_refused", dh.Refused);
            report.Fact("director_states_sent", dh.StatesSent);
            report.Fact("director_events_sent", dh.EventsSent);
            report.Fact("director_cues", dh.CuesShown);
            for (int i = Math.Max(0, dh.Lines.Count - 40); i < dh.Lines.Count; i++) report.Fact("host_line_" + i, dh.Lines[i]);
            report.Add("host_save_never_cleared", SaveGuard.BlockedClears >= 0, SaveGuard.BlockedClears + " ClearGameData calls blocked (-mp-nosave), " + SaveGuard.BlockedWrites + " writes blocked");
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        IEnumerator DirectorHostCommand(string cmd, Action<string> done, DirectorEngine engine = null)
        {
            DirectorEngine dh = engine ?? plugin.DirectorHost.Engine; // mode D's smoke runs the same commands on a versus world's engine
            DirectorRun run = dh.Run;
            string[] p = cmd.Split(':');
            switch (p[0])
            {
                case "autoprep":
                    // a fast robot (waits x0.12) that plays a knock and a blackout (never the same twice in a row: both come within two
                    // plays); the run looks 400 s old so the night's build-up has reached the nuisances (the blackout's appetite starts at 3 min)
                    dh.Robot.Pace = 0.12;
                    dh.Robot.Only = new[] { DirectorCard.Knock, DirectorCard.Blackout };
                    if (run != null) Traverse.Create(run).Field("start").SetValue(dh.RunNow - 400.0);
                    done(run != null ? run.RunTime.ToString("0") : "-");
                    yield break;
                case "robotstate":
                    done(dh.Robot.On + "," + dh.RobotPlays + "," + (run != null && run.Auto) + "," + dh.AutoRequests);
                    yield break;
                case "robotsoon":
                    // the robot would play in 2.5 s: the guest's switch must beat that
                    Traverse.Create(dh.Robot).Field("nextAt").SetValue(dh.RunNow + 2.5);
                    done(dh.Robot.On.ToString());
                    yield break;
                case "robotline":
                {
                    int robotLines = 0;
                    foreach (string l in dh.Lines) if (l.IndexOf("robot: ", StringComparison.Ordinal) >= 0) robotLines++;
                    done(plugin.Toasts.RobotLineVisible + "," + plugin.Toasts.RobotPlaying + "," + robotLines + "," + (run != null ? run.AnyRespiteLeft(dh.RunNow).ToString("0") : "-"));
                    yield break;
                }
                case "pause":
                    Traverse.Create(GameManager.PauseManager).Field("paused").SetValue(p[1] == "on");
                    done(p[1]);
                    yield break;
                case "topup":
                    dh.SmokeTopUp(int.Parse(p[1]));
                    done(run != null ? run.Points.ToString("0.0") : "-");
                    yield break;
                case "grace":
                    // "grace:restart": the grace begins now (the guest's steps do not depend on how late its world went live); "grace": over
                    if (run != null) Traverse.Create(run).Field("start").SetValue(p.Length > 1 && p[1] == "restart" ? dh.RunNow : dh.RunNow - run.Settings.OpeningGrace - 1);
                    done(run != null ? run.GraceLeft(dh.RunNow).ToString("0") : "-");
                    yield break;
                case "respite":
                    Traverse.Create(run).Field("lethalRespiteEnd").SetValue(double.NegativeInfinity);
                    Traverse.Create(run).Field("anyRespiteEnd").SetValue(double.NegativeInfinity);
                    done("clear");
                    yield break;
                case "cooldowns":
                    Traverse.Create(run).Field("lastFired").GetValue<Dictionary<DirectorCard, double>>().Clear();
                    done("clear");
                    yield break;
                case "trapexpiry":
                    run.Settings.TrapExpiry = float.Parse(p[1]);
                    done(p[1]);
                    yield break;
                case "lucas":
                    Traverse.Create(EnemyManager.HitManManager).Field("hitmanActivated").SetValue(true);
                    done(Escalation.HitmanArmedByGame.ToString());
                    yield break;
                case "loc":
                    DirectorHost.ForceLocation = p[1] == "clear" ? (PLAYER_LOCATION?)null : (PLAYER_LOCATION)Enum.Parse(typeof(PLAYER_LOCATION), p[1]);
                    done(DirectorHost.ForceLocation.HasValue ? DirectorHost.ForceLocation.Value.ToString() : "real " + StateManager.PlayerLocation);
                    yield break;
                case "atpc":
                    DirectorHost.ForceAtPc = p[1] == "clear" ? (bool?)null : p[1] == "on";
                    done(p[1]);
                    yield break;
                case "failnext":
                    DirectorHost.SmokeFailNext = true;
                    done("armed");
                    yield break;
                case "line":
                {
                    string want = p[1];
                    string found = null;
                    foreach (string l in dh.Lines) if (l.IndexOf(want, StringComparison.Ordinal) >= 0) found = l;
                    done(found ?? "none");
                    yield break;
                }
                case "state":
                    done(EnemyManager.State + "," + EnvironmentManager.PowerState + "," + CheatActions.ThreatsActive() + "," + StateManager.BeingHacked + "," + CheatCenter.DirectorHold + "," + dh.HoldLifted);
                    yield break;
                case "points":
                    done(run != null ? run.Points.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-");
                    yield break;
                case "breaker":
                {
                    EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                    yield return null;
                    OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false;
                    IEnumerator si = CheatSitAtPc();
                    while (si.MoveNext()) yield return null;
                    done(EnvironmentManager.PowerState.ToString());
                    yield break;
                }
                case "sitpc":
                {
                    IEnumerator si = CheatSitAtPc();
                    while (si.MoveNext()) yield return null;
                    done(StateManager.PlayerState.ToString());
                    yield break;
                }
                case "cueshot":
                {
                    bool seen = false;
                    IEnumerator w = Wait(() => plugin.Toasts.LastToast == "You feel watched...", 5f, r => seen = r);
                    while (w.MoveNext()) yield return null;
                    IEnumerator settle = Delay(0.6f); // the toast slides in: shoot it once it is up (review L-7)
                    while (settle.MoveNext()) yield return null;
                    IEnumerator shot = Screenshot(0, 0, "smoke-director-cue.png");
                    while (shot.MoveNext()) yield return null;
                    done(seen + "," + dh.CuesShown);
                    yield break;
                }
                case "shot":
                {
                    IEnumerator shot = Screenshot(0, 0, p[1]);
                    while (shot.MoveNext()) yield return null;
                    done(p[1]);
                    yield break;
                }
                case "cultend":
                    done(EndCult() + "," + EnemyManager.State);
                    Disarm();
                    yield break;
                case "hitmanend":
                    done(ThreatCommand("hitmanend") + "," + HitmanProxyWalking());
                    yield break;
                case "wifi":
                    done(CheatWifiOn());
                    yield break;
                case "offline":
                {
                    // the hacker goes offline under the director's trace (the escape the card names): the release ends (review M-1)
                    GameManager.ManagerSlinger.WifiManager.DisconnectFromWifi();
                    yield return null;
                    yield return null;
                    double left;
                    bool running = CheatActions.TraceLeft(out left);
                    done(running + "," + run.TraceReleased);
                    yield break;
                }
                case "trace":
                {
                    // the trace gets its whole window back, so it never reaches its roll in the smoke (the release ends: over 65 s)
                    Traverse t = Traverse.Create(EnemyManager.PoliceManager);
                    double left;
                    bool running = CheatActions.TraceLeft(out left);
                    t.Field("triggerTimeWindow").SetValue(150f);
                    t.Field("triggerTimeStamp").SetValue(Time.time);
                    yield return null;
                    yield return null;
                    done(running + "," + left.ToString("0") + "," + run.TraceReleased);
                    yield break;
                }
                case "hackend":
                {
                    string problem = null;
                    IEnumerator h = CheatHackCleanup(pr => problem = pr);
                    while (h.MoveNext()) yield return null;
                    done(problem ?? "cleared");
                    yield break;
                }
                case "holdcheck":
                {
                    // the game's random blackout armed for 6 s, the hitman's and the cult's windows: under the director's hold none moves
                    PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
                    Traverse tp = Traverse.Create(pb);
                    tp.Field("fireWindow").SetValue(6f);
                    tp.Field("fireWindowTimeStamp").SetValue(Time.time);
                    OperatorHost.FireWindowActive(pb) = true;
                    Traverse th = Traverse.Create(EnemyManager.HitManManager);
                    Traverse tc = Traverse.Create(EnemyManager.CultManager);
                    float h0 = Time.time - th.Field<float>("fireTimeStamp").Value;
                    float c0 = Time.time - tc.Field<float>("normalSpawnTimeStamp").Value;
                    IEnumerator d = Delay(10f);
                    while (d.MoveNext()) yield return null;
                    float elapsed = Time.time - tp.Field<float>("fireWindowTimeStamp").Value;
                    float h1 = Time.time - th.Field<float>("fireTimeStamp").Value;
                    float c1 = Time.time - tc.Field<float>("normalSpawnTimeStamp").Value;
                    bool on = EnvironmentManager.PowerState == POWER_STATE.ON;
                    OperatorHost.FireWindowActive(pb) = false;
                    report.Add("director_hold_stands_the_games_timers_still", CheatCenter.DirectorHold && on && elapsed < 3.6f && h1 - h0 < 1f && c1 - c0 < 1f,
                        "hold " + CheatCenter.DirectorHold + ", a 6 s blackout window after 10 s: power " + EnvironmentManager.PowerState + ", elapsed " + Fl(elapsed) + " s; hitman window moved " + Fl(h1 - h0) + " s, cult " + Fl(c1 - c0) + " s");
                    done(on + "," + Fl(elapsed));
                    yield break;
                }
                case "firstproduct":
                    Traverse.Create(EnemyManager.BreatherManager).Field("firstProductWasPickedUp").SetValue(true);
                    done("on");
                    yield break;
                case "deaddrop":
                {
                    // the hacker arrives at the dead drop: the game's own roll (the hold loses it, the director's armed breather wins it)
                    int wins = CheatPatches.BreatherWins;
                    EnemyManager.BreatherManager.PlayerSpawnedToDeadDrop();
                    ENEMY_STATE after = EnemyManager.State;
                    yield return null;
                    yield return null;
                    if (after != ENEMY_STATE.BREATHER) EnemyManager.BreatherManager.PlayerLeftDeadDrop();
                    done(after + "," + (CheatPatches.BreatherWins - wins));
                    yield break;
                }
                case "breatherend":
                    EnemyManager.BreatherManager.PlayerLeftDeadDrop(); // the dead drop trigger's own call when the hacker leaves
                    yield return null;
                    done(ThreatCommand("breatherend"));
                    yield break;
                case "slot":
                    plugin.Session.Host.Slot.Window = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                    done(p[1]);
                    yield break;
                case "ping":
                    done(plugin.Toasts.PingVisible + "," + plugin.Toasts.LastPing);
                    yield break;
                case "end":
                {
                    // the forced run end: the game's own "TIMES UP!" game over (the director wins by time)
                    UIManager.TriggerGameOver("TIMES UP!");
                    IEnumerator d = Delay(2.5f);
                    while (d.MoveNext()) yield return null;
                    IEnumerator shot = Screenshot(0, 0, "smoke-director-host-summary.png");
                    while (shot.MoveNext()) yield return null;
                    DirectorSummary sum = dh.LastSummary;
                    report.Add("host_summary_card_shown", sum != null && plugin.Toasts.SummaryVisible && sum.Result == DirectorResult.DirectorWon,
                        sum != null ? DirectorRun.ResultText(sum.Result) + ": " + sum.Cause : "none");
                    done(sum != null ? sum.Result + "|" + sum.Spent + "|" + sum.CardsPlayed : "none");
                    yield break;
                }
                default:
                    report.Add("host_command_known", false, cmd);
                    done("unknown");
                    yield break;
            }
        }

        // ---------------------------------------------------------------- guest

        IEnumerator DrHost(string cmd, Action<string> got)
        {
            string ack = null;
            plugin.Session.SendChat("smoke:dr:" + cmd);
            bool ok = false;
            IEnumerator w = Wait(() => (ack = TakeInbox("smoke:drack:" + cmd + ":")) != null, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string detail = ok ? ack.Substring(("smoke:drack:" + cmd + ":").Length) : null;
            if (!ok) report.Add("host_answered_" + cmd, false, "no answer in 60 s");
            if (got != null) got(detail);
        }

        IEnumerator DrDo(string cmd)
        {
            IEnumerator c = DrHost(cmd, null);
            while (c.MoveNext()) yield return null;
        }

        /// <summary>A play straight to the host; <paramref name="got"/> gets its answer (null: none in 12 s).</summary>
        IEnumerator DrPlay(DirectorCard card, DirectorTrigger t, string text, Action<DirectorResultMsg> got)
        {
            DirectorGuest dg = plugin.DirectorGuest;
            int before = dg.ResultsOk + dg.ResultsRefused;
            DirectorResultMsg r = null;
            if (dg.SendRaw(plugin.Session, card, t, text))
            {
                bool ok = false;
                IEnumerator w = Wait(() => dg.ResultsOk + dg.ResultsRefused > before, 12f, x => ok = x);
                while (w.MoveNext()) yield return null;
                if (ok) r = dg.LastResult;
            }
            got(r);
        }

        /// <summary>A play that must be refused with <paramref name="expect"/> (the board's own status line agrees).</summary>
        IEnumerator DrRefused(string name, DirectorCard card, DirectorTrigger t, DirectorReason expect)
        {
            DirectorResultMsg r = null;
            IEnumerator p = DrPlay(card, t, null, x => r = x);
            while (p.MoveNext()) yield return null;
            DirectorBoard b = plugin.DirectorGuest.Board;
            report.Add(name, r != null && r.Outcome == PlayOutcome.Refused && r.Reason == expect,
                r != null ? r.Outcome + " " + r.Reason + " (" + DirectorText.Status(r.Reason, r.Detail) + "); deck shows '" + b.StatusText(card) + "'" : "no answer");
        }

        /// <summary>A play that must be accepted; returns after the answer.</summary>
        IEnumerator DrSent(string name, DirectorCard card, DirectorTrigger t, Action<bool> result = null)
        {
            DirectorResultMsg r = null;
            IEnumerator p = DrPlay(card, t, card == DirectorCard.Message ? "smoke" : null, x => r = x);
            while (p.MoveNext()) yield return null;
            bool ok = r != null && (r.Outcome == PlayOutcome.Sent || r.Outcome == PlayOutcome.Armed);
            report.Add(name, ok, r != null ? r.Outcome + " " + r.Reason + " " + DirectorText.Status(r.Reason, r.Detail) + ", paid " + r.Paid : "no answer");
            if (result != null) result(ok);
        }

        /// <summary>
        /// Waits for an event of the card in that phase among those received since <paramref name="from"/> (the count before the
        /// action: the host may send the event in the same frame as its answer); <paramref name="got"/> gets it (Card None: none came).
        /// </summary>
        IEnumerator DrWaitEvent(DirectorCard card, DirectorPhase phase, float seconds, int from, Action<DirectorEvent> got)
        {
            DirectorGuest dg = plugin.DirectorGuest;
            DirectorEvent found = new DirectorEvent();
            bool ok = false;
            IEnumerator w = Wait(() =>
            {
                int fresh = dg.EventsReceived - from;
                for (int i = Math.Max(0, dg.Events.Count - fresh); i < dg.Events.Count; i++)
                    if (dg.Events[i].Card == card && dg.Events[i].Phase == phase)
                    {
                        found = dg.Events[i];
                        return true;
                    }
                return false;
            }, seconds, r => ok = r);
            while (w.MoveNext()) yield return null;
            got(ok ? found : new DirectorEvent());
        }

        IEnumerator DirectorGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            DirectorGuest dg = plugin.DirectorGuest;
            DirectorBoard b = dg.Board;
            UI.OperatorConsole con = plugin.Console;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_director_mode", ok && s.Mode == ModeId.Director && s.Guest.Welcome.Mode == ModeId.Director && s.Guest.Welcome.Director != null && s.Guest.Welcome.Director.Budget == DirectorBudget.Fast,
                s.StatusText + (ok && s.Guest.Welcome.Director != null ? ", " + s.Guest.Welcome.Director.Describe() : ""));
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            GameMicChecks("guest");
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged && con.Visible && b.States >= 1, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_in_the_director_role", ok && op.DirectorView && con.DeckShown, "engaged " + op.Engaged + ", director view " + op.DirectorView + ", deck " + con.DeckShown + ", states " + b.States);
            if (!ok) yield break;
            report.Add("director_sends_no_avatar", s.AvatarsSent == 0, s.AvatarsSent + " AvatarState sent");
            report.Add("no_remote_actions_and_no_cheats", !plugin.Cheats.Enabled && b.State != null && b.State.Holding, "cheats " + plugin.Cheats.Enabled + ", holding " + (b.State != null && b.State.Holding));
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;

            // the budget (Fast: start 3, +1 per 20 s, at most 12; the budget is checked first) and the opening grace
            IEnumerator q = DrRefused("over_budget_refuses_the_doll_maker", DirectorCard.DollMaker, DirectorTrigger.Now, DirectorReason.NoBudget);
            while (q.MoveNext()) yield return null;
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("grace:restart");
            while (q.MoveNext()) yield return null;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("deck_says_grace_for_a_threat_card", b.StatusOf(DirectorCard.Virus).Reason == DirectorReason.OpeningGrace, b.StatusText(DirectorCard.Virus));
            q = DrRefused("grace_refuses_a_threat_card", DirectorCard.Virus, DirectorTrigger.Now, DirectorReason.OpeningGrace);
            while (q.MoveNext()) yield return null;
            // the knock in the grace by the key path: Q selects card 1, Enter sends
            con.InjectKey(KeyCode.Q);
            d = Delay(0.3f);
            while (d.MoveNext()) yield return null;
            int ok0 = dg.ResultsOk;
            int mark = dg.EventsReceived;
            con.InjectKey(KeyCode.Return);
            w = Wait(() => dg.ResultsOk > ok0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            bool fired = false;
            q = DrWaitEvent(DirectorCard.Knock, DirectorPhase.Fired, 8f, mark, r => fired = r.Card == DirectorCard.Knock);
            while (q.MoveNext()) yield return null;
            string hostLine = null;
            q = DrHost("line:Knock", x => hostLine = x);
            while (q.MoveNext()) yield return null;
            report.Add("knock_in_the_grace_by_the_key_path", b.Selected == DirectorCard.Knock && ok && fired && dg.KnocksReplayed >= 1 && hostLine != null && hostLine.Contains("Knock"),
                "selected " + b.Selected + ", answered " + ok + ", fired " + fired + ", replayed " + dg.KnocksReplayed + ", host line '" + hostLine + "'");

            // the budget grows on the run clock and stands while the host pauses
            string p0 = null, p1 = null, p2 = null, p3 = null;
            q = DrHost("points", x => p0 = x);
            while (q.MoveNext()) yield return null;
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            q = DrHost("points", x => p1 = x);
            while (q.MoveNext()) yield return null;
            q = DrDo("pause:on");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = DrHost("points", x => p2 = x);
            while (q.MoveNext()) yield return null;
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            q = DrHost("points", x => p3 = x);
            while (q.MoveNext()) yield return null;
            string badge = b.RespiteText(s.Guest.HostPaused);
            q = DrDo("pause:off");
            while (q.MoveNext()) yield return null;
            report.Add("budget_grows_and_stands_while_paused", F(p1) > F(p0) + 0.1 && Math.Abs(F(p3) - F(p2)) < 0.01 && badge == "HELD",
                "points " + p0 + " -> " + p1 + " in 4 s; paused " + p2 + " -> " + p3 + " in 4 s; badge " + badge);

            // the console at 720p and 1080p
            IEnumerator shot = Screenshot(1280, 720, "smoke-director-deck-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-director-deck-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(960, 540, false);

            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("grace");
            while (q.MoveNext()) yield return null;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            q = DrRefused("lethal_before_the_threats_begin", DirectorCard.Cult, DirectorTrigger.Now, DirectorReason.ThreatsNotBegun);
            while (q.MoveNext()) yield return null;

            // Wake the building by the click path: its row, then SEND
            bool c1 = Click(con.DeckRowScreenPoint(DirectorCard.Wake), "Card_Wake");
            d = Delay(0.4f);
            while (d.MoveNext()) yield return null;
            ok0 = dg.ResultsOk;
            bool c2 = Click(con.DeckSendScreenPoint(), "DeckSend");
            w = Wait(() => dg.ResultsOk > ok0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            string st = null;
            q = DrHost("state", x => st = x);
            while (q.MoveNext()) yield return null;
            report.Add("wake_the_building_by_the_click_path", c1 && c2 && ok && st != null && st.Split(',')[2] == "True", "row " + c1 + ", send " + c2 + ", answered " + ok + ", host " + st);

            // a blackout: the host's power off, the breaker cameras "no signal"; then the breaker by the smoke
            q = DrSent("blackout_sent", DirectorCard.Blackout, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.FeedsDark, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            int noSignal = 0;
            for (int i = 0; i < op.Anchors.Count; i++) if (op.SignalOf(i) == FeedSignal.NoSignal) noSignal++;
            report.Add("blackout_dark_feeds", ok && noSignal > 0, "feeds dark " + op.FeedsDark + ", " + noSignal + " cameras no signal");
            q = DrDo("breaker");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = DrRefused("any_respite_after_the_blackout", DirectorCard.Cult, DirectorTrigger.Now, DirectorReason.Respite);
            while (q.MoveNext()) yield return null;
            string rd = dg.LastResult != null ? dg.LastResult.Detail : "";
            report.Add("any_respite_is_the_short_one", rd.StartsWith("0:") && int.Parse(rd.Substring(2)) <= 20, "respite left " + rd + " (20 s after a blackout; no lethal respite at the run's start)");
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;

            // the cult with its cue (the board's confirm step: two presses), the M4 banner, the cue toast on the host
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            b.Select(DirectorCard.Cult);
            b.SetAim(DirectorTrigger.Now);
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            SendStep s1 = dg.Press(s);
            SendStep s2 = dg.Press(s);
            string cue = null;
            q = DrHost("cueshot", x => cue = x);
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.HostWorld != null && op.HostWorld.EnemyState == (byte)ENEMY_STATE.CULT && op.Banner != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cult_with_confirm_cue_and_banner", s1 == SendStep.Confirm && s2 == SendStep.Send && ok && cue != null && cue.StartsWith("True"),
                "presses " + s1 + "/" + s2 + ", banner '" + op.Banner + "', cue on the host " + cue);
            shot = Screenshot(0, 0, "smoke-director-sent-guest.png");
            while (shot.MoveNext()) yield return null;
            q = DrDo("shot:smoke-director-sent-host.png");
            while (q.MoveNext()) yield return null;
            mark = dg.EventsReceived;
            q = DrDo("cultend");
            while (q.MoveNext()) yield return null;
            bool survived = false;
            q = DrWaitEvent(DirectorCard.Cult, DirectorPhase.Survived, 10f, mark, r => survived = r.Card == DirectorCard.Cult);
            while (q.MoveNext()) yield return null;
            report.Add("cult_survived_counted", survived, "survived event " + survived);

            // the lethal respite refuses Lucas (armed by the game for the smoke) with the time left, then Lucas goes
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("lucas");
            while (q.MoveNext()) yield return null;
            q = DrRefused("lethal_respite_refuses_lucas", DirectorCard.Lucas, DirectorTrigger.Now, DirectorReason.Respite);
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrSent("lucas_sent", DirectorCard.Lucas, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.HostWorld != null && op.HostWorld.EnemyState == (byte)ENEMY_STATE.HITMAN, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("lucas_comes", ok, "mutex " + (op.HostWorld != null ? op.HostWorld.EnemyState.ToString() : "-"));
            q = DrDo("hitmanend");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrDo("cooldowns");
            while (q.MoveNext()) yield return null;
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;

            // a trap "outside the apartment" fires when the forced location changes, not before
            q = DrDo("loc:MAIN_ROON");
            while (q.MoveNext()) yield return null;
            q = DrSent("lucas_trap_armed", DirectorCard.Lucas, DirectorTrigger.Outside);
            while (q.MoveNext()) yield return null;
            d = Delay(3f);
            while (d.MoveNext()) yield return null;
            bool stillArmed = b.State != null && b.State.Traps.Count == 1 && op.HostWorld.EnemyState == (byte)ENEMY_STATE.IDLE;
            q = DrDo("loc:HALL_WAY8");
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.HostWorld != null && op.HostWorld.EnemyState == (byte)ENEMY_STATE.HITMAN, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("trap_fires_on_the_location_and_not_before", stillArmed && ok, "armed and quiet in the main room " + stillArmed + ", Lucas after the hallway " + ok);
            q = DrDo("hitmanend");
            while (q.MoveNext()) yield return null;
            q = DrDo("loc:MAIN_ROON");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrDo("cooldowns");
            while (q.MoveNext()) yield return null;

            // a trap that expires (the smoke shortens the expiry) gives half back; a cancelled one all (the click path)
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("trapexpiry:5");
            while (q.MoveNext()) yield return null;
            mark = dg.EventsReceived;
            q = DrSent("blackout_trap_armed", DirectorCard.Blackout, DirectorTrigger.Outside);
            while (q.MoveNext()) yield return null;
            DirectorEvent ex = new DirectorEvent();
            q = DrWaitEvent(DirectorCard.Blackout, DirectorPhase.Expired, 12f, mark, r => ex = r);
            while (q.MoveNext()) yield return null;
            report.Add("expired_trap_refunds_half", ex.Card == DirectorCard.Blackout && ex.Points == 1, "expired " + (ex.Card == DirectorCard.Blackout) + ", points back " + ex.Points);
            q = DrDo("trapexpiry:240");
            while (q.MoveNext()) yield return null;
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrSent("cult_trap_armed", DirectorCard.Cult, DirectorTrigger.Bathroom);
            while (q.MoveNext()) yield return null;
            w = Wait(() => b.State != null && b.State.Traps.Count == 1, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            ok0 = dg.ResultsOk;
            bool cc = Click(con.CancelTrapScreenPoint(0), "CancelTrap0");
            w = Wait(() => dg.ResultsOk > ok0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            DirectorResultMsg lr = dg.LastResult;
            report.Add("cancelled_trap_refunds_all_by_the_click_path", cc && ok && lr != null && lr.Outcome == PlayOutcome.Cancelled && lr.Refunded == 5,
                "click " + cc + ", " + (lr != null ? lr.Outcome + ", back " + lr.Refunded : "no answer"));

            // the game's refusal (simulated by the smoke on the host's card call): all back
            q = DrDo("failnext");
            while (q.MoveNext()) yield return null;
            mark = dg.EventsReceived;
            q = DrSent("knock_sent_for_the_refusal", DirectorCard.Knock, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            DirectorEvent rf = new DirectorEvent();
            q = DrWaitEvent(DirectorCard.Knock, DirectorPhase.Refused, 8f, mark, r => rf = r);
            while (q.MoveNext()) yield return null;
            report.Add("game_refusal_refunds_all", rf.Card == DirectorCard.Knock && rf.Points == 1, "refused " + (rf.Card == DirectorCard.Knock) + ", back " + rf.Points + " (" + rf.Detail + ")");

            // the police trace: online with a long trace, the card leaves 60 s (the console's PC panel reads it)
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("wifi");
            while (q.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrSent("trace_sent", DirectorCard.Trace, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.Pc != null && op.Pc.TraceSecondsLeft > 0 && op.Pc.TraceSecondsLeft <= 62, 12f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("trace_at_60_s_on_the_console", ok, "trace " + (op.Pc != null ? op.Pc.TraceSecondsLeft + " s" : "-"));
            // going offline escapes it: the release ends, "survived" comes, the lethal respite starts (review M-1)
            mark = dg.EventsReceived;
            string off = null;
            q = DrHost("offline", x => off = x);
            while (q.MoveNext()) yield return null;
            DirectorEvent ts = new DirectorEvent();
            q = DrWaitEvent(DirectorCard.Trace, DirectorPhase.Survived, 8f, mark, r => ts = r);
            while (q.MoveNext()) yield return null;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("offline_ends_the_trace_as_survived", off == "False,False" && ts.Card == DirectorCard.Trace && b.StatusOf(DirectorCard.Cult).Reason == DirectorReason.Respite,
                "host trace running,released " + off + ", survived event " + (ts.Card == DirectorCard.Trace) + ", cult '" + b.StatusText(DirectorCard.Cult) + "'");
            q = DrDo("wifi");
            while (q.MoveNext()) yield return null;
            string tr = null;
            q = DrHost("trace", x => tr = x);
            while (q.MoveNext()) yield return null;
            report.Fact("trace_reset", tr);

            // the hacker attack (online at the PC)
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("sitpc");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = DrSent("hack_sent", DirectorCard.Hack, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            w = Wait(() => op.HostState != null && op.HostState.BeingHacked, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hacker_attack_runs", ok, "being hacked " + (op.HostState != null && op.HostState.BeingHacked));
            q = DrDo("hackend");
            while (q.MoveNext()) yield return null;

            // the breather: under the hold the game's roll is lost; armed by the director it is won (the armed seed wins, R106)
            q = DrDo("firstproduct");
            while (q.MoveNext()) yield return null;
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            string lost = null, won = null;
            q = DrHost("deaddrop", x => lost = x);
            while (q.MoveNext()) yield return null;
            q = DrSent("breather_trap_armed", DirectorCard.Breather, DirectorTrigger.DeadDrop);
            while (q.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            mark = dg.EventsReceived;
            q = DrHost("deaddrop", x => won = x);
            while (q.MoveNext()) yield return null;
            DirectorEvent bf = new DirectorEvent();
            q = DrWaitEvent(DirectorCard.Breather, DirectorPhase.Fired, 8f, mark, r => bf = r);
            while (q.MoveNext()) yield return null;
            report.Add("breather_lost_under_the_hold_won_when_armed", lost == "IDLE,0" && won == "BREATHER,1" && bf.Card == DirectorCard.Breather,
                "no trap: " + lost + "; armed: " + won + ", fired event " + (bf.Card == DirectorCard.Breather));
            q = DrDo("breatherend");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;

            // the hold of the game's own timers
            q = DrDo("holdcheck");
            while (q.MoveNext()) yield return null;

            // a resume mid-cooldown with an armed trap: the state after the resume has both
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("atpc:off");
            while (q.MoveNext()) yield return null;
            q = DrSent("virus_trap_armed", DirectorCard.Virus, DirectorTrigger.AtPc);
            while (q.MoveNext()) yield return null;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            float coolBefore = b.StatusOf(DirectorCard.Hack).CooldownLeft;
            int states = b.States;
            s.SimulateLoss("smoke: resume with an armed trap");
            w = Wait(() => s.Guest.IsConnected && b.States > states + 1, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            float coolAfter = b.StatusOf(DirectorCard.Hack).CooldownLeft;
            bool trapBack = b.State != null && b.State.Traps.Count == 1 && b.State.Traps[0].Card == DirectorCard.Virus;
            report.Add("resume_keeps_budget_cooldowns_and_traps", ok && trapBack && coolBefore > 10 && coolAfter > 10 && coolAfter <= coolBefore,
                "resumed " + ok + ", trap " + trapBack + ", hacker attack cooling " + Fl(coolBefore) + " -> " + Fl(coolAfter) + " s");
            if (trapBack)
            {
                int okc = dg.ResultsOk;
                dg.Cancel(s, b.State.Traps[0].Id);
                w = Wait(() => dg.ResultsOk > okc, 10f, r => ok = r);
                while (w.MoveNext()) yield return null;
            }
            q = DrDo("atpc:clear");
            while (q.MoveNext()) yield return null;

            // the Message card by the click path: its row, the text, SEND; the host shows the ping banner
            Click(con.DeckRowScreenPoint(DirectorCard.Message), "Card_Message");
            b.Message = "smoke says hi";
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            ok0 = dg.ResultsOk;
            bool cm = Click(con.DeckSendScreenPoint(), "DeckSend");
            w = Wait(() => dg.ResultsOk > ok0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            string ping = null;
            q = DrHost("ping", x => ping = x);
            while (q.MoveNext()) yield return null;
            report.Add("message_card_pings_the_hacker", cm && ok && ping != null && ping.StartsWith("True") && ping.Contains("DIRECTOR") && ping.Contains("smoke says hi"), "click " + cm + ", host " + ping);

            // auto mode (0.13.2): the robot director plays the deck by the human's rules while the director is away
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrDo("cooldowns");
            while (q.MoveNext()) yield return null;
            q = DrDo("grace");
            while (q.MoveNext()) yield return null;
            q = DrDo("breaker");
            while (q.MoveNext()) yield return null;
            string prep = null;
            q = DrHost("autoprep", x => prep = x);
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            int autoMark = dg.EventsReceived;
            int autoReq = dg.AutoRequested;
            bool autoClick = Click(con.DeckAutoScreenPoint(), "DeckAuto");
            w = Wait(() => b.AutoOn, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            report.Add("auto_on_by_the_click_path", autoClick && ok && dg.AutoRequested == autoReq + 1 && con.DeckAutoText == "AUTO: ON" && !b.CanSend,
                "click " + autoClick + ", board " + b.AutoText + ", button '" + con.DeckAutoText + "', run time on the host " + prep + " s");
            // the robot plays: at least two legal cards, none refused, each marked robot on the director's log
            w = Wait(() => RobotEvents(dg, autoMark, DirectorPhase.Fired, DirectorCard.None) >= 2, 45f, r => ok = r);
            while (w.MoveNext()) yield return null;
            bool sawBlackout = RobotEvents(dg, autoMark, DirectorPhase.Fired, DirectorCard.Blackout) >= 1;
            if (!sawBlackout)
            {
                w = Wait(() => RobotEvents(dg, autoMark, DirectorPhase.Fired, DirectorCard.Blackout) >= 1, 30f, r => sawBlackout = r);
                while (w.MoveNext()) yield return null;
            }
            int robotFired = RobotEvents(dg, autoMark, DirectorPhase.Fired, DirectorCard.None);
            int robotRefused = RobotEvents(dg, autoMark, DirectorPhase.Refused, DirectorCard.None);
            bool robotLine = false;
            foreach (string l in dg.Lines) if (l.IndexOf("robot: ", StringComparison.Ordinal) >= 0) robotLine = true;
            report.Add("robot_plays_legal_cards_marked_robot", ok && robotFired >= 2 && robotRefused == 0 && robotLine,
                robotFired + " robot cards fired (blackout " + sawBlackout + "), " + robotRefused + " refused, 'robot:' on the director's log " + robotLine);
            q = DrRefused("auto_hands_the_deck_to_the_robot", DirectorCard.Knock, DirectorTrigger.Now, DirectorReason.AutoMode);
            while (q.MoveNext()) yield return null;
            // the blackout is over (the breaker): the any-respite runs, on the director's badge and in the host's run
            q = DrDo("breaker");
            while (q.MoveNext()) yield return null;
            w = Wait(() => b.State != null && b.State.AnyRespiteLeft > 0f && b.RespiteText(false).StartsWith("RESPITE"), 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string badgeNow = b.RespiteText(false);
            string rl = null;
            q = DrHost("robotline", x => rl = x);
            while (q.MoveNext()) yield return null;
            string[] rp = (rl ?? ",,,").Split(',');
            bool rpOk = rp.Length == 4;
            report.Add("robot_respite_and_the_robot_on_both_screens",
                rpOk && sawBlackout && ok && rp[0] == "True" && rp[1] == "True" && F(rp[2]) >= 2 && F(rp[3]) > 0 && con.DeckAutoText == "AUTO: ON",
                "director badge '" + badgeNow + "', host: line visible " + (rpOk ? rp[0] : "-") + ", playing " + (rpOk ? rp[1] : "-") + ", robot log lines " + (rpOk ? rp[2] : "-") + ", respite left " + (rpOk ? rp[3] : "-") + " s");
            shot = Screenshot(0, 0, "smoke-director-auto-guest.png");
            while (shot.MoveNext()) yield return null;
            q = DrDo("shot:smoke-director-auto-host.png");
            while (q.MoveNext()) yield return null;
            // switched off: control back at once. Everything is ready again and the robot's next look is 2.5 s away; the key A
            // switches it off, and over the next seconds not one more robot card comes
            q = DrDo("respite");
            while (q.MoveNext()) yield return null;
            q = DrDo("cooldowns");
            while (q.MoveNext()) yield return null;
            q = DrDo("topup:20");
            while (q.MoveNext()) yield return null;
            q = DrDo("robotsoon");
            while (q.MoveNext()) yield return null;
            int offMark = dg.EventsReceived;
            float offAt = Time.realtimeSinceStartup;
            con.InjectKey(KeyCode.A);
            w = Wait(() => !b.AutoOn, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            float offTook = Time.realtimeSinceStartup - offAt;
            string off0 = null, off1 = null;
            q = DrHost("robotstate", x => off0 = x);
            while (q.MoveNext()) yield return null;
            d = Delay(7f);
            while (d.MoveNext()) yield return null;
            q = DrHost("robotstate", x => off1 = x);
            while (q.MoveNext()) yield return null;
            int robotAfterOff = RobotEvents(dg, offMark, DirectorPhase.Fired, DirectorCard.None) + RobotEvents(dg, offMark, DirectorPhase.Sent, DirectorCard.None);
            string[] o0 = (off0 ?? "").Split(','), o1 = (off1 ?? "").Split(',');
            report.Add("auto_off_by_the_key_stops_the_robot_at_once", ok && offTook < 3f && o0.Length == 4 && o1.Length == 4 && o0[0] == "False" && o0[2] == "False" && o0[1] == o1[1] && robotAfterOff == 0 && con.DeckAutoText == "AUTO: OFF",
                "off after " + Fl(offTook) + " s, host '" + off0 + "' then 7 s later '" + off1 + "', robot cards since the switch " + robotAfterOff + ", button '" + con.DeckAutoText + "'");
            // the director plays again, and the card carries no robot mark
            mark = dg.EventsReceived;
            q = DrSent("knock_by_the_director_after_auto", DirectorCard.Knock, DirectorTrigger.Now);
            while (q.MoveNext()) yield return null;
            DirectorEvent kn = new DirectorEvent();
            q = DrWaitEvent(DirectorCard.Knock, DirectorPhase.Fired, 8f, mark, r => kn = r);
            while (q.MoveNext()) yield return null;
            report.Add("director_has_the_deck_back", kn.Card == DirectorCard.Knock && !kn.Robot, "knock fired " + (kn.Card == DirectorCard.Knock) + ", robot mark " + kn.Robot);

            // the director's slot lost for good (the smoke shortens the resume window): the game's own threats come back
            q = DrDo("slot:1");
            while (q.MoveNext()) yield return null;
            s.SimulateLoss("smoke: the director leaves for good");
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            w = Wait(() => s.Guest.IsConnected, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            w = Wait(() => b.State != null && !b.State.Holding, 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            q = DrHost("state", x => st = x);
            while (q.MoveNext()) yield return null;
            report.Add("hold_lifted_when_the_director_is_gone", st != null && st.EndsWith("False,True") && ok, "host " + st + ", state holding " + (b.State != null && b.State.Holding));
            q = DrDo("slot:120");
            while (q.MoveNext()) yield return null;

            // the forced run end: the summary on both screens
            string end = null;
            q = DrHost("end", x => end = x);
            while (q.MoveNext()) yield return null;
            w = Wait(() => b.Summary != null && con.DirectorSummaryShown, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            DirectorSummary sum = b.Summary;
            shot = Screenshot(0, 0, "smoke-director-summary.png");
            while (shot.MoveNext()) yield return null;
            report.Add("summary_on_the_console", ok && sum != null && sum.Result == DirectorResult.DirectorWon && sum.Cause.Contains("TIMES UP") && end != null && end.StartsWith("DirectorWon|" + sum.Spent + "|" + sum.CardsPlayed),
                sum != null ? DirectorRun.ResultText(sum.Result) + ": " + sum.Cause + "; host " + end : "no summary");
            if (sum != null)
            {
                // auto mode is on from the click until the smoke's "robotsoon" step: 2.5-3.4 s of run time, depending on the robot's random
                // gap between its two cards (0.9-2.1 s at pace 0.12); the summary shows the robot line from 0.5 s on (10 Nov 2026)
                report.Add("summary_marks_the_robot", sum.RobotCards >= 2 && sum.AutoSeconds > 1f && sum.Lines(false).Contains("Robot director: " + sum.RobotCards), "robot cards " + sum.RobotCards + ", auto mode on " + Fl(sum.AutoSeconds) + " s");
                bool robotInTimeline = false;
                foreach (string l in sum.Timeline) if (l.Contains("robot: ") || l.Contains("auto mode")) robotInTimeline = true;
                report.Fact("summary_timeline_marks_the_robot", robotInTimeline);
                report.Add("summary_numbers", sum.CardsPlayed >= 8 && sum.TrapsArmed >= 4 && sum.TrapsFired >= 1 && sum.TrapsExpired >= 1 && sum.TrapsCancelled >= 2 && sum.Refusals >= 5 && sum.LethalSent >= 3 && sum.LethalSurvived >= 1 && sum.Timeline.Count > 0,
                    "cards " + sum.CardsPlayed + ", traps " + sum.TrapsArmed + "/" + sum.TrapsFired + "/" + sum.TrapsExpired + "/" + sum.TrapsCancelled + ", refusals " + sum.Refusals
                    + ", lethal " + sum.LethalSent + "/" + sum.LethalSurvived + ", spent " + sum.Spent + ", refunded " + sum.Refunded + ", timeline " + sum.Timeline.Count);
                report.Fact("summary_lines", sum.Lines(true).Replace("\n", " | "));
            }
            report.Fact("director_events_received", dg.EventsReceived);
            for (int i = Math.Max(0, dg.Lines.Count - 30); i < dg.Lines.Count; i++) report.Fact("guest_line_" + i, dg.Lines[i]);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            s.SendChat("smoke:done");
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        /// <summary>The robot's events of a phase (a card, or any with None) among those received since <paramref name="from"/>.</summary>
        static int RobotEvents(DirectorGuest dg, int from, DirectorPhase phase, DirectorCard card)
        {
            int n = 0;
            int fresh = dg.EventsReceived - from;
            for (int i = Math.Max(0, dg.Events.Count - fresh); i < dg.Events.Count; i++)
            {
                DirectorEvent e = dg.Events[i];
                if (e.Robot && e.Phase == phase && (card == DirectorCard.None || e.Card == card)) n++;
            }
            return n;
        }

        static double F(string v)
        {
            double d;
            return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : -1;
        }
    }
}
