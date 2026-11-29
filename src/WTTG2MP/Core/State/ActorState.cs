using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.State
{
    /// <summary>One animator layer: the state it is in (or going to) and how far it is (normalized time).</summary>
    public struct AnimLayer
    {
        public int Hash;
        public float Time;
    }

    /// <summary>A child transform of an actor that moves on its own (local pose), e.g. the doll maker's manikin.</summary>
    public struct SubPose
    {
        public Vec3 Pos;
        public Quat Rot;
    }

    /// <summary>
    /// How an enemy actor looks in the host's world (plan M4): which of its renderers and lights are on, where it is,
    /// which animator states it plays and its animator parameters. The guest copies this onto the same actor of its
    /// own world instead of running the threat's logic, so no kill or scheduler can start on the guest, and a snapshot
    /// of these states puts every actor where the host has it after a resume.
    /// </summary>
    public sealed class ActorState
    {
        public const int MaxIdLength = 160;
        public const int MaxParts = 64;
        public const int MaxLayers = 8;
        public const int MaxParams = 32;
        public const int MaxSubs = 4;

        public string Id = "";
        /// <summary>The guest moves its actor to <see cref="Pos"/>/<see cref="Rot"/> (false: only parts and animator).</summary>
        public bool Driven = true;
        /// <summary>The pose is relative to the parent (a door leaf) instead of world space.</summary>
        public bool Local;
        /// <summary>Bit i = renderer or light i of the actor is on.</summary>
        public ulong Parts;
        public byte PartCount;
        /// <summary>Actor-specific switches (bit 0: the hitman's footstep sounds).</summary>
        public byte Flags;
        public Vec3 Pos;
        public Quat Rot = Quat.Identity;
        public float AnimSpeed = 1f;
        public readonly List<AnimLayer> Layers = new List<AnimLayer>();
        /// <summary>The animator's float, int and bool parameters in controller order (triggers are not state).</summary>
        public readonly List<float> Params = new List<float>();
        public readonly List<SubPose> Subs = new List<SubPose>();

        public bool Visible { get { return Parts != 0; } }

        public void CopyFrom(ActorState o)
        {
            Id = o.Id;
            Driven = o.Driven;
            Local = o.Local;
            Parts = o.Parts;
            PartCount = o.PartCount;
            Flags = o.Flags;
            Pos = o.Pos;
            Rot = o.Rot;
            AnimSpeed = o.AnimSpeed;
            Layers.Clear();
            Layers.AddRange(o.Layers);
            Params.Clear();
            Params.AddRange(o.Params);
            Subs.Clear();
            Subs.AddRange(o.Subs);
        }

        public ActorState Clone()
        {
            var c = new ActorState();
            c.CopyFrom(this);
            return c;
        }

        /// <summary>
        /// Changes the guest must see at once: something appeared or vanished, an animator went to another state, a
        /// switch flipped. These are sent in the frame they happen.
        /// </summary>
        public static bool EventChange(ActorState a, ActorState b)
        {
            if (a.Parts != b.Parts || a.PartCount != b.PartCount || a.Flags != b.Flags || a.Driven != b.Driven || a.Local != b.Local) return true;
            if (Math.Abs(a.AnimSpeed - b.AnimSpeed) > 0.01f) return true;
            if (a.Layers.Count != b.Layers.Count || a.Params.Count != b.Params.Count || a.Subs.Count != b.Subs.Count) return true;
            for (int i = 0; i < a.Layers.Count; i++) if (a.Layers[i].Hash != b.Layers[i].Hash) return true;
            return false;
        }

        /// <summary>Continuous changes (movement, blend parameters): sent at most every sender interval.</summary>
        public static bool MotionChange(ActorState a, ActorState b)
        {
            if (Vec3.Distance(a.Pos, b.Pos) > 0.005f || Quat.Angle(a.Rot, b.Rot) > 0.5f) return true;
            for (int i = 0; i < a.Params.Count && i < b.Params.Count; i++) if (Math.Abs(a.Params[i] - b.Params[i]) > 0.02f) return true;
            for (int i = 0; i < a.Subs.Count && i < b.Subs.Count; i++)
                if (Vec3.Distance(a.Subs[i].Pos, b.Subs[i].Pos) > 0.002f || Quat.Angle(a.Subs[i].Rot, b.Subs[i].Rot) > 0.5f) return true;
            return false;
        }

        public void Write(BinaryWriter w)
        {
            string id = Id ?? "";
            if (id.Length > MaxIdLength) throw new InvalidOperationException("actor id too long");
            if (Layers.Count > MaxLayers || Params.Count > MaxParams || Subs.Count > MaxSubs || PartCount > MaxParts)
                throw new InvalidOperationException("actor state too large: " + id);
            w.Write(id);
            byte bits = (byte)((Driven ? 1 : 0) | (Local ? 2 : 0));
            w.Write(bits);
            w.Write(Parts);
            w.Write(PartCount);
            w.Write(Flags);
            Codec.WriteVec3(w, Pos);
            w.Write(Rot.X);
            w.Write(Rot.Y);
            w.Write(Rot.Z);
            w.Write(Rot.W);
            w.Write(AnimSpeed);
            w.Write((byte)Layers.Count);
            foreach (AnimLayer l in Layers)
            {
                w.Write(l.Hash);
                w.Write(l.Time);
            }
            w.Write((byte)Params.Count);
            foreach (float p in Params) w.Write(p);
            w.Write((byte)Subs.Count);
            foreach (SubPose s in Subs)
            {
                Codec.WriteVec3(w, s.Pos);
                w.Write(s.Rot.X);
                w.Write(s.Rot.Y);
                w.Write(s.Rot.Z);
                w.Write(s.Rot.W);
            }
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadString();
            if (Id.Length > MaxIdLength) throw new IOException("actor id too long");
            byte bits = r.ReadByte();
            Driven = (bits & 1) != 0;
            Local = (bits & 2) != 0;
            Parts = r.ReadUInt64();
            PartCount = r.ReadByte();
            if (PartCount > MaxParts) throw new IOException("too many actor parts: " + PartCount);
            Flags = r.ReadByte();
            Pos = Codec.ReadVec3(r);
            Rot = ReadQuat(r);
            AnimSpeed = ReadFinite(r);
            if (AnimSpeed < 0f) AnimSpeed = 0f;
            else if (AnimSpeed > MaxAnimSpeed) AnimSpeed = MaxAnimSpeed;
            int n = r.ReadByte();
            if (n > MaxLayers) throw new IOException("too many animator layers: " + n);
            Layers.Clear();
            for (int i = 0; i < n; i++) Layers.Add(new AnimLayer { Hash = r.ReadInt32(), Time = ReadFinite(r) });
            n = r.ReadByte();
            if (n > MaxParams) throw new IOException("too many animator parameters: " + n);
            Params.Clear();
            for (int i = 0; i < n; i++) Params.Add(ReadFinite(r));
            n = r.ReadByte();
            if (n > MaxSubs) throw new IOException("too many actor sub poses: " + n);
            Subs.Clear();
            for (int i = 0; i < n; i++)
            {
                Vec3 p = Codec.ReadVec3(r);
                if (!Finite(p)) throw new IOException("actor sub pose is not a number: " + Id);
                Subs.Add(new SubPose { Pos = p, Rot = ReadQuat(r) });
            }
            if (!Finite(Pos)) throw new IOException("actor pose is not a number: " + Id);
        }

        /// <summary>The guest's animator speed is clamped to 0..this.</summary>
        public const float MaxAnimSpeed = 8f;

        /// <summary>A non-finite quaternion or one far from unit length (Unity cannot build a matrix from it) is an error.</summary>
        static Quat ReadQuat(BinaryReader r)
        {
            float x = ReadFinite(r), y = ReadFinite(r), z = ReadFinite(r), w = ReadFinite(r);
            if (x * x + y * y + z * z + w * w < 0.25f) throw new IOException("actor rotation is not a rotation");
            return new Quat(x, y, z, w);
        }

        static float ReadFinite(BinaryReader r)
        {
            float f = r.ReadSingle();
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new IOException("actor state number is not finite");
            return f;
        }

        static bool Finite(Vec3 v)
        {
            return !(float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z) || float.IsInfinity(v.X) || float.IsInfinity(v.Y) || float.IsInfinity(v.Z));
        }

        public override string ToString()
        {
            return Id + (Visible ? " visible" : " hidden") + " at " + Pos + (Layers.Count > 0 ? " state " + Layers[0].Hash : "");
        }
    }

    /// <summary>
    /// Host side: sends every actor in a full batch the first time and after <see cref="RequestFull"/> (guest Ready,
    /// resume), then only the actors that changed: appearing, vanishing, animator state changes and switches at once,
    /// movement at most every <see cref="MinInterval"/> seconds per actor (10 Hz). A failed send falls back to a full
    /// batch next time.
    /// </summary>
    public sealed class ActorSyncSender
    {
        public double MinInterval = 0.1;

        readonly Dictionary<string, ActorState> lastSent = new Dictionary<string, ActorState>(StringComparer.Ordinal);
        readonly Dictionary<string, double> lastAt = new Dictionary<string, double>(StringComparer.Ordinal);
        bool needFull = true;

        public int FullSent { get; private set; }
        public int StatesSent { get; private set; }
        public bool NeedsFull { get { return needFull; } }

        public void RequestFull() { needFull = true; }

        public void Reset()
        {
            lastSent.Clear();
            lastAt.Clear();
            needFull = true;
        }

        /// <summary>Sends what changed; returns the number of actor states sent (0 when nothing changed).</summary>
        public int Update(IList<ActorState> current, double now, Func<IMessage, bool> send)
        {
            var msg = new ActorsMsg { Full = needFull };
            foreach (ActorState a in current)
            {
                if (msg.Full)
                {
                    msg.Actors.Add(a.Clone());
                    continue;
                }
                ActorState last;
                if (!lastSent.TryGetValue(a.Id, out last))
                {
                    msg.Actors.Add(a.Clone());
                    continue;
                }
                if (ActorState.EventChange(last, a)) msg.Actors.Add(a.Clone());
                else if (ActorState.MotionChange(last, a) && now - lastAt[a.Id] >= MinInterval - 1e-6) msg.Actors.Add(a.Clone());
            }
            if (!msg.Full && msg.Actors.Count == 0) return 0;
            if (!send(msg))
            {
                needFull = true;
                return 0;
            }
            if (msg.Full)
            {
                lastSent.Clear();
                lastAt.Clear();
                FullSent++;
            }
            foreach (ActorState a in msg.Actors)
            {
                lastSent[a.Id] = a;
                lastAt[a.Id] = now;
            }
            needFull = false;
            StatesSent += msg.Actors.Count;
            return msg.Actors.Count;
        }
    }

    /// <summary>
    /// Guest side: the pose of one actor over time, rendered <see cref="Delay"/> seconds in the past and interpolated
    /// between the host's samples. A teleport (spawn, despawn, more than <see cref="SnapDistance"/>) snaps.
    /// </summary>
    public sealed class ActorTrack
    {
        public const float SnapDistance = 3f;
        public double Delay = 0.1;
        /// <summary>A gap longer than this means the actor stood still: the motion starts from its last pose.</summary>
        public double Gap = 0.25;

        struct Point
        {
            public double T;
            public Vec3 Pos;
            public Quat Rot;
        }

        readonly List<Point> samples = new List<Point>(4);

        public int Count { get { return samples.Count; } }

        public void Clear() { samples.Clear(); }

        public void Push(double now, Vec3 pos, Quat rot, bool snap)
        {
            if (samples.Count > 0)
            {
                Point last = samples[samples.Count - 1];
                if (snap || Vec3.Distance(last.Pos, pos) > SnapDistance) samples.Clear();
                else if (now - last.T > Gap) samples.Add(new Point { T = now - Delay, Pos = last.Pos, Rot = last.Rot });
            }
            if (samples.Count > 0 && now <= samples[samples.Count - 1].T) samples.RemoveAt(samples.Count - 1); // same frame: newest wins
            samples.Add(new Point { T = now, Pos = pos, Rot = rot });
            while (samples.Count > 4) samples.RemoveAt(0);
        }

        /// <summary>The pose to show at <paramref name="now"/>; false before the first sample.</summary>
        public bool Sample(double now, out Vec3 pos, out Quat rot)
        {
            pos = default(Vec3);
            rot = Quat.Identity;
            if (samples.Count == 0) return false;
            double t = now - Delay;
            Point first = samples[0];
            if (t <= first.T)
            {
                pos = first.Pos;
                rot = first.Rot;
                return true;
            }
            for (int i = 1; i < samples.Count; i++)
            {
                Point b = samples[i];
                if (t > b.T) continue;
                Point a = samples[i - 1];
                float f = (float)((t - a.T) / Math.Max(1e-6, b.T - a.T));
                pos = Vec3.Lerp(a.Pos, b.Pos, f);
                rot = Quat.Nlerp(a.Rot, b.Rot, f);
                return true;
            }
            Point last = samples[samples.Count - 1];
            pos = last.Pos;
            rot = last.Rot;
            return true;
        }
    }

    /// <summary>Guest side: the host's actors as last reported, each with its pose track.</summary>
    public sealed class ActorMirror
    {
        public sealed class Entry
        {
            public ActorState Latest;
            public readonly ActorTrack Track = new ActorTrack();
            /// <summary>Bumped on every new state from the host.</summary>
            public int Version;
            /// <summary>The next apply puts the animator exactly into the host's states (first sight, snapshot).</summary>
            public bool Snap = true;
            /// <summary>Per layer: the host state the guest's animator was last sent to (see <see cref="AnimSync"/>).</summary>
            public readonly List<int> AppliedHash = new List<int>();
        }

        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public int FullReceived { get; private set; }
        public int StatesReceived { get; private set; }
        public bool HasFull { get { return FullReceived > 0; } }
        public Dictionary<string, Entry> Entries { get { return entries; } }

        public Entry Get(string id)
        {
            Entry e;
            return entries.TryGetValue(id, out e) ? e : null;
        }

        public void Handle(ActorsMsg msg, double now)
        {
            if (msg == null) return;
            if (msg.Full)
            {
                FullReceived++;
                var keep = new HashSet<string>(StringComparer.Ordinal);
                foreach (ActorState a in msg.Actors) keep.Add(a.Id);
                var gone = new List<string>();
                foreach (string id in entries.Keys) if (!keep.Contains(id)) gone.Add(id);
                foreach (string id in gone) entries.Remove(id);
            }
            foreach (ActorState a in msg.Actors)
            {
                StatesReceived++;
                Entry e;
                bool fresh = !entries.TryGetValue(a.Id, out e);
                if (fresh)
                {
                    e = new Entry();
                    entries[a.Id] = e;
                }
                bool appeared = e.Latest != null && !e.Latest.Visible && a.Visible;
                bool snap = msg.Full || fresh || appeared || (e.Latest != null && e.Latest.Local != a.Local);
                e.Track.Push(now, a.Pos, a.Rot, snap);
                e.Latest = a;
                e.Version++;
                if (msg.Full || fresh) e.Snap = true;
            }
        }

        public void Reset()
        {
            entries.Clear();
            FullReceived = 0;
        }
    }

    public enum AnimAction : byte
    {
        Keep = 0,
        /// <summary>Blend into the host's state (a normal state change).</summary>
        CrossFade = 1,
        /// <summary>Jump straight into the host's state at its time (first sight, after a resume).</summary>
        Play = 2,
    }

    /// <summary>
    /// When the guest's animator layer follows the host's. Only new information from the host moves it: a state the
    /// guest reaches on its own (exit-time transitions) is not pulled back to the host's older report, which would
    /// make every automatic transition stutter.
    /// </summary>
    public static class AnimSync
    {
        public static AnimAction Decide(int hostHash, int appliedHash, int guestHash, int guestNextHash, bool snap)
        {
            if (hostHash == 0) return AnimAction.Keep;
            if (snap) return AnimAction.Play;
            if (hostHash == appliedHash) return AnimAction.Keep;
            if (guestHash == hostHash || guestNextHash == hostHash) return AnimAction.Keep;
            return AnimAction.CrossFade;
        }
    }
}
