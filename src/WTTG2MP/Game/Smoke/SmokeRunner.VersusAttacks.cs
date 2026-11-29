using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Versus;
using WTTG2MP.Game.Cheats;
using WTTG2MP.Game.Modes.Director;
using WTTG2MP.Game.Modes.Versus;
using VersusSide = WTTG2MP.Game.Modes.Versus.VersusSide;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "versus-attacks" (part 2 of the versus smoke, plan M8 + M9 step 3; two instances, TCP loopback, mode Versus, the game's
    /// own threats stood still by the smoke so only the attacks come): every card in both directions through the victim's gates.
    /// The host drives; one symmetric command set (<see cref="VsX"/>) runs on either side, so the host's world is the victim in one
    /// direction and the attacker in the other. The guest answers "smoke:vs:x:&lt;command&gt;" in its versus loop.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        IEnumerator VersusAttacksHostSmoke()
        {
            CommonFacts();
            HookInbox();
            MpSession s = plugin.Session;
            VersusSide vs = plugin.Versus;
            plugin.VersusDeathOverride = VersusDeath.DeathLoses;
            plugin.VersusThreatOverride = 0; // the game's own threat timers stand: every threat in this smoke is an attack
            VersusSide.SmokeRaceSeed = CueSeed();
            VersusSide.SmokeCueSeed = VersusSide.SmokeRaceSeed; // the guest's smoke sets the same (each side's cue seed is its own, review M8 L-1)
            report.Fact("race_seed", VersusSide.SmokeRaceSeed);
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.Phase == GamePhase.Title && s.IsHosting, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            w = Wait(() => s.Host.Versus != null && s.Host.Versus.GameThreatPercent == 0, 10f, r => { });
            while (w.MoveNext()) yield return null;
            report.Add("hosting_versus_mode", ok && s.Versus && s.Host.Versus != null, s.StatusText + ", " + (s.Host != null && s.Host.Versus != null ? s.Host.Versus.Describe() : "-"));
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
            report.Add("both_engines_run", vs.Engine.Run != null && vs.Engine.Run.ExternalPrice, "host engine " + (vs.Engine.Run != null ? "on, coin prices " + vs.Engine.Run.ExternalPrice : "off"));

            // ---- the window opens with F5 (the key path) and is refused before nothing: then the attacks, host -> guest
            IEnumerator dir = VsDirection(true);
            while (dir.MoveNext()) yield return null;
            // ---- guest -> host
            dir = VsDirection(false);
            while (dir.MoveNext()) yield return null;

            // ---- the race ends (the guest dies): the end cards carry both worlds' attack numbers
            string reply = null;
            IEnumerator a = VsAsk("die:ASSASSINATED", 20f, x => reply = x);
            while (a.MoveNext()) yield return null;
            w = Wait(() => vs.Decided && vs.Result != null && vs.RivalWorld != null, 40f, r => ok = r);
            while (w.MoveNext()) yield return null;
            d = Delay(2.5f);
            while (d.MoveNext()) yield return null;
            VersusSummary sum = vs.Result;
            if (sum != null)
            {
                report.Add("end_card_attack_columns_on_host", ok && sum.Host.AttacksReceived > 0 && sum.Guest.AttacksReceived > 0 && sum.Host.CoinsSpent > 0 && sum.Guest.CoinsSpent > 0
                    && sum.Host.AttacksSent == sum.Guest.AttacksReceived && sum.Guest.AttacksSent == sum.Host.AttacksReceived,
                    "host: sent " + sum.Host.AttacksSent + ", received " + sum.Host.AttacksReceived + ", spent " + sum.Host.CoinsSpent + "/" + sum.Host.CoinsRefunded
                    + "; guest: sent " + sum.Guest.AttacksSent + ", received " + sum.Guest.AttacksReceived + ", spent " + sum.Guest.CoinsSpent + "/" + sum.Guest.CoinsRefunded
                    + "; deadly survived host " + sum.Host.LethalSurvived + "/" + sum.Host.LethalReceived + ", guest " + sum.Guest.LethalSurvived + "/" + sum.Guest.LethalReceived);
                report.Fact("end_card_host", (vs.Hud.EndText ?? "").Replace('\n', '/'));
                report.Add("end_card_shows_coins_taken_back", sum.Host.CoinCatches >= 1 && sum.Guest.CoinCatches >= 1 && (vs.Hud.EndText ?? "").Contains("Coins taken back"),
                    "host " + sum.Host.CoinCatches + "x " + sum.Host.CoinsTakenBack + ", guest " + sum.Guest.CoinCatches + "x " + sum.Guest.CoinsTakenBack);
                // the winner's world was still playing at the result: its numbers fill its column (VersusEndKind.Playing), the rival's too
                report.Add("end_card_both_columns_filled_on_host", VsCardColumnsFilled((vs.Hud.EndText ?? "").Replace('\n', '/')) && sum.Host.End != null && sum.Host.End.Kind == VersusEndKind.Playing,
                    (vs.Hud.EndText ?? "").Replace('\n', '/'));
            }
            else report.Add("end_card_attack_columns_on_host", false, "no result");
            report.Add("engines_stopped_with_the_result", vs.Engine.Run == null || vs.Engine.Run.Ended, vs.Engine.Run == null ? "dropped" : "ended " + vs.Engine.Run.Ended);
            IEnumerator shot = Screenshot(0, 0, "smoke-versus-attack-end-host.png");
            while (shot.MoveNext()) yield return null;
            a = VsAsk("x:endcard", 20f, x => reply = x);
            while (a.MoveNext()) yield return null;
            report.Add("end_card_attack_columns_on_guest", reply != null && reply.StartsWith("True|", StringComparison.Ordinal) && sum != null
                && reply.Contains("|" + sum.Host.AttacksSent + "," + sum.Guest.AttacksSent + "|"), reply);
            report.Add("end_card_both_columns_filled_on_guest", reply != null && reply.Split(new[] { '|' }, 4).Length == 4 && VsCardColumnsFilled(reply.Split(new[] { '|' }, 4)[3]), reply);
            a = VsAsk("shot:smoke-versus-attack-end-guest.png", 30f, x => { });
            while (a.MoveNext()) yield return null;

            report.Add("no_exceptions_in_host", Dev.LogWatch.Exceptions == 0, Dev.LogWatch.Exceptions + " exceptions logged");
            for (int i = 0; i < Dev.LogWatch.First.Count; i++) report.Fact("host_exception_" + i, Dev.LogWatch.First[i]);
            plugin.Session.SendChat("smoke:vs:done");
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
        }

        /// <summary>The attacker's last play: card, the counter before and right after SEND, the coins held (smoke "lastsend").</summary>
        static string vsLastSend;

        /// <summary>A cue seed whose plan gives each side a sign for its first deadly attack and none for its second.</summary>
        static uint CueSeed()
        {
            var st = new VersusSettings();
            for (uint seed = 1; seed < 100000; seed++)
            {
                bool good = true;
                foreach (Core.Versus.VersusSide v in new[] { Core.Versus.VersusSide.Host, Core.Versus.VersusSide.Guest })
                    if (!VersusCue.Plan(seed, v, 0, st).Show || VersusCue.Plan(seed, v, 1, st).Show) good = false;
                if (good) return seed;
            }
            return 1;
        }

        /// <summary>One direction: <paramref name="hostAttacks"/> = the host attacks the guest's world, else the guest the host's.</summary>
        IEnumerator VsDirection(bool hostAttacks)
        {
            string tag = hostAttacks ? "h2g_" : "g2h_";
            bool aHost = hostAttacks, vHost = !hostAttacks;
            Dictionary<string, string> af = null, vf = null;
            string r = null;
            Func<string, IEnumerator> V = c => VsOn(vHost, "vc:" + c, x => r = x);
            Func<string, IEnumerator> A = c => VsOn(aHost, c, x => r = x);
            IEnumerator q;

            q = A("coins:500");
            while (q.MoveNext()) yield return null;

            // the coin guard (owner answer 10 Nov 2026, review M8 H-1): a trainer's coins are taken back, logged and shown to both
            Dictionary<string, string> g0 = null, g1 = null;
            q = VsOn(vHost, "guard", x => g0 = VsMap(x));
            while (q.MoveNext()) yield return null;
            q = A("trainer:99999");
            while (q.MoveNext()) yield return null;
            string trained = r;
            IEnumerator gd = Delay(2f); // the attacker's next state carries the catch
            while (gd.MoveNext()) yield return null;
            q = VsOn(vHost, "guard", x => g1 = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "coin_guard_takes_back_a_trainers_coins", trained != null && trained.StartsWith("99999->500|", StringComparison.Ordinal) && trained.Contains("taken ")
                && VsCatchUp(trained) && trained.Contains("Coins appeared outside the game"), trained);
            report.Add(tag + "coin_guard_shown_to_the_rival", VsInt(g1, "rival") == VsInt(g0, "rival") + 1 && g1["log"].Contains("coins taken back"),
                "rival's count " + g0["rival"] + " -> " + g1["rival"] + "; rival's log: " + g1["log"]);
            q = A("coins:500");
            while (q.MoveNext()) yield return null;
            q = V("grace:restart");
            while (q.MoveNext()) yield return null;
            q = V("loc:clear");
            while (q.MoveNext()) yield return null;

            // the window by F5 (the key path) on the attacker
            q = A("f5");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "window_opens_with_f5", r == "True", "open " + r);
            IEnumerator d = Delay(1f);
            while (d.MoveNext()) yield return null;

            // a knock in the grace by the click path: its row, SEND; 10 coins taken; bangs only in the victim's world
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            int firedV0 = VsInt(vf, "fired");
            q = VsOn(aHost, "af", x => af = VsMap(x));
            while (q.MoveNext()) yield return null;
            int firedA0 = VsInt(af, "ownfired");
            q = A("click:row:Knock");
            while (q.MoveNext()) yield return null;
            string clickRow = r;
            q = A("click:send");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "knock_in_the_grace_by_the_click_path", clickRow == "True" && r != null && r.StartsWith("Sent|", StringComparison.Ordinal) && r.Contains("|500->490"), "row " + clickRow + ", " + r);
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            q = VsOn(aHost, "af", x => af = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "knock_only_in_the_victims_world", VsInt(vf, "fired") == firedV0 + 1 && VsInt(af, "ownfired") == firedA0, "victim's engine fired " + firedV0 + " -> " + vf["fired"] + ", attacker's own " + firedA0 + " -> " + af["ownfired"]);
            q = A("shot:smoke-versus-attack-window-" + tag.TrimEnd('_') + ".png");
            while (q.MoveNext()) yield return null;

            // the status lines: Lucas in the grace says the game has not armed him (threats not begun first)
            q = A("board:Lucas");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "status_lucas_not_yet", r != null && (r.StartsWith("ThreatsNotBegun", StringComparison.Ordinal) || r.StartsWith("LucasNotArmed", StringComparison.Ordinal)), r);
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "lucas_refused_before_the_game_armed_him", r != null && r.StartsWith("Refused|", StringComparison.Ordinal) && r.EndsWith("|490->490", StringComparison.Ordinal), r);
            // wake the building (not a scare: after the grace): the threats begin; Lucas is still not armed by the game
            q = V("grace");
            while (q.MoveNext()) yield return null;
            q = A("play:Wake:Now");
            while (q.MoveNext()) yield return null;
            string wake = r;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = A("board:Lucas");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "wake_then_the_game_has_not_armed_lucas", wake != null && wake.StartsWith("Sent|", StringComparison.Ordinal) && r != null && r.StartsWith("LucasNotArmed", StringComparison.Ordinal), "wake " + wake + "; Lucas " + r);
            // armed by the game (the smoke's flag): the grace refuses Lucas, the knock went through (above)
            q = V("grace:restart");
            while (q.MoveNext()) yield return null;
            q = V("lucas");
            while (q.MoveNext()) yield return null;
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "grace_refuses_lucas", r != null && r.StartsWith("Refused|OpeningGrace", StringComparison.Ordinal), r);
            // too few coins: refused here, nothing sent
            q = A("coins:5");
            while (q.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            int plays0 = VsInt(vf, "plays") + VsInt(vf, "refused");
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            string poor = r;
            d = Delay(0.6f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "too_few_coins_refused_before_sending", poor != null && poor.StartsWith("local|", StringComparison.Ordinal) && poor.Contains("needs 60 coins") && VsInt(vf, "plays") + VsInt(vf, "refused") == plays0,
                poor + "; victim's engine saw " + plays0 + " -> " + (VsInt(vf, "plays") + VsInt(vf, "refused")) + " plays");
            q = A("coins:500");
            while (q.MoveNext()) yield return null;
            q = V("grace");
            while (q.MoveNext()) yield return null;
            q = V("breaker");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;

            // a blackout: the victim's power off, the attacker's world untouched
            q = A("play:Blackout:Now");
            while (q.MoveNext()) yield return null;
            string bo = r;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            q = VsOn(aHost, "vf", x => af = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "blackout_in_the_victims_world_only", bo != null && bo.StartsWith("Sent|", StringComparison.Ordinal) && bo.EndsWith("500->470", StringComparison.Ordinal) && vf["power"] == "OFF" && af["power"] == "ON",
                bo + "; victim power " + vf["power"] + ", attacker power " + af["power"]);
            q = A("lastsend");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "price_leaves_the_counter_at_send", r == "Blackout|500->470|held 30", r + " (review M8 L-2: gear bought before the answer cannot make the play cheaper)");
            q = V("breaker");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;

            // the cult: the first deadly attack has a sign (the smoke's seed), then the mutex CULT in the victim's world
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            int signs0 = VsInt(vf, "signs");
            q = A("play:Cult:Now");
            while (q.MoveNext()) yield return null;
            string cult = r;
            bool cultCame = false;
            q = VsOn(vHost, "waitmutex:CULT:10", x => cultCame = x == "True");
            while (q.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "cult_with_a_sign", cult != null && cult.StartsWith("Sent|", StringComparison.Ordinal) && cultCame && VsInt(vf, "signs") == signs0 + 1 && vf["cuetoasts"] == "0",
                cult + "; mutex CULT " + cultCame + ", signs " + signs0 + " -> " + vf["signs"] + " (last '" + vf["lastsign"] + "'), text toasts of the cue " + vf["cuetoasts"]);
            q = VsOn(vHost, "shot:smoke-versus-attack-cult-" + tag.TrimEnd('_') + ".png", x => { });
            while (q.MoveNext()) yield return null;
            q = V("cultend");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;

            // Lucas: the lethal respite after the cult refuses him; then he comes, the second deadly attack without a sign
            q = V("lucas");
            while (q.MoveNext()) yield return null;
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "lethal_respite_refuses_lucas", r != null && r.StartsWith("Refused|Respite", StringComparison.Ordinal), r);
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            signs0 = VsInt(vf, "signs");
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            string lucas = r;
            bool hit = false;
            q = VsOn(vHost, "waitmutex:HITMAN:10", x => hit = x == "True");
            while (q.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "lucas_comes_without_a_sign", lucas != null && lucas.StartsWith("Sent|", StringComparison.Ordinal) && hit && VsInt(vf, "signs") == signs0,
                lucas + "; mutex HITMAN " + hit + ", signs " + signs0 + " -> " + vf["signs"]);
            q = V("hitmanend");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // a threat of the game's own (the smoke's cheat hitman) makes the rival's Lucas wait for the respite
            q = VsOn(vHost, "gamehitman", x => r = x);
            while (q.MoveNext()) yield return null;
            string gh = r;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = V("hitmanend");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = A("play:Lucas:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "game_threat_gives_breathing_room", gh != null && gh.StartsWith("True", StringComparison.Ordinal) && r != null && r.StartsWith("Refused|Respite", StringComparison.Ordinal), "game hitman " + gh + "; Lucas " + r);
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // the police trace: refused while the game could not trace (offline), then with the victim online it is cut to 60 s
            q = V("offline");
            while (q.MoveNext()) yield return null;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            q = A("play:Trace:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "trace_refused_when_the_game_could_not_trace", r != null && r.StartsWith("Refused|", StringComparison.Ordinal) && (r.Contains("|Offline|") || r.Contains("|NoTrace|")), r);
            q = V("wifi");
            while (q.MoveNext()) yield return null;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = V("trace");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            float left0 = float.Parse(vf["trace"], CultureInfo.InvariantCulture);
            float traceAt = Time.realtimeSinceStartup;
            q = A("play:Trace:Now");
            while (q.MoveNext()) yield return null;
            string trace = r;
            d = Delay(5f); // a deadly card may wait for its sign's lead (up to 4 s)
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            float left = float.Parse(vf["trace"], CultureInfo.InvariantCulture);
            float traceEl = Time.realtimeSinceStartup - traceAt;
            report.Add(tag + "tipoff_keeps_the_trace_time", trace != null && trace.StartsWith("Sent|", StringComparison.Ordinal) && left > 60f && Math.Abs(left0 - traceEl - left) < 4f,
                trace + "; victim's trace " + left0.ToString("0.0", CultureInfo.InvariantCulture) + " -> " + left.ToString("0.0", CultureInfo.InvariantCulture) + " s in "
                + traceEl.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            report.Add(tag + "tipoff_raises_the_police_roll", vf["tipoff"] == "True" && VsChanceRaised(vf["tipchance"]), "tip-off " + vf["tipoff"] + ", roll " + vf["tipchance"]);
            q = V("offline"); // escaping it (the game's own way out) before the roll: the tip-off ends with the trace
            while (q.MoveNext()) yield return null;
            report.Add(tag + "tipoff_ends_when_offline", r != null && r.EndsWith(",False", StringComparison.Ordinal), "running, tipped off: " + r);
            q = V("wifi");
            while (q.MoveNext()) yield return null;
            q = V("trace");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;

            // the hacker attack (online at the PC)
            q = V("sitpc");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = A("play:Hack:Now");
            while (q.MoveNext()) yield return null;
            string hack = r;
            d = Delay(2f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "hacker_attack_runs", hack != null && hack.StartsWith("Sent|", StringComparison.Ordinal) && vf["hacked"] == "True", hack + "; victim being hacked " + vf["hacked"]);
            q = V("hackend");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // the virus
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            firedV0 = VsInt(vf, "fired");
            q = A("play:Virus:Now");
            while (q.MoveNext()) yield return null;
            string virus = r;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "virus_runs", virus != null && virus.StartsWith("Sent|", StringComparison.Ordinal) && VsInt(vf, "fired") == firedV0 + 1, virus + "; victim's engine fired " + firedV0 + " -> " + vf["fired"]);
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // the taunt (the message card): the victim's ping banner "RIVAL"
            q = A("play:Message:Now:smoke says hi");
            while (q.MoveNext()) yield return null;
            string msg = r;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "taunt_banner", msg != null && msg.StartsWith("Sent|", StringComparison.Ordinal) && vf["ping"].Contains("smoke says hi"), msg + "; victim's banner " + vf["ping"]);

            // the false police alert: refused without the victim's scanner, sent with one
            q = A("play:FalseAlert:Now");
            while (q.MoveNext()) yield return null;
            string noScanner = r;
            q = VsOn(vHost, "scanner", x => r = x);
            while (q.MoveNext()) yield return null;
            q = A("play:FalseAlert:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "false_alert_needs_the_scanner", noScanner != null && noScanner.StartsWith("Refused|NoScanner", StringComparison.Ordinal) && r != null && r.StartsWith("Sent|", StringComparison.Ordinal),
                "without " + noScanner + "; with " + r);
            q = V("respite");
            while (q.MoveNext()) yield return null;

            // the breather: armed at the dead drop, he wins the game's roll there (the armed seed, R106)
            q = V("firstproduct");
            while (q.MoveNext()) yield return null;
            q = A("play:Breather:DeadDrop");
            while (q.MoveNext()) yield return null;
            string br = r;
            d = Delay(0.5f);
            while (d.MoveNext()) yield return null;
            q = V("deaddrop");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "breather_trap_wins_at_the_dead_drop", br != null && br.StartsWith("Armed|", StringComparison.Ordinal) && r == "BREATHER,1", br + "; dead drop " + r);
            q = V("breatherend");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // the doll maker: only after the victim visited his site (refused here, nothing taken)
            q = A("play:DollMaker:Now");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "doll_maker_refused_before_his_site", r != null && r.StartsWith("Refused|DollMaker", StringComparison.Ordinal) && VsSameCoins(r), r);

            // a trap "outside the apartment" fires on the location change, not before
            q = V("loc:MAIN_ROON");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;
            q = A("play:Lucas:Outside");
            while (q.MoveNext()) yield return null;
            string trap = r;
            d = Delay(3f);
            while (d.MoveNext()) yield return null;
            q = VsOn(vHost, "vf", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            bool quiet = vf["mutex"] == "IDLE";
            q = V("loc:HALL_WAY8");
            while (q.MoveNext()) yield return null;
            hit = false;
            q = VsOn(vHost, "waitmutex:HITMAN:12", x => hit = x == "True");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "trap_fires_on_the_location_and_not_before", trap != null && trap.StartsWith("Armed|", StringComparison.Ordinal) && quiet && hit, trap + "; quiet in the main room " + quiet + ", Lucas after the hallway " + hit);
            q = V("hitmanend");
            while (q.MoveNext()) yield return null;
            q = V("loc:MAIN_ROON");
            while (q.MoveNext()) yield return null;
            q = V("respite");
            while (q.MoveNext()) yield return null;
            q = V("cooldowns");
            while (q.MoveNext()) yield return null;

            // a cancelled trap gives every coin back (the window's CANCEL by the click path)
            q = A("coins:500");
            while (q.MoveNext()) yield return null;
            q = A("play:Cult:Bathroom");
            while (q.MoveNext()) yield return null;
            string armed = r;
            d = Delay(1f);
            while (d.MoveNext()) yield return null;
            q = A("click:cancel0");
            while (q.MoveNext()) yield return null;
            string cancelClick = r;
            d = Delay(1.5f);
            while (d.MoveNext()) yield return null;
            q = VsOn(aHost, "af", x => af = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "cancelled_trap_refunds_all", armed != null && armed.StartsWith("Armed|", StringComparison.Ordinal) && armed.EndsWith("500->450", StringComparison.Ordinal) && cancelClick == "True" && af["coins"] == "500",
                armed + "; cancel click " + cancelClick + ", coins after " + af["coins"] + ", back in all " + af["back"]);

            // the attack window's log names the attacks (both sides); then F5 closes it
            q = VsOn(vHost, "af", x => vf = VsMap(x));
            while (q.MoveNext()) yield return null;
            report.Add(tag + "attack_logs_name_them", af["log"].Contains("you sent Lucas") && vf["log"].Contains("sent Lucas") && !vf["log"].Contains("armed"),
                "attacker's last: " + af["last"] + "; victim's last: " + vf["last"]);
            q = A("f5");
            while (q.MoveNext()) yield return null;
            report.Add(tag + "f5_closes_the_window", r == "False", "open " + r);
            q = V("loc:clear");
            while (q.MoveNext()) yield return null;
        }

        /// <summary>A command on the host itself or on the guest.</summary>
        IEnumerator VsOn(bool onHost, string cmd, Action<string> got)
        {
            if (onHost)
            {
                IEnumerator c = VsX(cmd, got);
                while (c.MoveNext()) yield return null;
            }
            else
            {
                IEnumerator a = VsAsk("x:" + cmd, 40f, got);
                while (a.MoveNext()) yield return null;
            }
        }

        static Dictionary<string, string> VsMap(string s)
        {
            var m = new Dictionary<string, string>();
            if (s != null)
                foreach (string part in s.Split(';'))
                {
                    int eq = part.IndexOf('=');
                    if (eq > 0) m[part.Substring(0, eq)] = part.Substring(eq + 1);
                }
            foreach (string k in new[] { "fired", "ownfired", "plays", "refused", "signs", "lastsign", "cuetoasts", "power", "hacked", "trace", "ping", "mutex", "coins", "back", "log", "last", "tipoff", "tipchance", "catches", "rival" })
                if (!m.ContainsKey(k)) m[k] = "";
            return m;
        }

        /// <summary>The trainer command's "catches a->b" went up by one.</summary>
        static bool VsCatchUp(string r)
        {
            int i = r.IndexOf("catches ", StringComparison.Ordinal);
            if (i < 0) return false;
            string[] ab = r.Substring(i + 8).Split('|')[0].Split(new[] { "->" }, StringSplitOptions.None);
            int a, b;
            return ab.Length == 2 && int.TryParse(ab[0], out a) && int.TryParse(ab[1], out b) && b == a + 1;
        }

        /// <summary>The tip-off preview "30% -> 65%" raises the chance.</summary>
        static bool VsChanceRaised(string s)
        {
            string[] ab = (s ?? "").Replace("%", "").Split(new[] { " -> " }, StringSplitOptions.None);
            double a, b;
            return ab.Length == 2 && double.TryParse(ab[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a)
                && double.TryParse(ab[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && b > a;
        }

        /// <summary>A play's answer took nothing: its "a->b" coins are equal.</summary>
        static bool VsSameCoins(string r)
        {
            string c = r.Substring(r.LastIndexOf('|') + 1);
            int i = c.IndexOf("->", StringComparison.Ordinal);
            return i > 0 && c.Substring(0, i) == c.Substring(i + 2);
        }

        static int VsInt(Dictionary<string, string> m, string k)
        {
            int v;
            return m != null && m.ContainsKey(k) && int.TryParse(m[k], out v) ? v : -1;
        }

        static string Coins1()
        {
            return CurrencyManager.CurrentCurrency.ToString("0", CultureInfo.InvariantCulture);
        }

        /// <summary>The symmetric command set of part 2 (both sides run it on their own world and deck).</summary>
        IEnumerator VsX(string cmd, Action<string> done)
        {
            VersusSide vs = plugin.Versus;
            DeckClient deck = vs.Deck;
            UI.VersusDeckWindow win = plugin.VersusDeck;
            string[] p = cmd.Split(':');
            switch (p[0])
            {
                case "vc":
                {
                    IEnumerator c = DirectorHostCommand(cmd.Substring(3), done, vs.Engine);
                    while (c.MoveNext()) yield return null;
                    yield break;
                }
                case "lastsend":
                    done(vsLastSend ?? "none");
                    yield break;
                case "coins":
                    CoinGuard.SmokeSet(float.Parse(p[1], CultureInfo.InvariantCulture));
                    done(Coins1());
                    yield break;
                case "trainer":
                {
                    // the counter written directly, as WeMod or a memory editor would: the coin guard takes it back
                    int c0 = CoinGuard.Ledger.Catches;
                    CoinGuard.SmokeTrainer(float.Parse(p[1], CultureInfo.InvariantCulture));
                    string written = Coins1();
                    IEnumerator dl = Delay(0.5f);
                    while (dl.MoveNext()) yield return null;
                    done(written + "->" + Coins1() + "|catches " + c0 + "->" + CoinGuard.Ledger.Catches + "|taken " + CoinGuard.Ledger.TakenBack.ToString("0.#", CultureInfo.InvariantCulture)
                        + "|toast " + (plugin.Toasts.LastToast ?? "").Replace('|', '/'));
                    yield break;
                }
                case "guard":
                    done("catches=" + CoinGuard.Ledger.Catches + ";rival=" + vs.RivalCoinCatches + ";ledger=" + CoinGuard.Ledger.Expected.ToString("0.#", CultureInfo.InvariantCulture)
                        + ";started=" + CoinGuard.Ledger.Started + ";active=" + CoinGuard.Active + ";log=" + string.Join(" / ", vs.AttackLog.ToArray()).Replace(';', ','));
                    yield break;
                case "play":
                {
                    var card = (DirectorCard)Enum.Parse(typeof(DirectorCard), p[1]);
                    var trig = (DirectorTrigger)Enum.Parse(typeof(DirectorTrigger), p[2]);
                    string c0 = Coins1();
                    int answers = deck.ResultsOk + deck.ResultsRefused, local = deck.LocalRefusals;
                    bool sent = deck.SendRaw(card, trig, p.Length > 3 ? p[3] : null);
                    vsLastSend = card + "|" + c0 + "->" + Coins1() + "|held " + vs.CoinsHeld; // the counter right after SEND (review M8 L-2)
                    if (!sent)
                    {
                        done((deck.LocalRefusals > local ? "local|" : "notsent|") + deck.Board.LastAnswer);
                        yield break;
                    }
                    bool got = false;
                    IEnumerator w = Wait(() => deck.ResultsOk + deck.ResultsRefused > answers, 12f, x => got = x);
                    while (w.MoveNext()) yield return null;
                    yield return null;
                    DirectorResultMsg res = deck.LastResult;
                    done(got && res != null ? res.Outcome + "|" + res.Reason + "|" + res.Paid + "|" + res.Detail + "|" + c0 + "->" + Coins1() : "noanswer");
                    yield break;
                }
                case "board":
                {
                    var card = (DirectorCard)Enum.Parse(typeof(DirectorCard), p[1]);
                    done(deck.Board.StatusOf(card).Reason + "|" + deck.Board.StatusText(card));
                    yield break;
                }
                case "f5":
                {
                    win.InjectKey(plugin.Cfg.VersusDeckKey.Value);
                    IEnumerator dl = Delay(0.5f);
                    while (dl.MoveNext()) yield return null;
                    done(win.Open.ToString());
                    yield break;
                }
                case "click":
                {
                    Vector2 at = p[1] == "row" ? win.RowScreenPoint((DirectorCard)Enum.Parse(typeof(DirectorCard), p[2])) : p[1] == "send" ? win.SendScreenPoint() : win.CancelScreenPoint(0);
                    string name = p[1] == "row" ? "VsCard_" + p[2] : p[1] == "send" ? "VsSend" : "VsCancelTrap0";
                    if (p[1] != "send")
                    {
                        bool ok = Click(at, name);
                        IEnumerator dl = Delay(0.4f);
                        while (dl.MoveNext()) yield return null;
                        done(ok.ToString());
                        yield break;
                    }
                    string c0 = Coins1();
                    int answers = deck.ResultsOk + deck.ResultsRefused;
                    bool clicked = Click(at, name);
                    bool got = false;
                    IEnumerator w = Wait(() => deck.ResultsOk + deck.ResultsRefused > answers, 12f, x => got = x);
                    while (w.MoveNext()) yield return null;
                    yield return null;
                    DirectorResultMsg res = deck.LastResult;
                    done(!clicked ? "noclick" : got && res != null ? res.Outcome + "|" + res.Reason + "|" + res.Paid + "|" + c0 + "->" + Coins1() : "noanswer");
                    yield break;
                }
                case "vf":
                {
                    double left;
                    bool tr = CheatActions.TraceLeft(out left);
                    DirectorEngine e = vs.Engine;
                    done("fired=" + e.Fired + ";plays=" + e.Plays + ";refused=" + e.Refused + ";signs=" + (VersusSigns.Sounds + VersusSigns.Flickers) + ";lastsign=" + VersusSigns.Last
                        + ";cuetoasts=" + CueToasts() + ";power=" + EnvironmentManager.PowerState + ";hacked=" + StateManager.BeingHacked + ";trace=" + (tr ? left : 0).ToString("0.0", CultureInfo.InvariantCulture)
                        + ";ping=" + (plugin.Toasts.LastPing ?? "").Replace(';', ',') + ";mutex=" + EnemyManager.State
                        + ";tipoff=" + PoliceTipOff.Active + ";tipchance=" + PoliceTipOff.Preview());
                    yield break;
                }
                case "af":
                {
                    string log = string.Join(" / ", vs.AttackLog.ToArray()).Replace(';', ',');
                    done("coins=" + Coins1() + ";back=" + vs.CoinsBack.ToString("0", CultureInfo.InvariantCulture) + ";ownfired=" + vs.Engine.Fired + ";log=" + log
                        + ";last=" + (vs.AttackLog.Count > 0 ? vs.AttackLog[vs.AttackLog.Count - 1].Replace(';', ',') : ""));
                    yield break;
                }
                case "waitmutex":
                {
                    var want = (ENEMY_STATE)Enum.Parse(typeof(ENEMY_STATE), p[1]);
                    bool ok = false;
                    IEnumerator w = Wait(() => EnemyManager.State == want, float.Parse(p[2], CultureInfo.InvariantCulture), x => ok = x);
                    while (w.MoveNext()) yield return null;
                    done(ok.ToString());
                    yield break;
                }
                case "scanner":
                    InventoryDict()[HARDWARE_PRODUCTS.POLICE_SCANNER] = 1; // what picking the delivery up would do
                    done("scanner " + InventoryManager.GetProductCount(HARDWARE_PRODUCTS.POLICE_SCANNER));
                    yield break;
                case "gamehitman":
                {
                    string detail;
                    bool ok = CheatActions.Run(Core.Cheats.CheatId.Hitman, 0, out detail);
                    bool came = false;
                    IEnumerator w = Wait(() => EnemyManager.State == ENEMY_STATE.HITMAN, 8f, x => came = x);
                    while (w.MoveNext()) yield return null;
                    done(ok + "," + came + "," + detail);
                    yield break;
                }
                case "shot":
                {
                    IEnumerator shot = Screenshot(0, 0, p[1]);
                    while (shot.MoveNext()) yield return null;
                    done(p[1]);
                    yield break;
                }
                case "vl":
                    done(VsLinkFacts());
                    yield break;
                case "dollcame":
                {
                    IEnumerator dc = VsDollCame(float.Parse(p[1], CultureInfo.InvariantCulture), done);
                    while (dc.MoveNext()) yield return null;
                    yield break;
                }
                case "dollrelease":
                    VsDollRelease();
                    done("released");
                    yield break;
                case "endcard":
                {
                    VersusSummary sum = vs.Result;
                    done(sum != null ? vs.Hud.EndVisible + "|" + sum.Host.AttacksSent + "," + sum.Guest.AttacksSent + "|" + sum.Host.CoinsSpent + "," + sum.Guest.CoinsSpent + "|" + (vs.Hud.EndText ?? "").Replace('\n', '/').Replace(';', ',') : "none");
                    yield break;
                }
                default:
                    report.Add("versus_command_known", false, cmd);
                    done("unknown");
                    yield break;
            }
        }

        /// <summary>Cue toasts that name nothing must not exist in mode D: the sign is in the world, never a text.</summary>
        int CueToasts()
        {
            int n = 0;
            foreach (string l in plugin.Versus.Engine.Lines) if (l.IndexOf("You feel watched", StringComparison.Ordinal) >= 0) n++;
            return n + (plugin.Toasts.LastToast == "You feel watched..." ? 1 : 0);
        }
    }
}
