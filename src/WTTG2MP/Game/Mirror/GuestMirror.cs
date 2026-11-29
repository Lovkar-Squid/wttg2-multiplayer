using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// Guest side of the mirror: keeps the host's world as reported (WorldMirror) and, every frame while the local
    /// world is live, performs the planned game calls (MirrorPlanner) with the replay guard set. Every action runs in
    /// its own try/catch and errors are counted per action kind (plan M2 risk: "guest error log").
    /// </summary>
    internal sealed class GuestMirror
    {
        const float RescanInterval = 2f;
        const float DropMissingAfter = 10f;

        readonly WorldMirror mirror = new WorldMirror();
        readonly WorldObjects objects = new WorldObjects();
        readonly MirrorObservation obs = new MirrorObservation();
        readonly List<MirrorAction> actions = new List<MirrorAction>();
        readonly List<string> missing = new List<string>();
        readonly Dictionary<string, float> missingSince = new Dictionary<string, float>(StringComparer.Ordinal);
        readonly Dictionary<string, int> errors = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Queue<string> recent = new Queue<string>();
        bool wasLive;
        float lastScan;
        int enforcedEnemy = -1;

        public WorldMirror Mirror { get { return mirror; } }
        public WorldObjects Objects { get { return objects; } }
        /// <summary>The guest world as read in the last frame (before that frame's actions).</summary>
        public WorldState Actual { get { return obs.Actual; } }
        public int ActionsDone { get; private set; }
        public int ActionErrors { get; private set; }
        public Dictionary<string, int> ErrorsByAction { get { return errors; } }
        /// <summary>Times something on the guest changed the enemy mutex and the mirror set it back.</summary>
        public int EnemyCorrections { get; private set; }
        public int DroppedKeys { get; private set; }
        /// <summary>Quiet power-ons performed so lights could be switched during a blackout (MirrorPlanner).</summary>
        public int QuietPowerCycles { get; private set; }
        public IEnumerable<string> RecentActions { get { return recent; } }
        /// <summary>
        /// The local world was entered as a guest: it stays a mirror world (no own threats) until the title screen
        /// loads, also if the session ends meanwhile.
        /// </summary>
        public bool MirrorWorld { get; private set; }

        /// <summary>Takes a host message; true when it was a world message.</summary>
        public bool Handle(IMessage msg)
        {
            bool world = mirror.Handle(msg);
            if (world && msg.Type == MsgType.FullSnapshot)
                MpLog.Info("world snapshot received: " + mirror.Target.Summary() + " (" + mirror.Pending.Count + " parts to apply)");
            return world;
        }

        /// <summary>A different host or a new session: forget the old world.</summary>
        public void Reset()
        {
            mirror.Reset();
            missingSince.Clear();
            enforcedEnemy = -1;
        }

        public void Update(bool guestSession)
        {
            GamePhase phase = GameBridge.Phase;
            if (phase == GamePhase.Title && !GameBridge.StartRequested) MirrorWorld = false;
            // From the moment the guest starts (or loads) a world, not only once it is live: a session that fails while
            // the world loads must not leave an orphan world with its own threats (review M2-3, R16).
            bool entering = phase == GamePhase.Loading || phase == GamePhase.Live || (phase == GamePhase.Title && GameBridge.StartRequested);
            if (guestSession && entering && !MirrorWorld)
            {
                MirrorWorld = true;
                MpLog.Info("this world is a guest mirror: its threats, blackouts and clock follow the host only");
            }
            if (phase != GamePhase.Live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    objects.Clear();
                    Reset();
                }
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                objects.Scan();
                lastScan = Time.realtimeSinceStartup;
                MpLog.Info("world objects: " + objects.Doors.Count + " doors, " + objects.Lights.Count + " light switches");
            }
            if (!MirrorWorld || !mirror.HasSnapshot) return;

            objects.Read(obs);
            obs.Actual.ThreatsActivated = mirror.Target.ThreatsActivated; // the guest's own flag is not mirrored
            MirrorPlanner.Plan(mirror.Target, obs, mirror.Pending, mirror.LastPowerOnByBreaker, actions, missing);
            HandleMissing();

            if (actions.Count == 0) return;
            Replay.Begin();
            try
            {
                foreach (MirrorAction a in actions)
                {
                    if (a.Kind == MirrorActionKind.SetEnemyState)
                    {
                        if (enforcedEnemy == mirror.Target.EnemyState)
                        {
                            EnemyCorrections++;
                            MpLog.Warn("the enemy mutex changed on the guest (" + obs.Actual.EnemyState + "); set back to the host's " + mirror.Target.EnemyState);
                        }
                        enforcedEnemy = mirror.Target.EnemyState;
                    }
                    try
                    {
                        objects.Perform(a, mirror.Target);
                        ActionsDone++;
                        if (a.Kind == MirrorActionKind.PowerOn && a.Quiet) QuietPowerCycles++;
                        Remember(a.ToString());
                    }
                    catch (Exception e)
                    {
                        ActionErrors++;
                        string k = a.Kind.ToString();
                        int n;
                        errors.TryGetValue(k, out n);
                        errors[k] = n + 1;
                        if (n < 3) MpLog.Error("mirror action " + a + " failed: " + (e.InnerException ?? e));
                    }
                }
            }
            finally
            {
                Replay.End();
            }
        }

        void Remember(string s)
        {
            recent.Enqueue(s);
            while (recent.Count > 8) recent.Dequeue();
        }

        /// <summary>
        /// A host object the guest does not know yet: look again (late loads), and give up on it after a while so a
        /// truly absent object does not keep the guest scanning.
        /// </summary>
        void HandleMissing()
        {
            if (missing.Count == 0)
            {
                missingSince.Clear();
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (now - lastScan > RescanInterval)
            {
                lastScan = now;
                objects.Scan();
            }
            foreach (string key in missing)
            {
                float since;
                if (!missingSince.TryGetValue(key, out since))
                {
                    missingSince[key] = now;
                    continue;
                }
                if (now - since > DropMissingAfter)
                {
                    mirror.Pending.Remove(key);
                    missingSince.Remove(key);
                    DroppedKeys++;
                    MpLog.Warn("mirror: the host's " + key + " does not exist in this world; ignored");
                }
            }
        }
    }
}
