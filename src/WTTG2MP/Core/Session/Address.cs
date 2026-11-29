namespace WTTG2MP.Core.Session
{
    public static class Address
    {
        /// <summary>Splits "host:port" (the port is optional). IPv6 literals are not supported (Tailscale uses IPv4).</summary>
        public static bool TrySplit(string text, int defaultPort, out string host, out int port)
        {
            host = null;
            port = defaultPort;
            if (string.IsNullOrEmpty(text)) return false;
            text = text.Trim();
            int colon = text.LastIndexOf(':');
            if (colon >= 0)
            {
                if (text.IndexOf(':') != colon) return false;
                int p;
                if (!int.TryParse(text.Substring(colon + 1).Trim(), out p) || p <= 0 || p > 65535) return false;
                port = p;
                host = text.Substring(0, colon).Trim();
            }
            else
            {
                host = text;
            }
            return host.Length > 0 && host.IndexOf(' ') < 0;
        }
    }
}
