using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches.Threats
{
    /// <summary>
    /// Game-over hooks on both sides (plan M4) and the guest's guards for replayed enemy animations.
    /// Host: a game over is the hacker's death; it goes to the guest as a Kill event with the game's own text.
    /// Guest: no kill can fire in a mirror world. Its enemies only play the host's animations, but those animations fire
    /// the same animation events as on the host, and some of them hit the local camera, cut the power or end the run;
    /// the plain ones (sounds, the gun flash, footsteps) are left alone. The doll maker's talk keeps its voice only.
    /// </summary>
    internal static class ThreatGuards
    {
        static readonly AccessTools.FieldRef<DollMakerBehaviour, AudioSource> TalkSource =
            AccessTools.FieldRefAccess<DollMakerBehaviour, AudioSource>("hardVoiceSource");
        static readonly AccessTools.FieldRef<DollMakerBehaviour, AudioClip> TalkClip =
            AccessTools.FieldRefAccess<DollMakerBehaviour, AudioClip>("theTalkClip");

        /// <summary>Game-over calls this process blocked as a guest (a smoke expects 0: nothing even tried).</summary>
        public static int GuestGameOversBlocked { get; private set; }
        public static int HostKills { get; private set; }
        /// <summary>Mode A (M6): the guard's game plays the host's end of the run once (the game over or the ending).</summary>
        public static bool AllowOnce;

        // UIManager.TriggerGameOver(string) and TriggerHardGameOver(string)
        public static bool GameOverPrefix(string Reason, MethodBase __originalMethod)
        {
            if (GuestSchedulers.Active())
            {
                if (AllowOnce) return true; // the host's run ended: the guard's game shows the same end (M6)
                if (Modes.Guard.CoopGuest.TakeGameOver(Reason)) return false; // the guard's death: guard down, no fade, no scene load (M6)
                GuestGameOversBlocked++;
                GuestSchedulers.Count(__originalMethod);
                MpLog.Warn("guest: blocked a game over (" + Reason + ") in the mirror world");
                return false;
            }
            // mode D "Knocked out": a death in the race is no game over (no fade, no scene load, no save wipe); the knock-out runs instead
            if (Modes.Versus.VersusSide.TakeGameOver(Reason)) return false;
            if (OperatorFeed.HostActive())
            {
                HostKills++;
                OperatorFeed.Add(ThreatText.KillerOf(Reason), ThreatPhase.Kill, ThreatStep.None, Reason ?? "");
            }
            return true;
        }

        // UIManager.TriggerLoadEnding(): the end of the night (the cult's end jump reached the ending scene).
        public static bool LoadEndingPrefix(MethodBase __originalMethod)
        {
            if (GuestSchedulers.Active())
            {
                if (AllowOnce) return true;
                GuestGameOversBlocked++;
                GuestSchedulers.Count(__originalMethod);
                return false;
            }
            if (OperatorFeed.HostActive()) OperatorFeed.Add(ThreatKind.None, ThreatPhase.Kill, ThreatStep.None, ThreatText.Ending);
            return true;
        }

        // DollMakerBehaviour.TriggerTheTalk() (animation event): on the guest only the voice, no timers that end the
        // speech with the hacker's camera, door and state changes.
        public static bool TalkPrefix(DollMakerBehaviour __instance, MethodBase __originalMethod)
        {
            if (!GuestSchedulers.Active()) return true;
            GuestSchedulers.Count(__originalMethod);
            AudioSource src = TalkSource(__instance);
            AudioClip clip = TalkClip(__instance);
            if (src != null && clip != null)
            {
                src.clip = clip;
                src.Play();
            }
            return false;
        }
    }
}
