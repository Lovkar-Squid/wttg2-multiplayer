using System;
using System.Security.Cryptography;
using System.Text;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Session
{
    public static class PasswordHash
    {
        /// <summary>Hex SHA-256 of the password with a fixed prefix; empty for an empty password.</summary>
        public static string Compute(string password)
        {
            if (string.IsNullOrEmpty(password)) return "";
            using (var sha = new SHA256Managed())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes("wttg2mp|" + password));
                var sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

    /// <summary>What the host knows when a Hello arrives.</summary>
    public struct HostHandshakeContext
    {
        public string GameBuildId;
        /// <summary>Empty = no password required.</summary>
        public string PasswordHash;
        public ModeId Mode;
        /// <summary>The host runs mode E's "Operator + anomalies" variant (the guest then needs protocol 1.5).</summary>
        public bool Anomalies;
        /// <summary>True while the guest slot is taken (connected, or lost and waiting for a resume).</summary>
        public bool SlotTaken;
        /// <summary>True while the slot's guest is connected right now (not lost).</summary>
        public bool SlotConnected;
        /// <summary>The token of the guest holding the slot (null when the slot is free).</summary>
        public string SlotToken;
    }

    public struct HandshakeDecision
    {
        public RejectReason Reject;
        public bool Resume;
        /// <summary>Accepted as a fresh join that replaces a lost guest's slot.</summary>
        public bool TakeOver;
        public string Detail;

        public bool Accepted { get { return Reject == RejectReason.None; } }
    }

    public static class Handshake
    {
        /// <summary>Accept/reject matrix of plan section 1.4, checked in this order.</summary>
        public static HandshakeDecision Evaluate(HelloMsg hello, HostHandshakeContext host)
        {
            var d = new HandshakeDecision();
            if (hello.Magic != ProtocolInfo.Magic)
            {
                d.Reject = RejectReason.BadMagic;
                return d;
            }
            if (hello.ProtoMajor != ProtocolInfo.ProtoMajor)
            {
                d.Reject = RejectReason.ProtocolMismatch;
                d.Detail = "host protocol " + ProtocolInfo.ProtoMajor + ", guest " + hello.ProtoMajor;
                return d;
            }
            // fail closed: an unknown build on either side is a mismatch
            if (string.IsNullOrEmpty(host.GameBuildId) || string.IsNullOrEmpty(hello.GameBuildId)
                || !string.Equals(host.GameBuildId, hello.GameBuildId, StringComparison.OrdinalIgnoreCase))
            {
                d.Reject = RejectReason.GameBuildMismatch;
                d.Detail = "host " + host.GameBuildId + ", guest " + hello.GameBuildId;
                return d;
            }
            if (!string.IsNullOrEmpty(host.PasswordHash) && !string.Equals(host.PasswordHash, hello.PasswordHash, StringComparison.Ordinal))
            {
                d.Reject = RejectReason.WrongPassword;
                return d;
            }
            if (hello.Mode != host.Mode)
            {
                d.Reject = RejectReason.ModeMismatch;
                d.Detail = "host mode " + ProtocolInfo.ModeName(host.Mode) + ", guest asked for " + ProtocolInfo.ModeName(hello.Mode);
                return d;
            }
            ushort needed = ProtocolInfo.RequiredGuestMinor(host.Mode, host.Anomalies);
            if (hello.ProtoMinor < needed)
            {
                d.Reject = RejectReason.ProtocolMismatch;
                d.Detail = "mode " + ProtocolInfo.ModeName(host.Mode, host.Anomalies) + " needs protocol 1." + needed + " on the guest, it has 1." + hello.ProtoMinor + " (update the mod)";
                return d;
            }
            if (host.SlotTaken)
            {
                if (!string.IsNullOrEmpty(hello.ResumeToken) && string.Equals(hello.ResumeToken, host.SlotToken, StringComparison.Ordinal))
                {
                    d.Resume = true;
                    return d;
                }
                if (host.SlotConnected)
                {
                    d.Reject = RejectReason.SessionFull;
                    return d;
                }
                // The slot's guest is lost. A new (authenticated) join takes the slot over: with two players this
                // is the same friend whose game was restarted, and the plan wants that to work like a first join.
                d.TakeOver = true;
            }
            return d;
        }
    }
}
