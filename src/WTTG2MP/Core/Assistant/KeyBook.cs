using System.Collections.Generic;
using System.Text;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>One key the hacker has been shown: its number (1..8) and its hash value.</summary>
    public struct KeyEntry
    {
        public int Number;
        public string Hash;

        /// <summary>"3 - hash", the way the game writes a key file.</summary>
        public string Line { get { return Number + " - " + Hash; } }
    }

    /// <summary>
    /// The Assistant panel's key list (0.14.0): the keys of the world that the hacker has really been shown
    /// (<see cref="KeyTally.Has"/>), with their hash values. A key the hacker has not seen is never listed, so the panel
    /// cannot tell him anything the game has not.
    /// </summary>
    public static class KeyBook
    {
        /// <param name="keys">The world's keys, key N at index N-1 (what the game's key files and pages show).</param>
        /// <param name="tally">The keys the game really showed.</param>
        public static List<KeyEntry> Found(IList<string> keys, KeyTally tally)
        {
            var list = new List<KeyEntry>();
            if (keys == null || tally == null) return list;
            for (int n = 1; n <= keys.Count && n <= PcState.TotalKeys; n++)
            {
                if (!tally.Has(n) || string.IsNullOrEmpty(keys[n - 1])) continue;
                list.Add(new KeyEntry { Number = n, Hash = keys[n - 1] });
            }
            return list;
        }

        /// <summary>The text the copy button puts on the clipboard: one "N - hash" line per key found ("" when none).</summary>
        public static string CopyText(IList<KeyEntry> found)
        {
            if (found == null || found.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < found.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(found[i].Line);
            }
            return sb.ToString();
        }
    }
}
