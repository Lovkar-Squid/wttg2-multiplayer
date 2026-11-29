using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.State
{
    /// <summary>How the game hides a page's key (the meaning of its KEY_DISCOVERY_MODES; the game side maps them by name).</summary>
    public enum KeyMode : byte
    {
        /// <summary>Written on the tapped page as soon as it loads.</summary>
        PlainSight,
        /// <summary>A comment in the tapped page's source, seen in the source view.</summary>
        SourceCode,
        /// <summary>A click on the page makes a key file on the desktop (and plays the key sound).</summary>
        ClickToFile,
        /// <summary>A click on the page writes the key on it (and plays the key sound).</summary>
        ClickToPlainSight,
    }

    /// <summary>
    /// The host's count of the keys the hacker has really seen (owner report 25 Oct 2026). The game's own key counter
    /// (TheCloud.KeyDiscoveredEvent) goes up on the first visit of a site that holds a key, before the key is shown, so a
    /// console that followed it ran ahead of the hacker. A key counts as <b>found</b> here only when the game reveals it:
    /// the key-found sound of a click on a click-to-show or click-to-file site, a <c>Key&lt;N&gt;.txt</c> file on the desktop
    /// (the click-to-file key, or the reveal-key cheat), a tapped plain-sight page shown in the browser, a tapped source-code
    /// page's source view opened (both 0.15.2), each key number once. <b>Key sites visited</b> is the other
    /// number the consoles show: tapped sites the hacker has opened at least once (what the game's event follows).
    /// Neither number says which sites hold keys.
    /// </summary>
    public sealed class KeyTally
    {
        readonly bool[] found = new bool[PcState.TotalKeys + 1];
        int count;
        int sites;

        /// <summary>Keys the hacker has really been shown (0..8).</summary>
        public int Found { get { return count; } }

        /// <summary>Tapped (key holding) sites the hacker has opened at least once (0..8).</summary>
        public int SitesVisited
        {
            get { return sites; }
            set { sites = value < 0 ? 0 : value > PcState.TotalKeys ? PcState.TotalKeys : value; }
        }

        public bool Has(int key) { return key >= 1 && key <= PcState.TotalKeys && found[key]; }

        /// <summary>Key number <paramref name="key"/> (1..8) was revealed; true when it is new. Out of range is ignored.</summary>
        public bool MarkFound(int key)
        {
            if (key < 1 || key > PcState.TotalKeys || found[key]) return false;
            found[key] = true;
            count++;
            return true;
        }

        /// <summary>A text file the game put on the desktop: a key file counts its key.</summary>
        public bool OnTextDoc(string name) { return MarkFound(KeyOfDocName(name)); }

        /// <summary>
        /// The key-found sound played while the browser shows <paramref name="hashIndex"/>'s page: counted only on a tapped page
        /// whose key needs a click (a plain-sight key plays no sound; any other use of the sound is not a key).
        /// </summary>
        public bool OnKeySound(bool pageTapped, bool clickMode, int hashIndex)
        {
            return pageTapped && clickMode && MarkFound(hashIndex + 1);
        }

        /// <summary>The key-found sound of a click on a page whose key is hidden by <paramref name="mode"/>.</summary>
        public bool OnKeySound(bool pageTapped, KeyMode mode, int hashIndex)
        {
            return OnKeySound(pageTapped, NeedsClick(mode), hashIndex);
        }

        /// <summary>
        /// The browser has loaded and shows a page (0.15.2, owner report 10 Nov 2026): a plain-sight key is written on a tapped page
        /// at once, without a click or a sound, so showing the page is finding it. Every other mode needs more than the page.
        /// </summary>
        public bool OnPageShown(bool pageTapped, KeyMode mode, int hashIndex)
        {
            return pageTapped && mode == KeyMode.PlainSight && MarkFound(hashIndex + 1);
        }

        /// <summary>
        /// The hacker opened the source view of the page the browser shows (0.15.2): a source-code key sits in a tapped page's
        /// source, so opening it is finding it. The source of any other page holds no key.
        /// </summary>
        public bool OnSourceShown(bool pageTapped, KeyMode mode, int hashIndex)
        {
            return pageTapped && mode == KeyMode.SourceCode && MarkFound(hashIndex + 1);
        }

        /// <summary>The two modes whose key the game shows only after a click on the page (and then plays the key sound).</summary>
        public static bool NeedsClick(KeyMode mode)
        {
            return mode == KeyMode.ClickToPlainSight || mode == KeyMode.ClickToFile;
        }

        /// <summary>A loaded game: the key files already on the desktop were found before.</summary>
        public void Seed(IEnumerable<string> docNames)
        {
            if (docNames == null) return;
            foreach (string n in docNames) OnTextDoc(n);
        }

        public void Reset()
        {
            for (int i = 0; i < found.Length; i++) found[i] = false;
            count = 0;
            sites = 0;
        }

        /// <summary>"Key3.txt" is key 3 (the name AnnBehaviour and the reveal-key cheat give it); 0 for any other name.</summary>
        public static int KeyOfDocName(string name)
        {
            if (name == null || name.Length < 8 || !name.StartsWith("Key", System.StringComparison.Ordinal)
                || !name.EndsWith(".txt", System.StringComparison.Ordinal)) return 0;
            string digits = name.Substring(3, name.Length - 7);
            if (digits.Length == 0 || digits.Length > 2) return 0;
            foreach (char c in digits) if (c < '0' || c > '9') return 0;
            int n = int.Parse(digits, CultureInfo.InvariantCulture);
            return n >= 1 && n <= PcState.TotalKeys ? n : 0;
        }

        /// <summary>The consoles' key line: "keys found 2/8 · key sites visited 3/8".</summary>
        public static string Line(int found, int sitesVisited)
        {
            return "keys found " + found + "/" + PcState.TotalKeys + " · key sites visited " + sitesVisited + "/" + PcState.TotalKeys;
        }
    }
}
