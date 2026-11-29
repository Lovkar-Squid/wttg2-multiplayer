using System.Collections.Generic;

namespace WTTG2MP.Core.Assistant
{
    public sealed class VisitedSite
    {
        /// <summary>The address as the hacker types it, without a scheme or a page ("abc123.ann").</summary>
        public string Address;
        public string Title = "";
        /// <summary>The key cue (the shop's software) showed a key on a page of this site.</summary>
        public bool KeyCue;
    }

    /// <summary>
    /// The sites the hacker has opened, in the order he first did (the Assistant panel's second section). A site gets
    /// <see cref="VisitedSite.KeyCue"/> only when the caller saw the game's own cue light up on one of its pages, which
    /// needs the hacker to own the key cue: without it no site is ever marked, so the list says nothing the hacker could
    /// not know.
    /// </summary>
    public sealed class VisitedSites
    {
        public const int MaxSites = 200;
        const string Suffix = ".ann";

        readonly List<VisitedSite> sites = new List<VisitedSite>();
        readonly Dictionary<string, VisitedSite> byKey = new Dictionary<string, VisitedSite>();

        public IList<VisitedSite> Sites { get { return sites; } }
        public int Count { get { return sites.Count; } }

        public int KeyCueCount
        {
            get
            {
                int n = 0;
                foreach (VisitedSite s in sites) if (s.KeyCue) n++;
                return n;
            }
        }

        /// <summary>"http://abc.ann/page?x#y" and "ABC.ann" are both "abc" (null when nothing is left).</summary>
        public static string KeyOf(string url)
        {
            if (url == null) return null;
            string s = url.Trim();
            int scheme = s.IndexOf("://", System.StringComparison.Ordinal);
            if (scheme >= 0) s = s.Substring(scheme + 3);
            int cut = s.IndexOfAny(new[] { '/', '?', '#' });
            if (cut >= 0) s = s.Substring(0, cut);
            s = s.Trim().ToLowerInvariant();
            if (s.EndsWith(Suffix, System.StringComparison.Ordinal)) s = s.Substring(0, s.Length - Suffix.Length);
            return s.Length == 0 ? null : s;
        }

        /// <summary>Records a visit; true when the site is new. A later visit can fill in a title that was missing.</summary>
        public bool Add(string url, string title)
        {
            string key = KeyOf(url);
            if (key == null) return false;
            VisitedSite site;
            if (byKey.TryGetValue(key, out site))
            {
                if (site.Title.Length == 0 && !string.IsNullOrEmpty(title)) site.Title = title;
                return false;
            }
            if (sites.Count >= MaxSites) return false;
            site = new VisitedSite { Address = key + Suffix, Title = title ?? "" };
            sites.Add(site);
            byKey.Add(key, site);
            return true;
        }

        /// <summary>The cue showed a key on a page of this site (the site counts as visited); true when the mark is new.</summary>
        public bool MarkKeyCue(string url, string title)
        {
            string key = KeyOf(url);
            if (key == null) return false;
            Add(url, title);
            VisitedSite site;
            if (!byKey.TryGetValue(key, out site) || site.KeyCue) return false;
            site.KeyCue = true;
            return true;
        }

        public void Clear()
        {
            sites.Clear();
            byKey.Clear();
        }
    }
}
