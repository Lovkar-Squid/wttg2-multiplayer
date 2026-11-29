using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Game.Modes.Versus
{
    /// <summary>
    /// The subtle cue before a rival's deadly attack (owner answer Q5, 10 Nov 2026): never a text. "A quiet sound" is the game's own
    /// door-knob sound at a third of its volume on the apartment's main door (its audio hub, so the game's pause and 3D sound apply);
    /// "a flicker" dims the lit lights near the player twice for a tenth of a second (only their intensity: a blackout meanwhile
    /// still turns them off as the game does). Which sign, its lead and whether there is one at all come from Core
    /// <c>VersusCue.Plan</c> through the engine's cue planner.
    /// </summary>
    internal static class VersusSigns
    {
        const float FlickerRange = 14f;

        public static int Sounds { get; private set; }
        public static int Flickers { get; private set; }
        public static int Failed { get; private set; }
        public static string Last { get; private set; }
        /// <summary>Lights dimmed by the last flicker (smoke).</summary>
        public static int LastFlickerLights { get; private set; }

        public static void Play(string detail)
        {
            bool flicker = detail == CuePlan.Detail((byte)Core.Versus.CueSign.Flicker);
            Last = detail;
            try
            {
                if (flicker) Flicker();
                else Sound();
            }
            catch (Exception e)
            {
                Failed++;
                MpLog.Warn("versus: the sign (" + detail + ") could not play: " + e.Message);
            }
        }

        static void Sound()
        {
            DoorTrigger d = LookUp.Doors != null ? LookUp.Doors.MainDoor : null;
            if (d == null || d.AudioHub == null || LookUp.SoundLookUp == null || LookUp.SoundLookUp.DoorKnobSFX == null) throw new InvalidOperationException("no main door");
            var quiet = new AudioFileDefinition(LookUp.SoundLookUp.DoorKnobSFX);
            quiet.Volume = LookUp.SoundLookUp.DoorKnobSFX.Volume * 0.35f;
            d.AudioHub.PlaySound(quiet);
            Sounds++;
        }

        static void Flicker()
        {
            Camera cam = Camera.main;
            Vector3 at = cam != null ? cam.transform.position : Vector3.zero;
            var lights = new List<Light>();
            foreach (Light l in UnityEngine.Object.FindObjectsOfType<Light>())
                if (l != null && l.enabled && l.intensity > 0.01f && l.type != LightType.Directional && (cam == null || (l.transform.position - at).sqrMagnitude < FlickerRange * FlickerRange))
                    lights.Add(l);
            if (lights.Count == 0)
            {
                Sound(); // in the dark there is nothing to flicker: the quiet sound instead
                return;
            }
            LastFlickerLights = lights.Count;
            Flickers++;
            Plugin.Instance.StartCoroutine(Dim(lights));
        }

        static IEnumerator Dim(List<Light> lights)
        {
            var was = new float[lights.Count];
            for (int i = 0; i < lights.Count; i++) was[i] = lights[i].intensity;
            for (int k = 0; k < 2; k++)
            {
                for (int i = 0; i < lights.Count; i++) if (lights[i] != null) lights[i].intensity = was[i] * 0.25f;
                yield return new WaitForSecondsRealtime(0.1f);
                for (int i = 0; i < lights.Count; i++) if (lights[i] != null) lights[i].intensity = was[i];
                yield return new WaitForSecondsRealtime(0.12f);
            }
        }
    }
}
