using System;
using System.Collections.Generic;
using HarmonyLib;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// Host postfixes that count the keys the game really shows the hacker (0.13.3, owner report 25 Oct 2026) into
    /// <see cref="Tally"/>: the key-found sound of a click on a tapped site (AnnBehaviour's PlainKeyShow and FileKeyShow
    /// both play it) and every <c>Key&lt;N&gt;.txt</c> TextDocManager.CreateTextDoc makes (the click-to-file key and the
    /// reveal-key cheat); since 0.15.2 also the keys that need no click: a tapped plain-sight page the browser shows
    /// (AnnBehaviour.checkToSeeIfPageIsTapped) and a tapped source-code page's source view (TheCloud.GetCurrentPageSourceCode). <see cref="Modes.Operator.PcIntelHost"/> reads the tally into the PC state, and the Assistant panel
    /// (0.14.0) into its key list. Every world of the player's own counts, also single player (<see cref="Counting"/>): not a guest's
    /// mirror of the host's world.
    /// </summary>
    internal static class KeyWatch
    {
        static readonly AccessTools.FieldRef<TextDocManager, TextDocManagerData> DocData = AccessTools.FieldRefAccess<TextDocManager, TextDocManagerData>("myData");
        static readonly AccessTools.FieldRef<TheCloud, WebSiteDefinition> CurSite = AccessTools.FieldRefAccess<TheCloud, WebSiteDefinition>("curWebsiteDef");

        public static readonly KeyTally Tally = new KeyTally();

        /// <summary>True while this process runs a world of its own (single player or host), set by the plugin.</summary>
        public static Func<bool> Counting = () => false;

        /// <summary>Set around a sound the mod plays itself (the reveal-key cheat): that sound is not a click on the page.</summary>
        public static bool Quiet;

        /// <summary>Calls of the postfixes that counted a new key (smoke).</summary>
        public static int Counted { get; private set; }

        /// <summary>The host's world ended: the next one starts from nothing.</summary>
        public static void Reset()
        {
            Tally.Reset();
            Quiet = false;
        }

        /// <summary>
        /// Once per world, when the desktop has been staged: the key files already on it count as found (a loaded game found
        /// them before). False while the game has not loaded its text documents yet.
        /// </summary>
        public static bool TrySeed()
        {
            TextDocManager docs = GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.TextDocManager : null;
            TextDocManagerData data = docs != null ? DocData(docs) : null;
            if (data == null || data.CurrentDocs == null) return false;
            var names = new List<string>();
            foreach (TextDocIconData d in data.CurrentDocs) if (d != null) names.Add(d.TextDocName);
            Tally.Seed(names);
            return true;
        }

        // audioSlinger.PlaySound(AudioFileDefinition) (GameManager.AudioSlinger): every sound of the game, so the check is a reference compare first.
        public static void PlaySoundPostfix(AudioFileDefinition AudioFile)
        {
            if (AudioFile == null || Quiet || LookUp.SoundLookUp == null || AudioFile != LookUp.SoundLookUp.KeyFound) return;
            if (!Counting()) return;
            TheCloud cloud = GameManager.TheCloud;
            WebPageDefinition page = cloud != null ? cloud.GetCurrentWebPageDef() : null;
            if (page == null) return;
            if (Tally.OnKeySound(cloud.CheckIfSiteWasTapped(), Mode(page.KeyDiscoverMode), page.HashIndex)) Counted++;
        }

        // AnnBehaviour.checkToSeeIfPageIsTapped() (private, run by pageLoaded once the browser shows a valid page): a plain-sight
        // key is written on the tapped page right there (PickPTag), without a click or a sound (0.15.2, owner report 10 Nov 2026).
        public static void PageShownPostfix()
        {
            if (!Counting()) return;
            TheCloud cloud = GameManager.TheCloud;
            WebPageDefinition page = cloud != null ? cloud.GetCurrentWebPageDef() : null;
            if (page == null) return;
            if (Tally.OnPageShown(cloud.CheckIfSiteWasTapped(), Mode(page.KeyDiscoverMode), page.HashIndex)) Counted++;
        }

        // TheCloud.GetCurrentPageSourceCode() (the browser's code button, AnnBTNAction CODE): a source-code key is a comment in the
        // tapped page's source the game opens in the source viewer (0.15.2). Nothing is shown without a site and a page.
        public static void SourceShownPostfix(TheCloud __instance)
        {
            if (!Counting() || __instance == null || CurSite(__instance) == null) return;
            WebPageDefinition page = __instance.GetCurrentWebPageDef();
            if (page == null) return;
            if (Tally.OnSourceShown(__instance.CheckIfSiteWasTapped(), Mode(page.KeyDiscoverMode), page.HashIndex)) Counted++;
        }

        /// <summary>The game's discovery mode as the Core's (by name: the values are not relied on).</summary>
        public static KeyMode Mode(KEY_DISCOVERY_MODES m)
        {
            switch (m)
            {
                case KEY_DISCOVERY_MODES.PLAIN_SIGHT: return KeyMode.PlainSight;
                case KEY_DISCOVERY_MODES.SOURCE_CODE: return KeyMode.SourceCode;
                case KEY_DISCOVERY_MODES.CLICK_TO_FILE: return KeyMode.ClickToFile;
                default: return KeyMode.ClickToPlainSight;
            }
        }

        // TextDocManager.CreateTextDoc(string Name, string Text)
        public static void CreateTextDocPostfix(string Name)
        {
            if (!Counting()) return;
            if (Tally.OnTextDoc(Name)) Counted++;
        }
    }
}
