using System;
using HarmonyLib;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror.Threats
{
    /// <summary>
    /// Guest side: sounds the host's threat logic plays outside of any animation (so the actor mirror cannot carry them)
    /// are played in the guest's world when the matching threat event arrives: the door knob while the hitman picks the
    /// lock, the doll maker's music while he stands at the door, the breather's breathing at the dead drop door. Only new
    /// events play a cue, not a snapshot after a resume.
    /// </summary>
    internal static class ThreatCues
    {
        static readonly AccessTools.FieldRef<DollMakerManager, AudioFileDefinition> DollMakerMusic =
            AccessTools.FieldRefAccess<DollMakerManager, AudioFileDefinition>("dollMakerMusic");
        static readonly AccessTools.FieldRef<BreatherBehaviour, AudioHubObject> BreatherVoice =
            AccessTools.FieldRefAccess<BreatherBehaviour, AudioHubObject>("voiceAudioHub");
        static readonly AccessTools.FieldRef<BreatherBehaviour, AudioFileDefinition> Breathing =
            AccessTools.FieldRefAccess<BreatherBehaviour, AudioFileDefinition>("breathing");

        public static int Played { get; private set; }
        public static string Last { get; private set; }

        public static void Play(ThreatKind kind, ThreatPhase phase, ThreatStep step)
        {
            try
            {
                Replay.Begin();
                string cue = Do(kind, phase, step);
                if (cue == null) return;
                Played++;
                Last = cue;
                MpLog.Info("threat cue: " + cue);
            }
            catch (Exception e)
            {
                MpLog.Warn("threat cue for " + kind + " " + phase + " " + step + " failed: " + e.Message);
            }
            finally
            {
                Replay.End();
            }
        }

        static string Do(ThreatKind kind, ThreatPhase phase, ThreatStep step)
        {
            if (kind == ThreatKind.Hitman && step == ThreatStep.HitmanLockPick)
            {
                DoorTrigger d = LookUp.Doors != null ? LookUp.Doors.MainDoor : null;
                if (d == null || d.AudioHub == null || LookUp.SoundLookUp == null) return null;
                d.AudioHub.PlaySound(LookUp.SoundLookUp.DoorKnobSFX);
                return "door knob";
            }
            if (kind == ThreatKind.DollMaker)
            {
                DollMakerManager m = EnemyManager.DollMakerManager;
                AudioFileDefinition music = m != null ? DollMakerMusic(m) : null;
                if (music == null || GameManager.AudioSlinger == null) return null;
                if (phase == ThreatPhase.Start)
                {
                    GameManager.AudioSlinger.PlaySound(music);
                    return "doll maker music";
                }
                if (phase == ThreatPhase.End || step == ThreatStep.DollMakerPowerTrip)
                {
                    GameManager.AudioSlinger.KillSound(music);
                    return "doll maker music off";
                }
                return null;
            }
            if (kind == ThreatKind.Breather)
            {
                BreatherBehaviour b = BreatherBehaviour.Ins;
                AudioHubObject hub = b != null ? BreatherVoice(b) : null;
                AudioFileDefinition breath = b != null ? Breathing(b) : null;
                if (hub == null || breath == null) return null;
                if (step == ThreatStep.BreatherAtDoor)
                {
                    hub.PlaySound(breath);
                    return "breathing";
                }
                if (step == ThreatStep.BreatherWalksAway || phase == ThreatPhase.End)
                {
                    hub.KillSound(breath.AudioClip);
                    return "breathing off";
                }
            }
            return null;
        }
    }
}
