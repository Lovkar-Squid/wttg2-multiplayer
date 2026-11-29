using System;
using System.IO;
using WTTG2MP.Core.Rules;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>How a victim sequence on the guard's machine ended.</summary>
    public enum VictimResult : byte
    {
        Survived = 1,
        Died = 2,
        /// <summary>The sequence could not start or never finished (the host releases the threat).</summary>
        Failed = 3,
    }

    /// <summary>Something the guard did that the host's threats react to (the guest's own schedulers are switched off).</summary>
    public enum GuardEventKind : byte
    {
        /// <summary>The guard arrived at the dead drop (the game's <c>PlayerSpawnedToDeadDrop</c>): the breather may roll.</summary>
        EnteredDeadDrop = 1,
        /// <summary>The guard left the dead drop for the lobby (<c>PlayerLeftDeadDrop</c>).</summary>
        LeftDeadDrop = 2,
    }

    /// <summary>
    /// Host -> guest (mode A, protocol 1.8): a threat targets the guard; its sequence runs on the guard's machine (decisions D2,
    /// plan M6). Cult: <see cref="Index"/> is the spawn definition in the game's normal (or dark) spawn list. Hitman: caught in
    /// the apartment, or an ambush (<see cref="Door"/>, <see cref="Jump"/> = the game's jump class). Breather: the roll at the
    /// dead drop was won for the guard.
    /// </summary>
    public sealed class VictimStartMsg : IMessage
    {
        public const int MaxText = 48;

        public ushort Seq;
        public CoopThreat Threat;
        public bool Dark;
        public short Index = -1;
        public string Door = "";
        public string Jump = "";

        public MsgType Type { get { return MsgType.VictimStart; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Seq);
            w.Write((byte)Threat);
            w.Write(Dark);
            w.Write(Index);
            w.Write(Cut(Door, MaxText));
            w.Write(Cut(Jump, MaxText));
        }

        public void Read(BinaryReader r)
        {
            Seq = r.ReadUInt16();
            byte t = r.ReadByte();
            if (!Enum.IsDefined(typeof(CoopThreat), t)) throw new IOException("unknown co-op threat " + t);
            Threat = (CoopThreat)t;
            Dark = r.ReadBoolean();
            Index = r.ReadInt16();
            Door = Cut(r.ReadString(), MaxText);
            Jump = Cut(r.ReadString(), MaxText);
        }

        internal static string Cut(string s, int max)
        {
            if (s == null) return "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        public override string ToString()
        {
            return "#" + Seq + " " + Threat + (Index >= 0 ? " " + (Dark ? "dark" : "normal") + " spawn " + Index : "") + (Door.Length > 0 ? " at " + Door + " (" + Jump + ")" : "");
        }
    }

    /// <summary>Guest -> host: how the victim sequence <see cref="Seq"/> ended (<see cref="Reason"/>: the game's game-over text).</summary>
    public sealed class VictimOutcomeMsg : IMessage
    {
        public const int MaxReason = 80;

        public ushort Seq;
        public VictimResult Result;
        public string Reason = "";

        public MsgType Type { get { return MsgType.VictimOutcome; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Seq);
            w.Write((byte)Result);
            w.Write(VictimStartMsg.Cut(Reason, MaxReason));
        }

        public void Read(BinaryReader r)
        {
            Seq = r.ReadUInt16();
            byte v = r.ReadByte();
            if (!Enum.IsDefined(typeof(VictimResult), v)) throw new IOException("unknown victim result " + v);
            Result = (VictimResult)v;
            Reason = VictimStartMsg.Cut(r.ReadString(), MaxReason);
        }
    }

    /// <summary>
    /// Guest -> host: the guard's life (guard down, respawning) and whether the guard looks out of a hiding spot (the hitman's
    /// search counts it). Sent on change and once a second while down.
    /// </summary>
    public sealed class GuardStatusMsg : IMessage
    {
        public GuardStatus Status;
        public float SecondsLeft;
        public bool Peeking;
        public ushort Deaths;

        public MsgType Type { get { return MsgType.GuardStatus; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Status);
            w.Write(SecondsLeft);
            w.Write(Peeking);
            w.Write(Deaths);
        }

        public void Read(BinaryReader r)
        {
            byte s = r.ReadByte();
            if (!Enum.IsDefined(typeof(GuardStatus), s)) throw new IOException("unknown guard status " + s);
            Status = (GuardStatus)s;
            float left = r.ReadSingle();
            SecondsLeft = float.IsNaN(left) || float.IsInfinity(left) ? 0f : Math.Max(0f, Math.Min(left, CoopSettings.MaxDown));
            Peeking = r.ReadBoolean();
            Deaths = r.ReadUInt16();
        }
    }

    /// <summary>Guest -> host: the guard arrived at or left the dead drop.</summary>
    public sealed class GuardEventMsg : IMessage
    {
        public GuardEventKind Event;

        public MsgType Type { get { return MsgType.GuardEvent; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Event);
        }

        public void Read(BinaryReader r)
        {
            byte e = r.ReadByte();
            if (!Enum.IsDefined(typeof(GuardEventKind), e)) throw new IOException("unknown guard event " + e);
            Event = (GuardEventKind)e;
        }
    }

    /// <summary>
    /// Host -> guest: the host's co-op settings, whether the hitman searches the apartment now (the guard's warning) and the guard
    /// status as the host has it. After every Ready and on change.
    /// </summary>
    public sealed class CoopStateMsg : IMessage
    {
        public CoopSettings Settings = new CoopSettings();
        public bool Hunt;
        public GuardStatus HostSees;
        /// <summary>
        /// The room the hitman searches while <see cref="Hunt"/> (the hacker's, owner answers 12 Oct 2026). Appended in 0.12.1 (protocol
        /// 1.8 unchanged: an older peer ignores it); Unknown from a 0.12.0 host.
        /// </summary>
        public GuardPlace HuntRoom;

        public MsgType Type { get { return MsgType.CoopState; } }

        public void Write(BinaryWriter w)
        {
            Settings.Write(w);
            w.Write(Hunt);
            w.Write((byte)HostSees);
            w.Write((byte)HuntRoom);
        }

        public void Read(BinaryReader r)
        {
            Settings = CoopSettings.Read(r);
            Hunt = r.ReadBoolean();
            byte s = r.ReadByte();
            if (!Enum.IsDefined(typeof(GuardStatus), s)) throw new IOException("unknown guard status " + s);
            HostSees = (GuardStatus)s;
            HuntRoom = GuardPlace.Unknown;
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a 0.12.0 host
            byte p = r.ReadByte();
            if (!Enum.IsDefined(typeof(GuardPlace), p)) throw new IOException("unknown hunt room " + p);
            HuntRoom = (GuardPlace)p;
        }
    }
}
