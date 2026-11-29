using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "anomaly" ("Operator + anomalies", two instances over TCP loopback, mode Operator, the host with -mp-anomalies=on
    /// and -mp-nosave, its scheduler replaced by forced spawns). For every type and variant on real default cameras the guest
    /// captures its feed before and after (BepInEx/wttg2mp/smoke-anomaly-&lt;tag&gt;-before/after.png and the console's screen),
    /// checks the picture changed, has the host capture the same camera in its own world (-host.png, it must match the guest's
    /// before), checks the host's world is unchanged by the spawn and that every touched object is back after the renders,
    /// reports it correctly and checks the picture is clean again; the console's screen must show the change inside its
    /// picture (the camera's frame on the big view, review M-2). Then: the report card's click and key paths, the reference
    /// view, a wrong report and the 30 s lock (a report during the lock is refused with the remaining time), a resume
    /// mid-anomaly, the host's pause (the anomaly clock stands still, review M-1), coins on and off, switch 1 off, the meter's
    /// stages, the limit before the threats (a blackout) and after them (a real threat), the 8-minute cooldown (holding), the
    /// hitman rung and his DeSpawn postfix (review M-3), the frame rate with six anomalies, and the score at a forced run end
    /// on both screens. Control lines: "smoke:an:&lt;cmd&gt;" -> "smoke:aack:&lt;cmd&gt;:&lt;detail&gt;".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ---------------------------------------------------------------- host

        FeedRig hostRig;
        NightVision hostNv;

        IEnumerator AnomalyHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            AnomalyHost ah = plugin.AnomalyHost;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_with_anomalies", ok && s.Mode == ModeId.Operator && plugin.AnomalySettingsNow.On, s.StatusText + ", " + plugin.AnomalySettingsNow.Describe());
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke anomaly host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            ah.SchedulerOff = true;
            w = Wait(() => ah.Run != null && ah.ConsoleOn && s.Host.GuestReady, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("run_and_console_on", ok, ah.Run != null ? ah.Run.Settings.Describe() + ", console on " + ah.ConsoleOn : "no run");
            if (!ok) yield break;

            float giveUp = Time.realtimeSinceStartup + 1300f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                TraceSafety();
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
                if (!line.StartsWith("smoke:an:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:an:".Length);
                string detail = null;
                if (cmd == "end")
                {
                    // the forced run end: a game over through the game's own UI (the host's kill prefix scores the run)
                    UIManager.TriggerGameOver("SMOKE: THE NIGHT IS OVER");
                    IEnumerator d = Delay(2.5f);
                    while (d.MoveNext()) yield return null;
                    IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-score-host.png");
                    while (shot.MoveNext()) yield return null;
                    ScoreCard c = ah.LastScore;
                    report.Add("host_score_card_shown", c != null && plugin.Toasts.ScoreVisible, c != null ? c.Points + " points, grade " + c.Grade : "none");
                    detail = c != null ? CardText(c) : "none";
                }
                else detail = AnomalyCommand(cmd);
                yield return null;
                yield return null; // this frame's anomaly messages go out first
                s.SendChat("smoke:aack:" + cmd + ":" + (detail ?? ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("anomalies_spawned", ah.Spawned);
            report.Fact("reports", ah.Reports);
            report.Fact("coins_paid", ah.CoinsPaid);
            report.Fact("danger_states_sent", ah.DangerSent);
            report.Fact("snapshots_sent", ah.SnapshotsSent);
            report.Fact("cues_for_the_hacker", ah.Cues);
            report.Fact("hitman_disarms", Escalation.HitmanDisarms);
            report.Add("host_escalated_three_times", ah.Escalations >= 3, ah.Escalations + " escalations, last " + ah.LastThreat + " (" + ah.LastThreatDetail + ")");
            report.Add("host_never_raided", EnemyManager.State != ENEMY_STATE.POILCE && !safetyDisconnect, "enemy mutex " + EnemyManager.State);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            if (hostRig != null) hostRig.Destroy();
            if (hostNv != null) hostNv.Destroy();
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        static string CardText(ScoreCard c)
        {
            return c.Spawned + "," + c.Found + "," + c.Missed + "," + c.FalseReports + "," + c.Escalations + "," + c.Points + "," + c.Best + "," + c.Grade;
        }

        /// <summary>The host's world as text: power, every switch, every door, the enemy mutex, coins and the actors' parts.</summary>
        string HostDigest()
        {
            WorldState w = plugin.HostSync.Current;
            var sb = new StringBuilder();
            sb.Append("power ").Append(w.PowerOn).Append(" enemy ").Append(EnemyManager.State).Append(" coins ").Append(CurrencyManager.CurrentCurrency.ToString("0.##", Inv));
            var lights = new List<int>(w.Lights.Keys);
            lights.Sort();
            foreach (int id in lights) sb.Append(" L").Append(id).Append(w.Lights[id] ? "+" : "-");
            var doors = new List<string>(w.Doors.Keys);
            doors.Sort(string.CompareOrdinal);
            foreach (string d in doors) sb.Append(' ').Append(d).Append('=').Append(w.Doors[d]);
            foreach (ActorDef a in plugin.ActorsHost.Registry.All) sb.Append(' ').Append(a.Id.Length > 6 ? a.Id.Substring(0, 6) : a.Id).Append(Mask(a));
            return sb.ToString();
        }

        string AnomalyCommand(string cmd)
        {
            MpSession s = plugin.Session;
            AnomalyHost ah = plugin.AnomalyHost;
            try
            {
                if (cmd.StartsWith("spawn|", StringComparison.Ordinal))
                {
                    // spawn|<type>|<variant>|<target>|<extra> (targets like "cam:Hall 3" hold a colon)
                    string[] f = cmd.Split('|');
                    AnomalyInfo a = ah.Force(s, (AnomalyType)int.Parse(f[1], Inv), byte.Parse(f[2], Inv), f[3], f.Length > 4 ? f[4] : "");
                    return a != null ? a.Id.ToString(Inv) : "none";
                }
                string[] p = cmd.Split(':');
                switch (p[0])
                {
                    case "digest":
                        return HostDigest();
                    case "hostshot":
                    {
                        // hostshot:<camera name>:<file>[:ir]
                        if (hostRig == null)
                        {
                            Camera main;
                            CameraManager.Get(CAMERA_ID.MAIN, out main);
                            hostNv = new NightVision();
                            hostNv.Build();
                            hostRig = new FeedRig();
                            hostRig.Build(CameraTable.Defaults(), main, hostNv, long.MaxValue);
                        }
                        int cam = CameraTable.Defaults().FindIndex(a => a.Name == p[1]);
                        Texture2D t = hostRig.CaptureTexture(cam, p.Length > 3 && p[3] == "ir");
                        if (t == null) return "no capture";
                        File.WriteAllBytes(Path.Combine(Plugin.DataDir, p[2]), ImageConversion.EncodeToPNG(t));
                        UnityEngine.Object.Destroy(t);
                        return "ok";
                    }
                    case "clearall":
                        ah.ClearAll(s);
                        return "ok";
                    case "reportsclear":
                        ah.SetReportsClear(p[1] == "on");
                        return "ok";
                    case "coins":
                        ah.SetCoins(int.Parse(p[1], Inv));
                        return "ok";
                    case "coins?":
                        return CurrencyManager.CurrentCurrency.ToString("0.##", Inv);
                    case "age":
                        ah.ForceAge(double.Parse(p[1], Inv));
                        return "ok";
                    case "activate":
                        GameManager.StageManager.ManuallyActivateThreats();
                        return Escalation.ReadGates().ThreatsActivated.ToString();
                    case "state":
                        return EnemyManager.State + "," + EnvironmentManager.PowerState + "," + ah.Escalations + "," + ah.LastThreat + "," + (ah.Run != null ? ah.Run.Danger.Stage + "," + ah.Run.Planner.Holding + "," + ah.Run.Active.Count : "-");
                    case "poweron":
                        EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                        return EnvironmentManager.PowerState.ToString();
                    case "cultend":
                        return EndCult();
                    case "hitmanend":
                        return ThreatCommand("hitmanend");
                    case "cooldown":
                        if (ah.Run != null) ah.Run.Planner.ClearCooldown();
                        return "ok";
                    case "pause":
                    {
                        // the game's pause menu without its UI: the flag, the game state and the time scale
                        bool on = p[1] == "on";
                        Traverse.Create(GameManager.PauseManager).Field("paused").SetValue(on);
                        StateManager.GameState = on ? GAME_STATE.PAUSED : GAME_STATE.LIVE;
                        Time.timeScale = on ? 0f : 1f;
                        return ah.Paused.ToString();
                    }
                    case "clock":
                        return ah.RunNow.ToString("0.000", Inv) + "," + (ah.Run != null && ah.Run.Active.Count > 0 ? ah.Run.Active[0].VisibleAge.ToString("0.000", Inv) : "-1")
                            + "," + (ah.Run != null ? ah.Run.Active.Count : 0);
                    case "hitman":
                        return ah.SendThreat(s, EscalationThreat.Hitman) + "," + ah.LastThreatDetail;
                    case "hitmanvisitend":
                        return HitmanVisitEnd();
                    default:
                        report.Add("host_command_known", false, cmd);
                        return null;
                }
            }
            catch (Exception e)
            {
                report.Add("host_command_" + cmd.Split(':')[0], false, (e.InnerException ?? e).ToString());
                return "error";
            }
        }

        /// <summary>Ends the hitman's visit the way the game does (his DeSpawn) and reads what the postfix left.</summary>
        static string HitmanVisitEnd()
        {
            string before = EnemyManager.State.ToString();
            if (EnemyManager.State == ENEMY_STATE.HITMAN)
            {
                HitmanBehaviour.Ins.KillPatrol();
                HitmanBehaviour.Ins.KillWalk();
                HitmanBehaviour.Ins.DeSpawn();
                EnemyManager.HitManManager.DeSpawn();
            }
            Traverse hm = Traverse.Create(EnemyManager.HitManManager);
            return before + "," + EnemyManager.State + "," + Escalation.HitmanDisarms + "," + hm.Field("fireWindowActive").GetValue<bool>() + "," + hm.Field("hitmanActivated").GetValue<bool>();
        }

        // ---------------------------------------------------------------- guest

        sealed class TypeCase
        {
            public string Tag;
            public AnomalyType Type;
            public byte Variant;
            public string Target, Extra = "", Camera;
            public bool Screens;
        }

        static List<TypeCase> TypeCases()
        {
            return new List<TypeCase>
            {
                new TypeCase { Tag = "missing", Type = AnomalyType.Missing, Target = "lobby.chair1", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "moved", Type = AnomalyType.Moved, Variant = AnomalyVariant.MovedShift, Target = "apartment.chaircomputer", Camera = "Desk", Screens = true },
                new TypeCase { Tag = "moved-turn", Type = AnomalyType.Moved, Variant = AnomalyVariant.MovedTurn, Target = "lobby.couch", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "extra", Type = AnomalyType.Extra, Target = "lobby.chair2", Extra = "lobby.spot9", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "changed", Type = AnomalyType.Changed, Target = "lobby.couch", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "door", Type = AnomalyType.Door, Variant = AnomalyVariant.DoorWide, Target = "maintenance.door", Camera = "Maintenance room", Screens = true },
                new TypeCase { Tag = "light-dead", Type = AnomalyType.Light, Variant = AnomalyVariant.LightDead, Target = "lobby.lamplobbylightsceillight1", Camera = "Lobby wide", Screens = true },
                new TypeCase { Tag = "light-red", Type = AnomalyType.Light, Variant = AnomalyVariant.LightRed, Target = "hall5.lampfloor5halllight4", Camera = "Hall 5", Screens = true },
                new TypeCase { Tag = "light-flicker", Type = AnomalyType.Light, Variant = AnomalyVariant.LightFlicker, Target = "hall3.lampfloor3halllight4", Camera = "Hall 3" },
                new TypeCase { Tag = "figure", Type = AnomalyType.Figure, Target = "lobby.spot9", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "strange-upside-down", Type = AnomalyType.Strange, Variant = AnomalyVariant.StrangeUpsideDown, Target = "lobby.chair1", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "strange-floating", Type = AnomalyType.Strange, Variant = AnomalyVariant.StrangeFloating, Target = "bathroom.laundryhamper", Camera = "Bathroom", Screens = true },
                new TypeCase { Tag = "strange-on-its-side", Type = AnomalyType.Strange, Variant = AnomalyVariant.StrangeOnItsSide, Target = "lobby.vase2", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "strange-big", Type = AnomalyType.Strange, Variant = AnomalyVariant.StrangeBig, Target = "deaddroproom.garbagecan3", Camera = "Dead drop room", Screens = true },
                new TypeCase { Tag = "fault-static", Type = AnomalyType.CameraFault, Variant = AnomalyVariant.FaultStatic, Target = "cam:Lobby", Camera = "Lobby", Screens = true },
                new TypeCase { Tag = "fault-frozen", Type = AnomalyType.CameraFault, Variant = AnomalyVariant.FaultFrozen, Target = "cam:Lobby wide", Camera = "Lobby wide", Screens = true },
                new TypeCase { Tag = "fault-wrong-room", Type = AnomalyType.CameraFault, Variant = AnomalyVariant.FaultWrongRoom, Target = "cam:Hall 3", Extra = "Hall 6", Camera = "Hall 3", Screens = true },
                // a second area per type (plan "Done when": every type on at least two areas)
                new TypeCase { Tag = "missing-2", Type = AnomalyType.Missing, Target = "bathroom.toilet", Camera = "Bathroom", Screens = true },
                new TypeCase { Tag = "moved-2", Type = AnomalyType.Moved, Variant = AnomalyVariant.MovedShift, Target = "maintenance.stool", Camera = "Maintenance room", Screens = true },
                new TypeCase { Tag = "extra-2", Type = AnomalyType.Extra, Target = "maintenance.stool", Extra = "maintenance.spot8", Camera = "Maintenance room", Screens = true },
                new TypeCase { Tag = "changed-2", Type = AnomalyType.Changed, Target = "deaddroproom.shelves", Camera = "Dead drop room", Screens = true },
                new TypeCase { Tag = "door-2", Type = AnomalyType.Door, Variant = AnomalyVariant.DoorAjar, Target = "hall10.doorexit1", Camera = "Stairs top", Screens = true },
                new TypeCase { Tag = "light-2", Type = AnomalyType.Light, Variant = AnomalyVariant.LightDead, Target = "stairwell.lampstairwellpointlight20", Camera = "Stairs bottom", Screens = true },
                new TypeCase { Tag = "figure-2", Type = AnomalyType.Figure, Target = "hall5.spot46", Camera = "Hall 5", Screens = true },
                new TypeCase { Tag = "fault-2", Type = AnomalyType.CameraFault, Variant = AnomalyVariant.FaultStatic, Target = "cam:Hall 1", Camera = "Hall 1" },
            };
        }

        readonly Dictionary<ReportOutcome, int> outcomes = new Dictionary<ReportOutcome, int>();

        IEnumerator AnomalyGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            UI.OperatorConsole con = plugin.Console;
            AnomalyGuest an = op.Anomalies;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            AnomalySettings welcome = s.Guest != null && s.Guest.Welcome != null ? s.Guest.Welcome.Anomalies : null;
            report.Add("joined_with_the_variant_in_welcome", ok && welcome != null && welcome.On, welcome != null ? welcome.Describe() : "no settings in Welcome");
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => op.Engaged && con.Visible && an.On && an.Board.Snapshots >= 1 && an.References >= op.Anchors.Count, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_with_the_variant", ok, "snapshots " + an.Board.Snapshots + ", " + an.Board.Settings.Describe() + ", reference frames " + an.References + "/" + op.Anchors.Count);
            if (!ok) yield break;
            Screen.SetResolution(1280, 720, false);
            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;
            IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-console.png");
            while (shot.MoveNext()) yield return null;

            // ---- every type and variant
            int typesOk = 0;
            var failed = new List<string>();
            foreach (TypeCase c in TypeCases())
            {
                bool pass = false;
                string detail = null;
                IEnumerator t = TypeStep(c, (p, dt) =>
                {
                    pass = p;
                    detail = dt;
                });
                while (t.MoveNext()) yield return null;
                report.Add("type_" + c.Tag, pass, detail);
                if (pass) typesOk++;
                else failed.Add(c.Tag);
                IEnumerator cl = AnDoes("clearall", null);
                while (cl.MoveNext()) yield return null;
                d = Delay(0.6f);
                while (d.MoveNext()) yield return null;
            }
            report.Fact("types_rendered", typesOk + " of " + TypeCases().Count + (failed.Count > 0 ? " (failed: " + string.Join(", ", failed.ToArray()) + ")" : ""));
            report.Add("render_scoped_nothing_left_between_renders", an.Stage.Mismatches == 0, an.Stage.Mismatches + " frames with a touched object not back, " + an.Stage.Applies + " applies, " + an.Stage.Restores + " restores");
            report.Add("the_mirror_made_no_corrections", gm.ActionErrors == 0, gm.ActionsDone + " mirror actions, " + gm.ActionErrors + " errors");

            // ---- the report card's click path and key path
            IEnumerator k = ReportPaths(op, con, an);
            while (k.MoveNext()) yield return null;

            // ---- the reference view (Normal: allowed)
            uint rid = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair4", "", v => rid = v);
            while (sp.MoveNext()) yield return null;
            op.Select(Cam(op, "Lobby wide"));
            con.ForceReference = true;
            d = Delay(0.8f);
            while (d.MoveNext()) yield return null;
            bool refShown = con.ReferenceShown;
            shot = Screenshot(0, 0, "smoke-anomaly-reference.png");
            while (shot.MoveNext()) yield return null;
            con.ForceReference = false;
            report.Add("reference_view_on_tab", refShown && an.ReferenceAllowed, "reference shown " + refShown + ", allowed " + an.ReferenceAllowed);
            IEnumerator q = Report(an, op, "Lobby wide", AnomalyType.Missing, ReportOutcome.Correct, "reference_then_report");
            while (q.MoveNext()) yield return null;

            // ---- a wrong report, the lock, a report during the lock, the end of the lock
            IEnumerator l = LockStep(op, con, an, s);
            while (l.MoveNext()) yield return null;

            // ---- a resume mid-anomaly: the snapshot restores the anomalies, the lock and the meter
            IEnumerator rs = ResumeStep(op, an, s);
            while (rs.MoveNext()) yield return null;

            // ---- the host's pause: the anomaly clock stands still, reports wait (review M-1)
            IEnumerator ps = PauseStep(op, an, s);
            while (ps.MoveNext()) yield return null;

            // ---- coins on and off (switch 2)
            IEnumerator cs = CoinsStep(op, an);
            while (cs.MoveNext()) yield return null;

            // ---- switch 1 off: reports confirm, no lock, false alarms
            IEnumerator so = SwitchOffStep(op, an);
            while (so.MoveNext()) yield return null;

            // ---- the meter's stages, the limit before and after the threats, the cooldown
            IEnumerator ms = MeterStep(op, con, an);
            while (ms.MoveNext()) yield return null;

            // ---- frame rate with six anomalies
            IEnumerator f = AnomalyFps(op, an);
            while (f.MoveNext()) yield return null;

            // ---- the score at a forced run end (both screens)
            int resets = an.Clears(ClearCause.Reset);
            string hostCard = null;
            IEnumerator e = AnDoes("end", v => hostCard = v);
            while (e.MoveNext()) yield return null;
            w = Wait(() => an.Board.ScoreVersion > 0, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.2f);
            while (d.MoveNext()) yield return null;
            ScoreCard gc = an.Board.Score;
            bool shownCard = con.ScoreShown;
            shot = Screenshot(0, 0, "smoke-anomaly-score.png");
            while (shot.MoveNext()) yield return null;
            int found = Count(ReportOutcome.Correct) + Count(ReportOutcome.Confirmed), wrong = Count(ReportOutcome.Wrong);
            string expect = "found " + found + ", false " + wrong + ", missed (resets) " + resets + ", escalations 3";
            report.Add("score_card_on_both_screens", ok && gc != null && shownCard && hostCard == CardText(gc),
                "guest " + (gc != null ? CardText(gc) : "none") + ", host " + hostCard + ", card shown " + shownCard);
            report.Add("score_numbers_as_expected", gc != null && gc.Found == found && gc.FalseReports == wrong && gc.Missed == resets && gc.Escalations == 3
                && gc.Points == AnomalyCheck.Points(gc), expect + "; card " + (gc != null ? CardText(gc) : "none"));

            report.Fact("acks_sent", an.AcksSent);
            report.Fact("ack_failures", an.AckFailures + (an.LastAckFailure != null ? " (last: " + an.LastAckFailure + ")" : ""));
            report.Fact("reports_sent", an.ReportsSent);
            report.Fact("figure", Silhouette.Source ?? "not built");
            report.Fact("beeps", an.Beeps);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);

            // the host's game is over: the guest follows to the title (R4); the save stays untouched
            w = Wait(() => GameBridge.Phase == GamePhase.Title, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_follows_the_host_to_the_title", ok, "phase " + GameBridge.Phase);
            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            GameBridge.SaveFileState after = GameBridge.ProbeSaveFile();
            report.Add("save_file_untouched", saveBefore.SameAs(after), saveBefore + " -> " + after);
            report.Add("continue_as_before", DataManager.ContinuedGame == continueBefore, null);
        }

        int Count(ReportOutcome o)
        {
            int n;
            return outcomes.TryGetValue(o, out n) ? n : 0;
        }

        static int Cam(OperatorGuest op, string name)
        {
            for (int i = 0; i < op.Anchors.Count; i++) if (op.Anchors[i].Name == name) return i;
            return 0;
        }

        /// <summary>A host command; <paramref name="got"/> receives the detail.</summary>
        IEnumerator AnDoes(string cmd, Action<string> got)
        {
            plugin.Session.SendChat("smoke:an:" + cmd);
            string ack = null;
            bool ok = false;
            IEnumerator w = Wait(() => (ack = TakeInbox("smoke:aack:" + cmd + ":")) != null, 25f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok)
            {
                report.Add("host_did_" + cmd.Split(':')[0], false, "no ack");
                yield break;
            }
            if (got != null) got(ack.Substring(("smoke:aack:" + cmd + ":").Length));
        }

        IEnumerator Spawn(AnomalyType t, byte variant, string target, string extra, Action<uint> got)
        {
            string id = null;
            AnomalyGuest an = plugin.OperatorGuest.Anomalies;
            int fails = an.AckFailures;
            IEnumerator c = AnDoes("spawn|" + (int)t + "|" + variant + "|" + target + "|" + extra, v => id = v);
            while (c.MoveNext()) yield return null;
            uint n;
            if (id == null || !uint.TryParse(id, out n)) n = 0;
            bool ok = false;
            IEnumerator w = Wait(() => n == 0 || an.Stage.Has(n) || an.AckFailures > fails, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            got(n);
        }

        /// <summary>The camera as the operator sees it: infrared when its area is dark (the night alley, the stairwell).</summary>
        static Texture2D Capture(OperatorGuest op, int cam) { return op.Feeds.CaptureTexture(cam, op.SignalOf(cam) == FeedSignal.Infrared); }

        static void Save(Texture2D t, string file)
        {
            if (t != null) File.WriteAllBytes(Path.Combine(Plugin.DataDir, file), ImageConversion.EncodeToPNG(t));
        }

        static int Diff(Texture2D a, Texture2D b)
        {
            if (a == null || b == null || a.width != b.width || a.height != b.height) return -1;
            Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
            int n = 0;
            for (int i = 0; i < pa.Length; i++)
                if (Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b) > 30) n++;
            return n;
        }

        /// <summary>One type case: before, spawn, after, the host's picture, the host's world, the restore, a correct report, clean.</summary>
        IEnumerator TypeStep(TypeCase c, Action<bool, string> result)
        {
            OperatorGuest op = plugin.OperatorGuest;
            AnomalyGuest an = op.Anomalies;
            int cam = Cam(op, c.Camera);
            bool fault = c.Type == AnomalyType.CameraFault;
            bool frozen = fault && c.Variant == AnomalyVariant.FaultFrozen;
            // a frozen thumbnail is watched from another camera of its page (the selected camera has no thumbnail)
            int watch = frozen ? Cam(op, "Lobby entrance") : cam;
            op.ShowPage(op.Board.PageOf(cam));
            op.Select(watch);
            IEnumerator d = Delay(1.0f);
            while (d.MoveNext()) yield return null;
            string digest0 = null;
            IEnumerator h = AnDoes("digest", v => digest0 = v);
            while (h.MoveNext()) yield return null;
            Texture2D before = Capture(op, cam), before2 = Capture(op, cam);
            int noise = Diff(before, before2);
            Save(before, "smoke-anomaly-" + c.Tag + "-before.png");
            if (c.Screens)
            {
                op.Select(cam);
                d = Delay(0.4f);
                while (d.MoveNext()) yield return null;
                IEnumerator s0 = Screenshot(0, 0, "smoke-anomaly-" + c.Tag + "-before-screen.png");
                while (s0.MoveNext()) yield return null;
                s0 = Screenshot(0, 0, "smoke-anomaly-" + c.Tag + "-before2-screen.png"); // the screen's own noise (grain, lamps)
                while (s0.MoveNext()) yield return null;
                if (frozen) op.Select(watch);
            }
            int rendersBefore = op.Feeds.RenderCount(cam);
            int fails = an.AckFailures;
            uint id = 0;
            IEnumerator sp = Spawn(c.Type, c.Variant, c.Target, c.Extra, v => id = v);
            while (sp.MoveNext()) yield return null;
            if (id == 0 || !an.Stage.Has(id))
            {
                result(false, "not rendered: id " + id + ", ack failures " + fails + " -> " + an.AckFailures + " (" + an.LastAckFailure + ")");
                Destroy(before, before2);
                yield break;
            }
            d = Delay(fault ? 2.6f : 0.5f);
            while (d.MoveNext()) yield return null;
            Texture2D after = Capture(op, cam);
            int changed = Diff(before, after);
            for (int tries = 0; tries < 6 && c.Type == AnomalyType.Light && c.Variant == AnomalyVariant.LightFlicker && changed < noise + 40; tries++)
            {
                // a flicker is dark only part of the time: look again
                d = Delay(0.11f);
                while (d.MoveNext()) yield return null;
                Destroy(after);
                after = Capture(op, cam);
                changed = Diff(before, after);
            }
            Save(after, "smoke-anomaly-" + c.Tag + "-after.png");
            float meanB = FeedRig.MeanOf(before.GetPixels32()), meanA = FeedRig.MeanOf(after.GetPixels32());
            string detail = "";
            bool seen;
            if (!fault)
            {
                seen = changed >= noise + 40;
                detail = changed + " px changed (noise " + noise + ", mean " + meanB.ToString("0.000", Inv) + " -> " + meanA.ToString("0.000", Inv) + ")";
            }
            else
            {
                int rendersAfter = op.Feeds.RenderCount(cam);
                if (c.Variant == AnomalyVariant.FaultStatic) seen = an.Stage.Static(cam);
                else if (c.Variant == AnomalyVariant.FaultFrozen) seen = an.Stage.Frozen(cam) && rendersAfter == rendersBefore && rendersBefore > 0;
                else seen = an.Stage.SourceOf(cam) == Cam(op, c.Extra);
                detail = "fault " + AnomalyVariant.Name(c.Type, c.Variant) + " on camera " + (cam + 1) + ": static " + an.Stage.Static(cam) + ", frozen " + an.Stage.Frozen(cam)
                    + " (thumbnail renders " + rendersBefore + " -> " + rendersAfter + "), shows camera " + (an.Stage.SourceOf(cam) + 1);
                op.Select(cam);
                d = Delay(0.6f);
                while (d.MoveNext()) yield return null;
                if (c.Variant == AnomalyVariant.FaultWrongRoom)
                {
                    Camera main;
                    CameraManager.Get(CAMERA_ID.MAIN, out main);
                    float dist = (main.transform.position - CameraAnchors.Position(op.Anchors[Cam(op, c.Extra)])).magnitude;
                    seen = seen && dist < 0.05f;
                    detail += ", the big view stands at the other camera (" + dist.ToString("0.00", Inv) + " m)";
                }
            }
            if (c.Screens)
            {
                op.Select(cam);
                d = Delay(0.4f);
                while (d.MoveNext()) yield return null;
                IEnumerator s1 = Screenshot(0, 0, "smoke-anomaly-" + c.Tag + "-after-screen.png");
                while (s1.MoveNext()) yield return null;
                if (!fault)
                {
                    // what the operator really sees: the change inside the console's picture (review M-2)
                    string onScreen = null;
                    IEnumerator sd = PictureDiff(c.Tag, before, after, v => onScreen = v);
                    while (sd.MoveNext()) yield return null;
                    seen = seen && onScreen != null && !onScreen.StartsWith("NOT", StringComparison.Ordinal);
                    detail += "; on the console's picture " + (onScreen ?? "no screenshots");
                }
                else File.Delete(Path.Combine(Plugin.DataDir, "smoke-anomaly-" + c.Tag + "-before2-screen.png"));
            }
            // the hacker's world: its camera picture is the guest's "before", its state did not change
            string hostFile = "smoke-anomaly-" + c.Tag + "-host.png";
            IEnumerator hs = AnDoes("hostshot:" + c.Camera + ":" + hostFile + (op.SignalOf(cam) == FeedSignal.Infrared ? ":ir" : ""), null);
            while (hs.MoveNext()) yield return null;
            Texture2D host = Load(hostFile);
            // The host's main camera stands elsewhere, so its distance-faded lights differ a little all over the picture; what
            // counts is the anomaly's own pixels: there the hacker's picture must look like the guest's "before".
            int mask;
            float likeBefore = LikeBefore(before, after, host, out mask);
            bool hostClean = fault || (host != null && (mask == 0 || likeBefore >= 0.75f));
            string digest1 = null;
            h = AnDoes("digest", v => digest1 = v);
            while (h.MoveNext()) yield return null;
            bool hostSame = digest0 != null && digest0 == digest1;
            bool restored = an.Stage.VerifyRestored();
            detail += "; host picture like the guest's before in " + (likeBefore * 100f).ToString("0", Inv) + " % of the " + mask + " changed px, host world " + (hostSame ? "unchanged" : "CHANGED: " + digest0 + " -> " + digest1) + ", restored " + restored;
            // a correct report removes it and the picture is clean again
            ReportOutcome got = ReportOutcome.Invalid;
            IEnumerator q = ReportAndWait(an, op, c.Camera, c.Type, o => got = o);
            while (q.MoveNext()) yield return null;
            bool gone = false;
            IEnumerator wg = Wait(() => !an.Stage.Has(id), 5f, r => gone = r);
            while (wg.MoveNext()) yield return null;
            d = Delay(0.4f);
            while (d.MoveNext()) yield return null;
            Texture2D clean = Capture(op, cam);
            int left = Diff(before, clean);
            bool cleanAgain = fault || left <= noise + 40;
            detail += "; report " + got + ", gone " + gone + ", after the report " + left + " px differ from before";
            result(seen && hostClean && hostSame && restored && got == ReportOutcome.Correct && gone && cleanAgain, detail);
            Destroy(before, before2, after, host, clean);
        }

        /// <summary>Of the pixels the anomaly changed (before vs after), the share where <paramref name="host"/> is nearer to before.</summary>
        static float LikeBefore(Texture2D before, Texture2D after, Texture2D host, out int mask)
        {
            mask = 0;
            if (before == null || after == null || host == null || host.width != before.width || host.height != before.height) return 0f;
            Color32[] b = before.GetPixels32(), a = after.GetPixels32(), h = host.GetPixels32();
            int near = 0;
            for (int i = 0; i < b.Length; i++)
            {
                int ba = Math.Abs(b[i].r - a[i].r) + Math.Abs(b[i].g - a[i].g) + Math.Abs(b[i].b - a[i].b);
                if (ba <= 30) continue;
                mask++;
                int hb = Math.Abs(h[i].r - b[i].r) + Math.Abs(h[i].g - b[i].g) + Math.Abs(h[i].b - b[i].b);
                int ha = Math.Abs(h[i].r - a[i].r) + Math.Abs(h[i].g - a[i].g) + Math.Abs(h[i].b - a[i].b);
                if (hb < ha) near++;
            }
            return mask == 0 ? 1f : (float)near / mask;
        }

        static void Destroy(params Texture2D[] ts)
        {
            foreach (Texture2D t in ts) if (t != null) UnityEngine.Object.Destroy(t);
        }

        static Texture2D Load(string file)
        {
            string p = Path.Combine(Plugin.DataDir, file);
            if (!File.Exists(p)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
            ImageConversion.LoadImage(t, File.ReadAllBytes(p));
            return t;
        }

        /// <summary>Opens the card on <paramref name="camera"/>, picks the type, sends, waits for the answer.</summary>
        IEnumerator ReportAndWait(AnomalyGuest an, OperatorGuest op, string camera, AnomalyType type, Action<ReportOutcome> got)
        {
            IEnumerator d = Delay(1.1f); // the host's one-report-at-a-time spacing
            while (d.MoveNext()) yield return null;
            int cam = Cam(op, camera);
            op.Select(cam);
            yield return null;
            int results = an.Board.Results;
            an.Board.Close();
            if (!an.OpenCard(cam))
            {
                got(ReportOutcome.Locked);
                yield break;
            }
            an.Board.PickType(type);
            bool sent = an.SendReport(plugin.Session);
            bool ok = false;
            IEnumerator w = Wait(() => an.Board.Results > results, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            ReportOutcome o = ok && sent && an.Board.LastResult != null ? an.Board.LastResult.Outcome : ReportOutcome.Invalid;
            outcomes[o] = Count(o) + 1;
            got(o);
            an.Board.Close();
        }

        IEnumerator Report(AnomalyGuest an, OperatorGuest op, string camera, AnomalyType type, ReportOutcome expect, string name)
        {
            ReportOutcome got = ReportOutcome.Invalid;
            IEnumerator q = ReportAndWait(an, op, camera, type, o => got = o);
            while (q.MoveNext()) yield return null;
            report.Add("report_" + name, got == expect, "answer " + got + " (expected " + expect + ")" + (an.Board.LastResult != null && an.Board.LastResult.LockSeconds > 0 ? ", lock " + an.Board.LastResult.LockSeconds.ToString("0.0", Inv) + " s" : ""));
        }

        /// <summary>The card through the EventSystem (REPORT button, a type button, SEND REPORT) and through its keys (R, Q, Enter).</summary>
        IEnumerator ReportPaths(OperatorGuest op, UI.OperatorConsole con, AnomalyGuest an)
        {
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            op.Select(Cam(op, "Lobby"));
            IEnumerator d = Delay(1.2f);
            while (d.MoveNext()) yield return null;
            an.Board.Close();
            yield return null;
            int results = an.Board.Results;
            bool b1 = Click(con.ReportButtonScreenPoint(), "ReportButton");
            yield return null;
            yield return null;
            bool b2 = Click(con.TypeButtonScreenPoint(AnomalyType.Missing), "Type_Missing");
            d = Delay(0.4f);
            while (d.MoveNext()) yield return null;
            IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-report.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1920, 1080, false);
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-report-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(1280, 720, false);
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            bool b3 = Click(con.SendButtonScreenPoint(), "SendReport");
            bool ok = false;
            IEnumerator w = Wait(() => an.Board.Results > results, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1.6f); // past "VERIFYING"
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-report-result.png");
            while (shot.MoveNext()) yield return null;
            ReportOutcome o = an.Board.LastResult != null ? an.Board.LastResult.Outcome : ReportOutcome.Invalid;
            if (ok) outcomes[o] = Count(o) + 1;
            report.Add("report_card_click_path", b1 && b2 && b3 && ok && o == ReportOutcome.Correct, "clicks: REPORT " + b1 + ", type " + b2 + ", send " + b3 + "; answer " + o);
            w = Wait(() => !an.Board.IsOpen, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;

            sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            d = Delay(1.2f);
            while (d.MoveNext()) yield return null;
            an.Board.Close();
            yield return null;
            results = an.Board.Results;
            con.InjectKey(KeyCode.R);
            yield return null;
            yield return null;
            bool opened = an.Board.IsOpen;
            con.InjectKey(KeyCode.Q);
            yield return null;
            yield return null;
            bool typed = an.Board.CardType == AnomalyType.Missing;
            con.InjectKey(KeyCode.Return);
            w = Wait(() => an.Board.Results > results, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            o = an.Board.LastResult != null ? an.Board.LastResult.Outcome : ReportOutcome.Invalid;
            if (ok) outcomes[o] = Count(o) + 1;
            report.Add("report_card_key_path", opened && typed && ok && o == ReportOutcome.Correct, "R opened " + opened + ", Q picked Missing " + typed + ", Enter sent: " + o);
            w = Wait(() => !an.Board.IsOpen, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        static bool Click(Vector2 screen, string expect)
        {
            GameObject hit = UiRoot.Hit(screen);
            GameObject button = hit;
            while (button != null && button.GetComponent<UnityEngine.UI.Button>() == null) button = button.transform.parent != null ? button.transform.parent.gameObject : null;
            if (button == null || button.name.IndexOf(expect, StringComparison.Ordinal) < 0)
            {
                MpLog.Warn("smoke click at " + screen + ": hit " + (hit != null ? hit.name : "nothing") + ", button " + (button != null ? button.name : "none") + ", expected " + expect);
                return false;
            }
            var data = new PointerEventData(EventSystem.current) { position = screen, button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(button, data, ExecuteEvents.pointerClickHandler);
            return true;
        }

        IEnumerator LockStep(OperatorGuest op, UI.OperatorConsole con, AnomalyGuest an, MpSession s)
        {
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            IEnumerator q = Report(an, op, "Lobby", AnomalyType.Moved, ReportOutcome.Wrong, "wrong_type_locks");
            while (q.MoveNext()) yield return null;
            double lockEnd = MpSession.Now + an.Board.LockLeft(MpSession.Now);
            bool locked = an.Board.Locked(MpSession.Now) && an.Board.LockLeft(MpSession.Now) > 28;
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;
            IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-locked.png");
            while (shot.MoveNext()) yield return null;
            bool cannotOpen = !an.OpenCard(op.Selected);
            report.Add("lock_30_s_and_the_card_stays_shut", locked && cannotOpen, "locked " + locked + " (" + an.Board.LockLeft(MpSession.Now).ToString("0.0", Inv) + " s left), card refused " + cannotOpen);
            // a modified guest (or a race) sends a report during the lock: refused with the rest, the lock not extended
            int results = an.Board.Results;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            s.Guest.Send(new AnomalyReportMsg { ReportId = 60000, Camera = "Lobby", Area = "lobby", Kind = AnomalyType.Missing });
            bool ok = false;
            IEnumerator w = Wait(() => an.Board.Results > results, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            AnomalyReportResultMsg rr = an.Board.LastResult;
            double lockEnd2 = MpSession.Now + an.Board.LockLeft(MpSession.Now);
            report.Add("report_during_the_lock_refused_without_extension", ok && rr != null && rr.Outcome == ReportOutcome.Locked && rr.LockSeconds < 28.5f && Math.Abs(lockEnd2 - lockEnd) < 0.6,
                "answer " + (rr != null ? rr.Outcome + " with " + rr.LockSeconds.ToString("0.0", Inv) + " s left" : "none") + ", lock end moved by " + (lockEnd2 - lockEnd).ToString("0.00", Inv) + " s");
            w = Wait(() => !an.Board.Locked(MpSession.Now), 32f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("lock_lasted_s", (MpSession.Now - (lockEnd - AnomalySettings.LockSeconds)).ToString("0.0", Inv));
            q = Report(an, op, "Lobby", AnomalyType.Missing, ReportOutcome.Correct, "after_the_lock_goes_through");
            while (q.MoveNext()) yield return null;
        }

        IEnumerator ResumeStep(OperatorGuest op, AnomalyGuest an, MpSession s)
        {
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.vase2", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            IEnumerator q = Report(an, op, "Lobby", AnomalyType.Door, ReportOutcome.Wrong, "wrong_before_the_resume");
            while (q.MoveNext()) yield return null;
            int snaps = an.Board.Snapshots;
            s.SimulateLoss("smoke: simulated network loss mid-anomaly");
            bool ok = false;
            IEnumerator w = Wait(() => s.Guest != null && s.Guest.IsConnected && s.Guest.Welcome.Resumed && an.Board.Snapshots > snaps, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("resume_restores_anomalies_lock_and_meter", ok && an.Board.Get(id) != null && an.Stage.Has(id) && an.Board.Locked(MpSession.Now) && an.Board.Meter > 0f,
                "snapshots " + snaps + " -> " + an.Board.Snapshots + ", anomaly on the board " + (an.Board.Get(id) != null) + " and rendered " + an.Stage.Has(id) + ", locked " + an.Board.Locked(MpSession.Now) + ", meter " + an.Board.Meter.ToString("0.00", Inv));
            IEnumerator c = AnDoes("clearall", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => !an.Board.Locked(MpSession.Now) && an.Board.Count == 0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        IEnumerator CoinsStep(OperatorGuest op, AnomalyGuest an)
        {
            string c0 = null, c1 = null, c2 = null;
            IEnumerator c = AnDoes("coins:10", null);
            while (c.MoveNext()) yield return null;
            c = AnDoes("coins?", v => c0 = v);
            while (c.MoveNext()) yield return null;
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            IEnumerator q = Report(an, op, "Lobby", AnomalyType.Missing, ReportOutcome.Correct, "with_coins");
            while (q.MoveNext()) yield return null;
            int paid = an.Board.LastResult != null ? an.Board.LastResult.CoinsPaid : -1;
            IEnumerator d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            c = AnDoes("coins?", v => c1 = v);
            while (c.MoveNext()) yield return null;
            report.Add("coins_on_pay_the_hacker", paid == 10 && Num(c1) - Num(c0) == 10, "paid " + paid + ", host coins " + c0 + " -> " + c1);
            c = AnDoes("coins:0", null);
            while (c.MoveNext()) yield return null;
            sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            q = Report(an, op, "Lobby", AnomalyType.Missing, ReportOutcome.Correct, "without_coins");
            while (q.MoveNext()) yield return null;
            paid = an.Board.LastResult != null ? an.Board.LastResult.CoinsPaid : -1;
            c = AnDoes("coins?", v => c2 = v);
            while (c.MoveNext()) yield return null;
            report.Add("coins_off_pay_nothing", paid == 0 && Num(c2) == Num(c1), "paid " + paid + ", host coins " + c1 + " -> " + c2);
        }

        static float Num(string s)
        {
            float f;
            return s != null && float.TryParse(s, System.Globalization.NumberStyles.Float, Inv, out f) ? f : -9999f;
        }

        IEnumerator SwitchOffStep(OperatorGuest op, AnomalyGuest an)
        {
            IEnumerator c = AnDoes("reportsclear:off", null);
            while (c.MoveNext()) yield return null;
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            IEnumerator q = Report(an, op, "Lobby", AnomalyType.Missing, ReportOutcome.Confirmed, "switch_1_off_confirms");
            while (q.MoveNext()) yield return null;
            IEnumerator d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            bool stays = an.Stage.Has(id) && an.Board.Get(id) != null && an.Board.Get(id).Reported && !an.Board.Locked(MpSession.Now);
            q = Report(an, op, "Lobby", AnomalyType.Figure, ReportOutcome.Wrong, "switch_1_off_wrong_is_a_false_alarm");
            while (q.MoveNext()) yield return null;
            bool noLock = !an.Board.Locked(MpSession.Now) && an.Board.LastResult != null && an.Board.LastResult.LockSeconds == 0f;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("switch_1_off_stays_on_the_feed_no_lock", stays && noLock && an.Board.Meter > 0f,
                "still rendered and marked reported " + stays + ", no lock after a wrong report " + noLock + ", meter (the false alarm's weight) " + an.Board.Meter.ToString("0.00", Inv));
            c = AnDoes("reportsclear:on", null);
            while (c.MoveNext()) yield return null;
            c = AnDoes("clearall", null);
            while (c.MoveNext()) yield return null;
            bool ok = false;
            IEnumerator w = Wait(() => an.Board.Count == 0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        IEnumerator SpawnSet(string[] targets)
        {
            foreach (string t in targets)
            {
                uint id = 0;
                IEnumerator sp = Spawn(AnomalyType.Missing, 0, t, "", v => id = v);
                while (sp.MoveNext()) yield return null;
            }
        }

        static readonly string[] Four = { "lobby.chair1", "lobby.vase2", "maintenance.closet", "deaddroproom.shelves" };

        IEnumerator MeterStep(OperatorGuest op, UI.OperatorConsole con, AnomalyGuest an)
        {
            op.Select(Cam(op, "Lobby"));
            // Warning: three new anomalies are 3 of Normal's 6
            IEnumerator st = SpawnSet(new[] { Four[0], Four[1], Four[2] });
            while (st.MoveNext()) yield return null;
            bool ok = false;
            IEnumerator w = Wait(() => an.Board.Stage == DangerStage.Warning, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            IEnumerator d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-warning.png");
            while (shot.MoveNext()) yield return null;
            report.Add("meter_warning_at_50_percent", ok, "stage " + an.Board.Stage + ", integrity " + an.Board.IntegrityPercent + " %");
            // High: a fourth, all aged 30 s (4 x 1.25 = 5 of 6)
            st = SpawnSet(new[] { Four[3] });
            while (st.MoveNext()) yield return null;
            int beeps = an.Beeps;
            IEnumerator c = AnDoes("age:30", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => an.Board.Stage == DangerStage.High, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-high.png");
            while (shot.MoveNext()) yield return null;
            report.Add("meter_high_with_the_tone", ok && an.Beeps > beeps, "stage " + an.Board.Stage + ", integrity " + an.Board.IntegrityPercent + " %, beeps " + beeps + " -> " + an.Beeps);

            // The limit before the game's threats: the ladder's lethal entries are closed, the blackout goes out
            int resets = an.Clears(ClearCause.Reset);
            c = AnDoes("age:120", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => an.Clears(ClearCause.Reset) > resets && op.FeedsDark, 12f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string state = null;
            c = AnDoes("state", v => state = v);
            while (c.MoveNext()) yield return null;
            d = Delay(0.3f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-limit-blackout.png");
            while (shot.MoveNext()) yield return null;
            report.Add("limit_before_the_threats_sends_a_blackout", ok && state != null && state.Contains("Blackout") && an.Board.Count == 0 && an.Board.Meter == 0f,
                "host " + state + "; cameras dark " + op.FeedsDark + ", anomalies " + an.Board.Count + ", meter " + an.Board.Meter.ToString("0.00", Inv));
            c = AnDoes("poweron", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => !op.FeedsDark, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;

            // The cooldown: the limit again within 8 minutes holds instead of sending
            st = SpawnSet(Four);
            while (st.MoveNext()) yield return null;
            c = AnDoes("age:120", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => an.Board.Stage == DangerStage.Limit && an.Board.Holding, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(4f);
            while (d.MoveNext()) yield return null;
            c = AnDoes("state", v => state = v);
            while (c.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-holding.png");
            while (shot.MoveNext()) yield return null;
            report.Add("cooldown_holds_a_second_escalation", ok && state != null && state.StartsWith("IDLE,ON,1,", StringComparison.Ordinal), "holding " + an.Board.Holding + "; host " + state);

            // After the game's threat activation the ladder sends a real threat (Normal: the cult first)
            c = AnDoes("activate", null);
            while (c.MoveNext()) yield return null;
            resets = an.Clears(ClearCause.Reset);
            c = AnDoes("cooldown", null);
            while (c.MoveNext()) yield return null;
            op.Select(0);
            w = Wait(() => an.Clears(ClearCause.Reset) > resets && op.Banner != null, 12f, r => ok = r);
            while (w.MoveNext()) yield return null;
            c = AnDoes("state", v => state = v);
            while (c.MoveNext()) yield return null;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-anomaly-limit-threat.png");
            while (shot.MoveNext()) yield return null;
            bool real = state != null && (state.StartsWith("CULT", StringComparison.Ordinal) || state.StartsWith("HITMAN", StringComparison.Ordinal));
            report.Add("limit_after_the_threats_sends_a_real_threat", ok && real && an.Board.Count == 0, "host " + state + "; banner '" + op.Banner + "', anomalies " + an.Board.Count);
            c = AnDoes(state != null && state.StartsWith("HITMAN", StringComparison.Ordinal) ? "hitmanend" : "cultend", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.Banner == null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("threat_ended", "banner " + (op.Banner ?? "none"));

            // The hitman rung (Normal's and Hard's lethal one, review M-3): his fire window through the game's own Update, his
            // visit, then the game's DeSpawn; the game had not armed him, so the postfix disarms him again
            string fire = null, end = null;
            c = AnDoes("hitman", v => fire = v);
            while (c.MoveNext()) yield return null;
            state = null;
            for (int i = 0; i < 20 && (state == null || !state.StartsWith("HITMAN", StringComparison.Ordinal)); i++)
            {
                d = Delay(0.75f);
                while (d.MoveNext()) yield return null;
                c = AnDoes("state", v => state = v);
                while (c.MoveNext()) yield return null;
            }
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            string banner = op.Banner;
            c = AnDoes("hitmanvisitend", v => end = v);
            while (c.MoveNext()) yield return null;
            // before, after, disarms, fire window armed, activated by the game
            string[] e = (end ?? "").Split(',');
            bool visit = state != null && state.StartsWith("HITMAN", StringComparison.Ordinal) && e.Length == 5 && e[0] == "HITMAN" && e[1] == "IDLE";
            bool disarmed = e.Length == 5 && e[2] == "1" && e[3] == "False" && e[4] == "False";
            report.Add("limit_hitman_rung_and_the_despawn_postfix", fire != null && fire.StartsWith("True", StringComparison.Ordinal) && visit && disarmed,
                "fire " + fire + "; host " + state + "; guest banner '" + banner + "'; after the DeSpawn (before, after, disarms, window armed, activated) " + end);
            w = Wait(() => op.Banner == null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        /// <summary>The host's pause: the run's clock and the anomaly's age stand still, a report waits, then all runs on.</summary>
        IEnumerator PauseStep(OperatorGuest op, AnomalyGuest an, MpSession s)
        {
            uint id = 0;
            IEnumerator sp = Spawn(AnomalyType.Missing, 0, "lobby.chair1", "", v => id = v);
            while (sp.MoveNext()) yield return null;
            op.Select(Cam(op, "Lobby"));
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;
            string c0 = null, c1 = null, c2 = null;
            IEnumerator c = AnDoes("pause:on", null);
            while (c.MoveNext()) yield return null;
            bool ok = false;
            IEnumerator w = Wait(() => s.Guest != null && s.Guest.HostPaused, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            c = AnDoes("clock", v => c0 = v);
            while (c.MoveNext()) yield return null;
            d = Delay(6f);
            while (d.MoveNext()) yield return null;
            bool opened = an.OpenCard(op.Selected);
            an.Board.PickType(AnomalyType.Missing);
            int sent = an.ReportsSent;
            bool refused = !an.SendReport(s) && an.ReportsSent == sent;
            IEnumerator shot = Screenshot(0, 0, "smoke-anomaly-paused.png");
            while (shot.MoveNext()) yield return null;
            an.Board.Close();
            c = AnDoes("clock", v => c1 = v);
            while (c.MoveNext()) yield return null;
            c = AnDoes("pause:off", null);
            while (c.MoveNext()) yield return null;
            bool resumed = false;
            w = Wait(() => s.Guest != null && !s.Guest.HostPaused, 10f, r => resumed = r);
            while (w.MoveNext()) yield return null;
            d = Delay(2.5f);
            while (d.MoveNext()) yield return null;
            c = AnDoes("clock", v => c2 = v);
            while (c.MoveNext()) yield return null;
            float[] a0 = Nums(c0), a1 = Nums(c1), a2 = Nums(c2);
            bool still = a0 != null && a1 != null && Math.Abs(a1[0] - a0[0]) < 0.25f && Math.Abs(a1[1] - a0[1]) < 0.25f && a1[1] >= 0f;
            bool runs = a1 != null && a2 != null && a2[0] - a1[0] > 1f && a2[1] - a1[1] > 1f;
            report.Add("pause_stops_the_anomaly_clock", ok && resumed && still && runs && opened && refused && an.Stage.Has(id),
                "run clock, age, active: paused " + c0 + " -> " + c1 + " over 6 s, running again " + c2 + "; card opened " + opened + ", report while paused kept back " + refused + ", anomaly still rendered " + an.Stage.Has(id));
            c = AnDoes("clearall", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => an.Board.Count == 0, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        static float[] Nums(string s)
        {
            if (s == null) return null;
            string[] f = s.Split(',');
            var v = new float[f.Length];
            for (int i = 0; i < f.Length; i++) v[i] = Num(f[i]);
            return v;
        }

        /// <summary>
        /// The case's console screenshots compared inside the picture (the camera's frame on the big view), in the anomaly's
        /// own region (the pixels its feed capture changed, mapped onto the picture): before against after, the second
        /// "before" for the noise (lamps that flicker, the grain). "NOT SEEN ..." when the change is not clearly above it.
        /// </summary>
        IEnumerator PictureDiff(string tag, Texture2D feedBefore, Texture2D feedAfter, Action<string> got)
        {
            IEnumerator d = Delay(0.3f); // the last screenshot's file is complete
            while (d.MoveNext()) yield return null;
            Texture2D b = Load("smoke-anomaly-" + tag + "-before-screen.png"), b2 = Load("smoke-anomaly-" + tag + "-before2-screen.png"), a = Load("smoke-anomaly-" + tag + "-after-screen.png");
            UI.OperatorConsole con = plugin.Console;
            UiRect p = con.PictureRect;
            float k = con.Scale;
            if (b == null || b2 == null || a == null || p.W <= 0f || b.width < 64)
            {
                got(null);
                Destroy(b, b2, a);
                yield break;
            }
            int x0 = Mathf.CeilToInt(p.X * k) + 2, y0 = Mathf.CeilToInt(p.Y * k) + 2;
            int x1 = Mathf.FloorToInt(p.Right * k) - 2, y1 = Mathf.FloorToInt(p.Bottom * k) - 2;
            bool[] region = FeedMask(feedBefore, feedAfter);
            List<bool> flicker = DiffIn(b, b2, x0, y0, x1, y1, region), change = DiffIn(b, a, x0, y0, x1, y1, region);
            // only the region's steady blocks (the same in both "before" shots: no flickering lamp, no grain) can tell; an
            // eighth of them must change (at least 4)
            int steady = 0, changed = 0;
            for (int i = 0; i < change.Count && i < flicker.Count; i++)
            {
                if (flicker[i]) continue;
                steady++;
                if (change[i]) changed++;
            }
            int floor = Mathf.Max(4, steady / 8);
            bool seen = steady >= 4 && changed >= floor;
            got((seen ? "" : "NOT SEEN: ") + changed + " of the region's " + steady + " steady blocks changed (" + (change.Count - steady) + " flicker, floor " + floor + ", picture " + (x1 - x0) + "x" + (y1 - y0) + ")");
            Destroy(b, b2, a);
            File.Delete(Path.Combine(Plugin.DataDir, "smoke-anomaly-" + tag + "-before2-screen.png"));
        }

        const int Block = 4;

        /// <summary>The feed pixels the anomaly changed (summed RGB above 30), grown by one pixel; null if the sizes differ.</summary>
        static bool[] FeedMask(Texture2D before, Texture2D after)
        {
            if (before == null || after == null || before.width != after.width || before.height != after.height) return null;
            Color32[] pb = before.GetPixels32(), pa = after.GetPixels32();
            int w = before.width, h = before.height;
            var m = new bool[pb.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (Math.Abs(pb[i].r - pa[i].r) + Math.Abs(pb[i].g - pa[i].g) + Math.Abs(pb[i].b - pa[i].b) <= 30) continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx >= 0 && xx < w && yy >= 0 && yy < h) m[yy * w + xx] = true;
                        }
                }
            return m;
        }

        /// <summary>
        /// For each 4x4 block of the region, whether it differs (summed RGB of the block means above 15), inside the screen rectangle [x0, x1) x [y0, y1), y
        /// from the top, counting only blocks whose centre falls on the feed region (the picture is the feed's frame).
        /// Block means, not pixels: the main camera's film grain changes a fifth of the single pixels every frame.
        /// </summary>
        static List<bool> DiffIn(Texture2D a, Texture2D b, int x0, int y0, int x1, int y1, bool[] region)
        {
            var n = new List<bool>();
            if (a.width != b.width || a.height != b.height || region == null) return n;
            Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
            int w = a.width, h = a.height;
            int pw = x1 - x0, ph = y1 - y0;
            x0 = Mathf.Clamp(x0, 0, w);
            x1 = Mathf.Clamp(x1, 0, w);
            y0 = Mathf.Clamp(y0, 0, h);
            y1 = Mathf.Clamp(y1, 0, h);
            for (int by = y0; by + Block <= y1; by += Block)
                for (int bx = x0; bx + Block <= x1; bx += Block)
                {
                    int fx = Mathf.Clamp((int)((bx + Block * 0.5f - x0) / pw * FeedRig.Width), 0, FeedRig.Width - 1);
                    int fy = Mathf.Clamp(FeedRig.Height - 1 - (int)((by + Block * 0.5f - y0) / ph * FeedRig.Height), 0, FeedRig.Height - 1);
                    if (!region[fy * FeedRig.Width + fx]) continue;
                    int dr = 0, dg = 0, db = 0;
                    for (int y = by; y < by + Block; y++)
                    {
                        int row = (h - 1 - y) * w; // texture rows start at the bottom
                        for (int x = bx; x < bx + Block; x++)
                        {
                            Color32 ca = pa[row + x], cb = pb[row + x];
                            dr += ca.r - cb.r;
                            dg += ca.g - cb.g;
                            db += ca.b - cb.b;
                        }
                    }
                    n.Add((Math.Abs(dr) + Math.Abs(dg) + Math.Abs(db)) / (Block * Block) > 15);
                }
            return n;
        }

        IEnumerator AnomalyFps(OperatorGuest op, AnomalyGuest an)
        {
            op.Select(Cam(op, "Lobby"));
            float with = 0f, without = 0f;
            int vsync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            try
            {
                IEnumerator d = Delay(1.5f);
                while (d.MoveNext()) yield return null;
                IEnumerator f0 = Fps(v => without = v);
                while (f0.MoveNext()) yield return null;
                IEnumerator st = SpawnSet(new[] { "lobby.chair1", "lobby.vase2", "lobby.chair2", "lobby.couch", "lobby.chair4", "lobby.sidetable1" });
                while (st.MoveNext()) yield return null;
                d = Delay(1f);
                while (d.MoveNext()) yield return null;
                IEnumerator f1 = Fps(v => with = v);
                while (f1.MoveNext()) yield return null;
            }
            finally
            {
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = target;
            }
            report.Fact("fps.six_anomalies", with.ToString("0.0", Inv) + " fps with six anomalies on the Lobby camera, " + without.ToString("0.0", Inv) + " without");
            report.Add("six_anomalies_cost_little", with >= without * 0.85f, "with " + with.ToString("0.0", Inv) + ", without " + without.ToString("0.0", Inv));
            IEnumerator c = AnDoes("clearall", null);
            while (c.MoveNext()) yield return null;
        }

        IEnumerator Fps(Action<float> got)
        {
            int frames = 0;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 4f)
            {
                yield return null;
                frames++;
            }
            got(frames / (Time.realtimeSinceStartup - t0));
        }
    }

    /// <summary>The score's points from a card (the smoke checks the host's arithmetic against the card's own numbers).</summary>
    internal static class AnomalyCheck
    {
        /// <summary>Points without the speed bonus are a floor; with it at most 50 per found more.</summary>
        public static int Points(ScoreCard c)
        {
            int min = Math.Max(0, c.Found * 100 - c.FalseReports * 40 - c.Missed * 60 - c.Escalations * 150);
            int max = Math.Max(0, c.Found * 150 - c.FalseReports * 40 - c.Missed * 60 - c.Escalations * 150);
            return c.Points >= min && c.Points <= max ? c.Points : -1;
        }
    }
}
