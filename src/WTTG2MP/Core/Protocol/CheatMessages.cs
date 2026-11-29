using System.IO;
using WTTG2MP.Core.Cheats;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Host -> guest (protocol 1.6): whether cheats are on in this session and whether "no threats" is on. Sent after every
    /// Ready, and whenever either changes (the lobby switch on the title between runs, the "no threats" cheat in a game).
    /// </summary>
    public sealed class CheatStateMsg : IMessage
    {
        public const byte FormatVersion = 1;

        public bool Enabled;
        public bool NoThreats;

        public MsgType Type { get { return MsgType.CheatState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write(Enabled);
            w.Write(NoThreats);
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad cheat state version " + v);
            Enabled = r.ReadBoolean();
            NoThreats = r.ReadBoolean();
        }
    }

    /// <summary>Guest -> host: please run a cheat. The host answers every request with a CheatResult.</summary>
    public sealed class CheatRequestMsg : IMessage
    {
        public ushort Id;
        public CheatId Cheat;
        /// <summary>Coins, minutes, a product or 0/1 for a switch; 0 for cheats without an amount.</summary>
        public int Amount;

        public MsgType Type { get { return MsgType.CheatRequest; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Cheat);
            w.Write(Amount);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Cheat = (CheatId)r.ReadByte();
            Amount = r.ReadInt32();
        }
    }

    /// <summary>Host -> guest: what became of a cheat request (Reason Ok = it ran).</summary>
    public sealed class CheatResultMsg : IMessage
    {
        public ushort Id;
        public CheatId Cheat;
        public CheatReason Reason;
        public string Detail = "";

        public bool Accepted { get { return Reason == CheatReason.Ok; } }

        public MsgType Type { get { return MsgType.CheatResult; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Cheat);
            w.Write((byte)Reason);
            w.Write(Detail ?? "");
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Cheat = (CheatId)r.ReadByte();
            Reason = (CheatReason)r.ReadByte();
            Detail = r.ReadString();
            if (Detail.Length > 160) Detail = Detail.Substring(0, 160);
        }
    }

    /// <summary>Host -> guest: a cheat ran (by either player); the line goes to the guest's log and panels.</summary>
    public sealed class CheatEventMsg : IMessage
    {
        public CheatId Cheat;
        public int Amount;
        public CheatUser By;
        public string Detail = "";

        public MsgType Type { get { return MsgType.CheatEvent; } }

        /// <summary>The log line, built the same way on both sides.</summary>
        public string Line { get { return CheatText.Line(Cheat, Amount, By, Detail); } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Cheat);
            w.Write(Amount);
            w.Write((byte)By);
            w.Write(Detail ?? "");
        }

        public void Read(BinaryReader r)
        {
            Cheat = (CheatId)r.ReadByte();
            Amount = r.ReadInt32();
            By = (CheatUser)r.ReadByte();
            Detail = r.ReadString();
            if (Detail.Length > 160) Detail = Detail.Substring(0, 160);
        }
    }
}
