using System;
using System.IO;
using WTTG2MP.Core.Versus;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Both ways (protocol 1.12, mode D): one world's progress for the rival panel, on change (at most 2 per second) and after every
    /// Ready. Progress only (owner answer Q6 b): no room, PC, network, threat, coins or traps. From the host after Ready it also
    /// carries the host's settings. Format 2 (protocol 1.13) adds the coin guard's numbers after the settings (a 1.12 reader ignores
    /// the trailing bytes): coins that appeared outside the game's own paths are taken back and shown to both (owner answer 10 Nov).
    /// </summary>
    public sealed class VersusStateMsg : IMessage
    {
        public const byte FormatVersion = 2;
        public const int MaxClock = 16, MaxWebId = 32;

        public VersusLife Life;
        public int Keys;
        public string Clock = "";
        public float RaceTime;
        public float KnockoutLeft;
        public int Knockouts;
        /// <summary>The world's web id (the Assistant's run id): equal on both sides when the seed took.</summary>
        public string WebId = "";
        /// <summary>The world is held (before GO, or paused).</summary>
        public bool Held;
        public bool Paused;
        /// <summary>The host's settings (null from the guest, or when not sent).</summary>
        public VersusSettings Settings;
        /// <summary>The coin guard (format 2): coins taken back this race, and how many times.</summary>
        public float CoinsTakenBack;
        public int CoinCatches;

        public MsgType Type { get { return MsgType.VersusState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write((byte)Life);
            w.Write((byte)Math.Max(0, Math.Min(State.PcState.TotalKeys, Keys)));
            w.Write(VersusNames.Cap(Clock, MaxClock));
            w.Write(RaceTime);
            w.Write(KnockoutLeft);
            w.Write((byte)Math.Max(0, Math.Min(255, Knockouts)));
            w.Write(VersusNames.Cap(WebId, MaxWebId));
            w.Write(Held);
            w.Write(Paused);
            w.Write(Settings != null);
            if (Settings != null) Settings.Write(w);
            w.Write(Math.Max(0f, VersusNames.Finite(CoinsTakenBack)));
            w.Write((ushort)Math.Max(0, Math.Min(ushort.MaxValue, CoinCatches)));
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad versus state version " + v);
            Life = VersusNames.Checked<VersusLife>(r.ReadByte(), "versus life");
            int keys = r.ReadByte();
            if (keys > State.PcState.TotalKeys) throw new IOException("bad key count " + keys);
            Keys = keys;
            Clock = VersusNames.Cap(r.ReadString(), MaxClock);
            RaceTime = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
            KnockoutLeft = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
            Knockouts = r.ReadByte();
            WebId = VersusNames.Cap(r.ReadString(), MaxWebId);
            Held = r.ReadBoolean();
            Paused = r.ReadBoolean();
            Settings = r.ReadBoolean() ? VersusSettings.Read(r) : null;
            if (v >= 2)
            {
                CoinsTakenBack = Math.Max(0f, VersusNames.Finite(r.ReadSingle()));
                CoinCatches = r.ReadUInt16();
            }
        }
    }

    /// <summary>Host -> guest: the host's web (a <see cref="WebSeed"/> blob), or "no seed" with the reason (then two webs).</summary>
    public sealed class VersusSeedMsg : IMessage
    {
        public const int MaxReason = 120;

        public bool Ok;
        public string Reason = "";
        public byte[] Blob = new byte[0];

        public MsgType Type { get { return MsgType.VersusSeed; } }

        public void Write(BinaryWriter w)
        {
            byte[] b = Ok ? Blob ?? new byte[0] : new byte[0];
            if (b.Length > WebSeed.MaxBytes) throw new IOException("web seed over the cap (" + b.Length + " bytes)");
            w.Write(Ok);
            w.Write(VersusNames.Cap(Reason, MaxReason));
            w.Write(b.Length);
            w.Write(b);
        }

        public void Read(BinaryReader r)
        {
            Ok = r.ReadBoolean();
            Reason = VersusNames.Cap(r.ReadString(), MaxReason);
            int n = r.ReadInt32();
            if (n < 0 || n > WebSeed.MaxBytes) throw new IOException("bad web seed size " + n);
            Blob = r.ReadBytes(n);
            if (Blob.Length != n) throw new EndOfStreamException("web seed truncated");
        }
    }

    /// <summary>Host -> guest: both worlds are live; GO after <see cref="Delay"/> seconds. The race seed draws the knock-out penalties and cues.</summary>
    public sealed class VersusStartMsg : IMessage
    {
        public float Delay = 3f;
        public uint RaceSeed;
        /// <summary>The race's number in this session (1, 2, ...).</summary>
        public byte Race;

        public MsgType Type { get { return MsgType.VersusStart; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Delay);
            w.Write(RaceSeed);
            w.Write(Race);
        }

        public void Read(BinaryReader r)
        {
            float d = VersusNames.Finite(r.ReadSingle());
            Delay = d < 0f ? 0f : d > 10f ? 10f : d;
            RaceSeed = r.ReadUInt32();
            Race = r.ReadByte();
        }
    }

    /// <summary>Both ways: a pause (or its end) by <see cref="By"/>; it holds both worlds, only the pauser resumes.</summary>
    public sealed class VersusPauseMsg : IMessage
    {
        public bool Paused;
        public VersusSide By;

        public MsgType Type { get { return MsgType.VersusPause; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Paused);
            w.Write((byte)By);
        }

        public void Read(BinaryReader r)
        {
            Paused = r.ReadBoolean();
            By = VersusNames.Checked<VersusSide>(r.ReadByte(), "versus side");
        }
    }

    /// <summary>Both ways (the guest's goes to the referee, the host's own is local): a side's own end of the race.</summary>
    public sealed class VersusEndMsg : IMessage
    {
        public VersusEnd End = new VersusEnd();

        public MsgType Type { get { return MsgType.VersusEnd; } }

        public void Write(BinaryWriter w) { (End ?? new VersusEnd()).Write(w); }

        public void Read(BinaryReader r) { End = VersusEnd.Read(r); }
    }

    /// <summary>Host -> guest: the referee's result and the end card's summary.</summary>
    public sealed class VersusResultMsg : IMessage
    {
        public VersusSummary Summary = new VersusSummary();

        public MsgType Type { get { return MsgType.VersusResult; } }

        public void Write(BinaryWriter w) { (Summary ?? new VersusSummary()).Write(w); }

        public void Read(BinaryReader r) { Summary = VersusSummary.Read(r); }
    }
}
