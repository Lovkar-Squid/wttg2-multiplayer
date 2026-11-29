using System;
using System.Collections;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "breather" (owner's play session of 11 Oct 2026: the hacker braced the dead drop door and lived, the Operator's
    /// console played a death): two instances in mode Operator. The host runs two breather visits through the game's own
    /// door mechanic: first the hacker braces the door (held for him, the smoke cannot press the key), the breather walks to
    /// the door, pushes it, gives up and walks away; the guest must show the visit and no death, and its own world must
    /// not run the door mechanic its replayed animation reaches. Then the hacker does not brace: the game's door kill ends
    /// the host's run, and the guest shows the kill banner (YOU WERE KILLED) and the camera cut, with no game over of its
    /// own. The door attempts are shortened on the host (in memory) so a visit takes about half a minute.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly AccessTools.FieldRef<braceController, bool> Bracing = AccessTools.FieldRefAccess<braceController, bool>("playerIsBracing");
        static readonly AccessTools.FieldRef<BreatherManager, BreatherDataDefinition> BreatherData =
            AccessTools.FieldRefAccess<BreatherManager, BreatherDataDefinition>("breatherData");

        bool holdBrace;

        // ---------------------------------------------------------------- host

        IEnumerator BreatherHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke breather host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            w = Wait(() => plugin.ActorsHost.Sender.FullSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("actors_sent_after_guest_ready", ok, plugin.ActorsHost.Registry.Count + " actors");
            if (!ok) yield break;

            float giveUp = Time.realtimeSinceStartup + 540f;
            bool done = false;
            string kill = null; // the tracker is reset when the host's world ends
            OperatorHost oh = plugin.OperatorHost;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                if (holdBrace && braceController.Ins != null) Bracing(braceController.Ins) = true;
                if (kill == null && oh.Threats.HostDied) kill = oh.Threats.Killer + " (" + oh.Threats.KillReason + ")";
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
                if (!line.StartsWith("smoke:th:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:th:".Length);
                string detail = BreatherCommand(cmd);
                yield return null;
                yield return null;
                s.SendChat("smoke:tack:" + cmd + ":" + (detail ?? ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Add("host_kill_reported", ThreatGuards.HostKills == 1 && kill == "Breather (YOU WERE KILLED)", ThreatGuards.HostKills + " game overs, killer " + (kill ?? "none"));
            report.Fact("threat_events_sent", oh.ThreatEventsSent);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
        }

        string BreatherCommand(string cmd)
        {
            try
            {
                BreatherManager bm = EnemyManager.BreatherManager;
                switch (cmd)
                {
                    case "setup":
                    {
                        string before = ShortenBreather();
                        // The host's camera is in the apartment: the breather's animator must run although nobody sees it.
                        Animator a = BreatherBehaviour.Ins.GetComponent<Animator>();
                        string culling = a != null ? a.cullingMode.ToString() : "none";
                        if (a != null) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        return "game data " + before + ", animator culling " + culling + ", brace controller " + (braceController.Ins != null);
                    }
                    case "brace":
                    case "nobrace":
                        // A breather visit as the dead drop's roll arms it, then his patrol as after the hacker's brace time.
                        holdBrace = cmd == "brace";
                        if (braceController.Ins != null) Bracing(braceController.Ins) = holdBrace;
                        EnemyManager.State = ENEMY_STATE.BREATHER;
                        Traverse.Create(bm).Field("breatherIsActive").SetValue(true);
                        AccessTools.Method(typeof(BreatherManager), "triggerDoorPatrol").Invoke(bm, null);
                        return Pos(BreatherPatrolBehaviour.Ins.transform.position);
                    case "state":
                    {
                        Traverse t = Traverse.Create(bm);
                        return EnemyManager.State + ",attempts " + t.Field("currentDoorAttempts").GetValue<int>() + ",mech " + t.Field("doorMechanicActive").GetValue<bool>()
                            + ",kills " + ThreatGuards.HostKills + ",bracing " + (braceController.Ins != null && braceController.Ins.BracingDoor) + ",phase " + GameBridge.Phase;
                    }
                    case "end":
                        // The hacker leaves the dead drop after the breather walked away (the game's own despawn, which leaves
                        // the patrol able to walk again; HardDeSpawn would not).
                        holdBrace = false;
                        if (braceController.Ins != null) Bracing(braceController.Ins) = false;
                        Traverse.Create(bm).Field("doorMechanicActive").SetValue(false);
                        if (EnemyManager.State == ENEMY_STATE.BREATHER) bm.TriggerSafeDeSpawn();
                        bm.PlayerLeftDeadDrop();
                        return EnemyManager.State + ",kills " + ThreatGuards.HostKills;
                    default:
                        report.Add("host_command_known", false, cmd);
                        return null;
                }
            }
            catch (Exception e)
            {
                report.Add("host_command_" + cmd, false, (e.InnerException ?? e).ToString());
                return "error";
            }
        }

        /// <summary>
        /// Two door attempts of a few seconds each instead of the game's longer windows, in this process's copy of the game
        /// data; both sides do it, as both PCs run the same data. Returns the game's values.
        /// </summary>
        static string ShortenBreather()
        {
            BreatherDataDefinition d = BreatherData(EnemyManager.BreatherManager);
            string before = d.DoorAttemptsMin + "-" + d.DoorAttemptsMax + " attempts, windows " + d.DoorAttemptWindowMin + "-" + d.DoorAttemptWindowMax
                + " s, opening " + d.OpeningDoorWindowMin + "-" + d.OpeningDoorWindowMax + " s";
            d.DoorAttemptsMin = 2;
            d.DoorAttemptsMax = 3; // Random.Range(int, int): always 2
            d.DoorAttemptWindowMin = 3f;
            d.DoorAttemptWindowMax = 4f;
            d.OpeningDoorWindowMin = 2f;
            d.OpeningDoorWindowMax = 2.5f;
            return before;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator BreatherGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            OperatorGuest op = plugin.OperatorGuest;
            ThreatActorsGuest ag = plugin.ActorsGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => op.Engaged && ag.Mirror.HasFull && op.ThreatSnapshotsReceived >= 1, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_with_actors", ok, ag.Mirror.Entries.Count + " actors received");
            if (!ok) yield break;
            foreach (ActorDef d in ag.Registry.All) baseline[d.Id] = Mask(d);
            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);

            string setup = null;
            IEnumerator c = Th("setup", r => setup = r);
            while (c.MoveNext()) yield return null;
            report.Fact("host_setup", setup);
            ShortenBreather();
            op.Select(Cam(op, "Dead drop room"));

            // ---- visit 1: the hacker braces the door and lives
            int mechSkips = GuestSchedulers.BlockedCount("BreatherManager.TriggerDoorMech");
            c = Th("brace", null);
            while (c.MoveNext()) yield return null;
            bool banner = false, camTaken = false, guestMech = false;
            Action watch = () =>
            {
                if (op.KillBanner != null) banner = true;
                if (main != null && main.transform.parent != null) camTaken = true;
                BreatherManager gbm = EnemyManager.BreatherManager;
                if (gbm != null)
                {
                    Traverse t = Traverse.Create(gbm);
                    if (t.Field("doorMechanicActive").GetValue<bool>() || t.Field("openDoorActive").GetValue<bool>()) guestMech = true;
                }
            };
            w = Wait(() => { watch(); return op.Threats.StepOf(ThreatKind.Breather) == ThreatStep.BreatherAtDoor; }, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("braced_breather_reaches_the_door", ok && LogHas(op, "breathing at the dead drop door"), "step " + op.Threats.StepOf(ThreatKind.Breather) + ", cue " + ThreatCues.Last);
            w = Wait(() => { watch(); return LogHas(op, "pushing the dead drop door"); }, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("braced_breather_pushes_the_door", ok, "step " + op.Threats.StepOf(ThreatKind.Breather));
            IEnumerator shot = Screenshot(0, 0, "smoke-breather-door.png");
            while (shot.MoveNext()) yield return null;
            w = Wait(() => { watch(); return op.Threats.StepOf(ThreatKind.Breather) == ThreatStep.BreatherWalksAway; }, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string hostState = null;
            c = Th("state", r => hostState = r);
            while (c.MoveNext()) yield return null;
            report.Add("braced_breather_walks_away", ok && LogHas(op, "walked away from the dead drop door"), "step " + op.Threats.StepOf(ThreatKind.Breather) + "; host " + hostState);
            // The walk away's own animation exits (left door patrol) on both sides, and time for a door attempt of the
            // guest's own (3-4 s plus the opening) if its world ran the mechanic.
            w = Wait(() => { watch(); return false; }, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_world_runs_no_door_mechanic", !guestMech && GuestSchedulers.BlockedCount("BreatherManager.TriggerDoorMech") > mechSkips,
                "the guest's door mechanic ran " + guestMech + "; the replayed door state exits skipped " + (GuestSchedulers.BlockedCount("BreatherManager.TriggerDoorMech") - mechSkips)
                + ", door kills skipped " + GuestSchedulers.BlockedCount("BreatherManager.triggerDoorDoom"));
            report.Add("survived_visit_shows_no_death", !banner && !camTaken && ThreatGuards.GuestGameOversBlocked == 0 && GameBridge.Phase == GamePhase.Live
                && hostState != null && hostState.Contains("kills 0"),
                "kill banner " + banner + ", console camera taken " + camTaken + ", game overs blocked " + ThreatGuards.GuestGameOversBlocked + ", phase " + GameBridge.Phase + "; host " + hostState);
            shot = Screenshot(0, 0, "smoke-breather-survived.png");
            while (shot.MoveNext()) yield return null;
            w = Wait(() => !op.Threats.IsActive(ThreatKind.Breather), 30f, r => ok = r); // he walks off on his own
            while (w.MoveNext()) yield return null;
            report.Fact("breather_left_on_his_own", ok);
            c = Th("end", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => !op.Threats.IsActive(ThreatKind.Breather) && VisibleWith(Ids(ag), "Breather") == null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("survived_visit_ends_on_the_guest", ok && op.KillBanner == null, "active " + op.Threats.IsActive(ThreatKind.Breather) + ", banner '" + op.Banner + "'");

            // ---- visit 2: the hacker does not brace; the game's door kill ends the host's run
            c = Th("nobrace", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.KillBanner != null, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            int cam = op.KillCamera;
            report.Add("breather_kill_shows_the_death", ok && op.KillBanner == "THE HACKER IS DEAD (YOU WERE KILLED)" && op.Threats.Killer == ThreatKind.Breather && cam >= 0 && op.Selected == cam,
                "banner '" + op.KillBanner + "', killer " + op.Threats.Killer + ", cut to camera " + (cam + 1) + (cam >= 0 ? " (" + op.Anchors[cam].Name + ")" : "") + ", selected " + (op.Selected + 1));
            IEnumerator d2 = Delay(1f);
            while (d2.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-breather-kill.png");
            while (shot.MoveNext()) yield return null;
            report.Add("no_game_over_on_the_guest", ThreatGuards.GuestGameOversBlocked == 0 && GameBridge.Phase == GamePhase.Live && (main == null || main.transform.parent == null),
                ThreatGuards.GuestGameOversBlocked + " game overs blocked, phase " + GameBridge.Phase + ", console camera parent " + (main != null && main.transform.parent != null ? main.transform.parent.name : "none"));
            w = Wait(() => GameBridge.Phase == GamePhase.Title, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_follows_the_host_to_the_title", ok, "phase " + GameBridge.Phase);

            report.Add("actors_applied_without_errors", ag.ApplyErrors == 0 && ag.Missing == 0, ag.ApplyErrors + " errors, " + ag.Missing + " unknown actors");
            report.Fact("threat_events_received", op.ThreatEventsReceived);
            foreach (System.Collections.Generic.KeyValuePair<string, int> kv in GuestSchedulers.Blocked) report.Fact("skipped." + kv.Key, kv.Value);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);

            s.SendChat("smoke:done");
            d2 = Delay(0.5f);
            while (d2.MoveNext()) yield return null;
            s.Stop("smoke done");
            report.Add("save_file_untouched", saveBefore.SameAs(GameBridge.ProbeSaveFile()), null);
        }

        static string[] Ids(ThreatActorsGuest ag)
        {
            var l = new System.Collections.Generic.List<string>();
            foreach (ActorDef d in ag.Registry.All) l.Add(d.Id);
            return l.ToArray();
        }
    }
}
