using System.IO;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>A wire message: a type byte plus a body written with BinaryWriter (little endian).</summary>
    public interface IMessage
    {
        MsgType Type { get; }
        void Write(BinaryWriter w);
        void Read(BinaryReader r);
    }

    public sealed class HelloMsg : IMessage
    {
        public uint Magic = ProtocolInfo.Magic;
        public ushort ProtoMajor = ProtocolInfo.ProtoMajor;
        public ushort ProtoMinor = ProtocolInfo.ProtoMinor;
        public string ModVersion = "";
        public string GameBuildId = "";
        public string PlayerName = "";
        /// <summary>Hex SHA-256 of the password (see PasswordHash), empty when no password is given.</summary>
        public string PasswordHash = "";
        /// <summary>Empty on a first join; the token from Welcome when reconnecting.</summary>
        public string ResumeToken = "";
        public ModeId Mode;

        public MsgType Type { get { return MsgType.Hello; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Magic);
            w.Write(ProtoMajor);
            w.Write(ProtoMinor);
            w.Write(ModVersion ?? "");
            w.Write(GameBuildId ?? "");
            w.Write(PlayerName ?? "");
            w.Write(PasswordHash ?? "");
            w.Write(ResumeToken ?? "");
            w.Write((byte)Mode);
        }

        public void Read(BinaryReader r)
        {
            Magic = r.ReadUInt32();
            ProtoMajor = r.ReadUInt16();
            ProtoMinor = r.ReadUInt16();
            ModVersion = r.ReadString();
            GameBuildId = r.ReadString();
            PlayerName = r.ReadString();
            PasswordHash = r.ReadString();
            ResumeToken = r.ReadString();
            Mode = (ModeId)r.ReadByte();
        }
    }

    public sealed class WelcomeMsg : IMessage
    {
        public uint SessionId;
        public string ResumeToken = "";
        public ModeId Mode;
        public Role YourRole = Role.Guest;
        public string HostName = "";
        public string HostModVersion = "";
        public bool LeetMode;
        public GamePhase HostPhase;
        public bool Resumed;
        /// <summary>
        /// The host's "Operator + anomalies" settings (protocol 1.5, appended at the end so a 1.4 guest reads the old fields);
        /// null from an older host (= Classic).
        /// </summary>
        public AnomalySettings Anomalies;
        /// <summary>The host allows cheats in this session (protocol 1.6, after the settings block; false from an older host).</summary>
        public bool Cheats;
        /// <summary>The host's director settings (protocol 1.9, after the cheat switch; null from an older host).</summary>
        public Director.DirectorSettings Director;
        /// <summary>The host's mode D settings (protocol 1.12, after the director settings; null from an older host).</summary>
        public Versus.VersusSettings Versus;

        public MsgType Type { get { return MsgType.Welcome; } }

        public void Write(BinaryWriter w)
        {
            w.Write(SessionId);
            w.Write(ResumeToken ?? "");
            w.Write((byte)Mode);
            w.Write((byte)YourRole);
            w.Write(HostName ?? "");
            w.Write(HostModVersion ?? "");
            w.Write(LeetMode);
            w.Write((byte)HostPhase);
            w.Write(Resumed);
            (Anomalies ?? new AnomalySettings()).Write(w);
            w.Write(Cheats);
            (Director ?? new Director.DirectorSettings()).Write(w);
            (Versus ?? new Versus.VersusSettings()).Write(w);
        }

        public void Read(BinaryReader r)
        {
            SessionId = r.ReadUInt32();
            ResumeToken = r.ReadString();
            Mode = (ModeId)r.ReadByte();
            YourRole = (Role)r.ReadByte();
            HostName = r.ReadString();
            HostModVersion = r.ReadString();
            LeetMode = r.ReadBoolean();
            HostPhase = (GamePhase)r.ReadByte();
            Resumed = r.ReadBoolean();
            Anomalies = null;
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a protocol 1.4 host
            Anomalies = new AnomalySettings();
            Anomalies.Read(r);
            Cheats = false;
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a protocol 1.5 host
            Cheats = r.ReadBoolean();
            Director = null;
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a protocol 1.8 host
            Director = Core.Director.DirectorSettings.Read(r);
            Versus = null;
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a protocol 1.11 host
            Versus = Core.Versus.VersusSettings.Read(r);
        }
    }

    public sealed class RejectMsg : IMessage
    {
        public RejectReason Reason;
        public string Detail = "";

        public MsgType Type { get { return MsgType.Reject; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Reason);
            w.Write(Detail ?? "");
        }

        public void Read(BinaryReader r)
        {
            Reason = (RejectReason)r.ReadByte();
            Detail = r.ReadString();
        }
    }

    public sealed class PingMsg : IMessage
    {
        public uint Seq;
        /// <summary>Sender's clock in milliseconds; echoed back in Pong for the RTT.</summary>
        public long SentMs;

        public MsgType Type { get { return MsgType.Ping; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Seq);
            w.Write(SentMs);
        }

        public void Read(BinaryReader r)
        {
            Seq = r.ReadUInt32();
            SentMs = r.ReadInt64();
        }
    }

    public sealed class PongMsg : IMessage
    {
        public uint Seq;
        public long EchoMs;

        public MsgType Type { get { return MsgType.Pong; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Seq);
            w.Write(EchoMs);
        }

        public void Read(BinaryReader r)
        {
            Seq = r.ReadUInt32();
            EchoMs = r.ReadInt64();
        }
    }

    public sealed class ByeMsg : IMessage
    {
        public string Reason = "";

        public MsgType Type { get { return MsgType.Bye; } }

        public void Write(BinaryWriter w) { w.Write(Reason ?? ""); }

        public void Read(BinaryReader r) { Reason = r.ReadString(); }
    }

    public sealed class PhaseChangedMsg : IMessage
    {
        public GamePhase Phase;
        public bool LeetMode;
        public bool Paused;

        public MsgType Type { get { return MsgType.PhaseChanged; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Phase);
            w.Write(LeetMode);
            w.Write(Paused);
        }

        public void Read(BinaryReader r)
        {
            Phase = (GamePhase)r.ReadByte();
            LeetMode = r.ReadBoolean();
            Paused = r.ReadBoolean();
        }
    }

    /// <summary>Guest -> host: the guest's world is live (its StageManager raised TheGameIsLive).</summary>
    public sealed class ReadyMsg : IMessage
    {
        public MsgType Type { get { return MsgType.Ready; } }

        public void Write(BinaryWriter w) { }

        public void Read(BinaryReader r) { }
    }

    /// <summary>
    /// One avatar pose sample. Body = the roam controller root (capsule centre), Head = main camera world position,
    /// Yaw/Pitch = main camera world angles in degrees. States are the game's enum values as bytes.
    /// </summary>
    public sealed class AvatarStateMsg : IMessage
    {
        public uint Seq;
        /// <summary>Sender time in seconds (unscaled, monotonic) for interpolation.</summary>
        public double Time;
        public Vec3 Body;
        public Vec3 Head;
        public float Yaw;
        public float Pitch;
        public byte ControllerState;
        public byte PlayerState;
        public byte Location;
        public bool FlashlightOn;

        public MsgType Type { get { return MsgType.AvatarState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Seq);
            w.Write(Time);
            Codec.WriteVec3(w, Body);
            Codec.WriteVec3(w, Head);
            w.Write(Yaw);
            w.Write(Pitch);
            w.Write(ControllerState);
            w.Write(PlayerState);
            w.Write(Location);
            w.Write(FlashlightOn);
        }

        public void Read(BinaryReader r)
        {
            Seq = r.ReadUInt32();
            Time = r.ReadDouble();
            Body = Codec.ReadVec3(r);
            Head = Codec.ReadVec3(r);
            Yaw = r.ReadSingle();
            Pitch = r.ReadSingle();
            ControllerState = r.ReadByte();
            PlayerState = r.ReadByte();
            Location = r.ReadByte();
            FlashlightOn = r.ReadBoolean();
        }
    }

    public sealed class ChatMsg : IMessage
    {
        public string Text = "";

        public MsgType Type { get { return MsgType.Chat; } }

        public void Write(BinaryWriter w) { w.Write(Text ?? ""); }

        public void Read(BinaryReader r) { Text = r.ReadString(); }
    }
}
