using System.IO;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Host -> guest: the whole shared world (sent when the guest reports Ready, which also happens after every
    /// resume), plus the host's current pose so the ghost appears at once.
    /// </summary>
    public sealed class FullSnapshotMsg : IMessage
    {
        public WorldState World = new WorldState();
        public bool HasAvatar;
        public AvatarStateMsg Avatar;

        public MsgType Type { get { return MsgType.FullSnapshot; } }

        public void Write(BinaryWriter w)
        {
            World.Write(w);
            w.Write(HasAvatar && Avatar != null);
            if (HasAvatar && Avatar != null) Avatar.Write(w);
        }

        public void Read(BinaryReader r)
        {
            World = new WorldState();
            World.Read(r);
            HasAvatar = r.ReadBoolean();
            if (HasAvatar)
            {
                Avatar = new AvatarStateMsg();
                Avatar.Read(r);
            }
        }
    }

    public sealed class DoorChangedMsg : IMessage
    {
        public string Id = "";
        public bool Open;
        public bool Locked;

        public MsgType Type { get { return MsgType.DoorChanged; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id ?? "");
            w.Write(Open);
            w.Write(Locked);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadString();
            Open = r.ReadBoolean();
            Locked = r.ReadBoolean();
        }
    }

    public sealed class LightChangedMsg : IMessage
    {
        public int Id;
        public bool On;

        public MsgType Type { get { return MsgType.LightChanged; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write(On);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadInt32();
            On = r.ReadBoolean();
        }
    }

    public sealed class PowerChangedMsg : IMessage
    {
        public bool On;
        public bool LockedOut;
        /// <summary>The power came back through the breaker box (PowerBehaviour.SwitchPowerOn): sounds, handle, event.</summary>
        public bool ByBreaker;

        public MsgType Type { get { return MsgType.PowerChanged; } }

        public void Write(BinaryWriter w)
        {
            w.Write(On);
            w.Write(LockedOut);
            w.Write(ByBreaker);
        }

        public void Read(BinaryReader r)
        {
            On = r.ReadBoolean();
            LockedOut = r.ReadBoolean();
            ByBreaker = r.ReadBoolean();
        }
    }

    public sealed class ClockMsg : IMessage
    {
        public byte Hour;
        public byte Minute;

        public MsgType Type { get { return MsgType.Clock; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Hour);
            w.Write(Minute);
        }

        public void Read(BinaryReader r)
        {
            Hour = r.ReadByte();
            Minute = r.ReadByte();
            WorldState.CheckClock(Hour, Minute);
        }
    }

    /// <summary>EnemyManager.State on the host (the global enemy mutex).</summary>
    public sealed class EnemyMutexMsg : IMessage
    {
        public byte State;

        public MsgType Type { get { return MsgType.EnemyMutex; } }

        public void Write(BinaryWriter w) { w.Write(State); }

        public void Read(BinaryReader r)
        {
            State = r.ReadByte();
            WorldState.CheckEnemyState(State);
        }
    }

    /// <summary>The host's StageManager.ThreatsNowActivated fired. Information only: the guest runs no threats.</summary>
    public sealed class ThreatsActivatedMsg : IMessage
    {
        public bool Activated = true;

        public MsgType Type { get { return MsgType.ThreatsActivated; } }

        public void Write(BinaryWriter w) { w.Write(Activated); }

        public void Read(BinaryReader r) { Activated = r.ReadBoolean(); }
    }
}
