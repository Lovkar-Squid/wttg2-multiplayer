using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "mirror" (plan M2, two instances): the host changes its world step by step (main door open/close/lock,
    /// every light switch, blackout and breaker, clock, enemy mutex, a change while the guest is disconnected) and
    /// after each step tells the guest over chat what its world looks like; the guest waits until its own world reads
    /// the same and reports a check per step. Then the guest runs the kill-switch audit on its own world.
    /// Control lines: "smoke:step:&lt;name&gt;:&lt;hour&gt;:&lt;minute&gt;:&lt;fingerprint without clock&gt;", "smoke:drop",
    /// "smoke:killswitch", "smoke:done"; the guest answers "smoke:ack:&lt;name&gt;".
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        const float StepTimeout = 20f;

        readonly Queue<string> inbox = new Queue<string>();
        bool inboxHooked;

        void HookInbox()
        {
            if (inboxHooked) return;
            inboxHooked = true;
            plugin.Session.OtherMessage += m =>
            {
                var c = m as ChatMsg;
                if (c != null && c.Text.StartsWith("smoke:", StringComparison.Ordinal)) inbox.Enqueue(c.Text);
            };
        }

        /// <summary>
        /// Fingerprint without the clock (it ticks every 30 s and is checked on its own). The threat flag is included:
        /// on the guest it is the host's flag as received.
        /// </summary>
        static string NoClock(WorldState s)
        {
            WorldState c = s.Clone();
            c.HasClock = false;
            return c.Fingerprint(true);
        }

        // ---------------------------------------------------------------- host

        IEnumerator MirrorHost()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            HostWorldSync sync = plugin.HostSync;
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
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke mirror host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => sync.Sending && sync.Sender.SnapshotsSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_sent_after_guest_ready", ok, "snapshots " + sync.Sender.SnapshotsSent);
            if (!ok) yield break;

            WorldObjects objs = sync.Objects;
            report.Fact("host_doors", objs.Doors.Count + ": " + string.Join(", ", new List<string>(objs.Doors.Keys).ToArray()));
            report.Fact("host_light_switches", objs.Lights.Count);
            report.Add("door_and_light_ids_unique", objs.DuplicateDoorIds == 0 && objs.DuplicateLightIds == 0,
                "duplicate door ids " + objs.DuplicateDoorIds + ", duplicate light ids " + objs.DuplicateLightIds);
            report.Add("main_door_found", objs.Doors.ContainsKey("MainDoor"), null);
            report.Add("light_switches_found", objs.Lights.Count > 0, objs.Lights.Count + " switches");
            if (!objs.Doors.ContainsKey("MainDoor") || objs.Lights.Count == 0) yield break;
            DoorTrigger main = objs.Doors["MainDoor"];
            report.Fact("main_door_lockable", main.DoorLockable);

            IEnumerator st = Step("initial", null, null, 0f);
            while (st.MoveNext()) yield return null;

            st = Step("main_door_open", () => main.ForceOpenDoor(), () => sync.Current.Doors["MainDoor"].Open, 2f);
            while (st.MoveNext()) yield return null;
            st = Step("main_door_closed", () => main.ForceDoorClose(), () => !sync.Current.Doors["MainDoor"].Open, 2f);
            while (st.MoveNext()) yield return null;
            MethodBaseInvoker lockToggle = Invoker(typeof(DoorTrigger), "rightClickAction");
            st = Step("main_door_locked", () => lockToggle(main), () => sync.Current.Doors["MainDoor"].Locked, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("main_door_unlocked", () => lockToggle(main), () => !sync.Current.Doors["MainDoor"].Locked, 1f);
            while (st.MoveNext()) yield return null;

            MethodBaseInvoker lightToggle = Invoker(typeof(LightTrigger), "triggerLights");
            var before = new Dictionary<int, bool>(sync.Current.Lights);
            st = Step("every_light_switch_toggled", () => { foreach (LightTrigger l in objs.Lights.Values) lightToggle(l); },
                () => AllLights(sync.Current, before, true), 1f);
            while (st.MoveNext()) yield return null;
            st = Step("every_light_switch_back", () => { foreach (LightTrigger l in objs.Lights.Values) lightToggle(l); },
                () => AllLights(sync.Current, before, false), 1f);
            while (st.MoveNext()) yield return null;

            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            st = Step("power_off", () => pb.ForcePowerOff(), () => !sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            // Review M2-2: a switch used while the power stays off on both sides. The guest has to switch it inside a
            // quiet power cycle; switching it back restores the host's lamps for the breaker step (I-3).
            var dark = default(KeyValuePair<int, LightTrigger>);
            foreach (KeyValuePair<int, LightTrigger> kv in objs.Lights)
            {
                dark = kv;
                break;
            }
            bool darkBefore = sync.Current.Lights[dark.Key];
            report.Fact("blackout_switch", dark.Key);
            st = Step("light_toggled_in_blackout", () => lightToggle(dark.Value),
                () => sync.Current.Lights[dark.Key] != darkBefore && !sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("light_back_in_blackout", () => lightToggle(dark.Value),
                () => sync.Current.Lights[dark.Key] == darkBefore && !sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("power_on_by_breaker", () => pb.SwitchPowerOn(), () => sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("power_off_again", () => pb.ForcePowerOff(), () => !sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("power_on_forced", () => pb.ForcePowerOn(), () => sync.Current.PowerOn, 1f);
            while (st.MoveNext()) yield return null;
            st = Step("power_locked_out", () => pb.LockedOut = true, () => sync.Current.PowerLockedOut, 0.5f);
            while (st.MoveNext()) yield return null;
            st = Step("power_lock_out_cleared", () => pb.LockedOut = false, () => !sync.Current.PowerLockedOut, 0.5f);
            while (st.MoveNext()) yield return null;

            // The clock: one minute before the next hour, then let the host's own TimeKeeper roll it over.
            int hourBefore = GameManager.TimeKeeper.GetCurrentGameHour();
            st = Step("clock_advanced", () =>
            {
                TimeKeeper tk = GameManager.TimeKeeper;
                Traverse t = Traverse.Create(tk);
                t.Field("gameMin").SetValue(59);
                t.Field("curTimeStamp").SetValue(Time.time - t.Field<float>("secondsToMin").Value);
            }, () => GameManager.TimeKeeper.GetCurrentGameHour() == hourBefore + 1, 0.5f);
            while (st.MoveNext()) yield return null;
            report.Fact("host_clock_after_advance", GameManager.TimeKeeper.GetCurrentTimeString());

            st = Step("enemy_state_cult", () => EnemyManager.State = ENEMY_STATE.CULT, () => sync.Current.EnemyState == (byte)ENEMY_STATE.CULT, 0.5f);
            while (st.MoveNext()) yield return null;
            st = Step("enemy_state_idle", () => EnemyManager.State = ENEMY_STATE.IDLE, () => sync.Current.EnemyState == (byte)ENEMY_STATE.IDLE, 0.5f);
            while (st.MoveNext()) yield return null;

            // Reconnect: the guest drops its connection; the host changes its world meanwhile; the resume snapshot
            // must bring the guest to the same state.
            int snapshotsBefore = sync.Sender.SnapshotsSent;
            s.SendChat("smoke:drop");
            w = Wait(() => s.Host != null && s.Host.State == HostState.GuestLost, 20f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_connection_dropped", ok, s.StatusText);
            if (!ok) yield break;
            main.ForceOpenDoor();
            int changed = 0;
            foreach (LightTrigger l in objs.Lights.Values)
            {
                if (changed++ >= 2) break;
                lightToggle(l);
            }
            pb.ForcePowerOff();
            report.Add("host_changed_world_while_guest_was_away", sync.Sender.SnapshotsSent == snapshotsBefore, "main door open, 2 switches toggled, blackout");
            w = Wait(() => s.Host != null && s.Host.HasGuest && sync.Sending && sync.Sender.SnapshotsSent > snapshotsBefore, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_resumed_and_got_a_new_snapshot", ok, s.StatusText + ", snapshots " + sync.Sender.SnapshotsSent);
            if (!ok) yield break;
            st = Step("after_resume", null, null, 1.5f);
            while (st.MoveNext()) yield return null;

            st = Step("restored", () =>
            {
                main.ForceDoorClose();
                pb.ForcePowerOn();
                changed = 0;
                foreach (LightTrigger l in objs.Lights.Values)
                {
                    if (changed++ >= 2) break;
                    lightToggle(l);
                }
            }, () => sync.Current.PowerOn && !sync.Current.Doors["MainDoor"].Open, 2f);
            while (st.MoveNext()) yield return null;

            // Threat activation is reported (information only; the guest's own handlers stay skipped).
            st = Step("threats_activated", () => GameManager.StageManager.ManuallyActivateThreats(), () => sync.Current.ThreatsActivated, 0.5f);
            while (st.MoveNext()) yield return null;

            // Kill-switch audit on the guest, then one more comparison.
            s.SendChat("smoke:killswitch");
            string ack = null;
            w = Wait(() => (ack = TakeInbox("smoke:ack:killswitch")) != null, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_ran_kill_switch_audit", ok, null);
            st = Step("final", null, null, 0f);
            while (st.MoveNext()) yield return null;

            report.Fact("snapshots_sent", sync.Sender.SnapshotsSent);
            report.Fact("deltas_sent", sync.Sender.DeltasSent);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            report.Fact("exceptions_in_host", Dev.LogWatch.Exceptions);
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host (must be 0)");

            s.SendChat("smoke:done");
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        static bool AllLights(WorldState now, Dictionary<int, bool> before, bool flipped)
        {
            foreach (KeyValuePair<int, bool> kv in before)
            {
                bool cur;
                if (!now.Lights.TryGetValue(kv.Key, out cur)) return false;
                if ((cur != kv.Value) != flipped) return false;
            }
            return true;
        }

        delegate void MethodBaseInvoker(object target);

        static MethodBaseInvoker Invoker(Type t, string name)
        {
            var m = AccessTools.Method(t, name);
            return o => m.Invoke(o, null);
        }

        string TakeInbox(string prefix)
        {
            int n = inbox.Count;
            for (int i = 0; i < n; i++)
            {
                string line = inbox.Dequeue();
                if (line.StartsWith(prefix, StringComparison.Ordinal)) return line;
                inbox.Enqueue(line);
            }
            return null;
        }

        /// <summary>
        /// One host step: do <paramref name="act"/>, wait until the host itself reads the change
        /// (<paramref name="hostSees"/>) and <paramref name="settle"/> seconds for animations, then tell the guest the
        /// expected world and wait for its ack.
        /// </summary>
        IEnumerator Step(string name, Action act, Func<bool> hostSees, float settle)
        {
            MpSession s = plugin.Session;
            HostWorldSync sync = plugin.HostSync;
            bool ok = true;
            if (act != null)
            {
                try
                {
                    act();
                }
                catch (Exception e)
                {
                    report.Add("host_" + name, false, "action failed: " + e);
                    yield break;
                }
            }
            if (hostSees != null)
            {
                IEnumerator w = Wait(() => SafeTrue(hostSees), 10f, r => ok = r);
                while (w.MoveNext()) yield return null;
                report.Add("host_" + name, ok, "the host's own world reads the change");
            }
            IEnumerator d = Delay(settle);
            while (d.MoveNext()) yield return null;
            yield return null; // one more frame so this frame's deltas went out before the expectation
            WorldState cur = sync.Current;
            s.SendChat("smoke:step:" + name + ":" + cur.Hour + ":" + cur.Minute + ":" + NoClock(cur));
            string ack = null;
            IEnumerator wa = Wait(() => (ack = TakeInbox("smoke:ack:" + name)) != null, StepTimeout + 10f, r => ok = r);
            while (wa.MoveNext()) yield return null;
            if (!ok) report.Add("guest_ack_" + name, false, "no answer from the guest");
        }

        static bool SafeTrue(Func<bool> f)
        {
            try
            {
                return f();
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- guest

        IEnumerator MirrorGuest()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined", ok, s.StatusText + (s.SessionError != null ? " / " + s.SessionError : ""));
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            // Review M2-3: the world is a mirror (kill-switch on) while it still loads, so a session lost before the
            // world goes live cannot leave an orphan world with its own threats.
            w = Wait(() => GameBridge.Phase == GamePhase.Loading || GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("mirror_world_while_loading", ok && gm.MirrorWorld && GuestSchedulers.Active(), "phase " + GameBridge.Phase + ", mirror world " + gm.MirrorWorld);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            report.Add("isolated_world", SaveGuard.IsolatedWorld, null);
            report.Add("mirror_world", gm.MirrorWorld, "kill-switch active: " + GuestSchedulers.Active());
            w = Wait(() => gm.Mirror.HasSnapshot, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_received", ok, gm.Mirror.HasSnapshot ? gm.Mirror.Target.Summary() : null);
            if (!ok) yield break;
            report.Fact("guest_doors", gm.Objects.Doors.Count);
            report.Fact("guest_light_switches", gm.Objects.Lights.Count);

            int snapshotsAtDrop = 0;
            float giveUp = Time.realtimeSinceStartup + 300f;
            while (Time.realtimeSinceStartup < giveUp)
            {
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
                else if (line == "smoke:drop")
                {
                    snapshotsAtDrop = gm.Mirror.SnapshotsReceived;
                    s.SimulateLoss("smoke: simulated network loss");
                    report.Add("connection_dropped", !s.PeerConnected, s.StatusText);
                }
                else if (line == "smoke:killswitch")
                {
                    IEnumerator k = KillSwitchAudit();
                    while (k.MoveNext()) yield return null;
                    s.SendChat("smoke:ack:killswitch");
                }
                else if (line == "smoke:done")
                {
                    break;
                }
            }
            report.Add("resumed_with_a_new_snapshot", s.Guest != null && s.Guest.Welcome != null && s.Guest.Welcome.Resumed && gm.Mirror.SnapshotsReceived > snapshotsAtDrop,
                "snapshots received " + gm.Mirror.SnapshotsReceived + " (" + snapshotsAtDrop + " before the drop)");
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_host_object_missing_on_the_guest", gm.DroppedKeys == 0, gm.DroppedKeys + " dropped");
            report.Add("enemy_mutex_never_changed_locally", gm.EnemyCorrections == 0, gm.EnemyCorrections + " corrections");
            report.Fact("mirror_snapshots", gm.Mirror.SnapshotsReceived);
            report.Fact("mirror_deltas", gm.Mirror.DeltasReceived);
            report.Fact("mirror_actions", gm.ActionsDone);
            report.Fact("mirror_last_actions", string.Join(", ", new List<string>(gm.RecentActions).ToArray()));
            foreach (KeyValuePair<string, int> kv in GuestSchedulers.Blocked) report.Fact("skipped." + kv.Key, kv.Value);
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());

            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
        }

        IEnumerator CompareStep(string line)
        {
            // smoke:step:<name>:<hour>:<minute>:<fingerprint>
            string[] parts = line.Split(new[] { ':' }, 6);
            string name = parts[2];
            int hour = int.Parse(parts[3]);
            int minute = int.Parse(parts[4]);
            string expected = parts[5];
            GuestMirror gm = plugin.GuestMirror;
            bool inBlackout = name.EndsWith("_in_blackout", StringComparison.Ordinal);
            // Baselines from the previous ack: the step's delta may have been applied before this line is read.
            BlackoutLocks locksBefore = lastAckLocks;
            int cyclesBefore = lastAckCycles, errorsBefore = lastAckErrors, exceptionsBefore = lastAckExceptions;
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            IEnumerator w = Wait(() => NoClock(gm.Actual) == expected && ClockAtLeast(gm.Actual, hour, minute), StepTimeout, r => ok = r);
            while (w.MoveNext()) yield return null;
            string got = NoClock(gm.Actual);
            report.Add("mirror_" + name, ok, ok
                ? "matched after " + (Time.realtimeSinceStartup - t0).ToString("0.00") + " s (clock " + WorldState.ClockText(gm.Actual.Hour, gm.Actual.Minute) + ")"
                : "expected " + Diff(expected, got) + "; clock host " + hour + ":" + minute + " guest " + gm.Actual.Hour + ":" + gm.Actual.Minute + "; pending " + string.Join(",", new List<string>(gm.Mirror.Pending).ToArray()));
            if (inBlackout)
            {
                // Past the switch's 0.75 s cooldown, whose end unlocks the switch's own hook (game code, host too).
                IEnumerator d = Delay(1f);
                while (d.MoveNext()) yield return null;
                CheckQuietCycle(name, locksBefore, gm.QuietPowerCycles - cyclesBefore, gm.ActionErrors - errorsBefore, Dev.LogWatch.Exceptions - exceptionsBefore);
            }
            lastAckLocks = BlackoutLocks.Read();
            lastAckCycles = gm.QuietPowerCycles;
            lastAckErrors = gm.ActionErrors;
            lastAckExceptions = Dev.LogWatch.Exceptions;
            plugin.Session.SendChat("smoke:ack:" + name);
        }

        BlackoutLocks lastAckLocks;
        int lastAckCycles, lastAckErrors, lastAckExceptions;

        /// <summary>
        /// Review M2-2: after a light was switched inside a quiet power cycle the guest must look like an ordinary
        /// blackout again: power off, every lamp dark, and every interaction the blackout locked (the computer, the
        /// PowerBehaviour trigger colliders) locked as before. The switches' own hooks are left out: triggerLights
        /// unlocks its hook after the cooldown in any case.
        /// </summary>
        void CheckQuietCycle(string name, BlackoutLocks before, int cycles, int errors, int exceptions)
        {
            report.Add("guest_" + name + "_quiet_cycle", cycles >= 1 && errors == 0 && exceptions == 0,
                cycles + " quiet power cycles, " + errors + " new action errors, " + exceptions + " new exceptions");
            var lit = new List<string>();
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            foreach (InteractiveLight l in F<InteractiveLight[]>(pb, "Lights") ?? new InteractiveLight[0])
                if (l != null && l.MyLight != null && l.MyLight.enabled) lit.Add(l.name);
            foreach (LightTrigger t in plugin.GuestMirror.Objects.Lights.Values)
                foreach (InteractiveLight l in t.Lights ?? new InteractiveLight[0])
                    if (l != null && l.MyLight != null && l.MyLight.enabled && !lit.Contains(l.name)) lit.Add(l.name);
            report.Add("guest_" + name + "_lamps_dark", EnvironmentManager.PowerState == POWER_STATE.OFF && lit.Count == 0,
                "power " + EnvironmentManager.PowerState + (lit.Count == 0 ? ", no lamp lit" : ", lit: " + string.Join(", ", lit.ToArray())));
            BlackoutLocks after = BlackoutLocks.Read();
            report.Add("guest_" + name + "_locks_as_in_a_blackout", after.ComputerLocked && after.SameAs(before),
                "computer hook locked " + after.ComputerLocked + "; " + after.Summary() + " (before: " + before.Summary() + ")");
        }

        /// <summary>Lock state of the interactions PowerBehaviour locks in a blackout, without the light switches' hooks.</summary>
        sealed class BlackoutLocks
        {
            public bool ComputerLocked;
            public readonly List<bool> Colliders = new List<bool>();
            public int SwitchHooks;

            public static BlackoutLocks Read()
            {
                var r = new BlackoutLocks();
                switchToComputerController sc = switchToComputerController.Ins;
                InteractionHook ch = sc != null ? sc.GetComponent<InteractionHook>() : null;
                r.ComputerLocked = ch != null && ch.ForceLock;
                var switchHooks = new HashSet<InteractionHook>();
                foreach (LightTrigger t in UnityEngine.Object.FindObjectsOfType<LightTrigger>()) switchHooks.Add(t.GetComponent<InteractionHook>());
                foreach (InteractionHook h in F<InteractionHook[]>(EnvironmentManager.PowerBehaviour, "TriggerColliders") ?? new InteractionHook[0])
                {
                    if (h == null) continue;
                    if (switchHooks.Contains(h)) r.SwitchHooks++;
                    else r.Colliders.Add(h.ForceLock);
                }
                return r;
            }

            public bool SameAs(BlackoutLocks o)
            {
                if (o == null || o.Colliders.Count != Colliders.Count) return false;
                for (int i = 0; i < Colliders.Count; i++) if (Colliders[i] != o.Colliders[i]) return false;
                return true;
            }

            public string Summary()
            {
                int locked = Colliders.FindAll(x => x).Count;
                return locked + "/" + Colliders.Count + " trigger colliders locked (" + SwitchHooks + " light-switch hooks not counted)";
            }
        }

        /// <summary>The guest clock equals the host's at the step, or is at most one minute later (it ticks every 30 s).</summary>
        static bool ClockAtLeast(WorldState s, int hour, int minute)
        {
            int want = hour * 60 + minute;
            int got = s.Hour * 60 + s.Minute;
            return s.HasClock && got >= want && got <= want + 1;
        }

        /// <summary>The differing parts of two fingerprints, short enough for a report line.</summary>
        static string Diff(string expected, string got)
        {
            var e = new List<string>(expected.Replace(";", ",").Split(','));
            var g = new List<string>(got.Replace(";", ",").Split(','));
            var onlyE = e.FindAll(x => !g.Contains(x));
            var onlyG = g.FindAll(x => !e.Contains(x));
            return "[" + string.Join(" ", onlyE.ToArray()) + "] got [" + string.Join(" ", onlyG.ToArray()) + "]";
        }

        /// <summary>
        /// The guest's own schedulers must stay dead: activate the threats locally and force every scheduler window to
        /// elapse; nothing may start, the enemy mutex and power must stay as the host has them, the clock must not tick.
        /// </summary>
        IEnumerator KillSwitchAudit()
        {
            GuestMirror gm = plugin.GuestMirror;
            int handlersBefore = Count("threatsActivated") + GuestSchedulers.BlockedCount("HackerManager.activateThreats");
            GameManager.StageManager.ManuallyActivateThreats();
            yield return null;
            int handlers = Count("threatsActivated") + GuestSchedulers.BlockedCount("HackerManager.activateThreats") - handlersBefore;
            report.Add("guest_threat_handlers_skipped", handlers >= 7, handlers + " ThreatsNowActivated handlers skipped (Hitman, Cult, DollMaker, Police, Breather, Power, Hacker)");

            HitManManager hit = EnemyManager.HitManManager;
            CultManager cult = EnemyManager.CultManager;
            DollMakerManager doll = EnemyManager.DollMakerManager;
            HackerManager hacker = GameManager.HackerManager;
            bool noTimer = !F<bool>(hit, "fireWindowActive") && !F<bool>(hit, "hitmanActivated")
                && !F<bool>(cult, "normalSpawnFireWindowActive") && F<object>(cult, "forceNormalSpawnTimer") == null
                && !F<bool>(doll, "delayActive") && !F<bool>(doll, "markerActive")
                && !F<bool>(hacker, "fireWindowActive") && !F<bool>(hacker, "openForHacks")
                && !F<bool>(EnemyManager.PoliceManager, "threatsActive") && !F<bool>(EnemyManager.BreatherManager, "threatsActive");
            report.Add("guest_no_threat_timer_armed", noTimer, "hitman, cult (window and forced-spawn timer), doll maker, hacker, police, breather");

            byte enemyBefore = (byte)EnemyManager.State;
            bool powerBefore = EnvironmentManager.PowerState == POWER_STATE.ON;
            int hourBefore = GameManager.TimeKeeper.GetCurrentGameHour(), minBefore = GameManager.TimeKeeper.GetCurrentGameMin();
            var startsBefore = new Dictionary<string, int>();
            string[] starts = { "HitManManager.stageHitmanPatrol", "CultManager.attemptSpawn", "DollMakerManager.triggerDollMakerSpawn", "BreatherManager.PlayerSpawnedToDeadDrop" };
            foreach (string id in starts) startsBefore[id] = GuestSchedulers.BlockedCount(id);

            // Make every window elapse now.
            Set(hit, "fireWindow", 0f);
            Set(hit, "fireTimeStamp", 0f);
            Set(hit, "fireWindowActive", true);
            Set(cult, "normalSpawnFireWindow", 0f);
            Set(cult, "normalSpawnTimeStamp", 0f);
            Set(cult, "normalSpawnFireWindowActive", true);
            Set(doll, "delayWindow", 0f);
            Set(doll, "delayTimeStamp", 0f);
            Set(doll, "delayActive", true);
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            Set(pb, "fireWindow", 0f);
            Set(pb, "fireWindowTimeStamp", 0f);
            Set(pb, "fireWindowActive", true);
            Set(hacker, "fireWindow", 0f);
            Set(hacker, "fireWindowTimeStamp", 0f);
            Set(hacker, "fireWindowActive", true);
            EnemyManager.BreatherManager.PlayerSpawnedToDeadDrop(); // what the dead-drop door calls
            Set(GameManager.TimeKeeper, "curTimeStamp", Time.time - 1000f); // a running clock would tick now

            IEnumerator d = Delay(3f);
            while (d.MoveNext()) yield return null;

            var notSkipped = new List<string>();
            foreach (string id in starts) if (GuestSchedulers.BlockedCount(id) <= startsBefore[id]) notSkipped.Add(id);
            report.Add("guest_forced_threat_starts_skipped", notSkipped.Count == 0, notSkipped.Count == 0 ? "hitman, cult, doll maker, breather starts all skipped" : "not called/skipped: " + string.Join(", ", notSkipped.ToArray()));
            report.Add("guest_enemy_mutex_still_the_hosts", (byte)EnemyManager.State == enemyBefore && enemyBefore == gm.Mirror.Target.EnemyState,
                "state " + EnemyManager.State + ", host " + gm.Mirror.Target.EnemyState);
            report.Add("guest_no_own_blackout", (EnvironmentManager.PowerState == POWER_STATE.ON) == powerBefore && powerBefore == gm.Mirror.Target.PowerOn,
                "power " + EnvironmentManager.PowerState + " (PowerBehaviour.Update skipped " + GuestSchedulers.BlockedCount("PowerBehaviour.Update") + " times)");
            report.Add("guest_no_hack_started", !StateManager.BeingHacked, "HackerManager.Update skipped " + GuestSchedulers.BlockedCount("HackerManager.Update") + " times");
            report.Add("guest_clock_does_not_tick_by_itself", GameManager.TimeKeeper.GetCurrentGameHour() == hourBefore && GameManager.TimeKeeper.GetCurrentGameMin() == minBefore
                || (gm.Mirror.Target.Hour == GameManager.TimeKeeper.GetCurrentGameHour() && gm.Mirror.Target.Minute == GameManager.TimeKeeper.GetCurrentGameMin()),
                "clock " + GameManager.TimeKeeper.GetCurrentTimeString() + " (host " + WorldState.ClockText(gm.Mirror.Target.Hour, gm.Mirror.Target.Minute) + ")");
            // Put the windows back to inactive so nothing is left armed.
            Set(hit, "fireWindowActive", false);
            Set(cult, "normalSpawnFireWindowActive", false);
            Set(doll, "delayActive", false);
            Set(pb, "fireWindowActive", false);
            Set(hacker, "fireWindowActive", false);
        }

        static int Count(string suffix)
        {
            int n = 0;
            foreach (KeyValuePair<string, int> kv in GuestSchedulers.Blocked)
                if (kv.Key.EndsWith("." + suffix, StringComparison.Ordinal)) n += kv.Value;
            return n;
        }

        static T F<T>(object o, string field)
        {
            return Traverse.Create(o).Field<T>(field).Value;
        }

        static void Set(object o, string field, object value)
        {
            Traverse.Create(o).Field(field).SetValue(value);
        }
    }
}
