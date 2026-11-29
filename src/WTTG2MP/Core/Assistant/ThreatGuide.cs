using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>The numbers of Lucas's (the hitman's) definition as the game holds them, when they could be read.</summary>
    public sealed class LucasFacts
    {
        public int KeysRequired;
        public float WindowMin, WindowMax;
        public float LockPickSeconds;
        public int MaxPeeks;
        public float PeekCheckSeconds;
    }

    /// <summary>
    /// The Assistant's Threat guide: one short entry per threat of the game, written from what the game's code does (its managers
    /// for the hitman, the cult, the police, the breather, the doll maker, the hacker, the viruses and the power). Numbers that sit
    /// in the code are written in; numbers that live in scene assets and could not be read are left out rather than guessed.
    /// </summary>
    public static class ThreatGuide
    {
        /// <summary>The names of the entries, in the order they are listed.</summary>
        public static readonly string[] Names =
        {
            "Lucas (the hitman)", "The cult", "The police", "The breather", "The doll maker", "Hacker attacks", "Viruses", "Blackouts"
        };

        /// <summary>1337 mode stretches or shrinks the random waits of these threats by this factor.</summary>
        public const float LeetWaitFactor = 0.4f;

        static string N(float v) { return v.ToString("0.#", CultureInfo.InvariantCulture); }

        /// <param name="difficultyKnown">The game's difficulty was read (an own world is running); otherwise the normal numbers are shown and the intro says so.</param>
        public static List<PanelLine> Build(bool leet, LucasFacts lucas, bool difficultyKnown = true)
        {
            var o = new PanelLines();
            if (!difficultyKnown)
                o.Add(LineKind.Dim, "Normal-mode numbers: the difficulty of your game is read once your own game is running. Only one big threat is on you at a time: the others wait or try again later.");
            else
            o.Add(LineKind.Dim, (leet
                ? "1337 mode: the random waits of Lucas, the blackouts and the hacker are much shorter (Lucas and the blackouts wait 40% of the normal time), the police trace starts at 70%, a lost hack takes 95% of your coins and always brings a virus."
                : "Normal mode.")
                + " Only one big threat is on you at a time: the others wait or try again later. Each entry says how you notice the threat and how you live through it.");

            Lucas(o, leet, lucas);
            Cult(o);
            Police(o, leet);
            Breather(o, leet);
            DollMaker(o);
            Hacker(o, leet);
            Virus(o, leet);
            Blackout(o, leet);
            return o.Lines;
        }

        static void Entry(PanelLines o, string title, string what, string notice, string[] survive, string deadly)
        {
            o.Gap();
            o.Add(LineKind.Title, title);
            o.Add(LineKind.Body, what);
            o.Add(LineKind.Dim, "How you notice it: " + notice);
            foreach (string s in survive) o.Add(LineKind.Good, "·  " + s);
            if (deadly != null) o.Add(LineKind.Warn, "Deadly: " + deadly);
        }

        static void Lucas(PanelLines o, bool leet, LucasFacts f)
        {
            string keys = f != null ? f.KeysRequired + " keys" : "a couple of keys";
            string wait = "";
            if (f != null && f.WindowMax > 0)
                wait = " Between visits he waits " + N(leet ? f.WindowMin * LeetWaitFactor : f.WindowMin) + "-" + N(leet ? f.WindowMax * LeetWaitFactor : f.WindowMax) + " s of calm.";
            string pick = f != null && f.LockPickSeconds > 0 ? N(f.LockPickSeconds) + " s" : "a few seconds";
            int peeks = f != null && f.MaxPeeks > 0 ? f.MaxPeeks : 3;
            string every = f != null && f.PeekCheckSeconds > 0 ? N(f.PeekCheckSeconds) + " s" : "3 s";
            Entry(o, Names[0],
                "The assassin. He comes to your apartment door and kills you (ASSASSINATED) if he finds you out of cover. He starts coming once you have found " + keys + "." + wait
                + " He holds off while you are being hacked or another threat is on you.",
                "footsteps outside; if your main door is locked you hear the door knob rattle while he picks the lock (" + pick + ").",
                new[]
                {
                    "Lock the main door. Picking the lock takes him " + pick + ", time to get into cover.",
                    "Be hidden in the wardrobe or the shower before he is inside. Hidden, you are searched and he leaves.",
                    "While he searches, do not peek out: every " + every + " the game checks, and " + peeks + " peeks get you caught. Keep quiet if your microphone is on and never switch the flashlight on.",
                    "Stay hidden until he has walked out. Then the next wait starts.",
                    "Leave the computer off and the lights off before he comes: every machine, light and police scanner left on makes him search longer."
                },
                "opening the front door, the bathroom door or the peephole while he waits outside; being at the computer when he gets in (he is behind you the moment you leave it); "
                + "stepping out of your hiding place while he searches. A computer left on when he comes in also costs you your notes and half to most of your coins.");
        }

        static void Cult(PanelLines o)
        {
            Entry(o, Names[1],
                "Two figures: a man who stands and watches, and a woman with a hammer who kills you if he gets to you. They come at random, "
                + "and more ways open up as you find keys: attacks when the power goes out, and when the lights are left off.",
                "a figure standing in a room where you did not see anyone before, or someone standing in the dark after a blackout.",
                new[]
                {
                    "Look at him once, then look away: he usually goes. He also leaves by himself after about a minute.",
                    "Do not walk up to him: close by, the woman with the hammer appears behind you (some of them do it as soon as they have seen you).",
                    "Keep at least two lights on while you sit at the computer: if two or more lights stay off for the game's timer and you then leave the computer, she is behind you.",
                    "After a blackout, turn the power back on at once: the dark is when he can appear, and the more keys you hold the more likely it is."
                },
                "standing close to him, being seen by one that attacks on sight, leaving the computer after the lights were left off for too long.");
        }

        static void Police(PanelLines o, bool leet)
        {
            Entry(o, Names[2],
                "While you are online, a countdown runs for your wifi network. When it ends, the game rolls a die against the network's police chance; "
                + "a failed roll starts the full time again. Once the police are sent, nothing stops them: you are ARRESTED"
                + (leet ? " (on 1337 the first countdown after you connect is 70% of the network's time)." : "."),
                "only with a police scanner (shop): it sounds a warning about half a minute before the roll. Without it, the Wifi tab shows the countdown.",
                new[]
                {
                    "Go offline before the countdown ends: the time left is kept for the network for about a minute, then it starts fresh next time you connect.",
                    "Pick networks with a long trace time and a low chance (the Wifi tab lists both for every network).",
                    "The police only come when nothing else is going on and the power is on, otherwise they try again after half the time.",
                    "Be ready: where you are decides how they come (in the room, in the stairwell or on your floor)."
                },
                "being online when the countdown ends and the roll hits.");
        }

        static void Breather(PanelLines o, bool leet)
        {
            Entry(o, Names[3],
                "He lives at the dead drop. Each time you walk to the dead drop room to collect an order he may be there"
                + (leet ? " (on 1337 from the start; normally only after your first order)." : " (only after you have collected your first order).")
                + " The chance grows with the keys you have found: 20% with 0 or 1 keys, 25% with 2, up to 50% with 7 and 65% with 8.",
                "a creepy sound a moment after you enter the dead drop room.",
                new[]
                {
                    "Go to the door and brace it (the door handle, right mouse button), then hold the brace while he pushes the door open.",
                    "Your brace energy lasts about 4 seconds and refills while you let go: hold it while the door is open, rest while it is shut.",
                    "Stay at the door until he walks away: that ends the visit.",
                    "He only appears on trips to the dead drop: fewer trips, fewer chances."
                },
                "not bracing while the door is open, running out of energy at the wrong moment, leaving the door or the room while he is there (leaving early or too soon after he steps back gets you killed too).");
        }

        static void DollMaker(PanelLines o)
        {
            Entry(o, Names[4],
                "A maker of dolls who wants a victim. He visits your door, cuts the power and talks for about a minute, then leaves a marker. "
                + "You must place the marker on the door of a tenant before time runs out; then he takes that tenant and pays you (more for the last one).",
                "a mannequin at your door with eerie music, your doors locked, then the power trips; afterwards a marker item appears on your main door and a timer starts.",
                new[]
                {
                    "Pick up the marker and put it on a tenant's door from the Tenants tab marked \"The doll maker can take this tenant\".",
                    "Do it before the timer ends. He takes the tenant and goes away until the next marker.",
                    "The mannequin at your door is a scare, not a kill: looking through the peephole or not, the power trips.",
                    "If another threat or a blackout is on when the marker timer ends, the check waits a minute instead of killing you."
                },
                "no marker placed when time ends, or a marker on a tenant he cannot take (a man who is not marked): he comes for you.");
        }

        static void Hacker(PanelLines o, bool leet)
        {
            Entry(o, Names[5],
                "A hacker takes over your screen, then you must win a mini-game in time. Losing costs coins, may wipe your notes, and may give you a virus. "
                + "Browsing fake sites can set one off (a 10% roll, at most every four minutes).",
                "a sting sound, your cursor changes and a skull appears. Your desktop is locked until the game is over.",
                new[]
                {
                    "Buy a VPN: level 1 to 5 lets only 79%, 59%, 39%, 19% or 1% of the hacks through.",
                    "The hacker's countdown stops while you are offline: no hack comes while you are away from the network.",
                    "Buy a Backdoor program before you expect one: block the hack and it pays DOSCoin (it is used up either way).",
                    "Practise the mini-games in the help documents: they cost nothing there.",
                    leet ? "On 1337 a lost hack takes 95% of your coins and always infects you."
                         : "A lost hack takes a share of your coins (usually 20%, sometimes more), and 1 in 5 times your notes are gone."
                },
                null);
        }

        static void Virus(PanelLines o, bool leet)
        {
            Entry(o, Names[6],
                "A virus comes from a lost hack" + (leet ? " (always on 1337)." : " (usually, not always).")
                + " While the computer is on, it keeps taking DOSCoin (more with every virus) and can switch your computer off.",
                "coins dropping on their own and the computer shutting down by itself.",
                new[]
                {
                    "Buy VWipe in the shop: it scans and clears all viruses. During the scan no hack or blackout can start.",
                    "Switching the computer off stops the damage but not the virus."
                },
                null);
        }

        static void Blackout(PanelLines o, bool leet)
        {
            Entry(o, Names[7],
                "The power goes out at random, switching off your computer and the lights" + (leet ? " (about 2.5 times as often on 1337)." : ".")
                + " It does not strike while you are being hacked or another threat is on you; it tries again soon after.",
                "everything goes dark and quiet, the computer is off.",
                new[]
                {
                    "Go to the breaker box and flip the power back on; the next blackout timer only starts then.",
                    "Switch the lights back on: leaving two or more lights off puts you in danger from the cult.",
                    "Turn the computer on again only when the room is safe: the cult likes the dark."
                },
                null);
        }
    }
}
