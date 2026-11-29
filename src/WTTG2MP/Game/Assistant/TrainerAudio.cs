using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using WTTG2MP.Core.Assistant;

namespace WTTG2MP.Game.Assistant
{
    /// <summary>
    /// Plays the Lucas trainer's sounds: the game's own clips, found at runtime in its sound table (<c>SoundLookUp</c>) by the names
    /// the quiz uses and played on an audio source of ours. Nothing is copied, saved or shipped; the game's own audio hubs and
    /// mixers are not touched, so no game state changes (no hub muffling, no BlueWhisper echo).
    /// </summary>
    internal sealed class TrainerAudio
    {
        const float MinVolume = 0.3f, MaxVolume = 0.7f;

        GameObject go;
        AudioSource source;

        /// <summary>The names of the sound table's entries that hold a clip right now (empty before a world is staged).</summary>
        public static List<string> Available()
        {
            var names = new List<string>();
            try
            {
                if (LookUp.SoundLookUp == null) return names;
                var all = new List<string>(LucasTrainer.DecoyIds) { LucasTrainer.LockPickId };
                foreach (string id in all)
                    if (Clip(id) != null) names.Add(id);
            }
            catch (Exception)
            {
                names.Clear();
            }
            return names;
        }

        static AudioFileDefinition Definition(string id)
        {
            SoundLookUp table = LookUp.SoundLookUp;
            if (table == null) return null;
            FieldInfo f = typeof(SoundLookUp).GetField(id, BindingFlags.Public | BindingFlags.Instance);
            return f != null ? f.GetValue(table) as AudioFileDefinition : null;
        }

        static AudioClip Clip(string id)
        {
            AudioFileDefinition d = Definition(id);
            return d != null ? d.AudioClip : null;
        }

        public bool Playing { get { return source != null && source.isPlaying; } }

        /// <summary>The name of the sound last started ("" none; the smoke reads it).</summary>
        public string LastPlayed { get; private set; }

        /// <summary>Plays the sound once (a sound still playing is cut off). False when the game has no clip for it.</summary>
        public bool Play(string id)
        {
            AudioFileDefinition d = Definition(id);
            AudioClip clip = d != null ? d.AudioClip : null;
            if (clip == null) return false;
            if (source == null)
            {
                go = new GameObject("WTTG2MP_LucasTrainer");
                UnityEngine.Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.loop = false;
            }
            source.Stop();
            source.clip = clip;
            source.volume = Mathf.Clamp(d.Volume > 0f ? d.Volume : 1f, MinVolume, MaxVolume);
            source.Play();
            LastPlayed = id;
            return true;
        }

        public void Stop()
        {
            if (source != null && source.isPlaying) source.Stop();
        }
    }
}
