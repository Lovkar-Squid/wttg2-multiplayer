using System;
using System.Collections.Generic;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.State
{
    /// <summary>
    /// Host side: turns the world read every frame into a FullSnapshot (first time, after the guest reports Ready, and
    /// after any failed send) or into deltas against what was last sent.
    /// </summary>
    public sealed class WorldSyncSender
    {
        readonly List<IMessage> scratch = new List<IMessage>();
        WorldState lastSent;
        bool needSnapshot = true;

        public int SnapshotsSent { get; private set; }
        public int DeltasSent { get; private set; }
        public bool NeedsSnapshot { get { return needSnapshot || lastSent == null; } }
        /// <summary>The state the guest has been told about (null before the first snapshot).</summary>
        public WorldState LastSent { get { return lastSent; } }

        /// <summary>The next update sends a full snapshot (guest Ready, resume, new world).</summary>
        public void RequestSnapshot() { needSnapshot = true; }

        public void Reset()
        {
            lastSent = null;
            needSnapshot = true;
        }

        /// <summary>
        /// Sends what changed since the last update. <paramref name="send"/> returns false when the message could not
        /// be queued (guest gone); the sender then falls back to a full snapshot next time. <paramref name="decorate"/>
        /// may add extra data to a snapshot (the host's pose). Returns the number of messages sent.
        /// </summary>
        public int Update(WorldState current, bool powerOnByBreaker, Func<IMessage, bool> send, Action<FullSnapshotMsg> decorate)
        {
            if (current == null) throw new ArgumentNullException("current");
            scratch.Clear();
            bool snapshot = NeedsSnapshot;
            if (snapshot)
            {
                var s = new FullSnapshotMsg { World = current.Clone() };
                if (decorate != null) decorate(s);
                scratch.Add(s);
            }
            else
            {
                WorldDiff.Diff(lastSent, current, powerOnByBreaker, scratch);
            }
            for (int i = 0; i < scratch.Count; i++)
            {
                if (!send(scratch[i]))
                {
                    needSnapshot = true;
                    return i;
                }
            }
            if (lastSent == null) lastSent = current.Clone();
            else lastSent.CopyFrom(current);
            needSnapshot = false;
            if (snapshot) SnapshotsSent++;
            else DeltasSent += scratch.Count;
            return scratch.Count;
        }
    }

    /// <summary>
    /// Guest side: the host's world as last reported (<see cref="Target"/>) and the keys that still have to be applied
    /// to the local world (<see cref="Pending"/>). Only what the host changed becomes pending, so a guest's own local
    /// action stays until the host changes that object again (guest interactions become requests in M5).
    /// </summary>
    public sealed class WorldMirror
    {
        public readonly WorldState Target = new WorldState();
        public readonly HashSet<string> Pending = new HashSet<string>(StringComparer.Ordinal);

        public bool HasSnapshot { get; private set; }
        /// <summary>The last power change from the host was a breaker flip (replay with the breaker's sounds).</summary>
        public bool LastPowerOnByBreaker { get; private set; }
        public int SnapshotsReceived { get; private set; }
        public int DeltasReceived { get; private set; }

        /// <summary>Takes a world message; false for any other message.</summary>
        public bool Handle(IMessage msg)
        {
            if (msg == null) return false;
            if (msg.Type == MsgType.FullSnapshot)
            {
                Pending.Clear();
                LastPowerOnByBreaker = false;
            }
            if (!WorldDiff.Apply(Target, msg, Pending)) return false;
            if (msg.Type == MsgType.FullSnapshot)
            {
                HasSnapshot = true;
                SnapshotsReceived++;
            }
            else
            {
                DeltasReceived++;
                var p = msg as PowerChangedMsg;
                if (p != null) LastPowerOnByBreaker = p.On && p.ByBreaker;
            }
            return true;
        }

        /// <summary>Forget everything (the local world was left or reloaded; a new snapshot follows the next Ready).</summary>
        public void Reset()
        {
            Target.Reset();
            Pending.Clear();
            HasSnapshot = false;
            LastPowerOnByBreaker = false;
        }
    }
}
