using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Guard;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "coop-death" (plan M6, two instances, TCP loopback, mode A). The host forces a cult spawn that goes for the guard
    /// (a normal spawn of the guard's room that measures the distance); the guard turns away until the figure stands there, then
    /// walks into it: the cult's close jump runs in the guard's world and its game over is the guard's death. The guard watches
    /// the operator console (the face blur on the hacker's model) for the host's 60 s, the world reloads and the guard stands in
    /// the lobby. Then the hitman's real visit from the game's own spawn: the guard at the peephole holds his lock pick once,
    /// the hacker hides, the game's own search (mainRoomHunt) catches the guard standing in the main room with a motion sensor
    /// in hand (the jump in the guard's world, guard down, respawn; the sensor is back on its shelf and can be taken again), and
    /// a second visit: the main door, and the bathroom door for a hacker in the bathroom, are held shut for the guard, the floor 1 door the guard opens
    /// from the lobby springs the game's hallway ambush; with the host's option "guard death ends the run" on, that death ends
    /// the run (the host's game over, no save touched). The host's run is untouched by the first two deaths. Screenshots
    /// BepInEx/wttg2mp/smoke-coop-*.png. Host commands: "smoke:cd:..." answered "smoke:cdack:...".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly AccessTools.FieldRef<CultManager, CultSpawnDefinition[]> CdNormalSpawns =
            AccessTools.FieldRefAccess<CultManager, CultSpawnDefinition[]>("normalSpawns");
        PLAYER_STATE cdHostState = PLAYER_STATE.DESK;

        // ---------------------------------------------------------------- host

        IEnumerator CoopDeathHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-coop-host-*.png")) File.Delete(old);
            int clearsBefore = SaveGuard.BlockedClears;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_guard_mode", ok && s.Mode == ModeId.Guard, s.StatusText + ", mode " + s.Mode);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke coop-death host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f); // no threats of the night during the smoke
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            report.Fact("coop_settings", plugin.CoopHost.Settings.ToString());
            HitmanDataDefinition hd = EnemyManager.HitManManager != null ? EnemyManager.HitManManager.Data : null;
            if (hd != null) report.Fact("hitman_data", "lock pick " + hd.LockPickingTime + " s, peek check " + hd.CheckPeakingInterval + " s, max peeks " + hd.MaxPeakCount);

            float giveUp = Time.realtimeSinceStartup + 840f;
            bool done = false;
            bool sawTitle = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                if (GameBridge.Phase == GamePhase.Title) sawTitle = true;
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
                if (!line.StartsWith("smoke:cd:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:cd:".Length);
                string head = cmd.Split(':')[0];
                string detail;
                try
                {
                    detail = CoopCommand(cmd);
                }
                catch (Exception e)
                {
                    detail = "error " + (e.InnerException ?? e).Message;
                    report.Add("host_cd_" + head, false, (e.InnerException ?? e).ToString());
                }
                if (head == "shot")
                {
                    yield return null;
                    yield return null;
                }
                yield return null;
                yield return null;
                s.SendChat("smoke:cdack:" + head + ":" + (detail ?? ""));
            }
            CoopHost ch = plugin.CoopHost;
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("coop_host", ch.Describe());
            report.Fact("coop_victims_sent", ch.VictimsSent);
            report.Fact("coop_guard_deaths", ch.GuardDeaths);
            report.Fact("coop_cult_to_guard", ch.CultToGuard);
            report.Fact("coop_held_shut", ch.HeldShut);
            report.Fact("coop_ambushes", ch.Ambushes);
            report.Fact("host_kills", ThreatGuards.HostKills);
            report.Add("guard_deaths_seen_by_the_host", ch.GuardDeaths >= 3 && ch.VictimsSent >= 3, ch.GuardDeaths + " deaths, " + ch.VictimsSent + " sequences sent");
            report.Add("only_the_option_ended_the_run", ch.RunEndsByGuardDeath == 1 && ThreatGuards.HostKills == 1 && sawTitle,
                ch.RunEndsByGuardDeath + " run end(s) by a guard death, " + ThreatGuards.HostKills + " game over(s) on the host, back on the title " + sawTitle);
            report.Add("host_save_never_cleared", SaveGuard.BlockedClears == clearsBefore, "ClearGameData calls " + (SaveGuard.BlockedClears - clearsBefore) + " (-mp-nosave counts every call)");
            report.Fact("host_save_writes_blocked", SaveGuard.BlockedWrites);
            report.Add("host_intercepts_nothing", GuestInteractions.Intercepted == 0, GuestInteractions.Intercepted + " calls taken from the host's own world");
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        string CoopCommand(string cmd)
        {
            string[] p = cmd.Split(':');
            CoopHost ch = plugin.CoopHost;
            switch (p[0])
            {
                case "state":
                {
                    IAvatarView g = plugin.Ghosts.Ghost;
                    return "guard=" + ch.GuardSees + "|pending=" + (ch.PendingThreat.HasValue ? ch.PendingThreat.Value.ToString() : "none") + "|deaths=" + ch.GuardDeaths
                        + "|enemy=" + EnemyManager.State + "|lockedout=" + (EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut ? 1 : 0)
                        + "|phase=" + GameBridge.Phase + "|kills=" + ThreatGuards.HostKills + "|ghost=" + (g != null && g.Visible ? "visible" : "hidden")
                        + "|ends=" + ch.RunEndsByGuardDeath + "|held=" + ch.HeldShut + "|ambush=" + ch.Ambushes + "|victims=" + ch.VictimsSent + "|outcome=" + (ch.LastOutcome ?? "-")
                        + "|maindoor=" + (LookUp.Doors.MainDoor.Locked ? "locked" : "unlocked") + "|hitman=" + V(HitmanBehaviour.Ins.transform.position)
                        + "|lockpick=" + (ch.LockPicking ? 1 : 0) + "|delays=" + ch.LockPickDelays + "|delay=" + (ch.LastLockPickDelay ?? "-") + "|hunts=" + ch.HuntsStarted + "|hunting=" + (ch.Hunting ? 1 : 0)
                        + "|desc=" + ch.Describe();
                }
                case "cultspawns":
                {
                    var l = new List<string>();
                    CultSpawnDefinition[] all = CdNormalSpawns(EnemyManager.CultManager);
                    for (int i = 0; i < all.Length; i++)
                    {
                        CultSpawnDefinition d = all[i];
                        if (d == null) continue;
                        l.Add(i + "," + d.Location + "," + (d.CheckDistance ? Gf(d.DistanceThreshold) : "-") + "," + (d.SeePlayer ? "see" : "-") + "," + Gf(d.Position.x) + "," + Gf(d.Position.y) + "," + Gf(d.Position.z));
                    }
                    report.Fact("cult_normal_spawns", string.Join(" ", l.ToArray()));
                    return string.Join(";", l.ToArray());
                }
                case "cult":
                {
                    // as CultManager.attemptSpawn does before it invokes a spawn; the co-op prefix sends it to the guard
                    int index = int.Parse(p[1], Inv2);
                    CultSpawnDefinition d = CdNormalSpawns(EnemyManager.CultManager)[index];
                    EnemyManager.State = ENEMY_STATE.CULT;
                    EnvironmentManager.PowerBehaviour.LockedOut = true;
                    DataManager.LockSave = true;
                    CoopHost.ForceCultTarget = true;
                    CoopHost.ForceCultIndex = index;
                    int before = ch.CultToGuard;
                    d.InvokeSpawnEvent();
                    return (ch.CultToGuard > before ? "guard" : "hacker") + "|" + ch.Describe();
                }
                case "givesensor":
                {
                    // what a delivered box's pick-up does: the game spawns the sensor on its shelf spot
                    ProductsManager pm = GameManager.ManagerSlinger.ProductsManager;
                    ShadowMarketProductDefinition def = null;
                    foreach (ShadowMarketProductDefinition d in pm.ShadowMarketProducts) if (d.productID == HARDWARE_PRODUCTS.MOTION_SENSOR) def = d;
                    pm.ActivateShadowMarketProduct(def);
                    List<MotionSensorObject> owned = GuardObjects.OwnedSensors();
                    return (owned != null ? owned.Count : 0).ToString(Inv2);
                }
                case "sensor":
                {
                    GuardSensor gs;
                    if (!plugin.GuardHost.State.TrySensor(int.Parse(p[1], Inv2), out gs)) return "none";
                    return gs.Where + "|carried slot " + plugin.GuardHost.GuardSensorSlot;
                }
                case "realvisit":
                {
                    // The hitman's visit from the game's own spawn (what his proxy's walk ends in): he walks to the main door,
                    // picks its lock (HitmanBehaviour.TriggerAnim "lockPick", the lock pick timer), and when the timer ends
                    // mainRoomAttackAction sends him in; the hacker hiding makes that the search (mainRoomHunt). The smoke host
                    // stays at the desk, so it lends the hide controller the wardrobe's hide spot, as the threats smoke does.
                    Disarm();
                    EnemyManager.State = ENEMY_STATE.HITMAN; // as HitManManager.stageHitmanPatrol
                    EnvironmentManager.PowerBehaviour.LockedOut = true;
                    DataManager.LockSave = true;
                    DoorTrigger main = LookUp.Doors.MainDoor;
                    if (!main.Locked) WorldObjects.ToggleLock(main);
                    GoHideTrigger spot = null;
                    foreach (GoHideTrigger g in UnityEngine.Object.FindObjectsOfType<GoHideTrigger>()) if (spot == null) spot = g;
                    if (spot != null && hideController.Ins.HideTrigger == null) Traverse.Create(hideController.Ins).Field("currentHideTrigger").SetValue(spot);
                    // the end of the proxy's walk without a trigger hit (HitManManager.ProxyHitEnd): the fail-safe spawn trigger
                    // hands its spawn data to SpawnHitman, which walks him to the main door
                    HitmanSpawnTrigger failSafe = Traverse.Create(EnemyManager.HitManManager).Field("failSafeTrigger").GetValue<HitmanSpawnTrigger>();
                    failSafe.FailSafe();
                    return StateManager.PlayerLocation + "|" + StateManager.PlayerState + "|lock toggled " + (!main.Locked) + "|hide spot " + (hideController.Ins.HideTrigger != null)
                        + "|hitman at " + V(HitmanBehaviour.Ins.transform.position);
                }
                case "hide":
                    // the hacker hides before the lock pick ends: mainRoomAttackAction takes the hiding branch (the search)
                    cdHostState = StateManager.PlayerState;
                    StateManager.PlayerState = PLAYER_STATE.HIDING;
                    return cdHostState + " -> " + StateManager.PlayerState;
                case "visit":
                    EnemyManager.State = ENEMY_STATE.HITMAN; // a visit begins (the guard's ambush and the held doors follow the mutex)
                    return ch.Describe();
                case "hackerloc":
                    // the hacker's place for the held doors (the bathroom door while Lucas waits at it); "back" ends it. The game
                    // sets PlayerLocation from its location volumes every frame, so the co-op rules get it from the override.
                    CoopHost.ForceHackerLocation = p[1] == "back" ? (PLAYER_LOCATION?)null : (PLAYER_LOCATION)Enum.Parse(typeof(PLAYER_LOCATION), p[1]);
                    return (CoopHost.ForceHackerLocation ?? StateManager.PlayerLocation).ToString();
                case "endvisit":
                {
                    // the end of his search through the game's own methods (the postfixes end the watch), then he is gone
                    string end = "";
                    if (EnemyManager.State == ENEMY_STATE.HITMAN)
                    {
                        HitmanPatrolBehaviour.Ins.ReachedPatrolExitPoint();
                        Timer pt = Traverse.Create(HitmanPatrolBehaviour.Ins).Field("patrolTimer").GetValue<Timer>();
                        if (pt != null) pt.KillMe();
                        StopHitmanProxy();
                        HitmanBehaviour.Ins.KillPatrol();
                        HitmanBehaviour.Ins.KillWalk();
                        HitmanBehaviour.Ins.DeSpawn();
                        EnemyManager.HitManManager.DeSpawn();
                        end = "despawned";
                    }
                    if (StateManager.PlayerState == PLAYER_STATE.HIDING) StateManager.PlayerState = cdHostState;
                    Disarm();
                    return end + "|" + EnemyManager.State + "|" + StateManager.PlayerState + "|" + ch.Describe();
                }
                case "endsrun":
                    plugin.CoopDeathOverride = p[1] == "on";
                    return plugin.CoopSettingsNow.ToString();
                case "shot":
                {
                    string path = Path.Combine(Plugin.DataDir, "smoke-coop-host-" + p[1] + ".png");
                    if (File.Exists(path)) File.Delete(path);
                    ScreenCapture.CaptureScreenshot(path);
                    return GameBridge.Phase.ToString();
                }
            }
            return "unknown";
        }

        // ---------------------------------------------------------------- guest

        IEnumerator HostCd(string cmd, Action<string> result)
        {
            plugin.Session.SendChat("smoke:cd:" + cmd);
            string head = "smoke:cdack:" + cmd.Split(':')[0] + ":";
            string got = null;
            bool ok = false;
            IEnumerator w = Wait(() => (got = TakeInbox(head)) != null, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok) report.Add("host_cd_" + cmd.Split(':')[0], false, "no answer");
            if (result != null) result(ok ? got.Substring(head.Length) : null);
        }

        static string Field(string state, string key)
        {
            if (state == null) return null;
            foreach (string part in state.Split('|'))
                if (part.StartsWith(key + "=", StringComparison.Ordinal)) return part.Substring(key.Length + 1);
            return null;
        }

        IEnumerator CoopShot(string name)
        {
            string path = Path.Combine(Plugin.DataDir, "smoke-coop-" + name + ".png");
            if (File.Exists(path)) File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
            bool ok = false;
            IEnumerator w = Wait(() => File.Exists(path), 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("screenshot.smoke-coop-" + name + ".png", ok ? Screen.width + "x" + Screen.height : "missing");
        }

        /// <summary>The guard stands up once the intro has seated the guard (decisions R95) and the body is the smoke's to move.</summary>
        IEnumerator StandUp(string tag)
        {
            bool ok = false;
            float seatedSince = -1f;
            IEnumerator w = Wait(() =>
            {
                if (StateManager.PlayerState == PLAYER_STATE.ROAMING) return true;
                if (StateManager.PlayerState != PLAYER_STATE.DESK) seatedSince = -1f;
                else if (seatedSince < 0f) seatedSince = Time.realtimeSinceStartup;
                return seatedSince > 0f && Time.realtimeSinceStartup - seatedSince > 1.5f;
            }, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (StateManager.PlayerState == PLAYER_STATE.DESK)
                AccessTools.Method(typeof(deskController), "switchToRoamController").Invoke(ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK), null);
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.ROAMING, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add(tag, ok, StateManager.PlayerState.ToString());
            roamController.Ins.SetMasterLock(true);
        }

        /// <summary>The guard down: dead, the console on, the countdown; then the reload and the guard in the lobby.</summary>
        IEnumerator DownAndBack(string tag, string killer, bool expectRespawn)
        {
            CoopGuest cg = plugin.CoopGuest;
            bool ok = false;
            IEnumerator w = Wait(() => cg.Life.Status == GuardStatus.Down, 25f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add(tag + "_guard_down", ok && (killer == null || cg.Life.KilledBy == killer), cg.Describe() + ", killed by " + cg.Life.KilledBy);
            if (!ok) yield break;
            float downAt = Time.realtimeSinceStartup;
            w = Wait(() => plugin.OperatorGuest.Engaged && plugin.OperatorGuest.GuardDownView, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add(tag + "_console_on", ok, "engaged " + plugin.OperatorGuest.Engaged + ", banner " + plugin.OperatorGuest.KillBanner);
            if (!expectRespawn) yield break;
            string st = null;
            IEnumerator q = HostCd("state", r => st = r);
            while (q.MoveNext()) yield return null;
            report.Add(tag + "_host_run_goes_on", Field(st, "phase") == "Live" && Field(st, "kills") == "0" && Field(st, "guard") == "Down" && Field(st, "ghost") == "hidden"
                && Field(st, "pending") == "none", st);
            if (tag == "cult")
            {
                report.Add("cult_released_on_the_host", Field(st, "enemy") == "IDLE" && Field(st, "lockedout") == "0", st);
                // the console: the hacker at his desk on a camera, his face blurred (owner decision), no name tag, no remote actions
                OperatorGuestSelect("Desk");
                IEnumerator d = Delay(2.5f);
                while (d.MoveNext()) yield return null;
                int patches = FaceBlurRenderer.Patches;
                d = Delay(2f);
                while (d.MoveNext()) yield return null;
                report.Add("console_blurs_the_hackers_face", FaceBlurRenderer.Patches > patches && FaceBlurRenderer.LabelsHidden,
                    (FaceBlurRenderer.Patches - patches) + " patches in 2 s, name tags hidden " + FaceBlurRenderer.LabelsHidden + ", camera " + plugin.OperatorGuest.Selected);
                var dv = MainCameraHook.Ins != null ? Traverse.Create(MainCameraHook.Ins).Field("doubleVis").GetValue() as Behaviour : null;
                var lb = MainCameraHook.Ins != null ? Traverse.Create(MainCameraHook.Ins).Field("lensDistBlurPost").GetValue() as Behaviour : null;
                report.Add("console_picture_without_the_jumps_effects", dv != null && !dv.enabled && lb != null && !lb.enabled, "double vision " + (dv != null && dv.enabled) + ", lens blur " + (lb != null && lb.enabled));
                IEnumerator c = CoopShot("console");
                while (c.MoveNext()) yield return null;
                q = HostCd("shot:while-down", null);
                while (q.MoveNext()) yield return null;
            }
            w = Wait(() => cg.Life.Status == GuardStatus.Respawning, 100f, r => ok = r);
            while (w.MoveNext()) yield return null;
            float downFor = Time.realtimeSinceStartup - downAt;
            report.Add(tag + "_down_for_the_hosts_time", ok && Mathf.Abs(downFor - cg.Settings.DownSeconds) < 4f, downFor.ToString("0.0") + " s on the console (setting " + cg.Settings.DownSeconds + " s)");
            w = Wait(() => GameBridge.Phase == GamePhase.Title || GameBridge.Phase == GamePhase.Loading, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add(tag + "_world_reloads", ok, GameBridge.Phase.ToString());
            float reloadAt = Time.realtimeSinceStartup;
            w = Wait(() => cg.Life.Status == GuardStatus.Alive && GameBridge.Phase == GamePhase.Live, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            IEnumerator dd = Delay(1f);
            while (dd.MoveNext()) yield return null;
            report.Add(tag + "_respawned_in_the_lobby", ok && StateManager.PlayerLocation == PLAYER_LOCATION.LOBBY && !plugin.OperatorGuest.Engaged,
                "after " + (Time.realtimeSinceStartup - reloadAt).ToString("0.0") + " s: " + cg.Describe() + ", at " + StateManager.PlayerLocation + " " + V(roamController.Ins != null ? roamController.Ins.transform.position : Vector3.zero)
                + " (lobby spot " + V(cg.LobbySpot) + "), console " + plugin.OperatorGuest.Engaged);
            if (tag == "cult")
            {
                IEnumerator c = CoopShot("lobby");
                while (c.MoveNext()) yield return null;
            }
            roamController.Ins.SetMasterLock(true);
            // the host sees the guard again
            string back = null;
            IEnumerator hu = HostUntil2("state", r => Field(r, "guard") == "Alive" && Field(r, "ghost") == "visible", 20f, (k, r) => back = r);
            while (hu.MoveNext()) yield return null;
            report.Add(tag + "_host_sees_the_guard_again", Field(back, "guard") == "Alive" && Field(back, "ghost") == "visible", back);
        }

        IEnumerator HostUntil2(string cmd, Func<string, bool> want, float seconds, Action<bool, string> result)
        {
            float end = Time.realtimeSinceStartup + seconds;
            string last = null;
            bool ok = false;
            while (Time.realtimeSinceStartup < end)
            {
                IEnumerator q = HostCd(cmd, r => last = r);
                while (q.MoveNext()) yield return null;
                if (last != null && want(last))
                {
                    ok = true;
                    break;
                }
                IEnumerator d = Delay(0.5f);
                while (d.MoveNext()) yield return null;
            }
            result(ok, last);
        }

        void OperatorGuestSelect(string name)
        {
            IList<AnchorSpec> cams = plugin.OperatorGuest.Anchors;
            for (int i = 0; i < cams.Count; i++)
                if (cams[i].Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    plugin.OperatorGuest.Select(i);
                    return;
                }
        }

        static SkinnedMeshRenderer CultRenderer(CultSpawner c)
        {
            return Traverse.Create(c).Field<SkinnedMeshRenderer>("myRenderer").Value;
        }

        /// <summary>A cult figure standing in the world (its renderer on, away from the parking spot at the origin).</summary>
        static Transform CultFigure()
        {
            foreach (CultSpawner c in UnityEngine.Object.FindObjectsOfType<CultSpawner>())
            {
                SkinnedMeshRenderer r = CultRenderer(c);
                if (r != null && r.enabled && c.transform.position.sqrMagnitude > 25f) return c.transform;
            }
            return null;
        }

        IEnumerator CoopDeathGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            CoopGuest cg = plugin.CoopGuest;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            foreach (string old in Directory.GetFiles(Plugin.DataDir, "smoke-coop-*.png")) if (!Path.GetFileName(old).StartsWith("smoke-coop-host-", StringComparison.Ordinal)) File.Delete(old);
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_guard_mode", ok && s.Mode == ModeId.Guard, s.StatusText + ", mode " + s.Mode);
            if (!ok) yield break;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => gm.Mirror.HasSnapshot && plugin.GuardGuest.Engaged && plugin.Ghosts.Ghost != null && plugin.Ghosts.Ghost.Visible, 90f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("mirror_and_hacker_shown", ok, "snapshot " + gm.Mirror.HasSnapshot);
            if (!ok) yield break;
            Screen.SetResolution(1280, 720, false);
            IEnumerator d = Delay(2f);
            while (d.MoveNext()) yield return null;
            report.Add("coop_settings_from_the_host", !cg.Settings.DeathEndsRun && Mathf.Abs(cg.Settings.DownSeconds - 60f) < 0.01f, cg.Settings.ToString());
            IEnumerator su = StandUp("guard_stands_up");
            while (su.MoveNext()) yield return null;
            Vector3 desk = Floor(roamController.Ins.transform.position);
            report.Fact("guard_start", StateManager.PlayerLocation + " " + V(desk));

            // ---- 1. the cult goes for the guard; the guard walks into it
            string spawns = null;
            IEnumerator q = HostCd("cultspawns", r => spawns = r);
            while (q.MoveNext()) yield return null;
            int pick = -1;
            float threshold = 0f;
            Vector3 spot = Vector3.zero;
            foreach (string e in (spawns ?? "").Split(';'))
            {
                string[] f = e.Split(',');
                if (f.Length < 7 || f[1] != StateManager.PlayerLocation.ToString() || f[2] == "-") continue;
                pick = int.Parse(f[0], Inv2);
                threshold = P(f[2]);
                spot = new Vector3(P(f[4]), P(f[5]), P(f[6]));
                if (f[3] == "-") break; // prefer one that does not also need to see the player
            }
            report.Add("a_cult_spawn_that_measures_the_distance", pick >= 0, "in " + StateManager.PlayerLocation + ": " + (pick >= 0 ? "spawn " + pick + " at " + V(spot) + ", threshold " + threshold + " m" : spawns));
            if (pick < 0) yield break;
            // stand 5.5 m from the spot, looking away (the see-and-hide spawn appears only out of sight and 4 m away)
            // the cult female's close jump appears 0.85 m behind the guard and re-rolls until nothing is in her capsule there,
            // so the guard comes from a side with room behind the spot where the distance triggers
            Vector3 from = desk;
            float best = float.MaxValue;
            for (float a = 0f; a < 360f; a += 10f)
            {
                Vector3 dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                Vector3 c = Floor(spot + dir * 5.5f);
                if (Mathf.Abs(c.y - desk.y) > 0.3f || !Clear(c)) continue;
                bool room = true;
                for (float r = threshold - 0.6f; r <= threshold + 1.3f && room; r += 0.35f)
                {
                    Vector3 b = Floor(spot + dir * r);
                    room = Mathf.Abs(b.y - desk.y) < 0.3f && !Physics.CheckCapsule(b + Vector3.up * 0.2f, b + Vector3.up * 1.8f, 0.45f, ~((1 << 2) | (1 << 12) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore);
                }
                if (!room) continue;
                float dd = Vector3.Distance(c, desk);
                if (dd < best)
                {
                    best = dd;
                    from = c;
                }
            }
            GuardTo(from, YawTo(spot, from));
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            string ans = null;
            q = HostCd("cult:" + pick, r => ans = r);
            while (q.MoveNext()) yield return null;
            report.Add("host_sends_the_cult_to_the_guard", ans != null && ans.StartsWith("guard", StringComparison.Ordinal), ans);
            w = Wait(() => cg.Running != null && cg.Running.Threat == CoopThreat.Cult, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cult_runs_in_the_guards_world", ok && cg.Life.Status == GuardStatus.Dying, cg.Describe());
            Transform figure = null;
            w = Wait(() => (figure = CultFigure()) != null, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cult_figure_appears_for_the_guard", ok, figure != null ? figure.name + " at " + V(figure.position) : "none (guard at " + V(roamController.Ins.transform.position) + ")");
            if (!ok) yield break;
            // walk into it, looking at it; once the cult stages its close jump (it clears the save: blocked) the guard stands still
            Vector3 pos = Floor(roamController.Ins.transform.position);
            float walkStart = Time.realtimeSinceStartup;
            bool shot = false;
            int clears0 = SaveGuard.BlockedClears;
            float nextDiag = 0f;
            int inMesh = 0, notInMesh = 0;
            CultFemaleBehaviour fem = CultFemaleBehaviour.Ins;
            CultSpawner femSpawner = fem != null ? fem.GetComponent<CultSpawner>() : null;
            if (femSpawner != null)
            {
                femSpawner.InMeshEvents.Event += () => inMesh++;
                femSpawner.NotInMeshEvents.Event += () => notInMesh++;
            }
            while (cg.Life.Status == GuardStatus.Dying && Time.realtimeSinceStartup - walkStart < 30f)
            {
                bool staged = SaveGuard.BlockedClears > clears0;
                if (staged && Time.realtimeSinceStartup >= nextDiag)
                {
                    nextDiag = Time.realtimeSinceStartup + 1f;
                    var ft = fem != null ? Traverse.Create(femSpawner) : null;
                    MpLog.Info("smoke coop: close jump staged; female " + (fem == null ? "none" : (fem.gameObject.activeInHierarchy ? "active" : "INACTIVE") + " at " + V(fem.transform.position)
                        + ", spawner enabled " + (femSpawner != null && femSpawner.enabled) + ", check " + (ft != null ? ft.Field<bool>("inMeshCheckActive").Value : false)
                        + ", inMesh events " + inMesh + ", not " + notInMesh + ", colliders " + DescribeColliders(fem.gameObject) + ", overlaps " + Overlaps(fem.gameObject))
                        + "; closeJumpActive " + Traverse.Create(EnemyManager.CultManager).Field<bool>("closeJumpActive").Value + ", player " + V(roamController.Ins.transform.position) + " " + StateManager.PlayerState);
                }
                Vector3 target = Floor(figure.position);
                Vector3 to = target - pos;
                to.y = 0f;
                if (to.magnitude > 0.5f && !staged) pos = Floor(pos + to.normalized * Mathf.Min(2.0f * Time.unscaledDeltaTime, to.magnitude - 0.5f));
                if (StateManager.PlayerState == PLAYER_STATE.ROAMING || StateManager.PlayerState == PLAYER_STATE.BUSY)
                {
                    roamController roam = roamController.Ins;
                    if (roam != null && cg.Life.Status == GuardStatus.Dying && !CultJumping() && !staged) GuardTo(pos, YawTo(pos, target), 5f);
                }
                if (!shot && CultJumping() && Time.realtimeSinceStartup - jumpSeenAt > 1.2f)
                {
                    shot = true;
                    IEnumerator c = CoopShot("cult-jump");
                    while (c.MoveNext()) yield return null;
                }
                yield return null;
            }
            report.Fact("cult_walk_s", (Time.realtimeSinceStartup - walkStart).ToString("0.0"));
            IEnumerator dab = DownAndBack("cult", "KILLED", true);
            while (dab.MoveNext()) yield return null;
            if (cg.Life.Status != GuardStatus.Alive) yield break;

            // ---- 2. the hitman's real visit (the game's own spawn, lock pick and search, review m6 M3): the guard at the peephole
            //      holds him at the door once; then the guard takes a motion sensor and is caught standing in the main room by
            //      the game's own mainRoomHunt; the sensor goes back to its shelf for both players (review m6 M1)
            string give = null;
            q = HostCd("givesensor", r => give = r);
            while (q.MoveNext()) yield return null;
            List<MotionSensorObject> owned = null;
            w = Wait(() => (owned = GuardObjects.OwnedSensors()) != null && owned.Count >= 1 && GuardObjects.SensorShown(owned[0]), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("a_motion_sensor_on_its_shelf_for_the_guard", ok, "host owns " + give + "; the guard's world " + (owned != null ? owned.Count + " sensors" + (owned.Count > 0 ? ", slot 0 at " + V(owned[0].transform.position) : "") : "none"));
            Vector3 shelf = ok ? owned[0].transform.position : desk;
            DoorTrigger mainDoor = gm.Objects.Doors[RequestValidator.MainDoor];
            Vector3 doorAt = mainDoor.transform.position;
            Vector3 peepFrom = Floor(doorAt + (desk - doorAt).normalized * 0.8f);
            GuardTo(peepFrom, YawTo(peepFrom, doorAt));
            w = Wait(() => StateManager.PlayerLocation == PLAYER_LOCATION.MAIN_ROON, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            peepHoleController.Ins.DoTakeOver();
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.PEEPING, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_at_the_peephole", ok, StateManager.PlayerLocation + " " + StateManager.PlayerState);
            q = HostCd("realvisit", r => ans = r);
            while (q.MoveNext()) yield return null;
            report.Fact("hitman_visit_started", ans);
            string st2 = null;
            IEnumerator hu2 = HostUntil2("state", r => Field(r, "delays") == "1", 120f, (k2, r) => st2 = r);
            while (hu2.MoveNext()) yield return null;
            report.Add("the_peephole_holds_his_lock_pick_once", Field(st2, "delays") == "1" && Field(st2, "lockpick") == "1", "delay " + Field(st2, "delay") + " / " + st2);
            if (Field(st2, "delays") != "1") yield break;
            IEnumerator c2 = CoopShot("peephole");
            while (c2.MoveNext()) yield return null;
            peepHoleController.Ins.ForceOut();
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.ROAMING, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            q = HostCd("hide", r => ans = r);
            while (q.MoveNext()) yield return null;
            report.Fact("host_hides", ans);
            RequestResultMsg res = null;
            MotionSensorObject carried = owned != null && owned.Count > 0 ? owned[0] : null;
            bool tookSensor = carried != null; // the reload destroys this world's sensor (a destroyed Unity object == null)
            if (tookSensor)
            {
                Vector3 st = Floor(shelf + (desk - shelf).normalized * 0.9f);
                GuardTo(st, YawTo(st, shelf), 20f);
                d = Delay(0.5f);
                while (d.MoveNext()) yield return null;
                IEnumerator k0 = Click(() => Invoke(carried, "enterPlacementMode"), r => res = r);
                while (k0.MoveNext()) yield return null;
                string hs = null;
                IEnumerator hu3 = HostUntil2("sensor:0", r => r.StartsWith("Guard", StringComparison.Ordinal), 6f, (k3, r) => hs = r);
                while (hu3.MoveNext()) yield return null;
                report.Add("guard_carries_the_sensor_into_the_search", res != null && res.Accepted && hs != null && hs.StartsWith("Guard", StringComparison.Ordinal),
                    "answer " + Answer(res) + "; host " + hs + "; the guard " + StateManager.PlayerState + " at " + StateManager.PlayerLocation);
            }
            // he searches only the hacker's room (owner answers of 12 Oct 2026, R103): the hacker hides in the main room, so a
            // guard in the bathroom is left alone; back in the main room during the same search the guard is caught
            Vector3 mainSpot = Floor(roamController.Ins.transform.position);
            DoorTrigger bathDoor;
            gm.Objects.Doors.TryGetValue(CoopRules.BathroomDoor, out bathDoor);
            bool inBath = false;
            if (bathDoor != null)
            {
                Vector3 bd = bathDoor.transform.position;
                Vector3 fw = bathDoor.transform.forward, rt = bathDoor.transform.right;
                fw.y = 0f;
                rt.y = 0f;
                foreach (float dist in new[] { 1.0f, 1.5f, 2.0f })
                    foreach (Vector3 dir in new[] { fw, -fw, rt, -rt })
                    {
                        if (inBath) break;
                        Vector3 bathSpot = Floor(bd + dir.normalized * dist);
                        GuardTo(bathSpot, YawTo(bathSpot, bd));
                        w = Wait(() => StateManager.PlayerLocation == PLAYER_LOCATION.BATH_ROOM, 1f, r => inBath = r);
                        while (w.MoveNext()) yield return null;
                    }
            }
            report.Add("guard_goes_to_the_bathroom_before_the_search", inBath, StateManager.PlayerLocation + " at " + V(roamController.Ins.transform.position) + ", door found " + (bathDoor != null));
            string stOther = null;
            IEnumerator huOther = HostUntil2("state", r => Field(r, "hunting") == "1", 90f, (k4, r) => stOther = r);
            while (huOther.MoveNext()) yield return null;
            d = Delay(cg.Settings.HuntGraceSeconds + 3f);
            while (d.MoveNext()) yield return null;
            q = HostCd("state", r => stOther = r);
            while (q.MoveNext()) yield return null;
            bool spared = Field(stOther, "hunting") == "1" && cg.Running == null && cg.Life.Status == GuardStatus.Alive && StateManager.PlayerLocation == PLAYER_LOCATION.BATH_ROOM;
            report.Add("guard_in_the_other_room_survives_his_search", inBath && spared, "searched " + cg.HuntRoom + ", guard " + cg.Life.Status + " at " + StateManager.PlayerLocation + " / " + stOther);
            GuardTo(mainSpot, YawTo(mainSpot, shelf));
            while (w.MoveNext()) yield return null;
            q = HostCd("state", r => st2 = r);
            while (q.MoveNext()) yield return null;
            report.Add("the_games_own_search_catches_the_guard", ok && Field(st2, "hunts") == "1", "hunts started by the game " + Field(st2, "hunts") + " / " + cg.Describe() + " / " + st2);
            if (ok)
            {
                d = Delay(1.0f);
                while (d.MoveNext()) yield return null;
                IEnumerator c = CoopShot("hitman-jump");
                while (c.MoveNext()) yield return null;
            }
            q = HostCd("endvisit", r => ans = r);
            while (q.MoveNext()) yield return null;
            report.Fact("hitman_visit_ended", ans);
            dab = DownAndBack("hitman", "ASSASSINATED", true);
            while (dab.MoveNext()) yield return null;
            if (cg.Life.Status != GuardStatus.Alive) yield break;
            if (tookSensor)
            {
                string hs = null;
                IEnumerator hu4 = HostUntil2("sensor:0", r => r.StartsWith("Home", StringComparison.Ordinal), 6f, (k4, r) => hs = r);
                while (hu4.MoveNext()) yield return null;
                w = Wait(() => (owned = GuardObjects.OwnedSensors()) != null && owned.Count >= 1 && GuardObjects.SensorShown(owned[0]) && Vector3.Distance(owned[0].transform.position, shelf) < 0.05f, 15f, r => ok = r);
                while (w.MoveNext()) yield return null;
                report.Add("the_sensor_the_guard_carried_is_back_on_its_shelf", hs != null && hs.StartsWith("Home", StringComparison.Ordinal) && ok,
                    "host " + hs + "; the respawned guard's world " + (owned != null && owned.Count > 0 ? V(owned[0].transform.position) + (GuardObjects.SensorShown(owned[0]) ? " shown" : " hidden") : "none"));
                if (ok)
                {
                    MotionSensorObject again = owned[0];
                    Vector3 st = Floor(shelf + (desk - shelf).normalized * 0.9f);
                    GuardTo(st, YawTo(st, shelf), 20f);
                    d = Delay(0.5f);
                    while (d.MoveNext()) yield return null;
                    IEnumerator k5 = Click(() => Invoke(again, "enterPlacementMode"), r => res = r);
                    while (k5.MoveNext()) yield return null;
                    bool took = res != null && res.Accepted;
                    w = Wait(() => GuardObjects.CarriedSensor() == again, 6f, r => ok = r);
                    while (w.MoveNext()) yield return null;
                    k5 = Click(() => GuardObjects.Sensors.ReturnMotionSensor(), r => res = r);
                    while (k5.MoveNext()) yield return null;
                    IEnumerator hu5 = HostUntil2("sensor:0", r => r.StartsWith("Home", StringComparison.Ordinal), 6f, (k6, r) => hs = r);
                    while (hu5.MoveNext()) yield return null;
                    report.Add("the_sensor_can_be_taken_and_put_back_again", took && ok && res != null && res.Accepted && hs.StartsWith("Home", StringComparison.Ordinal), "take " + took + ", put back " + Answer(res) + "; host " + hs);
                }
            }
            GuardTo(Floor(cg.LobbySpot), roamController.Ins.transform.eulerAngles.y);
            w = Wait(() => StateManager.PlayerLocation == PLAYER_LOCATION.LOBBY && StateManager.PlayerState == PLAYER_STATE.ROAMING, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guard_back_in_the_lobby", ok, StateManager.PlayerLocation + " " + StateManager.PlayerState + " at " + V(roamController.Ins.transform.position));

            // ---- 3. his visit: the main door is held shut for the guard; the floor 1 door springs the ambush; the option ends the run
            q = HostCd("endsrun:on", r => ans = r);
            while (q.MoveNext()) yield return null;
            q = HostCd("visit", null);
            while (q.MoveNext()) yield return null;
            w = Wait(() => cg.Settings.DeathEndsRun && EnemyManager.State == ENEMY_STATE.HITMAN, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("option_and_visit_reach_the_guard", ok, cg.Settings + ", mutex " + EnemyManager.State);
            res = null;
            DoorTrigger main = gm.Objects.Doors[RequestValidator.MainDoor];
            IEnumerator k = Click(() => plugin.GuardGuest.RequestDoor(main, RemoteAction.DoorUse), r => res = r);
            while (k.MoveNext()) yield return null;
            report.Add("main_door_held_shut_during_the_visit", res != null && res.Reason == RequestReason.HeldShut, Answer(res));
            // the hacker in the bathroom: he waits at its door with the hacker's jump on it (review m6 M2)
            string loc = null;
            q = HostCd("hackerloc:BATH_ROOM", r => loc = r);
            while (q.MoveNext()) yield return null;
            DoorTrigger bath;
            gm.Objects.Doors.TryGetValue(CoopRules.BathroomDoor, out bath);
            res = null;
            if (bath != null)
            {
                k = Click(() => plugin.GuardGuest.RequestDoor(bath, RemoteAction.DoorUse), r => res = r);
                while (k.MoveNext()) yield return null;
            }
            q = HostCd("hackerloc:back", null);
            while (q.MoveNext()) yield return null;
            report.Add("bathroom_door_held_shut_for_a_hacker_in_the_bathroom", loc == "BATH_ROOM" && res != null && res.Reason == RequestReason.HeldShut, "hacker at " + loc + ", door found " + (bath != null) + ", answer " + Answer(res));
            report.Fact("guard_before_the_ambush", StateManager.PlayerLocation + " " + V(roamController.Ins.transform.position));
            DoorTrigger door1;
            gm.Objects.Doors.TryGetValue("Door1", out door1);
            res = null;
            if (door1 != null)
            {
                k = Click(() => plugin.GuardGuest.RequestDoor(door1, RemoteAction.DoorUse), r => res = r);
                while (k.MoveNext()) yield return null;
            }
            w = Wait(() => cg.Running != null && cg.Running.Threat == CoopThreat.HitmanVisit, 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("floor_door_springs_the_ambush", ok && cg.Running.Jump == "HitmanFloor1Jump", Answer(res) + " / " + cg.Describe());
            if (ok)
            {
                d = Delay(1.0f);
                while (d.MoveNext()) yield return null;
                IEnumerator c = CoopShot("ambush-jump");
                while (c.MoveNext()) yield return null;
            }
            dab = DownAndBack("ambush", "ASSASSINATED", false);
            while (dab.MoveNext()) yield return null;
            w = Wait(() => plugin.OperatorGuest.KillBanner == ThreatText.KillBanner(ThreatText.GuardKilled), 15f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("the_option_ends_the_run", ok, "banner " + plugin.OperatorGuest.KillBanner);
            if (ok)
            {
                IEnumerator c = CoopShot("runend");
                while (c.MoveNext()) yield return null;
                q = HostCd("shot:runend", null);
                while (q.MoveNext()) yield return null;
            }
            w = Wait(() => GameBridge.Phase == GamePhase.Title, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("both_back_on_the_title", ok && cg.Life.Status == GuardStatus.Alive, GameBridge.Phase + ", " + cg.Describe());

            report.Fact("guest_game_overs_blocked", ThreatGuards.GuestGameOversBlocked);
            report.Fact("guest_game_overs_taken", cg.GameOversTaken);
            report.Add("three_deaths_three_game_overs_taken", cg.GameOversTaken == 3 && ThreatGuards.GuestGameOversBlocked == 0, cg.GameOversTaken + " taken, " + ThreatGuards.GuestGameOversBlocked + " blocked (" + cg.Describe() + ")");
            report.Add("no_sequence_errors", cg.SequenceErrors == 0, cg.LastError ?? "none");
            GameBridge.SaveFileState saveAfter = GameBridge.ProbeSaveFile();
            report.Add("guest_save_untouched", saveAfter.SameAs(saveBefore), saveBefore + " -> " + saveAfter);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            s.SendChat("smoke:done");
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
        }

        float jumpSeenAt = -1f;

        static string Overlaps(GameObject go)
        {
            var cap = go.GetComponent<CapsuleCollider>();
            if (cap == null) return "-";
            Vector3 c = go.transform.TransformPoint(cap.center);
            float h = Mathf.Max(0f, cap.height * 0.5f - cap.radius);
            Vector3 axis = cap.direction == 0 ? go.transform.right : cap.direction == 2 ? go.transform.forward : go.transform.up;
            var l = new List<string>();
            foreach (Collider o in Physics.OverlapCapsule(c - axis * h, c + axis * h, cap.radius, ~0, QueryTriggerInteraction.Collide))
                if (o != null && o.gameObject != go) l.Add(o.name + "[" + LayerMask.LayerToName(o.gameObject.layer) + (o.isTrigger ? ",trigger" : "") + "]");
            return "r " + cap.radius.ToString("0.00", Inv2) + " h " + cap.height.ToString("0.00", Inv2) + ": " + (l.Count == 0 ? "none" : string.Join(" ", l.ToArray()));
        }

        static string DescribeColliders(GameObject go)
        {
            var l = new List<string>();
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) l.Add(c.GetType().Name + (c.enabled ? "" : " off") + (c.isTrigger ? " trigger" : ""));
            Rigidbody rb = go.GetComponent<Rigidbody>();
            return (l.Count == 0 ? "none" : string.Join("/", l.ToArray())) + (rb != null ? ", rigidbody" : ", no rigidbody");
        }

        /// <summary>The cult's close jump took the guard's controls (the hammer behind the guard).</summary>
        bool CultJumping()
        {
            bool j = StateManager.PlayerState == PLAYER_STATE.BUSY || (CultRoamJumper.Ins != null && GameManager.InteractionManager != null && Traverse.Create(GameManager.InteractionManager).Field<bool>("lockInteraction").Value);
            if (j && jumpSeenAt < 0f) jumpSeenAt = Time.realtimeSinceStartup;
            return j;
        }
    }
}
