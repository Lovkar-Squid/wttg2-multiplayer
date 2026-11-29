using System.Security.Cryptography;
using System.Text;

namespace WTTG2MP.Core.Session
{
    /// <summary>
    /// The host's single guest slot. A joined guest gets a random resume token; after a connection loss the slot is
    /// held for <see cref="Window"/> seconds and only a Hello carrying that token may take it back.
    /// </summary>
    public sealed class ResumeSlot
    {
        public double Window = 120.0;

        static readonly RandomNumberGenerator Rng = new RNGCryptoServiceProvider();

        public string Token { get; private set; }
        public bool Taken { get { return Token != null; } }
        public bool Lost { get; private set; }
        public double LostAt { get; private set; }

        public string Issue()
        {
            var b = new byte[16];
            lock (Rng) Rng.GetBytes(b);
            var sb = new StringBuilder(32);
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2"));
            Token = sb.ToString();
            Lost = false;
            return Token;
        }

        public void MarkLost(double now)
        {
            if (!Taken || Lost) return;
            Lost = true;
            LostAt = now;
        }

        public void MarkResumed()
        {
            Lost = false;
        }

        public bool IsExpired(double now)
        {
            return Taken && Lost && now - LostAt > Window;
        }

        public double SecondsLeft(double now)
        {
            if (!Lost) return Window;
            double left = Window - (now - LostAt);
            return left < 0 ? 0 : left;
        }

        public void Clear()
        {
            Token = null;
            Lost = false;
        }
    }
}
