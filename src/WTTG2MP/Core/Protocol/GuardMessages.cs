using System.IO;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Host -> guest (mode A, protocol 1.7): the delivered boxes, the motion sensors and the doll maker's marker, sent after
    /// every Ready and whenever they change. <see cref="Full"/> marks the first state after a Ready.
    /// </summary>
    public sealed class GuardWorldMsg : IMessage
    {
        public GuardWorldState State = new GuardWorldState();
        public bool Full;

        public MsgType Type { get { return MsgType.GuardWorld; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Full);
            State.Write(w);
        }

        public void Read(BinaryReader r)
        {
            Full = r.ReadBoolean();
            State = new GuardWorldState();
            State.Read(r);
        }
    }
}
