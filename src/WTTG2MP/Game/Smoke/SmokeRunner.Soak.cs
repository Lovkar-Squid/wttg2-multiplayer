using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "soak" (plan M2 done-when: "20 minutes of host play with threats active produce no threat on the guest").
    /// The host activates its threats at once and lets its own schedulers run for <c>-mp-soak-minutes</c> (default
    /// 20), optionally after discovering <c>-mp-soak-keys</c> keys so the hitman and the cult are armed; when a blackout hits, it flips the breaker after 10 s like a player would. Every minute the guest compares
    /// its world with the host's (as in "mirror"); every frame it checks that its enemy mutex is the host's and that
    /// none of its own threat starts was reached. The host's player stays at the desk, so a host threat may end the
    /// run early (that is reported, the guest's checks up to then still count).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        IEnumerator SoakHost()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            HostWorldSync sync = plugin.HostSync;
            float minutes = plugin.Args.SoakMinutes > 0 ? plugin.Args.SoakMinutes : 20f;
            report.Fact("soak_minutes", minutes);
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting", ok, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;
            w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke soak host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => sync.Sending && sync.Sender.SnapshotsSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_sent_after_guest_ready", ok, null);
            if (!ok) yield break;

            GameManager.StageManager.ManuallyActivateThreats();
            report.Add("host_threats_activated", GameBridge.ThreatsActivatedInWorld, null);
            report.Fact("soak_keys", plugin.Args.SoakKeys);
            for (int i = 0; i < plugin.Args.SoakKeys; i++) GameManager.TheCloud.ForceKeyDiscover(); // arms hitman and cult like found keys

            float start = Time.realtimeSinceStartup;
            float end = start + minutes * 60f;
            float nextCompare = start + 60f;
            float offSince = -1f;
            int blackouts = 0, breakerFlips = 0, compares = 0;
            var enemyStates = new List<string>();
            byte lastEnemy = (byte)EnemyManager.State;
            bool worldEnded = false;
            while (Time.realtimeSinceStartup < end)
            {
                if (GameBridge.Phase != GamePhase.Live)
                {
                    worldEnded = true;
                    break;
                }
                if (!s.PeerConnected) break;
                float now = Time.realtimeSinceStartup;
                if ((byte)EnemyManager.State != lastEnemy)
                {
                    lastEnemy = (byte)EnemyManager.State;
                    enemyStates.Add(EnemyManager.State + "@" + (now - start).ToString("0") + "s");
                    MpLog.Info("soak: host enemy mutex " + EnemyManager.State);
                }
                if (EnvironmentManager.PowerState == POWER_STATE.OFF)
                {
                    if (offSince < 0)
                    {
                        offSince = now;
                        blackouts++;
                        MpLog.Info("soak: host blackout #" + blackouts);
                    }
                    else if (now - offSince > 10f && EnvironmentManager.PowerBehaviour != null)
                    {
                        EnvironmentManager.PowerBehaviour.SwitchPowerOn(); // the player flips the breaker
                        breakerFlips++;
                        offSince = -1f;
                    }
                }
                else
                {
                    offSince = -1f;
                }
                if (now >= nextCompare)
                {
                    nextCompare = now + 60f;
                    compares++;
                    IEnumerator st = Step("minute_" + compares, null, null, 0f);
                    while (st.MoveNext()) yield return null;
                    continue;
                }
                yield return null;
            }
            float ran = (Time.realtimeSinceStartup - start) / 60f;
            report.Fact("soak_ran_minutes", ran.ToString("0.0"));
            report.Fact("host_blackouts", blackouts);
            report.Fact("host_breaker_flips", breakerFlips);
            report.Fact("host_enemy_states", enemyStates.Count == 0 ? "none" : string.Join(", ", enemyStates.ToArray()));
            report.Fact("host_world_ended_early", worldEnded);
            report.Fact("deltas_sent", sync.Sender.DeltasSent);
            report.Fact("exceptions_in_host", Dev.LogWatch.Exceptions);
            report.Add("guest_stayed_connected", s.PeerConnected || worldEnded, s.StatusText);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host (must be 0)");
            if (!worldEnded && s.PeerConnected)
            {
                IEnumerator st = Step("end", null, null, 0f);
                while (st.MoveNext()) yield return null;
            }
            s.SendChat("smoke:done");
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        IEnumerator SoakGuest()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined", ok, s.StatusText);
            if (!ok) yield break;
            w = Wait(() => GameBridge.Phase == GamePhase.Live && gm.Mirror.HasSnapshot, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live_with_snapshot", ok, null);
            if (!ok) yield break;

            string[] starts =
            {
                "HitManManager.stageHitmanPatrol", "CultManager.attemptSpawn", "CultManager.powerWentOff", "CultManager.attemptLightJump",
                "DollMakerManager.triggerDollMakerSpawn", "DollMakerManager.triggerMarkerTimesUp", "DollMakerManager.forcePowerTrip",
                "BreatherManager.PlayerSpawnedToDeadDrop", "HackerManager.RollHack",
            };
            int mismatchFrames = 0, longestMismatch = 0, run = 0;
            float giveUp = Time.realtimeSinceStartup + 60f * 60f;
            bool hostGone = false;
            while (Time.realtimeSinceStartup < giveUp)
            {
                if (GameBridge.Phase == GamePhase.Live && gm.Mirror.HasSnapshot)
                {
                    // The mirror runs before this check in the frame: a difference that lasts is a local change.
                    if ((byte)EnemyManager.State != gm.Mirror.Target.EnemyState)
                    {
                        mismatchFrames++;
                        run++;
                        if (run > longestMismatch) longestMismatch = run;
                    }
                    else
                    {
                        run = 0;
                    }
                }
                if (!s.IsGuestActive || GameBridge.Phase == GamePhase.Title)
                {
                    hostGone = true;
                    break;
                }
                if (inbox.Count == 0)
                {
                    yield return null;
                    continue;
                }
                string line = inbox.Dequeue();
                if (line.StartsWith("smoke:step:", StringComparison.Ordinal))
                {
                    IEnumerator c = CompareStep(line);
                    while (c.MoveNext()) yield return null;
                }
                else if (line == "smoke:done")
                {
                    break;
                }
            }
            var reached = new List<string>();
            foreach (string id in starts) if (GuestSchedulers.BlockedCount(id) > 0) reached.Add(id + " x" + GuestSchedulers.BlockedCount(id));
            report.Add("guest_no_threat_start_reached", reached.Count == 0, reached.Count == 0 ? "no start method of the guest's own schedulers was even called" : "skipped: " + string.Join(", ", reached.ToArray()));
            report.Add("guest_enemy_mutex_followed_the_host", longestMismatch <= 2 && gm.EnemyCorrections == 0,
                mismatchFrames + " frames differed, longest run " + longestMismatch + " frames, " + gm.EnemyCorrections + " corrections");
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("host_left_or_ended_world_early", hostGone);
            report.Fact("mirror_deltas", gm.Mirror.DeltasReceived);
            report.Fact("mirror_actions", gm.ActionsDone);
            foreach (KeyValuePair<string, int> kv in GuestSchedulers.Blocked) report.Fact("skipped." + kv.Key, kv.Value);
            if (s.Active) s.Stop("smoke done");
        }
    }
}
