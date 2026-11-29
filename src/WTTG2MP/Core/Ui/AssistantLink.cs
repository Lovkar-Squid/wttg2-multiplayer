using System;

namespace WTTG2MP.Core.Ui
{
    /// <summary>
    /// The link to the fan tool "WTTG2 Assistant" (by FierceThundr, GPL-3.0), opened in the player's own web browser. Only the
    /// address lives here: none of the tool's code or text is bundled with the mod.
    /// </summary>
    public static class AssistantLink
    {
        public const string DefaultUrl = "https://fiercethundr.github.io/wttg2-assistant/";

        /// <summary>The configured address, or <see cref="DefaultUrl"/> when it is empty or not an http(s) address.</summary>
        public static string Resolve(string configured)
        {
            if (configured == null) return DefaultUrl;
            string url = configured.Trim();
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return DefaultUrl;
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps ? url : DefaultUrl;
        }
    }
}
