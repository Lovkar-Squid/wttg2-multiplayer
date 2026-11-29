using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "threats" (plan M4, two instances in mode Operator, the host with -mp-trace-threats): the host forces each
    /// threat in its own world - the hitman's apartment search (start to exit), a cult spawn, the doll maker at the door
    /// and his power trip, the breather's patrol at the dead drop, and last a police room raid that arrests the hacker -
    /// and the guest checks that its world shows the same actor (visible, in the same place, gone again), that the log
    /// has the steps, that a resume in the middle of the hitman's search puts him back where he is, and that the
    /// hacker's death cuts the console to the nearest camera with the kill banner while no game over runs on the guest.
    /// Control lines: the guest sends "smoke:th:&lt;cmd&gt;", the host answers "smoke:tack:&lt;cmd&gt;:&lt;detail&gt;".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- host

        float breatherGuardUntil = -1f;
        PLAYER_STATE awayState;
        PLAYER_LOCATION awayLocation;
        int hookedBefore;
        Action stuckVisit;

        IEnumerator ThreatsHostSmoke()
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
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke threats host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            // No threats of the game's own during the run: the 450 s grace timer is pushed out, the microphone check off.
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            w = Wait(() => plugin.ActorsHost.Sender.FullSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("actors_sent_after_guest_ready", ok, plugin.ActorsHost.Registry.Count + " actors");
            report.Fact("host_actors", plugin.ActorsHost.Registry.Describe());
            report.Fact("host_location", StateManager.PlayerLocation + ", " + StateManager.PlayerState);
            if (!ok) yield break;

            float giveUp = Time.realtimeSinceStartup + 720f;
            bool done = false;
            string kill = null; // the tracker is reset when the host's world ends, so remember the kill when it happens
            OperatorHost oh = plugin.OperatorHost;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                GuardBreather();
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
                string detail = ThreatCommand(cmd);
                yield return null;
                yield return null; // this frame's actor states went out first
                s.SendChat("smoke:tack:" + cmd + ":" + (detail ?? ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Add("host_kill_reported", ThreatGuards.HostKills == 1 && kill == "Police (ARRESTED)", ThreatGuards.HostKills + " game overs, killer " + (kill ?? "none"));
            report.Fact("threat_events_sent", oh.ThreatEventsSent);
            report.Fact("threat_snapshots_sent", oh.ThreatSnapshotsSent);
            report.Fact("actor_full_batches_sent", plugin.ActorsHost.Sender.FullSent);
            report.Fact("actor_states_sent", plugin.ActorsHost.Sender.StatesSent);
            report.Add("actor_snapshot_after_the_resume", plugin.ActorsHost.Sender.FullSent >= 2 && oh.ThreatSnapshotsSent >= 2,
                plugin.ActorsHost.Sender.FullSent + " full actor batches, " + oh.ThreatSnapshotsSent + " threat snapshots");
            report.Fact("trace_lines", Dev.ThreatTrace.Lines);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        /// <summary>The breather may open the dead drop door on the host, which kills a hacker who is not bracing it.</summary>
        void GuardBreather()
        {
            if (breatherGuardUntil < 0 || EnemyManager.BreatherManager == null) return;
            Traverse t = Traverse.Create(EnemyManager.BreatherManager);
            t.Field("doorMechanicActive").SetValue(false);
            t.Field("openDoorAttemptActive").SetValue(false);
            t.Field("openDoorActive").SetValue(false);
            t.Field("playerLeavesBraceDoomActive").SetValue(false);
            if (Time.realtimeSinceStartup > breatherGuardUntil) breatherGuardUntil = -1f;
        }

        static void LockForThreat(ENEMY_STATE st)
        {
            EnemyManager.State = st;
            EnvironmentManager.PowerBehaviour.LockedOut = true;
        }

        static void Idle()
        {
            EnemyManager.State = ENEMY_STATE.IDLE;
            EnvironmentManager.PowerBehaviour.LockedOut = false;
        }

        /// <summary>The managers re-arm their own timers when a threat ends; the smoke keeps the host quiet.</summary>
        static void Disarm()
        {
            if (EnemyManager.HitManManager != null) Traverse.Create(EnemyManager.HitManManager).Field("fireWindowActive").SetValue(false);
            if (EnemyManager.CultManager != null) Traverse.Create(EnemyManager.CultManager).Field("normalSpawnFireWindowActive").SetValue(false);
        }

        /// <summary>
        /// The game's own hitman (his fire window, the anomaly ladder's rung, the cheat) starts with an invisible proxy on a
        /// spline through the building; its spawn triggers or the path's end send the hitman in about 30 s later. Ending the
        /// hitman must stop it too, or he comes anyway and kills the host (review camfix, cheats smoke).
        /// </summary>
        static void StopHitmanProxy()
        {
            foreach (HitmanProxyBehaviour proxy in UnityEngine.Object.FindObjectsOfType<HitmanProxyBehaviour>())
            {
                SWS.splineMove move = proxy.GetComponent<SWS.splineMove>();
                if (move != null)
                {
                    move.Stop();
                    move.PathIsCompleted -= (SWS.splineMove.CustomVoidActions)Delegate.CreateDelegate(typeof(SWS.splineMove.CustomVoidActions), proxy, "triggerPathCompleteEvents");
                }
                proxy.transform.position = Vector3.zero;
            }
            foreach (HitmanSpawnTrigger t in UnityEngine.Object.FindObjectsOfType<HitmanSpawnTrigger>()) t.Deactivate();
        }

        /// <summary>The hitman's proxy is on its path (see <see cref="StopHitmanProxy"/>).</summary>
        static bool HitmanProxyWalking()
        {
            foreach (HitmanProxyBehaviour proxy in UnityEngine.Object.FindObjectsOfType<HitmanProxyBehaviour>())
            {
                SWS.splineMove move = proxy.GetComponent<SWS.splineMove>();
                if (move != null && Traverse.Create(move).Field("tween").GetValue() != null) return true;
            }
            return false;
        }

        static string Pos(Vector3 p) { return p.x.ToString("0.###", Inv) + "," + p.y.ToString("0.###", Inv) + "," + p.z.ToString("0.###", Inv); }

        string ThreatCommand(string cmd)
        {
            try
            {
                if (cmd.StartsWith("pose:", StringComparison.Ordinal))
                {
                    ActorState a = plugin.ActorsHost.Find(cmd.Substring(5));
                    return a == null ? "none" : a.Pos.X.ToString("0.###", Inv) + "," + a.Pos.Y.ToString("0.###", Inv) + "," + a.Pos.Z.ToString("0.###", Inv) + "," + a.Parts.ToString(Inv);
                }
                switch (cmd)
                {
                    case "actors":
                    {
                        var ids = new List<string>();
                        foreach (ActorDef d in plugin.ActorsHost.Registry.All) ids.Add(d.Id);
                        return string.Join("|", ids.ToArray());
                    }
                    case "hitman":
                        Disarm();
                        LockForThreat(ENEMY_STATE.HITMAN);
                        // The search runs when the hacker hides; it works on the hide controller's current hide spot.
                        // The smoke host stays at the desk, so it lends the controller the main room's wardrobe.
                        GoHideTrigger spot = null;
                        foreach (GoHideTrigger g in UnityEngine.Object.FindObjectsOfType<GoHideTrigger>()) if (spot == null) spot = g;
                        if (spot != null && hideController.Ins.HideTrigger == null) Traverse.Create(hideController.Ins).Field("currentHideTrigger").SetValue(spot);
                        HitmanPatrolBehaviour.Ins.Patrol(); // the search of the apartment, as when the hacker hides
                        return StateManager.PlayerLocation.ToString();
                    case "hitmanstate":
                        return EnemyManager.State + "," + Pos(HitmanBehaviour.Ins.transform.position);
                    case "hitmanend":
                        if (EnemyManager.State == ENEMY_STATE.HITMAN)
                        {
                            StopHitmanProxy();
                            HitmanBehaviour.Ins.KillPatrol();
                            HitmanBehaviour.Ins.KillWalk();
                            HitmanBehaviour.Ins.DeSpawn();
                            EnemyManager.HitManManager.DeSpawn();
                        }
                        Disarm();
                        return EnemyManager.State.ToString();
                    case "hitmanproxy":
                        return HitmanProxyWalking() ? "walking" : "parked";
                    case "cult":
                        return StartCult();
                    case "cultend":
                        return EndCult();
                    case "dollmaker":
                        LockForThreat(ENEMY_STATE.DOLL_MAKER);
                        AccessTools.Method(typeof(DollMakerManager), "stageDoorSpawn").Invoke(EnemyManager.DollMakerManager, null);
                        return Pos(DollMakerBehaviour.Ins.transform.position);
                    case "dollaway":
                        // The hacker away from the PC (in the hallway) when the doll maker's visit is due (11 Oct 2026).
                        awayState = StateManager.PlayerState;
                        awayLocation = StateManager.PlayerLocation;
                        Idle();
                        StateManager.PlayerState = PLAYER_STATE.ROAMING;
                        StateManager.PlayerLocation = PLAYER_LOCATION.HALL_WAY8;
                        int deferred = DollMakerPatches.Deferred;
                        AccessTools.Method(typeof(DollMakerManager), "triggerDollMakerSpawn").Invoke(EnemyManager.DollMakerManager, null);
                        return EnemyManager.State + ",lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ",deferred " + (DollMakerPatches.Deferred - deferred)
                            + ",retry armed " + Traverse.Create(EnemyManager.DollMakerManager).Field("delayActive").GetValue<bool>();
                    case "dollstuck":
                        // The state 0.9.3 was left in: the game's own branch for a hacker away from the PC (mutex, lock-out,
                        // save lock, the visit hooked on the PC), without our prefix; the watchdog's limit made short.
                        EnemyManager.State = ENEMY_STATE.DOLL_MAKER;
                        // The forced trip earlier armed his trigger in the apartment (the game then waits for the hacker); off.
                        Traverse.Create(EnemyManager.DollMakerManager).Field("warningTrigger").GetValue<EnemyHotZoneTrigger>().SetInActive();
                        DataManager.LockSave = true;
                        EnvironmentManager.PowerBehaviour.LockedOut = true;
                        hookedBefore = computerController.Ins.EnterEvents.Count;
                        stuckVisit = (Action)Delegate.CreateDelegate(typeof(Action), EnemyManager.DollMakerManager, "stageDoorSpawn");
                        computerController.Ins.EnterEvents.Event += stuckVisit;
                        return EnemyManager.State + ",lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ",releases " + plugin.OperatorHost.WatchdogReleases;
                    case "dollnet":
                        plugin.OperatorHost.Watchdog.Limit = 8; // instead of 5 minutes
                        return "limit " + plugin.OperatorHost.Watchdog.Limit;
                    case "dollwatch":
                        return "releases " + plugin.OperatorHost.WatchdogReleases + ",state " + EnemyManager.State + ",last probe " + plugin.OperatorHost.LastBacking;
                    case "dollback":
                        plugin.OperatorHost.Watchdog.Limit = 300;
                        string back = "releases " + plugin.OperatorHost.WatchdogReleases + ",state " + EnemyManager.State + ",lock-out " + EnvironmentManager.PowerBehaviour.LockedOut
                            + ",save lock " + DataManager.LockSave + ",retry armed " + Traverse.Create(EnemyManager.DollMakerManager).Field("delayActive").GetValue<bool>()
                            + ",hooked on the PC " + (computerController.Ins.EnterEvents.Count - hookedBefore);
                        Traverse.Create(EnemyManager.DollMakerManager).Field("delayActive").SetValue(false); // no visit later in the run
                        if (stuckVisit != null) computerController.Ins.EnterEvents.Event -= stuckVisit; // left over if the watchdog did not release
                        stuckVisit = null;
                        StateManager.PlayerState = awayState;
                        StateManager.PlayerLocation = awayLocation;
                        return back;
                    case "dollmakertrip":
                        AccessTools.Method(typeof(DollMakerManager), "forcePowerTrip").Invoke(EnemyManager.DollMakerManager, null);
                        return EnvironmentManager.PowerState.ToString();
                    case "dollmakerend":
                        EnvironmentManager.PowerBehaviour.SwitchPowerOn();
                        Idle();
                        return EnvironmentManager.PowerState.ToString();
                    case "breather":
                        LockForThreat(ENEMY_STATE.BREATHER);
                        EnvironmentManager.PowerBehaviour.LockedOut = false; // the breather does not lock the power
                        breatherGuardUntil = Time.realtimeSinceStartup + 600f;
                        AccessTools.Method(typeof(BreatherManager), "triggerDoorPatrol").Invoke(EnemyManager.BreatherManager, null);
                        return Pos(BreatherPatrolBehaviour.Ins.transform.position);
                    case "breatherend":
                        BreatherBehaviour.Ins.HardDeSpawn();
                        EnemyManager.BreatherManager.TriggerSafeDeSpawn();
                        breatherGuardUntil = Time.realtimeSinceStartup + 4f;
                        Idle();
                        return EnemyManager.State.ToString();
                    case "police":
                        Disarm();
                        Idle();
                        AccessTools.Method(typeof(PoliceManager), "processAttack").Invoke(EnemyManager.PoliceManager, null);
                        return EnemyManager.State + "," + StateManager.PlayerLocation + "," + EnvironmentManager.PowerState;
                    case "raid":
                        if (plugin.OperatorHost.Threats.StepOf(ThreatKind.Police) == ThreatStep.PoliceBreach) return "already breaking in";
                        AccessTools.Method(typeof(PoliceManager), "TriggerRaidRoomRoam").Invoke(EnemyManager.PoliceManager, null);
                        return "raid";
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

        CultSpawnDefinition cultDef;

        /// <summary>
        /// A normal spawn for the hacker's room, as CultManager.attemptSpawn does it, picking the definition farthest
        /// outside its own kill distance so the hacker at the desk survives it.
        /// </summary>
        string StartCult()
        {
            Disarm();
            var defs = Traverse.Create(EnemyManager.CultManager).Field<CultSpawnDefinition[]>("normalSpawns").Value;
            Vector3 me = roamController.Ins.transform.position;
            float best = float.MinValue;
            cultDef = null;
            foreach (CultSpawnDefinition d in defs)
            {
                if (d == null || d.Location != StateManager.PlayerLocation) continue;
                float margin = (d.Position - me).magnitude - (d.CheckDistance ? d.DistanceThreshold : 0f) - (d.SeePlayer ? 3f : 0f);
                if (margin > best)
                {
                    best = margin;
                    cultDef = d;
                }
            }
            if (cultDef == null) return "no spawn for " + StateManager.PlayerLocation;
            LockForThreat(ENEMY_STATE.CULT);
            cultDef.InvokeSpawnEvent();
            return cultDef.name + " at " + Pos(cultDef.Position) + " (margin " + best.ToString("0.0", Inv) + " m, see " + cultDef.SeePlayer + ", distance check " + cultDef.CheckDistance + ")";
        }

        /// <summary>Despawns the visible cult figure the way its spawner does (the scene wires CultManager.DeSpawn to it).</summary>
        string EndCult()
        {
            string which = "none visible";
            foreach (CultSpawner sp in Resources.FindObjectsOfTypeAll<CultSpawner>())
            {
                if (sp == null || !sp.gameObject.scene.IsValid()) continue;
                Renderer r = sp.GetComponentInChildren<Renderer>(true);
                if (r == null || !r.enabled) continue;
                // The see-and-hide spawner's own early exit (the balcony door opening) also stops its 60 s auto-despawn
                // timer and its look-away checks, which would otherwise end a later threat's mutex.
                if (sp is CultSeeAndHideSpawn) AccessTools.Method(typeof(CultSeeAndHideSpawn), "balcDoorFix").Invoke(sp, null);
                else AccessTools.Method(typeof(CultSpawner), "DeSpawn").Invoke(sp, null);
                which = sp.name;
            }
            if (EnemyManager.State == ENEMY_STATE.CULT) EnemyManager.CultManager.DeSpawn();
            Disarm();
            return which + ", " + EnemyManager.State;
        }

        // ---------------------------------------------------------------- guest

        IEnumerator ThreatsGuestSmoke()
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
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => op.Engaged && ag.Mirror.HasFull && op.ThreatSnapshotsReceived >= 1, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on_with_actors", ok, ag.Mirror.Entries.Count + " actors received, " + op.ThreatSnapshotsReceived + " threat snapshots");
            if (!ok) yield break;
            report.Fact("guest_actors", ag.Registry.Describe());
            // Some actors keep a renderer on while parked (the hitman has one): "visible" means more than at the start.
            foreach (ActorDef d in ag.Registry.All) baseline[d.Id] = Mask(d);
            foreach (KeyValuePair<string, ulong> kv in baseline) if (kv.Value != 0) report.Fact("idle_parts." + kv.Key, kv.Value);

            // Both worlds know the same actors.
            string hostIds = null;
            IEnumerator c = Th("actors", d => hostIds = d);
            while (c.MoveNext()) yield return null;
            var mine = new HashSet<string>();
            foreach (ActorDef d in ag.Registry.All) mine.Add(d.Id);
            var onlyHost = new List<string>();
            string[] theirs = (hostIds ?? "").Split('|');
            foreach (string id in theirs) if (id.Length > 0 && !mine.Remove(id)) onlyHost.Add(id);
            report.Add("actor_ids_match", hostIds != null && onlyHost.Count == 0 && mine.Count == 0,
                theirs.Length + " host actors; only on the host: " + Join(onlyHost) + "; only here: " + Join(new List<string>(mine)));
            string hitmanId = Find(theirs, "Hitman:");
            report.Fact("hitman_id", hitmanId ?? "none");

            // ---- the hitman: enters, searches, leaves (the whole visible chain)
            string where = null;
            c = Th("hitman", d => where = d);
            while (c.MoveNext()) yield return null;
            report.Fact("host_location_for_the_hitman", where);
            w = Wait(() => Visible(hitmanId), 30f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hitman_visible_on_the_guest", ok, "after " + Since(GameBridge.PhaseSince));
            w = Wait(() => op.Threats.StepOf(ThreatKind.Hitman) == ThreatStep.HitmanSearching, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hitman_steps_reach_the_console", ok && LogHas(op, "coming in through the main door") && LogHas(op, "searching the apartment") && op.Banner == "Someone is in the apartment",
                "step " + op.Threats.StepOf(ThreatKind.Hitman) + "; banner '" + op.Banner + "'");
            op.Select(0); // the main room camera
            IEnumerator d2 = Delay(2f);
            while (d2.MoveNext()) yield return null;
            c = PoseCheck("hitman_pose_matches_the_host", hitmanId, 1.0f);
            while (c.MoveNext()) yield return null;
            ActorDef hd = ag.Registry.Get(hitmanId);
            report.Fact("hitman_renderer_seen_by_a_camera", hd != null && hd.Renderers.Length > 0 && Array.Exists(hd.Renderers, r => r != null && r.isVisible));
            IEnumerator shot = Screenshot(0, 0, "smoke-threats-hitman.png");
            while (shot.MoveNext()) yield return null;

            // a resume in the middle of the search
            int fullBefore = ag.Mirror.FullReceived;
            s.SimulateLoss("smoke: simulated network loss mid-threat");
            w = Wait(() => s.Guest != null && s.Guest.IsConnected && s.Guest.Welcome.Resumed && ag.Mirror.FullReceived > fullBefore, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("resume_mid_threat_gets_the_actors_again", ok, "full actor batches " + fullBefore + " -> " + ag.Mirror.FullReceived + ", hitman step " + op.Threats.StepOf(ThreatKind.Hitman));
            d2 = Delay(0.5f);
            while (d2.MoveNext()) yield return null;
            c = PoseCheck("resume_mid_threat_shows_the_hitman_where_he_is", hitmanId, 1.0f);
            while (c.MoveNext()) yield return null;
            report.Add("resume_mid_threat_keeps_the_phase", op.Threats.IsActive(ThreatKind.Hitman), "step " + op.Threats.StepOf(ThreatKind.Hitman));

            w = Wait(() => !op.Threats.IsActive(ThreatKind.Hitman) && !Visible(hitmanId), 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hitman_leaves_and_is_gone_on_the_guest", ok && LogHas(op, "leaving the apartment"),
                "active " + op.Threats.IsActive(ThreatKind.Hitman) + ", visible " + Visible(hitmanId) + ", after " + Since(GameBridge.PhaseSince));
            c = Th("hitmanend", null); // cleanup (no-op when he left by himself)
            while (c.MoveNext()) yield return null;
            w = Wait(() => !op.Threats.IsActive(ThreatKind.Hitman) && !Visible(hitmanId), 10f, r => ok = r);
            while (w.MoveNext()) yield return null;

            // ---- a cult figure
            string cultInfo = null;
            c = Th("cult", d => cultInfo = d);
            while (c.MoveNext()) yield return null;
            report.Fact("cult_spawn", cultInfo);
            string cultId = null;
            w = Wait(() => (cultId = VisibleWith(theirs, "Cult")) != null, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cult_visible_on_the_guest", ok && op.Threats.IsActive(ThreatKind.Cult), (cultId ?? "none") + "; banner '" + op.Banner + "'");
            if (cultId != null)
            {
                c = PoseCheck("cult_pose_matches_the_host", cultId, 0.3f);
                while (c.MoveNext()) yield return null;
                shot = Screenshot(0, 0, "smoke-threats-cult.png");
                while (shot.MoveNext()) yield return null;
            }
            c = Th("cultend", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => (cultId == null || !Visible(cultId)) && !op.Threats.IsActive(ThreatKind.Cult), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cult_gone_on_the_guest", ok, "figure visible " + (cultId != null && Visible(cultId)) + ", active " + op.Threats.IsActive(ThreatKind.Cult));

            // ---- the doll maker at the door, then his power trip
            c = Th("dollmaker", null);
            while (c.MoveNext()) yield return null;
            string dollId = Find(theirs, "DollMaker:");
            w = Wait(() => Visible(dollId) && Visible("DollMakerDoorLight"), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("doll_maker_at_the_door_on_the_guest", ok && op.Banner == "Someone is at the door",
                (dollId ?? "none") + " visible " + Visible(dollId) + ", door light " + Visible("DollMakerDoorLight") + ", banner '" + op.Banner + "', cue " + ThreatCues.Last);
            c = PoseCheck("doll_maker_pose_matches_the_host", dollId, 0.3f);
            while (c.MoveNext()) yield return null;
            op.Select(3); // outside the main door
            d2 = Delay(1.5f);
            while (d2.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-threats-dollmaker.png");
            while (shot.MoveNext()) yield return null;
            c = Th("dollmakertrip", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => !Visible(dollId) && op.FeedsDark, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("doll_maker_power_trip_on_the_guest", ok && LogHas(op, "cut the power"), "visible " + Visible(dollId) + ", cameras dark " + op.FeedsDark + ", last cue " + ThreatCues.Last);
            c = Th("dollmakerend", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => !op.FeedsDark, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;

            // ---- the breather's patrol at the dead drop
            c = Th("breather", null);
            while (c.MoveNext()) yield return null;
            string breatherId = null;
            w = Wait(() => (breatherId = VisibleWith(theirs, "Breather")) != null, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("breather_visible_on_the_guest", ok && LogHas(op, "walking behind the dead drop"), (breatherId ?? "none") + "; banner '" + op.Banner + "'");
            string moverId = Find(theirs, "BreatherPatrol:") ?? breatherId;
            op.Select(op.Anchors.Count >= 9 ? 8 : 0); // the dead drop alley
            d2 = Delay(2f);
            while (d2.MoveNext()) yield return null;
            c = PoseCheck("breather_pose_matches_the_host", moverId, 1.0f);
            while (c.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-threats-breather.png");
            while (shot.MoveNext()) yield return null;
            c = Th("breatherend", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => VisibleWith(theirs, "Breather") == null && !op.Threats.IsActive(ThreatKind.Breather), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("breather_gone_on_the_guest", ok, "active " + op.Threats.IsActive(ThreatKind.Breather));

            // ---- the doll maker's visit while the hacker is away from the PC: nothing may stick (11 Oct 2026)
            // (After the breather: the cult figure of the step above walks off on its own about 90 s after its end, and its
            // despawn idles the game's mutex, which would end the stuck state below by itself.)
            string away = null;
            c = Th("dollaway", r => away = r);
            while (c.MoveNext()) yield return null;
            d2 = Delay(2.5f);
            while (d2.MoveNext()) yield return null;
            report.Add("doll_maker_away_holds_nothing", op.Banner == null && op.HostWorld.EnemyState == ThreatBoard.EnemyIdle && !op.HostWorld.PowerLockedOut
                && away != null && away.Contains("deferred 1") && away.Contains("retry armed True"), "host: " + away + "; banner '" + op.Banner + "'");
            IEnumerator q = Req("doll_maker_away_power_cut_allowed", RemoteAction.BreakerOff, 0, RequestReason.Ok, () => !plugin.GuestMirror.Actual.PowerOn, "the guest's power is off");
            while (q.MoveNext()) yield return null;
            q = Req("doll_maker_away_breaker_on", RemoteAction.BreakerOn, 0, RequestReason.Ok, () => plugin.GuestMirror.Actual.PowerOn, "power back");
            while (q.MoveNext()) yield return null;
            // The power actions' cooldown (60 s since the cut above) runs out before the stuck state is made, so its refusal
            // comes at once and nothing else in the smoke world (the cult figure above walks off about 90 s after its end and
            // idles the mutex) can end the state before the watchdog does (review camfix M-1).
            d2 = Delay(65f);
            while (d2.MoveNext()) yield return null;
            string stuck = null;
            c = Th("dollstuck", r => stuck = r);
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.Banner != null, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("doll_maker_stuck_state", "host: " + stuck + "; banner '" + op.Banner + "'");
            q = Req("doll_maker_stuck_refuses_the_power_cut", RemoteAction.BreakerOff, 0, RequestReason.EnemyActive, null, null);
            while (q.MoveNext()) yield return null;
            c = Th("dollnet", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.Banner == null && !op.HostWorld.PowerLockedOut && op.HostWorld.EnemyState == ThreatBoard.EnemyIdle, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            string released = null;
            c = Th("dollwatch", r => released = r);
            while (c.MoveNext()) yield return null;
            report.Add("watchdog_clears_the_stuck_banner", ok && released != null && released.StartsWith("releases 1,", StringComparison.Ordinal),
                "banner '" + op.Banner + "', enemy " + op.HostWorld.EnemyState + ", lock-out " + op.HostWorld.PowerLockedOut + "; host " + released);
            q = Req("watchdog_clears_the_refusal", RemoteAction.BreakerOff, 0, RequestReason.Ok, () => !plugin.GuestMirror.Actual.PowerOn, "the guest's power is off");
            while (q.MoveNext()) yield return null;
            q = Req("watchdog_breaker_on", RemoteAction.BreakerOn, 0, RequestReason.Ok, () => plugin.GuestMirror.Actual.PowerOn, "power back");
            while (q.MoveNext()) yield return null;
            string back = null;
            c = Th("dollback", r => back = r);
            while (c.MoveNext()) yield return null;
            report.Add("watchdog_released_and_rearmed_the_visit", back != null && back.Contains("releases 1") && back.Contains("retry armed True") && back.Contains("hooked on the PC 0")
                && back.Contains("save lock False"), "host: " + back);

            // ---- police: the room raid stages, breaks in and arrests the hacker
            op.Select(0);
            string police = null;
            c = Th("police", d => police = d);
            while (c.MoveNext()) yield return null;
            report.Fact("police_attack", police);
            w = Wait(() => CountVisible(theirs, "Swat:") >= 2, 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("swat_staging_on_the_guest", ok && op.Threats.IsActive(ThreatKind.Police),
                CountVisible(theirs, "Swat:") + " SWAT men visible, step " + op.Threats.StepOf(ThreatKind.Police));
            string swatId = VisibleWith(theirs, "Swat:");
            if (swatId != null)
            {
                c = PoseCheck("swat_pose_matches_the_host", swatId, 0.5f);
                while (c.MoveNext()) yield return null;
            }
            c = Th("raid", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => op.KillBanner != null, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            int cam = op.KillCamera;
            report.Add("kill_banner_and_camera_cut", ok && cam >= 0 && op.Selected == cam && op.KillBanner == "THE HACKER WAS ARRESTED",
                "banner '" + op.KillBanner + "', cut to camera " + (cam + 1) + (cam >= 0 ? " (" + op.Anchors[cam].Name + ")" : "") + ", selected " + (op.Selected + 1));
            d2 = Delay(1f); // past the motion blur of the cut
            while (d2.MoveNext()) yield return null;
            shot = Screenshot(0, 0, "smoke-threats-kill.png");
            while (shot.MoveNext()) yield return null;
            report.Add("no_game_over_on_the_guest", ThreatGuards.GuestGameOversBlocked == 0 && GameBridge.Phase == GamePhase.Live,
                ThreatGuards.GuestGameOversBlocked + " game overs blocked, phase " + GameBridge.Phase);

            // the host's world ends; the guest follows to the title (R4)
            w = Wait(() => GameBridge.Phase == GamePhase.Title, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_follows_the_host_to_the_title", ok, "phase " + GameBridge.Phase);

            report.Add("actors_applied_without_errors", ag.ApplyErrors == 0 && ag.Missing == 0, ag.ApplyErrors + " errors, " + ag.Missing + " unknown actors");
            report.Fact("anim_plays", ag.AnimPlays);
            report.Fact("anim_crossfades", ag.AnimFades);
            report.Fact("actor_states_received", ag.Mirror.StatesReceived);
            report.Fact("threat_events_received", op.ThreatEventsReceived);
            report.Fact("cues_played", ThreatCues.Played);
            foreach (KeyValuePair<string, int> kv in GuestSchedulers.Blocked) report.Fact("skipped." + kv.Key, kv.Value);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());

            s.SendChat("smoke:done");
            d2 = Delay(0.5f);
            while (d2.MoveNext()) yield return null;
            s.Stop("smoke done");
            GameBridge.SaveFileState after = GameBridge.ProbeSaveFile();
            report.Add("save_file_untouched", saveBefore.SameAs(after), saveBefore + " -> " + after);
            report.Add("continue_as_before", DataManager.ContinuedGame == continueBefore, null);
        }

        static string Join(List<string> l) { return l.Count == 0 ? "none" : string.Join(", ", l.ToArray()); }

        static string Find(string[] ids, string prefix)
        {
            foreach (string id in ids) if (id.StartsWith(prefix, StringComparison.Ordinal)) return id;
            return null;
        }

        static string Since(float t) { return (Time.realtimeSinceStartup - t).ToString("0.0") + " s live"; }

        readonly Dictionary<string, ulong> baseline = new Dictionary<string, ulong>();

        static ulong Mask(ActorDef d)
        {
            ulong m = 0;
            for (int i = 0; i < d.PartCount; i++) if (d.PartOn(i)) m |= 1UL << i;
            return m;
        }

        /// <summary>The guest's actor shows more of itself than when everything was idle.</summary>
        bool Visible(string id)
        {
            ActorDef d = id != null ? plugin.ActorsGuest.Registry.Get(id) : null;
            if (d == null) return false;
            ulong b;
            baseline.TryGetValue(id, out b);
            return (Mask(d) & ~b) != 0;
        }

        string VisibleWith(string[] ids, string prefix)
        {
            foreach (string id in ids) if (id.StartsWith(prefix, StringComparison.Ordinal) && Visible(id)) return id;
            return null;
        }

        int CountVisible(string[] ids, string prefix)
        {
            int n = 0;
            foreach (string id in ids) if (id.StartsWith(prefix, StringComparison.Ordinal) && Visible(id)) n++;
            return n;
        }

        /// <summary>Asks the host for a step and waits for its ack; <paramref name="got"/> receives the detail.</summary>
        IEnumerator Th(string cmd, Action<string> got)
        {
            plugin.Session.SendChat("smoke:th:" + cmd);
            string ack = null;
            bool ok = false;
            IEnumerator w = Wait(() => (ack = TakeInbox("smoke:tack:" + cmd + ":")) != null, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok)
            {
                report.Add("host_did_" + cmd, false, "no ack");
                yield break;
            }
            if (got != null) got(ack.Substring(("smoke:tack:" + cmd + ":").Length));
        }

        /// <summary>The guest's actor stands within <paramref name="tolerance"/> m of where the host has it, and is visible as there.</summary>
        IEnumerator PoseCheck(string name, string id, float tolerance)
        {
            if (id == null)
            {
                report.Add(name, false, "no such actor");
                yield break;
            }
            string host = null;
            IEnumerator c = Th("pose:" + id, d => host = d);
            while (c.MoveNext()) yield return null;
            ActorDef d0 = plugin.ActorsGuest.Registry.Get(id);
            string[] p = (host ?? "").Split(',');
            if (d0 == null || p.Length < 4)
            {
                report.Add(name, false, "host pose '" + host + "', guest actor " + (d0 != null));
                yield break;
            }
            var hp = new Vector3(float.Parse(p[0], Inv), float.Parse(p[1], Inv), float.Parse(p[2], Inv));
            float dist = (d0.Root.position - hp).magnitude;
            ulong hostParts = ulong.Parse(p[3], Inv), mine = Mask(d0);
            report.Add(name, dist <= tolerance && hostParts == mine && Visible(id),
                id + ": host " + Pos(hp) + " parts " + hostParts + ", guest " + Pos(d0.Root.position) + " parts " + mine + ", " + dist.ToString("0.00", Inv) + " m apart");
        }
    }
}
