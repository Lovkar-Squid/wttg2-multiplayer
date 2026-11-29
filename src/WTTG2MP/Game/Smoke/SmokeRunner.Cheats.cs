using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Cheats;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Mirror.Threats;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "cheats" (review M-1 of the cheats chunk, two instances in mode Operator + anomalies, the host started with
    /// -mp-cheats=on): every cheat of the table is used from the hacker's side (the F9 window's entry, CheatCenter.Use on the
    /// host) and from the Operator's CHEATS tab (the same call on the guest, which sends the request), each with the verdict,
    /// the effect read in the host's own game, the log line on both sides (the host's mod log, the guest's mod log and the
    /// console's event log) and a clean-up (a threat is ended the way the threats smoke ends it, then the enemy mutex must be
    /// idle again). Every gate of CheatRules is hit in the real game at least once, then the host switches cheats off (every
    /// request is refused, the CHEATS tab is gone, "no threats" turns off) and on again; the F9 window and the CHEATS tab are
    /// photographed at 720p and 1080p. Control lines: the guest sends "smoke:ch:&lt;command&gt;", the host does it (a cheat step
    /// reads the game before and after) and answers "smoke:cack:&lt;command&gt;:&lt;result&gt;"; "smoke:done" ends the host.
    /// The smoke host stays alive by ending every threat a cheat starts within a few seconds and by keeping "no threats" on
    /// (the game's own threat timers would otherwise start once the doll maker cheat begins the night's threats).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        // ================================================================ host

        /// <summary>What the host's world looked like before a cheat (the effect and the "nothing changed" checks read it).</summary>
        sealed class CheatSnap
        {
            public float Coins;
            public int Minutes = -1;
            public ENEMY_STATE Mutex;
            public bool PowerOn, LockedOut, Hacked, NoThreats;
            public int Virus = -1, Shipped = -1, Warnings, Anomalies = -1, KeyDocs = -1, KeysFound = -1;

            /// <summary>Everything a refused cheat must leave as it was (the clock ticks and the scheduler spawns anomalies on their own: left out).</summary>
            public string Sig()
            {
                return Mutex + ";" + PowerOn + ";" + LockedOut + ";" + Hacked + ";" + NoThreats + ";" + Fl(Coins) + ";" + Virus + ";" + Shipped + ";" + Warnings + ";" + KeyDocs + ";" + KeysFound;
            }
        }

        CheatSnap cheatSnap = new CheatSnap();
        long cheatLogMark;
        int cheatWarnings;
        object cheatSavedRun;
        readonly Dictionary<string, ulong> cheatBase = new Dictionary<string, ulong>();

        static string Fl(float v) { return v.ToString("0.0", Inv); }

        static bool Near(float a, float b, float tol) { return Math.Abs(a - b) <= tol; }

        static string Clip(string s, int n)
        {
            if (s == null) return "";
            return s.Length > n ? s.Substring(0, n) : s;
        }

        static void Try(Action a)
        {
            try
            {
                a();
            }
            catch (Exception)
            {
            }
        }

        static int CountIn(string hay, string needle)
        {
            if (string.IsNullOrEmpty(hay) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while ((i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        static long LogLength()
        {
            try
            {
                using (var fs = new FileStream(MpLog.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return fs.Length;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>This process's mod log from a byte offset on (the writer keeps the file open, so it is read shared).</summary>
        static string LogFrom(long from)
        {
            try
            {
                using (var fs = new FileStream(MpLog.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (from > fs.Length) from = 0;
                    fs.Seek(from, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs, new UTF8Encoding(false))) return r.ReadToEnd();
                }
            }
            catch (Exception)
            {
                return "";
            }
        }

        static int ClockMinutes()
        {
            Traverse t = Traverse.Create(GameManager.TimeKeeper);
            return t.Field<int>("gameHour").Value * 60 + t.Field<int>("gameMin").Value;
        }

        static int ShippedCount()
        {
            IList l = Traverse.Create(GameManager.ManagerSlinger.ProductsManager).Field("currentShippedProducts").GetValue<IList>();
            return l != null ? l.Count : -1;
        }

        static int KeyDocCount()
        {
            IDictionary d = Traverse.Create(GameManager.ManagerSlinger.TextDocManager).Field("currentTextDocIcons").GetValue<IDictionary>();
            return d != null ? d.Count : -1;
        }

        int AnomalyCount()
        {
            return plugin.AnomalyHost.Run != null ? plugin.AnomalyHost.Run.Active.Count : -1;
        }

        CheatSnap CheatRead()
        {
            var c = new CheatSnap();
            Try(() => c.Coins = CurrencyManager.CurrentCurrency);
            Try(() => c.Mutex = EnemyManager.State);
            Try(() => c.PowerOn = EnvironmentManager.PowerState == POWER_STATE.ON);
            Try(() => c.LockedOut = EnvironmentManager.PowerBehaviour != null && EnvironmentManager.PowerBehaviour.LockedOut);
            Try(() => c.Hacked = StateManager.BeingHacked);
            c.NoThreats = CheatCenter.NoThreats;
            Try(() => c.Minutes = ClockMinutes());
            Try(() => c.Virus = VirusManager.Ins != null ? Traverse.Create(VirusManager.Ins).Field<int>("virusCount").Value : -1);
            Try(() => c.Shipped = ShippedCount());
            c.Warnings = cheatWarnings;
            Try(() => c.Anomalies = AnomalyCount());
            Try(() => c.KeyDocs = KeyDocCount());
            c.KeysFound = KeyWatch.Tally.Found;
            return c;
        }

        /// <summary>The host's actor (by id prefix) shows more of itself than when everything was idle.</summary>
        bool HostShown(string prefix)
        {
            foreach (ActorDef d in plugin.ActorsHost.Registry.All)
            {
                if (!d.Id.StartsWith(prefix, StringComparison.Ordinal)) continue;
                ulong b;
                cheatBase.TryGetValue(d.Id, out b);
                if ((Mask(d) & ~b) != 0) return true;
            }
            return false;
        }

        /// <summary>The host's own safety net while the smoke runs: a shortened police trace never reaches its roll.</summary>
        float traceResetAt = -1f;

        void CheatSafety()
        {
            if (GameBridge.Phase != GamePhase.Live) return;
            if (traceResetAt >= 0f && Time.realtimeSinceStartup >= traceResetAt)
            {
                traceResetAt = -1f;
                if (EnemyManager.PoliceManager != null) Traverse.Create(EnemyManager.PoliceManager).Field("triggerTimeStamp").SetValue(Time.time);
            }
            TraceSafety();
        }

        IEnumerator CheatsHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("hosting_operator_mode_cheats_on", ok && s.Mode == ModeId.Operator && s.Host.Cheats && plugin.Cheats.Enabled, s.StatusText + ", mode " + s.Mode + ", cheats " + (s.Host != null && s.Host.Cheats));
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            if (!ok) yield break;
            w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_joined", ok, s.PeerName);
            if (!ok) yield break;

            float giveUp = Time.realtimeSinceStartup + 1400f;
            bool done = false;
            while (!done && Time.realtimeSinceStartup < giveUp)
            {
                CheatSafety();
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
                if (!line.StartsWith("smoke:ch:", StringComparison.Ordinal)) continue;
                string cmd = line.Substring("smoke:ch:".Length);
                string detail = null;
                IEnumerator c = CheatHostCommand(cmd, d => detail = d);
                while (true)
                {
                    bool more;
                    try
                    {
                        more = c.MoveNext();
                    }
                    catch (Exception e)
                    {
                        report.Add("host_command_" + Clip(cmd, 40), false, (e.InnerException ?? e).ToString());
                        detail = "error";
                        break;
                    }
                    if (!more) break;
                    CheatSafety();
                    yield return null;
                }
                yield return null; // this frame's world deltas and the cheat's events go out first
                s.SendChat("smoke:cack:" + cmd + ":" + (detail ?? ""));
            }
            report.Add("guest_finished_its_steps", done, null);
            report.Fact("cheats_ran_on_the_host", plugin.Cheats.Ran);
            report.Fact("cheats_refused_on_the_host", plugin.Cheats.Refused);
            report.Add("host_kill_switch_inert", GuestSchedulers.TotalBlocked == 0, GuestSchedulers.TotalBlocked + " calls skipped on the host");
            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());
            w = Wait(() => s.Host == null || s.Host.State == HostState.Listening, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Fact("guest_left_cleanly", ok);
        }

        /// <summary>One host step for the guest; <paramref name="done"/> gets the result text for the ack.</summary>
        IEnumerator CheatHostCommand(string cmd, Action<string> done)
        {
            string[] p = cmd.Split(':');
            switch (p[0])
            {
                case "go":
                {
                    IEnumerator g = CheatGo(done);
                    while (g.MoveNext()) yield return null;
                    yield break;
                }
                case "own":
                case "pre":
                case "post":
                {
                    IEnumerator r = CheatRoute(p, done);
                    while (r.MoveNext()) yield return null;
                    yield break;
                }
                case "holdtest":
                {
                    IEnumerator h = CheatHoldTest(done);
                    while (h.MoveNext()) yield return null;
                    yield break;
                }
                case "holdrelease":
                {
                    IEnumerator h = CheatHoldRelease(done);
                    while (h.MoveNext()) yield return null;
                    yield break;
                }
                case "breatherlose":
                {
                    IEnumerator b = CheatBreatherLose(done);
                    while (b.MoveNext()) yield return null;
                    yield break;
                }
                case "offall":
                {
                    IEnumerator o = CheatOffAll(done);
                    while (o.MoveNext()) yield return null;
                    yield break;
                }
                case "switch":
                {
                    IEnumerator sw = CheatSwitch(p[1] == "on", done);
                    while (sw.MoveNext()) yield return null;
                    yield break;
                }
                case "f9":
                {
                    IEnumerator f = CheatF9(p[1] == "open", done);
                    while (f.MoveNext()) yield return null;
                    yield break;
                }
                case "shot":
                {
                    IEnumerator sh = Screenshot(int.Parse(p[2], Inv), int.Parse(p[3], Inv), p[1]);
                    while (sh.MoveNext()) yield return null;
                    done(Screen.width + "x" + Screen.height);
                    yield break;
                }
                case "res":
                    Screen.SetResolution(int.Parse(p[1], Inv), int.Parse(p[2], Inv), false);
                    done(p[1] + "x" + p[2]);
                    yield break;
                case "sit":
                {
                    IEnumerator si = CheatSitAtPc();
                    while (si.MoveNext()) yield return null;
                    done(StateManager.PlayerState.ToString());
                    yield break;
                }
                default:
                    done(CheatSetup(cmd));
                    yield break;
            }
        }

        /// <summary>The instant set-ups: the world conditions a refusal needs, and the facts the guest plans by.</summary>
        string CheatSetup(string cmd)
        {
            switch (cmd)
            {
                case "pause:on":
                case "pause:off":
                    Traverse.Create(GameManager.PauseManager).Field("paused").SetValue(cmd == "pause:on");
                    return cmd;
                case "night:locked":
                    EnemyManager.State = ENEMY_STATE.LOCKED;
                    return cmd;
                case "night:idle":
                    EnemyManager.State = ENEMY_STATE.IDLE;
                    return cmd;
                case "lockout:on":
                case "lockout:off":
                    EnvironmentManager.PowerBehaviour.LockedOut = cmd == "lockout:on";
                    return cmd;
                case "scanner:on":
                    InventoryDict()[HARDWARE_PRODUCTS.POLICE_SCANNER] = 1; // what picking the delivery up would do
                    return "scanner " + InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER);
                case "scanner:off":
                    InventoryDict().Remove(HARDWARE_PRODUCTS.POLICE_SCANNER);
                    return "scanner " + InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER);
                case "firstproduct:on":
                    Traverse.Create(EnemyManager.BreatherManager).Field("firstProductWasPickedUp").SetValue(true);
                    return cmd;
                case "wifi:on":
                    return CheatWifiOn();
                case "dollreset":
                {
                    // his release window has fired once: put him back as he was before the cheat (the threats stay begun)
                    DollMakerManager dm = EnemyManager.DollMakerManager;
                    Traverse t = Traverse.Create(dm);
                    t.Field("dollMakerReleased").SetValue(false);
                    t.Field("dollMakerActivated").SetValue(false);
                    t.Field("delayActive").SetValue(false);
                    DollMakerData data = t.Field<DollMakerData>("myDollMakerData").Value;
                    if (data != null) data.IsReleased = false;
                    return cmd;
                }
                case "anom:off":
                {
                    Traverse t = Traverse.Create(plugin.AnomalyHost);
                    cheatSavedRun = t.Field("run").GetValue();
                    t.Field("run").SetValue(null);
                    return cmd;
                }
                case "anom:on":
                    Traverse.Create(plugin.AnomalyHost).Field("run").SetValue(cheatSavedRun);
                    return cmd;
                case "info:cult":
                    return Escalation.ReadGates().CultSpawnHere ? "1" : "0";
                default:
                    report.Add("host_command_known", false, cmd);
                    return "unknown";
            }
        }

        static Dictionary<HARDWARE_PRODUCTS, int> InventoryDict()
        {
            return Traverse.Create(typeof(InventoryManager)).Field("_currentlyOwnedHardwareProducts").GetValue<Dictionary<HARDWARE_PRODUCTS, int>>();
        }

        /// <summary>
        /// Online on the network with the longest trace, the trace window set to 150 s (a trace under 60 s refuses the cheat), as
        /// a blackout disconnects the wifi and a reconnect would resume the old window.
        /// </summary>
        string CheatWifiOn()
        {
            WifiManager wm = GameManager.ManagerSlinger.WifiManager;
            WifiNetworkDefinition cur;
            bool online = wm.GetCurrentConnectedNetwork(out cur) && cur != null;
            WifiNetworkDefinition best = null;
            foreach (WifiNetworkDefinition n in wm.GetCurrentWifiNetworks())
                if (best == null || n.networkTrackRate > best.networkTrackRate) best = n;
            if (best == null) return "no network";
            if (!(online && cur == best)) wm.ConnectToWifi(best, true);
            Traverse t = Traverse.Create(EnemyManager.PoliceManager);
            if (t.Field<bool>("triggerActive").Value)
            {
                t.Field("triggerTimeWindow").SetValue(150f);
                t.Field("triggerTimeStamp").SetValue(Time.time);
            }
            return best.networkName + ", trace " + best.networkTrackRate + " s, held at 150 s";
        }

        IEnumerator CheatGo(Action<string> done)
        {
            HostWorldSync sync = plugin.HostSync;
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_new_game_started", ok && GameBridge.StartIsolatedNewGame(false, "smoke cheats host"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("host_live", ok, null);
            if (!ok)
            {
                done("failed");
                yield break;
            }
            // No threats of the game's own during the run: the grace timer is pushed out, the microphone check off.
            Traverse.Create(GameManager.StageManager).Field("threatWindow").SetValue(36000f);
            if (OptionDataHook.Ins != null && OptionDataHook.Ins.Options != null) OptionDataHook.Ins.Options.Mic = false;
            w = Wait(() => sync.Sending && sync.Sender.SnapshotsSent >= 1 && plugin.ActorsHost.Sender.FullSent >= 1, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("snapshot_and_actors_sent_after_guest_ready", ok, plugin.ActorsHost.Registry.Count + " actors");
            foreach (ActorDef d in plugin.ActorsHost.Registry.All) cheatBase[d.Id] = Mask(d);
            EnemyManager.PoliceManager.FireWarning += () => cheatWarnings++;
            report.Fact("host_location", StateManager.PlayerLocation + ", " + StateManager.PlayerState);
            report.Fact("host_start_clock", GameManager.TimeKeeper.GetCurrentTimeString());
            report.Fact("host_start_coins", Fl(CurrencyManager.CurrentCurrency));
            done(ok ? "live" : "failed");
        }

        // ---------------------------------------------------------------- one cheat on the host

        /// <summary>
        /// "own:" = the hacker's F9 path (CheatCenter.Use on the host, then the checks); "pre:" = read the world before the
        /// guest's request; "post:" = the checks after it. Fields: id, amount, expected reason, text the answer must contain,
        /// and an optional second cheat that must be refused while the first one is on ("Cult&gt;EnemyActive").
        /// </summary>
        IEnumerator CheatRoute(string[] p, Action<string> done)
        {
            string kind = p[0];
            bool own = kind == "own";
            CheatId id = (CheatId)Enum.Parse(typeof(CheatId), p[1]);
            int amount = int.Parse(p[2], Inv);
            CheatReason expect = (CheatReason)Enum.Parse(typeof(CheatReason), p[3]);
            string frag = p.Length > 4 ? p[4] : "";
            string extra = p.Length > 5 ? p[5] : "";
            CheatCenter cc = plugin.Cheats;
            CheatDef def = CheatTable.Get(id);
            string label = def != null ? def.Label : "Cheat";
            bool ran = expect == CheatReason.Ok;

            if (kind != "post")
            {
                cheatSnap = CheatRead();
                cheatLogMark = LogLength();
            }
            if (kind == "pre")
            {
                done("ready");
                yield break;
            }
            bool answerOk = ran;
            string answer = "";
            if (own)
            {
                float t0 = cc.LastAnswerAt;
                cc.Use(id, amount);
                answerOk = cc.LastAnswerOk && cc.LastAnswerAt > t0;
                answer = cc.LastAnswer ?? "";
            }
            var notes = new StringBuilder();
            bool pass = true;
            if (own)
            {
                string want = ran ? CheatText.What(id, amount) : label + ": " + CheatValidator.Describe(expect);
                bool fine = answerOk == ran && answer.StartsWith(want, StringComparison.Ordinal) && (frag.Length == 0 || answer.Contains(frag));
                pass &= fine;
                notes.Append("answer '").Append(Clip(answer, 110)).Append(fine ? "'" : "' (expected " + (ran ? "ok" : "a refusal") + " '" + want + "'" + (frag.Length > 0 ? " with '" + frag + "'" : "") + ")");
            }

            // the effect in the host's world, or nothing changed
            string problem = null;
            if (ran)
            {
                IEnumerator e = CheatEffect(id, amount, cheatSnap, pr => problem = pr);
                while (e.MoveNext()) yield return null;
            }
            else
            {
                CheatSnap now = CheatRead();
                problem = now.Sig() == cheatSnap.Sig() ? null : "changed by a refusal: " + cheatSnap.Sig() + " -> " + now.Sig();
            }
            pass &= problem == null;
            notes.Append("; ").Append(problem ?? (ran ? "effect seen" : "nothing changed"));

            // while a threat runs, a second one must be refused (the hacker's own panel; the guest asks for its own)
            string extraProblem = null;
            if (own && ran && extra.Length > 0)
            {
                string[] x = extra.Split('>');
                CheatId xid = (CheatId)Enum.Parse(typeof(CheatId), x[0]);
                CheatReason xr = (CheatReason)Enum.Parse(typeof(CheatReason), x[1]);
                cc.Use(xid, 0);
                string xw = CheatTable.Get(xid).Label + ": " + CheatValidator.Describe(xr);
                string xa = cc.LastAnswer ?? "";
                extraProblem = !cc.LastAnswerOk && xa.StartsWith(xw, StringComparison.Ordinal) ? null : "the second cheat answered '" + Clip(xa, 100) + "', expected '" + xw + "'";
                pass &= extraProblem == null;
                notes.Append("; ").Append(extraProblem ?? "second cheat refused while the first runs");
            }

            // the host's own log has the line (the refusal or the cheat, by the right user)
            string log = LogFrom(cheatLogMark);
            string needle = ran ? CheatText.Line(id, amount, own ? CheatUser.Hacker : CheatUser.Operator, null) : " refused: " + label + ": " + CheatValidator.Describe(expect);
            bool logged = log.Contains(needle);
            pass &= logged;
            notes.Append("; host log ").Append(logged ? "has it" : "LACKS '" + needle + "'");

            // end it the way the threats smoke ends a threat
            string cleanProblem = null;
            if (ran)
            {
                IEnumerator c = CheatCleanup(id, pr => cleanProblem = pr);
                while (c.MoveNext()) yield return null;
                pass &= cleanProblem == null;
                if (cleanProblem != null) notes.Append("; clean-up: ").Append(cleanProblem);
            }
            report.Add("host_" + (own ? "hacker_" : "operator_") + id + (amount != 0 ? "_" + amount : "") + "_" + expect, pass, notes.ToString());
            done((answerOk ? "1" : "0") + "|" + Clip(answer, 120) + "|" + (problem ?? extraProblem ?? cleanProblem ?? "fine"));
        }

        static bool Gate(bool cond, string text, ref string problem)
        {
            if (!cond) problem = problem == null ? text : problem + "; " + text;
            return cond;
        }

        /// <summary>The effect of a cheat that was accepted, read in the host's own game (null = as it should be).</summary>
        IEnumerator CheatEffect(CheatId id, int amount, CheatSnap b, Action<string> result)
        {
            string p = null;
            bool shown = false;
            IEnumerator w;
            switch (id)
            {
                case CheatId.AddCoins:
                    Gate(Near(CurrencyManager.CurrentCurrency, b.Coins + amount, 0.6f), "coins " + Fl(b.Coins) + " -> " + Fl(CurrencyManager.CurrentCurrency) + ", expected +" + amount, ref p);
                    break;
                case CheatId.RemoveCoins:
                    Gate(Near(CurrencyManager.CurrentCurrency, Mathf.Max(0f, b.Coins - amount), 0.6f), "coins " + Fl(b.Coins) + " -> " + Fl(CurrencyManager.CurrentCurrency) + ", expected -" + amount + " (not below 0)", ref p);
                    break;
                case CheatId.Hitman:
                    Gate(EnemyManager.State == ENEMY_STATE.HITMAN, "mutex " + EnemyManager.State + ", expected HITMAN", ref p);
                    Gate(EnvironmentManager.PowerBehaviour.LockedOut, "the power is not locked out", ref p);
                    Gate(DataManager.LockSave, "the save is not locked", ref p);
                    // He comes the way his fire window sends him: his invisible proxy walks the building first and its
                    // spawn trigger sends him in about 30 s later (the threats smoke shows his visible chain).
                    w = Wait(HitmanProxyWalking, 3f, r => shown = r);
                    while (w.MoveNext()) yield return null;
                    Gate(shown, "the hitman's proxy is not on its path within 3 s", ref p);
                    break;
                case CheatId.Cult:
                    Gate(EnemyManager.State == ENEMY_STATE.CULT, "mutex " + EnemyManager.State + ", expected CULT", ref p);
                    Gate(EnvironmentManager.PowerBehaviour.LockedOut, "the power is not locked out", ref p);
                    w = Wait(() => HostShown("Cult"), 3f, r => shown = r);
                    while (w.MoveNext()) yield return null;
                    Gate(shown, "no cult actor shown within 3 s", ref p);
                    break;
                case CheatId.DollMaker:
                    Gate(EnemyManager.State == ENEMY_STATE.DOLL_MAKER, "mutex " + EnemyManager.State + ", expected DOLL_MAKER", ref p);
                    Gate(EnvironmentManager.PowerBehaviour.LockedOut, "the power is not locked out", ref p);
                    Gate(GameManager.StageManager != null && Traverse.Create(GameManager.StageManager).Field<bool>("threatsActivated").Value, "the night's threats did not begin", ref p);
                    if (StateManager.PlayerState == PLAYER_STATE.COMPUTER)
                    {
                        w = Wait(() => HostShown("DollMaker:"), 3f, r => shown = r);
                        while (w.MoveNext()) yield return null;
                        Gate(shown, "no doll maker actor shown within 3 s", ref p);
                    }
                    else p = (p == null ? "" : p + "; ") + "the hacker is not at the PC (" + StateManager.PlayerState + "): he waits for the PC";
                    break;
                case CheatId.PoliceTrace:
                {
                    Traverse t = Traverse.Create(EnemyManager.PoliceManager);
                    float left = t.Field<float>("triggerTimeWindow").Value - (Time.time - t.Field<float>("triggerTimeStamp").Value);
                    Gate(left >= 55f && left <= 62f, "trace left " + Fl(left) + " s, expected about 60", ref p);
                    // what the console is sent of it (the hacker's PC state, read every frame)
                    yield return null;
                    yield return null;
                    PcState pc = plugin.OperatorHost.Pc.State;
                    Gate(pc.Trace == TraceStatus.Running && pc.TraceSecondsLeft >= 55 && pc.TraceSecondsLeft <= 62, "the console's PC state: " + pc.Summary(), ref p);
                    break;
                }
                case CheatId.PoliceWarning:
                    Gate(cheatWarnings == b.Warnings + 1, "FireWarning raised " + (cheatWarnings - b.Warnings) + " times, expected once", ref p);
                    break;
                case CheatId.Blackout:
                    Gate(EnvironmentManager.PowerState == POWER_STATE.OFF, "the power is still " + EnvironmentManager.PowerState, ref p);
                    Gate(!OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour), "the random blackout is still armed", ref p);
                    break;
                case CheatId.BreakerOn:
                    Gate(EnvironmentManager.PowerState == POWER_STATE.ON, "the power is still " + EnvironmentManager.PowerState, ref p);
                    break;
                case CheatId.Breather:
                {
                    // the cheat armed his roll; the dead drop trigger's own call then rolls, and he must win it
                    bool armed = CheatPatches.BreatherArmed;
                    Gate(armed, "the breather is not armed", ref p);
                    EnemyManager.BreatherManager.PlayerSpawnedToDeadDrop();
                    Gate(EnemyManager.State == ENEMY_STATE.BREATHER, "the roll was not won (mutex " + EnemyManager.State + ")", ref p);
                    Gate(!CheatPatches.BreatherArmed, "the armed flag was not used up by the roll", ref p);
                    break;
                }
                case CheatId.HackAttack:
                    Gate(StateManager.BeingHacked, "BeingHacked is false (the VPN may have blocked it)", ref p);
                    break;
                case CheatId.Virus:
                {
                    int now = VirusManager.Ins != null ? Traverse.Create(VirusManager.Ins).Field<int>("virusCount").Value : -1;
                    Gate(now == b.Virus + 1, "virus count " + b.Virus + " -> " + now, ref p);
                    break;
                }
                case CheatId.SkipTime:
                {
                    int d = ClockMinutes() - b.Minutes;
                    Gate(d >= amount && d <= amount + 4, "the clock moved " + d + " min, expected " + amount + " (plus the natural ticks)", ref p);
                    break;
                }
                case CheatId.FreeItem:
                {
                    ShadowMarketProductDefinition def = null;
                    foreach (ShadowMarketProductDefinition d in GameManager.ManagerSlinger.ProductsManager.ShadowMarketProducts)
                        if (d != null && (int)d.productID == amount) def = d;
                    Gate(def != null && def.productIsShipped, "the product is not marked shipped", ref p);
                    Gate(ShippedCount() == b.Shipped + 1, "shipped products " + b.Shipped + " -> " + ShippedCount(), ref p);
                    break;
                }
                case CheatId.RevealKey:
                    Gate(KeyDocCount() == b.KeyDocs + 1, "key files on the desktop " + b.KeyDocs + " -> " + KeyDocCount(), ref p);
                    // 0.13.3: the revealed key counts as found (once: the cheat's own key sound is not a second key)
                    Gate(KeyWatch.Tally.Found == b.KeysFound + 1, "keys found " + b.KeysFound + " -> " + KeyWatch.Tally.Found, ref p);
                    break;
                case CheatId.NoThreats:
                    Gate(CheatCenter.NoThreats == (amount != 0), "no threats is " + CheatCenter.NoThreats, ref p);
                    break;
                case CheatId.SpawnAnomaly:
                    Gate(AnomalyCount() > b.Anomalies, "active anomalies " + b.Anomalies + " -> " + AnomalyCount(), ref p);
                    break;
                case CheatId.ClearAnomalies:
                    Gate(AnomalyCount() == 0, "active anomalies after the clear: " + AnomalyCount(), ref p);
                    break;
            }
            result(p);
        }

        /// <summary>Ends what the cheat started, so the next one meets an idle world (the mutex must be idle again).</summary>
        IEnumerator CheatCleanup(CheatId id, Action<string> result)
        {
            string p = null;
            IEnumerator w;
            switch (id)
            {
                case CheatId.Hitman:
                    ThreatCommand("hitmanend");
                    yield return null;
                    yield return null;
                    Gate(EnemyManager.State == ENEMY_STATE.IDLE && !EnvironmentManager.PowerBehaviour.LockedOut && !DataManager.LockSave, "after the hitman: mutex " + EnemyManager.State + ", lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ", save lock " + DataManager.LockSave, ref p);
                    Gate(!HitmanProxyWalking(), "after the hitman: his proxy is still on its path", ref p);
                    break;
                case CheatId.Cult:
                    EndCult();
                    yield return null;
                    yield return null;
                    Gate(EnemyManager.State == ENEMY_STATE.IDLE && !EnvironmentManager.PowerBehaviour.LockedOut && !DataManager.LockSave, "after the cult: mutex " + EnemyManager.State + ", lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ", save lock " + DataManager.LockSave, ref p);
                    break;
                case CheatId.DollMaker:
                    w = CheatDollCleanup();
                    while (w.MoveNext()) yield return null;
                    Gate(EnemyManager.State == ENEMY_STATE.IDLE && !EnvironmentManager.PowerBehaviour.LockedOut && !DataManager.LockSave && EnvironmentManager.PowerState == POWER_STATE.ON, "after the doll maker: mutex " + EnemyManager.State + ", lock-out " + EnvironmentManager.PowerBehaviour.LockedOut + ", save lock " + DataManager.LockSave + ", power " + EnvironmentManager.PowerState, ref p);
                    break;
                case CheatId.Breather:
                    EnemyManager.BreatherManager.PlayerLeftDeadDrop(); // the dead drop trigger's own call when the hacker leaves
                    yield return null;
                    Gate(EnemyManager.State == ENEMY_STATE.IDLE && !DataManager.LockSave, "after the breather: mutex " + EnemyManager.State + ", save lock " + DataManager.LockSave, ref p);
                    break;
                case CheatId.HackAttack:
                    w = CheatHackCleanup(pr => p = pr);
                    while (w.MoveNext()) yield return null;
                    break;
                case CheatId.PoliceTrace:
                    // the trace gets its whole window back, so it never reaches its roll during the smoke; only after the
                    // guest had its look at the console's 60 s (up to 8 s after this step's answer)
                    traceResetAt = Time.realtimeSinceStartup + 10f;
                    break;
                case CheatId.Virus:
                {
                    // a virus ticks every 30 s (coins, a PC shutdown): the smoke has seen enough of it
                    Traverse t = Traverse.Create(VirusManager.Ins);
                    t.Field("virusCount").SetValue(0);
                    t.Field("hasVirus").SetValue(false);
                    VirusManagerData d = t.Field<VirusManagerData>("myData").Value;
                    if (d != null)
                    {
                        d.HasVirus = false;
                        d.VirusCount = 0;
                    }
                    break;
                }
                case CheatId.BreakerOn:
                    OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false; // the breaker armed the next random blackout
                    w = CheatSitAtPc();
                    while (w.MoveNext()) yield return null;
                    break;
            }
            result(p);
        }

        /// <summary>
        /// The doll maker at the door: the cheat started his power-trip timer; the smoke kills it, runs the trip itself (doors
        /// back, him gone, the power cut and locked out), flips the breaker on (the unlock) and sets the mutex idle.
        /// </summary>
        IEnumerator CheatDollCleanup()
        {
            DollMakerManager dm = EnemyManager.DollMakerManager;
            Timer trip = Traverse.Create(dm).Field("forcePowerTripTimer").GetValue<Timer>();
            if (trip != null) GameManager.TimeSlinger.KillTimer(trip);
            AccessTools.Method(typeof(DollMakerManager), "forcePowerTrip").Invoke(dm, null);
            yield return null;
            yield return null;
            EnvironmentManager.PowerBehaviour.SwitchPowerOn();
            EnemyManager.State = ENEMY_STATE.IDLE;
            EnvironmentManager.PowerBehaviour.LockedOut = false;
            DataManager.LockSave = false;
            OperatorHost.FireWindowActive(EnvironmentManager.PowerBehaviour) = false;
            Disarm();
            yield return null;
            IEnumerator s = CheatSitAtPc();
            while (s.MoveNext()) yield return null;
        }

        /// <summary>
        /// A hack the cheat started plays the game's own sweeper game (the hacker would have to click). The smoke ends it the way
        /// the game's test hack ends: both test flags on and the sweeper's own time-up, whose result clears the hack.
        /// </summary>
        IEnumerator CheatHackCleanup(Action<string> result)
        {
            if (!StateManager.BeingHacked)
            {
                result(null);
                yield break;
            }
            HackerManager hm = GameManager.HackerManager;
            Traverse th = Traverse.Create(hm);
            object sweeper = th.Field("sweeperHack").GetValue();
            Traverse ts = Traverse.Create(sweeper);
            bool up = false;
            IEnumerator w = Wait(() => ts.Field<bool>("gameIsActive").Value, 60f, r => up = r);
            while (w.MoveNext()) yield return null;
            th.Field("isInTestMode").SetValue(true);
            ts.Field("isTestMode").SetValue(true);
            AccessTools.Method(typeof(SweeperHack), "TimesUp").Invoke(sweeper, null);
            bool cleared = false;
            w = Wait(() => !StateManager.BeingHacked, 15f, r => cleared = r);
            while (w.MoveNext()) yield return null;
            Try(() => CursorManager.Ins.ClearHackerCursor());
            Try(() => ComputerCameraManager.Ins.ClearPostFXs());
            result(cleared ? null : "the hack did not clear (sweeper game " + (up ? "was" : "never was") + " active)");
        }

        /// <summary>The hacker back at the PC after a blackout threw him off it (the desk's own switch).</summary>
        IEnumerator CheatSitAtPc()
        {
            if (StateManager.PlayerState == PLAYER_STATE.COMPUTER || EnvironmentManager.PowerState != POWER_STATE.ON) yield break;
            bool ok = false;
            IEnumerator w = Wait(() => StateManager.PlayerState == PLAYER_STATE.DESK, 4f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok) yield break;
            ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK).SwitchToComputerController();
            w = Wait(() => StateManager.PlayerState == PLAYER_STATE.COMPUTER, 5f, r => ok = r);
            while (w.MoveNext()) yield return null;
        }

        // ---------------------------------------------------------------- the other host steps

        /// <summary>"No threats" stands the timers still: a random blackout armed for 6 s does not come in 10 s.</summary>
        IEnumerator CheatHoldTest(Action<string> done)
        {
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            Traverse t = Traverse.Create(pb);
            t.Field("fireWindow").SetValue(6f);
            t.Field("fireWindowTimeStamp").SetValue(Time.time);
            OperatorHost.FireWindowActive(pb) = true;
            IEnumerator d = Delay(10f);
            while (d.MoveNext()) yield return null;
            float elapsed = Time.time - t.Field<float>("fireWindowTimeStamp").Value;
            bool on = EnvironmentManager.PowerState == POWER_STATE.ON;
            report.Add("no_threats_holds_a_blackout_timer_for_10_s", CheatCenter.NoThreats && on && elapsed < 3.6f && OperatorHost.FireWindowActive(pb),
                "no threats " + CheatCenter.NoThreats + ", a 6 s window held for 10 s: power " + EnvironmentManager.PowerState + ", elapsed " + Fl(elapsed) + " s, armed " + OperatorHost.FireWindowActive(pb));
            done(CheatCenter.NoThreats + "," + on + "," + Fl(elapsed));
        }

        /// <summary>"No threats" was turned off by a cheat: the held blackout runs on and fires by itself; then the smoke restores the power.</summary>
        IEnumerator CheatHoldRelease(Action<string> done)
        {
            bool off = false;
            IEnumerator w = Wait(() => EnvironmentManager.PowerState == POWER_STATE.OFF, 12f, r => off = r);
            while (w.MoveNext()) yield return null;
            report.Add("releasing_no_threats_lets_the_held_blackout_fire", off, "power " + EnvironmentManager.PowerState + " (the 6 s window had been held; it runs on from where it stood)");
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            if (off) pb.SwitchPowerOn();
            yield return null;
            OperatorHost.FireWindowActive(pb) = false;
            IEnumerator s = CheatSitAtPc();
            while (s.MoveNext()) yield return null;
            done(off ? "fired" : "held");
        }

        /// <summary>No threats on and the breather not armed: his roll is lost (the game's 20% roll would win one in five times).</summary>
        IEnumerator CheatBreatherLose(Action<string> done)
        {
            long mark = LogLength();
            bool armedBefore = CheatPatches.BreatherArmed;
            EnemyManager.BreatherManager.PlayerSpawnedToDeadDrop();
            ENEMY_STATE after = EnemyManager.State;
            EnemyManager.BreatherManager.PlayerLeftDeadDrop();
            yield return null;
            string log = LogFrom(mark);
            report.Add("no_threats_makes_the_breather_lose_his_roll", CheatCenter.NoThreats && !armedBefore && after == ENEMY_STATE.IDLE && log.Contains("the breather's roll is lost (no threats)"),
                "no threats " + CheatCenter.NoThreats + ", mutex after the visit " + after + ", log line " + log.Contains("the breather's roll is lost (no threats)") + ", mutex now " + EnemyManager.State);
            done(after.ToString());
        }

        /// <summary>Every cheat of the table through the hacker's entry while the switch is off: all refused, the world untouched.</summary>
        IEnumerator CheatOffAll(Action<string> done)
        {
            CheatCenter cc = plugin.Cheats;
            CheatSnap before = CheatRead();
            long mark = LogLength();
            int refused = 0, total = 0;
            var wrong = new List<string>();
            foreach (CheatDef d in CheatTable.All)
            {
                total++;
                cc.Use(d.Id, d.MinAmount > 0 ? d.MinAmount : (d.Id == CheatId.FreeItem ? CheatTable.Items[0].Product : 0));
                string want = d.Label + ": " + CheatValidator.Describe(CheatReason.CheatsOff);
                if (!cc.LastAnswerOk && (cc.LastAnswer ?? "").StartsWith(want, StringComparison.Ordinal)) refused++;
                else wrong.Add(d.Id + " -> '" + Clip(cc.LastAnswer, 60) + "'");
                yield return null;
            }
            string log = LogFrom(mark);
            int lines = CountIn(log, " refused: ") ;
            CheatSnap now = CheatRead();
            report.Add("hacker_every_cheat_refused_while_cheats_are_off", refused == total && lines >= total && now.Sig() == before.Sig(),
                refused + " of " + total + " refused with '" + CheatValidator.Describe(CheatReason.CheatsOff) + "', " + lines + " refusal lines in the host log, world " + (now.Sig() == before.Sig() ? "untouched" : "CHANGED") + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong.ToArray()) : ""));
            done(refused + "/" + total);
        }

        /// <summary>The session's cheat switch on or off in mid-game (the lobby's toggle is locked while the game runs).</summary>
        IEnumerator CheatSwitch(bool on, Action<string> done)
        {
            plugin.Session.Host.Cheats = on;
            for (int i = 0; i < 4; i++) yield return null;
            report.Add("host_switch_" + (on ? "on" : "off"), plugin.Cheats.Enabled == on && (on || !CheatCenter.NoThreats),
                "cheats " + plugin.Cheats.Enabled + ", no threats " + CheatCenter.NoThreats + (on ? "" : " (turns off with the switch, review L-1)"));
            done("nothreats=" + CheatCenter.NoThreats);
        }

        /// <summary>The F9 window as the hacker's key opens it (the key itself cannot be pressed from here).</summary>
        IEnumerator CheatF9(bool open, Action<string> done)
        {
            plugin.CheatPanel.Toggle(open);
            IEnumerator d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            string grey = "unknown";
            Try(() =>
            {
                object view = Traverse.Create(plugin.CheatPanel).Field("view").GetValue();
                if (view != null) grey = Traverse.Create(view).Field("addButton").Property<bool>("Interactable").Value ? "Add coins is clickable" : "Add coins is greyed out";
            });
            if (open)
                report.Add("f9_window_when_cheats_are_" + (plugin.Cheats.Enabled ? "on" : "off"), plugin.CheatPanel.Open || !plugin.Cheats.Enabled,
                    "window " + (plugin.CheatPanel.Open ? "open" : "closed") + ", " + grey + (plugin.Cheats.Enabled ? "" : " (review L-5: with cheats off F9 opens the window, which says how to turn them on)"));
            done((plugin.CheatPanel.Open ? "open" : "closed") + ", " + grey);
        }

        // ================================================================ guest

        /// <summary>One planned step: a cheat from one side with its expected verdict, or a custom step.</summary>
        sealed class CheatStep
        {
            public bool Hacker;
            public CheatId Id;
            public int Amount;
            public CheatReason Expect;
            public string Frag;
            public CheatId Extra;
            public CheatReason ExtraExpect = CheatReason.EnemyActive;
            public Func<float> Probe;
            public Func<float, float, bool> ProbeOk;
            public string ProbeText;
            public Func<IEnumerator> Custom;

            /// <summary>A second cheat that must be refused while this one is on (a threat running).</summary>
            public CheatStep X(CheatId extra, CheatReason reason)
            {
                Extra = extra;
                ExtraExpect = reason;
                return this;
            }

            /// <summary>What the Operator's console shows afterwards: a value read before, then until <paramref name="ok"/> holds.</summary>
            public CheatStep P(Func<float> probe, Func<float, float, bool> ok, string text)
            {
                Probe = probe;
                ProbeOk = ok;
                ProbeText = text;
                return this;
            }
        }

        static CheatStep CS(bool hacker, CheatId id, int amount = 0, CheatReason expect = CheatReason.Ok, string frag = null)
        {
            return new CheatStep { Hacker = hacker, Id = id, Amount = amount, Expect = expect, Frag = frag };
        }

        static CheatStep Do(Func<IEnumerator> f) { return new CheatStep { Custom = f }; }

        readonly List<CheatStep> cheatPlan = new List<CheatStep>();
        readonly Dictionary<CheatId, float> cheatUsedAt = new Dictionary<CheatId, float>();

        /// <summary>The cooldown is checked before the gates that follow it; a refusal that comes first needs no wait.</summary>
        static bool AfterCooldown(CheatReason r)
        {
            switch (r)
            {
                case CheatReason.Cooldown:
                case CheatReason.UnknownCheat:
                case CheatReason.CheatsOff:
                case CheatReason.NotLive:
                case CheatReason.Paused:
                case CheatReason.NightOver:
                case CheatReason.BadAmount:
                    return false;
                default:
                    return true;
            }
        }

        static int CountLog(OperatorGuest op, string text)
        {
            int n = 0;
            foreach (OperatorGuest.LogLine l in op.Log) if (l.Text.Contains(text)) n++;
            return n;
        }

        bool CheatTabBuilt()
        {
            Traverse t = Traverse.Create(plugin.Console);
            return t.Field<bool>("builtCheats").Value && t.Field("cheatView").GetValue() != null;
        }

        /// <summary>The host does a step; <paramref name="got"/> gets its result text (null when the host did not answer).</summary>
        IEnumerator CheatHost(string cmd, Action<string> got)
        {
            plugin.Session.SendChat("smoke:ch:" + cmd);
            string prefix = "smoke:cack:" + cmd + ":";
            string ack = null;
            bool ok = false;
            IEnumerator w = Wait(() => (ack = TakeInbox(prefix)) != null, 420f, r => ok = r);
            while (w.MoveNext()) yield return null;
            if (!ok)
            {
                report.Add("host_did_" + Clip(cmd, 40), false, "no ack");
                if (got != null) got(null);
                yield break;
            }
            if (got != null) got(ack.Substring(prefix.Length));
        }

        /// <summary>A host step with nothing to read back (the ack is enough).</summary>
        IEnumerator HostDo(string cmd)
        {
            IEnumerator c = CheatHost(cmd, null);
            while (c.MoveNext()) yield return null;
        }

        /// <summary>A cheat request from this guest's side (the CHEATS tab's call) and its answer.</summary>
        IEnumerator CheatAsk(CheatId id, int amount, Action<bool, string> got)
        {
            CheatCenter cc = plugin.Cheats;
            float t0 = cc.LastAnswerAt;
            cc.Use(id, amount);
            bool answered = false;
            IEnumerator w = Wait(() => cc.LastAnswerAt > t0, 12f, r => answered = r);
            while (w.MoveNext()) yield return null;
            got(answered && cc.LastAnswerOk, answered ? cc.LastAnswer : "no answer");
        }

        /// <summary>
        /// One cheat step: the hacker's side is one host command ("own"); the Operator's side reads the host's world, asks
        /// through the CHEATS tab's call, then lets the host read the effect ("pre" / "post"). Then the guest's own checks:
        /// the answer, the console's event log and the guest's mod log (or, for a refusal, the refusal text).
        /// </summary>
        IEnumerator CheatRun(CheatStep st)
        {
            if (st.Custom != null)
            {
                IEnumerator cu = st.Custom();
                while (cu.MoveNext()) yield return null;
                yield break;
            }
            OperatorGuest op = plugin.OperatorGuest;
            CheatCenter cc = plugin.Cheats;
            CheatDef def = CheatTable.Get(st.Id);
            string label = def != null ? def.Label : "Cheat";
            bool wantOk = st.Expect == CheatReason.Ok;
            string name = (st.Hacker ? "hk_" : "op_") + st.Id + (st.Amount != 0 ? "_" + st.Amount : "") + "_" + st.Expect;

            float used;
            if (def != null && AfterCooldown(st.Expect) && cheatUsedAt.TryGetValue(st.Id, out used))
            {
                float left = used + (float)def.Cooldown + 0.5f - Time.realtimeSinceStartup;
                if (left > 0f)
                {
                    IEnumerator dd = Delay(left);
                    while (dd.MoveNext()) yield return null;
                }
            }
            string whole = st.Id + ":" + st.Amount + ":" + st.Expect + ":" + (st.Frag ?? "") + ":" + (st.Extra != CheatId.None && st.Hacker ? st.Extra + ">" + st.ExtraExpect : "");
            CheatUser user = st.Hacker ? CheatUser.Hacker : CheatUser.Operator;
            string okLine = CheatText.Line(st.Id, st.Amount, user, null);
            string refusalLine = " refused: " + label + ": " + CheatValidator.Describe(st.Expect);
            int logBefore = CountLog(op, okLine);
            string fileBefore = LogFrom(0);
            int fileOkBefore = CountIn(fileBefore, okLine), fileRefBefore = CountIn(fileBefore, refusalLine);
            float probeBefore = st.Probe != null ? st.Probe() : 0f;
            int pcBefore = op.PcStatesReceived;

            var notes = new StringBuilder();
            bool pass = true;
            bool answerOk;
            string answer;
            string hostResult = null;
            if (st.Hacker)
            {
                IEnumerator h = CheatHost("own:" + whole, r => hostResult = r);
                while (h.MoveNext()) yield return null;
                string hostAnswer;
                string unused;
                SplitCheatResult(hostResult, out answerOk, out hostAnswer, out unused);
                answer = hostAnswer;
            }
            else
            {
                IEnumerator pre = CheatHost("pre:" + whole, null);
                while (pre.MoveNext()) yield return null;
                bool ok2 = false;
                string ans2 = null;
                IEnumerator a = CheatAsk(st.Id, st.Amount, (o, t) =>
                {
                    ok2 = o;
                    ans2 = t;
                });
                while (a.MoveNext()) yield return null;
                answerOk = ok2;
                answer = ans2 ?? "";
                if (st.Extra != CheatId.None && answerOk)
                {
                    // the threat is running on the host: this player's second request must be refused
                    bool xok = true;
                    string xans = null;
                    IEnumerator xa = CheatAsk(st.Extra, 0, (o, t) =>
                    {
                        xok = o;
                        xans = t;
                    });
                    while (xa.MoveNext()) yield return null;
                    string xw = CheatTable.Get(st.Extra).Label + ": " + CheatValidator.Describe(st.ExtraExpect);
                    bool xfine = !xok && (xans ?? "").StartsWith(xw, StringComparison.Ordinal);
                    pass &= xfine;
                    notes.Append("second request while it runs: '").Append(Clip(xans, 90)).Append(xfine ? "' (refused); " : "' (expected '" + xw + "'); ");
                }
                IEnumerator post = CheatHost("post:" + whole, r => hostResult = r);
                while (post.MoveNext()) yield return null;
            }

            // the answer this side saw
            string want = wantOk ? CheatText.What(st.Id, st.Amount) : label + ": " + CheatValidator.Describe(st.Expect);
            bool answerFine = answerOk == wantOk && answer.StartsWith(want, StringComparison.Ordinal) && (string.IsNullOrEmpty(st.Frag) || answer.Contains(st.Frag));
            pass &= answerFine;
            notes.Append(st.Hacker ? "F9 answer '" : "tab answer '").Append(Clip(answer, 100)).Append(answerFine ? "'" : "' (expected " + (wantOk ? "ok" : "a refusal") + " '" + want + "'" + (string.IsNullOrEmpty(st.Frag) ? "" : " with '" + st.Frag + "'") + ")");

            // the host's own checks (effect, log, clean-up) came back in the result
            bool hostAnswerOk;
            string hostAnswerText, hostProblem;
            SplitCheatResult(hostResult, out hostAnswerOk, out hostAnswerText, out hostProblem);
            pass &= hostProblem == "fine";
            notes.Append("; host: ").Append(hostProblem);

            // the guest's logs
            if (wantOk)
            {
                bool inLog = false;
                IEnumerator w = Wait(() => CountLog(op, okLine) > logBefore, 6f, r => inLog = r);
                while (w.MoveNext()) yield return null;
                bool inFile = CountIn(LogFrom(0), okLine) > fileOkBefore;
                pass &= inLog && inFile;
                notes.Append("; console log ").Append(inLog ? "has the line" : "LACKS the line").Append(", guest mod log ").Append(inFile ? "has it" : "LACKS it");
            }
            else if (!st.Hacker)
            {
                bool refInFile = CountIn(LogFrom(0), refusalLine) > fileRefBefore;
                pass &= refInFile;
                notes.Append("; guest mod log ").Append(refInFile ? "has the refusal" : "LACKS the refusal '" + refusalLine + "'");
            }
            else
            {
                IEnumerator quiet = Delay(0.4f);
                while (quiet.MoveNext()) yield return null;
                bool silent = CountLog(op, okLine) == logBefore;
                pass &= silent;
                notes.Append("; a refusal on the hacker's panel ").Append(silent ? "is not broadcast" : "WAS BROADCAST");
            }
            // what the Operator's console shows of it
            if (wantOk && st.Probe != null)
            {
                bool seen = false;
                IEnumerator w = Wait(() => st.ProbeOk(probeBefore, st.Probe()), 8f, r => seen = r);
                while (w.MoveNext()) yield return null;
                pass &= seen;
                notes.Append("; console ").Append(st.ProbeText).Append(seen ? " (seen)" : " NOT seen (" + Fl(probeBefore) + " -> " + Fl(st.Probe()) + "; " + (op.PcStatesReceived - pcBefore) + " PC states since, last " + (op.Pc != null ? op.Pc.Summary() : "none") + ")");
            }
            if (answerOk && wantOk) cheatUsedAt[st.Id] = Time.realtimeSinceStartup;
            report.Add(name, pass, notes.ToString());
        }

        /// <summary>The host's result text: "1|answer|fine" (answered ok, the answer, "fine" or what was wrong).</summary>
        static void SplitCheatResult(string r, out bool answerOk, out string answer, out string problem)
        {
            answerOk = false;
            answer = "";
            problem = "no result from the host";
            if (r == null) return;
            int first = r.IndexOf('|'), last = r.LastIndexOf('|');
            if (first < 0 || last <= first) return;
            answerOk = r.Substring(0, first) == "1";
            answer = r.Substring(first + 1, last - first - 1);
            problem = r.Substring(last + 1);
        }

        /// <summary>The cult figure needs a spawn where the hacker is; the host says whether the game has one, the step expects accordingly.</summary>
        IEnumerator CultStep(bool hk)
        {
            string info = null;
            IEnumerator c = CheatHost("info:cult", r => info = r);
            while (c.MoveNext()) yield return null;
            bool spawn = info == "1";
            report.Fact("cult_spawn_for_the_hackers_room", spawn);
            CheatStep st = spawn ? CS(hk, CheatId.Cult).X(CheatId.Blackout, CheatReason.EnemyActive) : CS(hk, CheatId.Cult, 0, CheatReason.Failed, "no spawn");
            c = CheatRun(st);
            while (c.MoveNext()) yield return null;
        }

        /// <summary>The cheats of one side in the order the world allows them (the hacker's pass also runs the gate tests).</summary>
        void CheatPlanPass(bool hk)
        {
            OperatorGuest op = plugin.OperatorGuest;
            CheatCenter cc = plugin.Cheats;
            GuestMirror gm = plugin.GuestMirror;
            List<CheatStep> p = cheatPlan;
            Func<float> coins = () => op.Pc != null ? op.Pc.Coins : -1f;
            Func<int, Func<float, float, bool>> plus = n => (b, a) => Near(a, b + n, 0.6f);
            Func<int, Func<float, float, bool>> minus = n => (b, a) => Near(a, Mathf.Max(0f, b - n), 0.6f);
            Func<float> noThreats = () => cc.NoThreatsShown ? 1f : 0f;
            Func<float> power = () => gm.Actual.PowerOn ? 1f : 0f;

            // ---- "no threats" first: it also keeps the game's own threat timers quiet once the night's threats begin
            if (hk) p.Add(CS(true, CheatId.NoThreats, 1).P(noThreats, (b, a) => a == 1f, "shows no threats ON"));
            else p.Add(CS(false, CheatId.NoThreats, 1, CheatReason.AlreadyDone, "already on"));

            // ---- coins
            if (hk)
            {
                p.Add(CS(true, CheatId.AddCoins, 700).P(coins, plus(700), "coins +700"));
                p.Add(CS(true, CheatId.RemoveCoins, CheatTable.MaxCoins, CheatReason.Ok, "now 0.0").P(coins, minus(CheatTable.MaxCoins), "coins at 0"));
                p.Add(CS(true, CheatId.AddCoins, 500).P(coins, plus(500), "coins +500"));
            }
            else
            {
                p.Add(CS(false, CheatId.AddCoins, 300).P(coins, plus(300), "coins +300"));
                p.Add(CS(false, CheatId.RemoveCoins, 200).P(coins, minus(200), "coins -200"));
            }

            // ---- time
            p.Add(CS(hk, CheatId.SkipTime, hk ? 10 : 60));

            // ---- items, keys, virus
            if (hk) p.Add(CS(true, CheatId.FreeItem, 4)); // the police scanner
            else
            {
                p.Add(CS(false, CheatId.FreeItem, 2)); // the motion sensor
                p.Add(CS(false, CheatId.FreeItem, 4, CheatReason.Failed, "already on its way"));
            }
            p.Add(CS(hk, CheatId.RevealKey));
            p.Add(CS(hk, CheatId.Virus));
            p.Add(CS(hk, CheatId.Virus, 0, CheatReason.Cooldown, " s)")); // the cooldown gate (10 s, shared by both players)

            // ---- the police scanner's warning (the scanner is "picked up" by the smoke)
            if (hk)
            {
                p.Add(CS(true, CheatId.PoliceWarning, 0, CheatReason.Failed, "no police scanner"));
                p.Add(Do(() => HostDo("scanner:on")));
            }
            p.Add(CS(hk, CheatId.PoliceWarning));

            // ---- anomalies
            p.Add(CS(hk, CheatId.SpawnAnomaly));
            p.Add(CS(hk, CheatId.ClearAnomalies));

            if (hk)
            {
                // ---- anomalies off (the run is set aside for one request), then the gates of the validator, each hit once in the
                // real game. They are the Operator's requests (so the host's log and the guest's answer both carry the text), plus
                // one on the hacker's own panel.
                p.Add(Do(() => HostDo("anom:off")));
                p.Add(CS(false, CheatId.SpawnAnomaly, 0, CheatReason.AnomaliesOff));
                p.Add(Do(() => HostDo("anom:on")));
                p.Add(CS(false, CheatId.AddCoins, 0, CheatReason.BadAmount, "1-100000"));
                p.Add(CS(false, CheatId.AddCoins, CheatTable.MaxCoins + 1, CheatReason.BadAmount, "1-100000"));
                p.Add(CS(true, CheatId.AddCoins, 0, CheatReason.BadAmount, "1-100000"));
                p.Add(CS(false, CheatId.Hitman, 5, CheatReason.BadAmount, "takes no amount"));
                p.Add(CS(false, CheatId.FreeItem, 99, CheatReason.BadAmount, "not a listed item"));
                p.Add(CS(false, (CheatId)99, 0, CheatReason.UnknownCheat));
                p.Add(Do(() => HostDo("pause:on")));
                p.Add(CS(false, CheatId.AddCoins, 1, CheatReason.Paused));
                p.Add(Do(() => HostDo("pause:off")));
                p.Add(Do(() => HostDo("night:locked")));
                p.Add(CS(false, CheatId.AddCoins, 1, CheatReason.NightOver));
                p.Add(Do(() => HostDo("night:idle")));
                p.Add(Do(() => HostDo("lockout:on")));
                p.Add(CS(false, CheatId.Hitman, 0, CheatReason.EnemyActive, "locked out"));
                p.Add(Do(() => HostDo("lockout:off")));
                // the night's threats have not begun (the game's grace timer is pushed out)
                p.Add(CS(false, CheatId.PoliceTrace, 0, CheatReason.ThreatsNotActive));
                p.Add(CS(false, CheatId.Blackout, 0, CheatReason.ThreatsNotActive));
                p.Add(CS(false, CheatId.Breather, 0, CheatReason.ThreatsNotActive));
            }

            // ---- threats now: each is ended again right after its effect was read (the clean-up checks the mutex is idle)
            p.Add(CS(hk, CheatId.Hitman).X(CheatId.Cult, CheatReason.EnemyActive));
            p.Add(Do(() => CultStep(hk)));
            p.Add(Do(() => HostDo("sit")));
            if (!hk) p.Add(Do(() => HostDo("dollreset")));
            // the doll maker's release begins the night's threats (no threats is on, so the game's timers stay quiet)
            p.Add(CS(hk, CheatId.DollMaker).X(CheatId.Blackout, CheatReason.EnemyActive));
            if (hk)
            {
                // the hacker is offline until the smoke connects him: the two cheats that need a trace or an online hacker refuse
                p.Add(CS(false, CheatId.PoliceTrace, 0, CheatReason.Failed, "not online"));
                p.Add(CS(true, CheatId.HackAttack, 0, CheatReason.Failed, "offline"));
            }
            p.Add(Do(() => HostDo("wifi:on")));
            p.Add(CS(hk, CheatId.PoliceTrace).P(() => op.Pc != null ? op.Pc.TraceSecondsLeft : -1f, (b, a) => a >= 50f && a <= 62f, "trace at about 60 s"));
            p.Add(CS(hk, CheatId.HackAttack).X(CheatId.Blackout, CheatReason.BeingHacked));

            // the breather needs "no threats" off: he wins the roll the cheat armed
            p.Add(CS(hk, CheatId.NoThreats, 0).P(noThreats, (b, a) => a == 0f, "shows no threats OFF"));
            if (hk)
            {
                p.Add(CS(true, CheatId.Breather, 0, CheatReason.Failed, "first delivery"));
                p.Add(Do(() => HostDo("firstproduct:on")));
            }
            p.Add(CS(hk, CheatId.Breather));
            p.Add(CS(hk, CheatId.NoThreats, 1).P(noThreats, (b, a) => a == 1f, "shows no threats ON"));

            // a blackout, the gates it leaves open, and the breaker back on
            p.Add(CS(hk, CheatId.Blackout).P(power, (b, a) => a == 0f, "power off"));
            p.Add(CS(!hk, CheatId.Hitman, 0, CheatReason.PowerOff));
            p.Add(CS(hk, CheatId.BreakerOn).P(power, (b, a) => a == 1f, "power back on"));
            if (hk) p.Add(CS(false, CheatId.BreakerOn, 0, CheatReason.PowerOn));

            if (hk)
            {
                // "no threats" for real: the breather loses his roll, and a blackout armed for 6 s does not come in 10 s but fires
                // by itself once the switch is off
                p.Add(Do(() => HostDo("breatherlose")));
                p.Add(Do(() => HostDo("holdtest")));
                p.Add(CS(true, CheatId.NoThreats, 0).P(noThreats, (b, a) => a == 0f, "shows no threats OFF"));
                p.Add(Do(() => HostDo("holdrelease")));
                p.Add(CS(true, CheatId.NoThreats, 1).P(noThreats, (b, a) => a == 1f, "shows no threats ON"));
            }
        }

        static int CheatAmountFor(CheatDef d)
        {
            return d.MinAmount > 0 ? d.MinAmount : (d.Id == CheatId.FreeItem ? CheatTable.Items[0].Product : 0);
        }

        IEnumerator CheatsGuestSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            GuestMirror gm = plugin.GuestMirror;
            OperatorGuest op = plugin.OperatorGuest;
            CheatCenter cc = plugin.Cheats;
            GameBridge.SaveFileState saveBefore = GameBridge.ProbeSaveFile();
            bool ok = false;
            IEnumerator w = Wait(() => s.PeerConnected, 150f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("joined_operator_mode", ok && s.Mode == ModeId.Operator, s.StatusText);
            report.Add("hook_audit_green", HookTargets.AllGreen, (HookTargets.All.Count - plugin.AuditFailures) + "/" + HookTargets.All.Count + " targets resolved, patches applied");
            if (!ok) yield break;
            bool continueBefore = DataManager.ContinuedGame;
            w = Wait(() => cc.Enabled, 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("welcome_carries_the_hosts_cheat_switch", ok && s.Guest.Welcome.Cheats, "cheats " + cc.Enabled + ", Welcome " + s.Guest.Welcome.Cheats);

            // ---- on the title: no game yet, so both sides are refused "not in a game"
            IEnumerator c = CheatRun(CS(false, CheatId.AddCoins, 5, CheatReason.NotLive));
            while (c.MoveNext()) yield return null;
            c = CheatRun(CS(true, CheatId.AddCoins, 5, CheatReason.NotLive));
            while (c.MoveNext()) yield return null;

            // ---- the host starts its game; the guest follows
            string live = null;
            c = CheatHost("go", r => live = r);
            while (c.MoveNext()) yield return null;
            report.Add("host_world_is_live", live == "live", live);
            if (live != "live") yield break;
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 300f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_live", ok, null);
            if (!ok) yield break;
            w = Wait(() => gm.Mirror.HasSnapshot && op.Engaged, 60f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_on", ok, null);
            if (!ok) yield break;
            w = Wait(() => CheatTabBuilt(), 10f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("console_has_the_cheats_tab", ok && cc.AnomaliesOn, "tab built " + CheatTabBuilt() + ", anomaly cheats offered " + cc.AnomaliesOn);
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;

            // ---- every cheat from both sides, with the gates
            cheatPlan.Clear();
            CheatPlanPass(true);
            CheatPlanPass(false);
            report.Fact("planned_steps", cheatPlan.Count);
            foreach (CheatStep st in cheatPlan)
            {
                c = CheatRun(st);
                while (c.MoveNext()) yield return null;
            }

            // ---- the F9 window (host) and the CHEATS tab (guest) at 720p and 1080p, with a log full of cheats
            string f9 = null;
            c = CheatHost("f9:open", r => f9 = r);
            while (c.MoveNext()) yield return null;
            report.Fact("f9_window_with_cheats_on", f9);
            c = CheatHost("shot:smoke-cheats-f9-720.png:1280:720", null);
            while (c.MoveNext()) yield return null;
            c = CheatHost("shot:smoke-cheats-f9-1080.png:1920:1080", null);
            while (c.MoveNext()) yield return null;
            c = CheatHost("f9:close", null);
            while (c.MoveNext()) yield return null;
            c = CheatHost("res:960:540", null);
            while (c.MoveNext()) yield return null;
            plugin.Console.ShowCheats = true; // what F9 does for the Operator
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            report.Add("f9_shows_the_cheats_tab_on_the_console", plugin.Console.ShowCheats, null);
            IEnumerator shot = Screenshot(1280, 720, "smoke-cheats-tab-720.png");
            while (shot.MoveNext()) yield return null;
            shot = Screenshot(1920, 1080, "smoke-cheats-tab-1080.png");
            while (shot.MoveNext()) yield return null;
            Screen.SetResolution(960, 540, false);
            plugin.Console.ShowCheats = false;

            // ---- the host switches cheats off in mid-game
            string sw = null;
            c = CheatHost("switch:off", r => sw = r);
            while (c.MoveNext()) yield return null;
            report.Add("no_threats_is_off_when_the_switch_goes_off", sw == "nothreats=False", sw);
            w = Wait(() => !cc.Enabled, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_sees_cheats_off", ok, "guest cheats " + cc.Enabled);
            w = Wait(() => !CheatTabBuilt(), 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cheats_tab_gone_on_the_console", ok, "tab built " + CheatTabBuilt());
            plugin.Console.ShowCheats = true; // F9 with cheats off only goes back to the map
            d = Delay(0.3f);
            while (d.MoveNext()) yield return null;
            report.Add("f9_on_the_console_stays_on_the_map_when_cheats_are_off", !plugin.Console.ShowCheats && plugin.Console.ShowMap, "cheats tab shown " + plugin.Console.ShowCheats + ", map " + plugin.Console.ShowMap);
            w = Wait(() => !cc.NoThreatsShown, 6f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("guest_sees_no_threats_off", ok, "shown " + cc.NoThreatsShown);
            // every request is refused, as a modified guest (one that still sends them) would see it
            foreach (CheatDef def in CheatTable.All)
            {
                c = CheatRun(CS(false, def.Id, CheatAmountFor(def), CheatReason.CheatsOff));
                while (c.MoveNext()) yield return null;
            }
            string off = null;
            c = CheatHost("offall", r => off = r);
            while (c.MoveNext()) yield return null;
            report.Fact("hacker_refusals_while_off", off);
            f9 = null;
            c = CheatHost("f9:open", r => f9 = r);
            while (c.MoveNext()) yield return null;
            report.Fact("f9_window_with_cheats_off", f9);
            c = CheatHost("shot:smoke-cheats-f9-off-720.png:1280:720", null);
            while (c.MoveNext()) yield return null;
            c = CheatHost("f9:close", null);
            while (c.MoveNext()) yield return null;
            c = CheatHost("res:960:540", null);
            while (c.MoveNext()) yield return null;

            // ---- and on again
            c = CheatHost("switch:on", null);
            while (c.MoveNext()) yield return null;
            w = Wait(() => cc.Enabled && CheatTabBuilt(), 8f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("cheats_on_again_with_the_tab_back", ok, "guest cheats " + cc.Enabled + ", tab built " + CheatTabBuilt());
            c = CheatRun(CS(false, CheatId.AddCoins, 50));
            while (c.MoveNext()) yield return null;
            c = CheatRun(CS(true, CheatId.AddCoins, 60));
            while (c.MoveNext()) yield return null;

            // ---- the end
            report.Fact("cheats_answered_ok_on_the_guest", cc.Ran);
            report.Fact("cheats_refused_to_the_guest", cc.Refused);
            for (int i = Math.Max(0, op.Log.Count - 8); i < op.Log.Count; i++) report.Fact("log." + i, op.Log[i].Clock + " " + op.Log[i].Text);
            report.Add("mirror_actions_without_errors", gm.ActionErrors == 0, gm.ActionsDone + " actions, " + gm.ActionErrors + " errors");
            report.Add("no_exceptions_in_guest", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("guest_exception_" + i, Dev.LogWatch.First[i]);
            report.Fact("rtt_ms", ((int)s.RttMs).ToString());

            s.SendChat("smoke:done");
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            s.Stop("smoke done");
            IEnumerator back = LeaveToTitleAndCheckSave(saveBefore, continueBefore);
            while (back.MoveNext()) yield return null;
            report.Add("console_off_on_the_title", !op.Engaged && op.Feeds.Count == 0, null);
        }
    }
}
