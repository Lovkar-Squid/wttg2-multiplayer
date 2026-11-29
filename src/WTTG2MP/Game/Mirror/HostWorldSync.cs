using System;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// Host side of the mirror: once the guest's world is live (Ready), reads the host's shared world every frame and
    /// sends a FullSnapshot first, then only what changed (decision R12: state is read and diffed, not collected from
    /// patched setters, so every caller of every setter is covered).
    /// </summary>
    internal sealed class HostWorldSync
    {
        const float RescanAfter = 5f;

        readonly WorldObjects objects = new WorldObjects();
        readonly WorldSyncSender sender = new WorldSyncSender();
        readonly MirrorObservation obs = new MirrorObservation();
        readonly AvatarStateMsg snapshotAvatar = new AvatarStateMsg();
        bool wasLive;
        bool readyInThisWorld;
        float liveSince;
        bool rescanned;
        int breakerSeen;

        public WorldObjects Objects { get { return objects; } }
        public WorldSyncSender Sender { get { return sender; } }
        /// <summary>The host world as read in the last frame (for the overlay and the smoke runner).</summary>
        public WorldState Current { get { return obs.Actual; } }
        /// <summary>The host world with its busy doors and switches as read in the last frame (operator requests).</summary>
        public MirrorObservation Observation { get { return obs; } }
        /// <summary>The world was read this frame (live host).</summary>
        public bool HasWorld { get { return wasLive; } }
        public bool Sending { get; private set; }

        /// <summary>The guest reported Ready (its world is live, also after a resume): send a full snapshot.</summary>
        public void OnGuestReady()
        {
            readyInThisWorld = true;
            sender.RequestSnapshot();
        }

        public void Update(MpSession s)
        {
            Sending = false;
            // the read half runs in every own world of a session (mode D: both sides), the send half only for a mirroring guest (R123)
            if (GameBridge.Phase != GamePhase.Live || !s.Active || !s.OwnsWorld)
            {
                if (wasLive)
                {
                    wasLive = false;
                    readyInThisWorld = false; // a new world needs a new Ready from the guest
                    objects.Clear();
                    sender.Reset();
                }
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                liveSince = Time.realtimeSinceStartup;
                rescanned = false;
                breakerSeen = PowerPatches.BreakerFlips;
                objects.Scan();
                MpLog.Info("world objects: " + objects.Doors.Count + " doors, " + objects.Lights.Count + " light switches");
            }
            else if (!rescanned && Time.realtimeSinceStartup - liveSince > RescanAfter)
            {
                rescanned = true; // late additive loads: one more look
                int before = objects.Doors.Count + objects.Lights.Count;
                objects.Scan();
                if (objects.Doors.Count + objects.Lights.Count != before)
                    MpLog.Info("world objects after rescan: " + objects.Doors.Count + " doors, " + objects.Lights.Count + " light switches");
            }

            objects.Read(obs);
            obs.Actual.ThreatsActivated |= GameBridge.ThreatsActivatedInWorld;
            bool breaker = PowerPatches.BreakerFlips != breakerSeen;
            breakerSeen = PowerPatches.BreakerFlips;
            if (!s.SendsWorld || !s.Host.HasGuest || !s.Host.GuestReady || !readyInThisWorld) return;

            Sending = true;
            bool snapshot = sender.NeedsSnapshot;
            int n = sender.Update(obs.Actual, breaker, m => s.Host.Send(m), DecorateSnapshot);
            if (snapshot && !sender.NeedsSnapshot)
                MpLog.Info("sent world snapshot: " + obs.Actual.Summary());
            else if (n > 0 && breaker)
                MpLog.Info("power back on by the breaker");
        }

        void DecorateSnapshot(FullSnapshotMsg snap)
        {
            if (!GameBridge.TrySampleAvatar(snapshotAvatar)) return;
            snapshotAvatar.Time = MpSession.Now;
            snap.HasAvatar = true;
            snap.Avatar = snapshotAvatar;
        }
    }
}
