using System;
using System.Collections.Generic;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>Frame = u32 little-endian payload length + payload.</summary>
    public static class Framing
    {
        public const int HeaderBytes = 4;

        public static byte[] Frame(byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException("payload");
            if (payload.Length == 0 || payload.Length > ProtocolInfo.MaxFrameBytes)
                throw new ProtocolException("frame payload size " + payload.Length + " out of range");
            var frame = new byte[HeaderBytes + payload.Length];
            WriteLength(frame, payload.Length);
            Buffer.BlockCopy(payload, 0, frame, HeaderBytes, payload.Length);
            return frame;
        }

        static void WriteLength(byte[] buf, int len)
        {
            buf[0] = (byte)len;
            buf[1] = (byte)(len >> 8);
            buf[2] = (byte)(len >> 16);
            buf[3] = (byte)(len >> 24);
        }
    }

    /// <summary>
    /// Reassembles frames from an arbitrary chunking of the byte stream (1-byte reads, coalesced frames).
    /// Not thread safe: one reader thread owns it.
    /// </summary>
    public sealed class FrameDecoder
    {
        readonly int maxFrame;
        byte[] buf = new byte[4096];
        int count;

        public FrameDecoder() : this(ProtocolInfo.MaxFrameBytes) { }

        public FrameDecoder(int maxFrameBytes)
        {
            maxFrame = maxFrameBytes;
        }

        /// <summary>Bytes buffered but not yet returned as a frame.</summary>
        public int Buffered { get { return count; } }

        /// <summary>Appends bytes and adds every complete payload to <paramref name="frames"/>.</summary>
        public void Push(byte[] data, int offset, int length, List<byte[]> frames)
        {
            if (length <= 0) return;
            Ensure(count + length);
            Buffer.BlockCopy(data, offset, buf, count, length);
            count += length;

            int pos = 0;
            while (count - pos >= Framing.HeaderBytes)
            {
                int len = buf[pos] | (buf[pos + 1] << 8) | (buf[pos + 2] << 16) | (buf[pos + 3] << 24);
                if (len <= 0 || len > maxFrame)
                    throw new ProtocolException("frame length " + (uint)len + " out of range (max " + maxFrame + ")");
                if (count - pos - Framing.HeaderBytes < len) break;
                var payload = new byte[len];
                Buffer.BlockCopy(buf, pos + Framing.HeaderBytes, payload, 0, len);
                frames.Add(payload);
                pos += Framing.HeaderBytes + len;
            }
            if (pos > 0)
            {
                Buffer.BlockCopy(buf, pos, buf, 0, count - pos);
                count -= pos;
            }
        }

        void Ensure(int needed)
        {
            if (needed <= buf.Length) return;
            int size = buf.Length;
            while (size < needed) size *= 2;
            var n = new byte[size];
            Buffer.BlockCopy(buf, 0, n, 0, count);
            buf = n;
        }
    }
}
