using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Versus
{
    /// <summary>The two sides of a race (the host referees; both sides play a full world).</summary>
    public enum VersusSide : byte
    {
        Host = 0,
        Guest = 1,
    }

    /// <summary>The host's lobby switch "Death" (owner answer Q2, 10 Nov 2026).</summary>
    public enum VersusDeath : byte
    {
        /// <summary>A death or TIMES UP loses at once (the default).</summary>
        DeathLoses = 0,
        /// <summary>A death puts the player out for a while, with a penalty; TIMES UP compares keys.</summary>
        KnockedOut = 1,
    }

    /// <summary>Where a player is in the race (the rival panel, progress only: owner answer Q6 b).</summary>
    public enum VersusLife : byte
    {
        /// <summary>The world is loading or held before GO.</summary>
        Waiting = 0,
        Playing = 1,
        KnockedOut = 2,
        Dead = 3,
        Finished = 4,
        /// <summary>TIMES UP at 4 AM.</summary>
        TimedOut = 5,
        Left = 6,
    }

    /// <summary>How a side's race ended (its own report, <c>VersusEnd</c>).</summary>
    public enum VersusEndKind : byte
    {
        Ending = 1,
        Death = 2,
        TimesUp = 3,
        Left = 4,
        /// <summary>Not an end: the numbers of a world that was still playing when the race was decided (for the end card's column).</summary>
        Playing = 5,
    }

    /// <summary>The referee's decision.</summary>
    public enum VersusOutcome : byte
    {
        None = 0,
        Win = 1,
        Draw = 2,
        /// <summary>A player left (or crashed) before a result: nobody wins (a crash must not decide a race).</summary>
        NoResult = 3,
    }

    /// <summary>The result as one side reads it (the end card's title).</summary>
    public enum VersusVerdict : byte
    {
        None = 0,
        YouWin = 1,
        YouLose = 2,
        Draw = 3,
        NoResult = 4,
    }

    /// <summary>The subtle cue's in-world sign (owner answer Q5: a quiet sound or a short flicker, never a text).</summary>
    public enum CueSign : byte
    {
        None = 0,
        Sound = 1,
        Flicker = 2,
    }

    public static class VersusNames
    {
        public static VersusSide Other(VersusSide s) { return s == VersusSide.Host ? VersusSide.Guest : VersusSide.Host; }

        public static string Life(VersusLife l)
        {
            switch (l)
            {
                case VersusLife.Waiting: return "loading...";
                case VersusLife.Playing: return "alive";
                case VersusLife.KnockedOut: return "knocked out";
                case VersusLife.Dead: return "dead";
                case VersusLife.Finished: return "finished";
                case VersusLife.TimedOut: return "out (TIMES UP)";
                case VersusLife.Left: return "left";
                default: return "?";
            }
        }

        public static string Verdict(VersusVerdict v)
        {
            switch (v)
            {
                case VersusVerdict.YouWin: return "YOU WIN";
                case VersusVerdict.YouLose: return "YOU LOSE";
                case VersusVerdict.Draw: return "DRAW";
                case VersusVerdict.NoResult: return "NO RESULT";
                default: return "";
            }
        }

        public static string Death(VersusDeath d) { return d == VersusDeath.KnockedOut ? "Knocked out" : "Death loses"; }

        /// <summary>A string read from the wire: capped, never null.</summary>
        public static string Cap(string s, int max)
        {
            if (s == null) return "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        public static float Finite(float f) { return float.IsNaN(f) || float.IsInfinity(f) ? 0f : f; }

        public static double Finite(double f) { return double.IsNaN(f) || double.IsInfinity(f) ? 0 : f; }

        public static T Checked<T>(byte b, string what)
        {
            object v = Enum.ToObject(typeof(T), b);
            if (!Enum.IsDefined(typeof(T), v)) throw new IOException("bad " + what + " " + b);
            return (T)v;
        }
    }

    /// <summary>
    /// The attack prices in DOS coins (owner answer Q3 b: attacks cost the game's money; the table is a host setting). The default
    /// is <see cref="DefaultPerPoint"/> coins per mode B point: the planner's guide of 25 would make a Lucas cost 150 of the 100
    /// starting coins. Config: "knock=10,virus=20,..." (cards left out keep their default).
    /// </summary>
    public sealed class VersusPrices
    {
        public const int DefaultPerPoint = 10;
        public const int MaxPrice = 5000;

        readonly Dictionary<DirectorCard, int> prices = new Dictionary<DirectorCard, int>();

        public VersusPrices()
        {
            foreach (CardDef d in DirectorDeck.All) prices[d.Card] = d.Cost * DefaultPerPoint;
        }

        /// <summary>The card's price; -1 for a card that is not in the deck.</summary>
        public int Of(DirectorCard c)
        {
            int p;
            return prices.TryGetValue(c, out p) ? p : -1;
        }

        public void Set(DirectorCard c, int coins)
        {
            if (!DirectorDeck.Known(c)) return;
            prices[c] = coins < 0 ? 0 : coins > MaxPrice ? MaxPrice : coins;
        }

        public VersusPrices Clone()
        {
            var p = new VersusPrices();
            foreach (KeyValuePair<DirectorCard, int> kv in prices) p.prices[kv.Key] = kv.Value;
            return p;
        }

        public bool SameAs(VersusPrices o)
        {
            if (o == null) return false;
            foreach (CardDef d in DirectorDeck.All) if (Of(d.Card) != o.Of(d.Card)) return false;
            return true;
        }

        /// <summary>"knock=10,message=0,..." in deck order (the config's value).</summary>
        public string Format()
        {
            var sb = new StringBuilder();
            foreach (CardDef d in DirectorDeck.All)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(d.Card.ToString().ToLowerInvariant()).Append('=').Append(Of(d.Card).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads a config value onto the defaults. Unknown cards and bad numbers are skipped and named in <paramref name="errors"/>
        /// (the config may keep the rest).
        /// </summary>
        public static VersusPrices Parse(string text, List<string> errors)
        {
            var p = new VersusPrices();
            if (string.IsNullOrEmpty(text)) return p;
            foreach (string part in text.Split(',', ';'))
            {
                string item = part.Trim();
                if (item.Length == 0) continue;
                int eq = item.IndexOf('=');
                DirectorCard card;
                int coins;
                if (eq <= 0 || !TryCard(item.Substring(0, eq).Trim(), out card)
                    || !int.TryParse(item.Substring(eq + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out coins))
                {
                    if (errors != null) errors.Add(item);
                    continue;
                }
                p.Set(card, coins);
            }
            return p;
        }

        static bool TryCard(string name, out DirectorCard card)
        {
            card = DirectorCard.None;
            foreach (CardDef d in DirectorDeck.All)
                if (string.Equals(d.Card.ToString(), name, StringComparison.OrdinalIgnoreCase))
                {
                    card = d.Card;
                    return true;
                }
            return false;
        }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)DirectorDeck.All.Length);
            foreach (CardDef d in DirectorDeck.All)
            {
                w.Write((byte)d.Card);
                w.Write((ushort)Of(d.Card));
            }
        }

        /// <summary>Reads the table; a card this build does not know is skipped (a later deck), a missing one keeps its default.</summary>
        public static VersusPrices Read(BinaryReader r)
        {
            var p = new VersusPrices();
            int n = r.ReadByte();
            if (n > 64) throw new IOException("too many prices " + n);
            for (int i = 0; i < n; i++)
            {
                var c = (DirectorCard)r.ReadByte();
                int coins = r.ReadUInt16();
                p.Set(c, coins);
            }
            return p;
        }
    }

    /// <summary>
    /// The host's mode D settings (<c>[Versus]</c> in wttg2mp.cfg; owner answers of 10 Nov 2026). Sent at the end of Welcome after the
    /// director settings, in the Steam lobby data (key <c>versus</c>, the death rule) and in every VersusState the host sends after
    /// Ready. The guest shows them read-only.
    /// </summary>
    public sealed class VersusSettings
    {
        /// <summary>2 = protocol 1.13 (<see cref="TipOffPercent"/> at the end; a 1.12 reader ignores the trailing byte).</summary>
        public const byte FormatVersion = 2;

        /// <summary>Q1 a: the same web, copied from the host's world.</summary>
        public bool SameWeb = true;
        /// <summary>Q2: the death rule (the host's switch).</summary>
        public VersusDeath Death = VersusDeath.DeathLoses;
        /// <summary>Q2 "Knocked out": race seconds out of play after a death.</summary>
        public float KnockoutSeconds = 60f;
        /// <summary>Q2: the share of the DOS coins a knock-out costs.</summary>
        public int CoinLossPercent = 30;
        /// <summary>Q2: the share of the notes a knock-out costs (at least one note when there are any and this is above 0).</summary>
        public int NotesLossPercent = 50;
        /// <summary>Q2: a knock-out makes the player forget one found key (its key document is taken away).</summary>
        public bool ForgetKey = true;
        /// <summary>Q4: the game's own threats at this percentage of their single-player rate (100 = as in single player).</summary>
        public int GameThreatPercent = 70;
        /// <summary>Q5: the subtle cue before a lethal attack.</summary>
        public bool Cue = true;
        public float CueLeadMin = 1f;
        public float CueLeadMax = 4f;
        /// <summary>Q5: the share of lethal attacks that come without any sign.</summary>
        public int NoCuePercent = 25;
        /// <summary>Q3 b: the attack prices in DOS coins.</summary>
        public VersusPrices Prices = new VersusPrices();
        /// <summary>Lucas once the victim's game armed him (mode B's Q3 b).</summary>
        public LucasFrom Lucas = LucasFrom.GameArmed;
        public float RespiteLethal = 90f;
        public float RespiteAny = 20f;
        public float OpeningGrace = 120f;
        public float TrapExpiry = 240f;
        /// <summary>The guest waits this long for the host's web before it generates its own (two webs).</summary>
        public float SeedTimeout = 20f;
        public int CountdownSeconds = 3;
        /// <summary>
        /// Owner answer of 10 Nov 2026 (later): the police card is a tip-off. The victim's trace time stays as the game has it; the
        /// police roll at its end hits with the network's chance plus this share of the rest (50: a 30 % network rolls 65 %).
        /// Protocol 1.13, the last field of the settings.
        /// </summary>
        public int TipOffPercent = 50;

        /// <summary>The tip-off's chance of the police roll for a network whose own chance is <paramref name="chance"/> (0..1).</summary>
        public float TippedOffChance(float chance)
        {
            if (float.IsNaN(chance) || chance < 0f) chance = 0f;
            if (chance >= 1f) return chance;
            return chance + (1f - chance) * Clamp(TipOffPercent, 0, 100) / 100f;
        }

        /// <summary>The game's own threat waits are stretched by this factor (Q4: 70 % -> x1.43; 0 % -> no game threats).</summary>
        public float GameThreatWaitFactor
        {
            get { return GameThreatPercent <= 0 ? float.PositiveInfinity : 100f / GameThreatPercent; }
        }

        public VersusSettings Clone()
        {
            var c = (VersusSettings)MemberwiseClone();
            c.Prices = (Prices ?? new VersusPrices()).Clone();
            return c;
        }

        /// <summary>Every number in its range (a bad config entry or wire value cannot break the rules).</summary>
        public VersusSettings Clamped()
        {
            VersusSettings c = Clone();
            if (!Enum.IsDefined(typeof(VersusDeath), c.Death)) c.Death = VersusDeath.DeathLoses;
            if (!Enum.IsDefined(typeof(LucasFrom), c.Lucas)) c.Lucas = LucasFrom.GameArmed;
            c.KnockoutSeconds = Clamp(c.KnockoutSeconds, 10f, 600f);
            c.CoinLossPercent = Clamp(c.CoinLossPercent, 0, 100);
            c.NotesLossPercent = Clamp(c.NotesLossPercent, 0, 100);
            c.GameThreatPercent = Clamp(c.GameThreatPercent, 0, 100);
            c.CueLeadMin = Clamp(c.CueLeadMin, 0f, 10f);
            c.CueLeadMax = Clamp(c.CueLeadMax, c.CueLeadMin, 10f);
            c.NoCuePercent = Clamp(c.NoCuePercent, 0, 100);
            c.RespiteLethal = Clamp(c.RespiteLethal, 0f, 600f);
            c.RespiteAny = Clamp(c.RespiteAny, 0f, 300f);
            c.OpeningGrace = Clamp(c.OpeningGrace, 0f, 900f);
            c.TrapExpiry = Clamp(c.TrapExpiry, 30f, 1800f);
            c.SeedTimeout = Clamp(c.SeedTimeout, 5f, 120f);
            c.CountdownSeconds = Clamp(c.CountdownSeconds, 0, 10);
            c.TipOffPercent = Clamp(c.TipOffPercent, 0, 100);
            return c;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        static float Clamp(float v, float lo, float hi) { return float.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v; }

        /// <summary>
        /// The settings of the engine that runs in each world (mode B's rules with the versus numbers): the game's own threats run
        /// (Q4 a), no winner of its own (the race decides), no text cue (Q5: the versus cue planner gives the subtle sign), no points
        /// (Q3 b: the engine runs with the coin prices as an external price).
        /// </summary>
        public DirectorSettings ToDirector()
        {
            return new DirectorSettings
            {
                Budget = DirectorBudget.Normal,
                Source = DirectorSource.GameAndDirector,
                Lucas = Lucas,
                Cue = HackerCue.None,
                Winner = false,
                StartPoints = 0,
                RespiteLethal = RespiteLethal,
                RespiteAny = RespiteAny,
                OpeningGrace = OpeningGrace,
                TrapExpiry = TrapExpiry,
            }.Clamped();
        }

        public bool SameAs(VersusSettings o)
        {
            return o != null && SameWeb == o.SameWeb && Death == o.Death && KnockoutSeconds == o.KnockoutSeconds
                && CoinLossPercent == o.CoinLossPercent && NotesLossPercent == o.NotesLossPercent && ForgetKey == o.ForgetKey
                && GameThreatPercent == o.GameThreatPercent && Cue == o.Cue && CueLeadMin == o.CueLeadMin && CueLeadMax == o.CueLeadMax
                && NoCuePercent == o.NoCuePercent && (Prices ?? new VersusPrices()).SameAs(o.Prices ?? new VersusPrices()) && Lucas == o.Lucas
                && RespiteLethal == o.RespiteLethal && RespiteAny == o.RespiteAny && OpeningGrace == o.OpeningGrace
                && TrapExpiry == o.TrapExpiry && SeedTimeout == o.SeedTimeout && CountdownSeconds == o.CountdownSeconds
                && TipOffPercent == o.TipOffPercent;
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write(SameWeb);
            w.Write((byte)Death);
            w.Write(KnockoutSeconds);
            w.Write((byte)CoinLossPercent);
            w.Write((byte)NotesLossPercent);
            w.Write(ForgetKey);
            w.Write((byte)GameThreatPercent);
            w.Write(Cue);
            w.Write(CueLeadMin);
            w.Write(CueLeadMax);
            w.Write((byte)NoCuePercent);
            (Prices ?? new VersusPrices()).Write(w);
            w.Write((byte)Lucas);
            w.Write(RespiteLethal);
            w.Write(RespiteAny);
            w.Write(OpeningGrace);
            w.Write(TrapExpiry);
            w.Write(SeedTimeout);
            w.Write((byte)CountdownSeconds);
            w.Write((byte)Clamp(TipOffPercent, 0, 100)); // format 2 (protocol 1.13)
        }

        /// <summary>Reads (and clamps) the settings; new fields go at the end, read only when present.</summary>
        public static VersusSettings Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad versus settings version " + v);
            var s = new VersusSettings();
            s.SameWeb = r.ReadBoolean();
            s.Death = VersusNames.Checked<VersusDeath>(r.ReadByte(), "death rule");
            s.KnockoutSeconds = r.ReadSingle();
            s.CoinLossPercent = r.ReadByte();
            s.NotesLossPercent = r.ReadByte();
            s.ForgetKey = r.ReadBoolean();
            s.GameThreatPercent = r.ReadByte();
            s.Cue = r.ReadBoolean();
            s.CueLeadMin = r.ReadSingle();
            s.CueLeadMax = r.ReadSingle();
            s.NoCuePercent = r.ReadByte();
            s.Prices = VersusPrices.Read(r);
            s.Lucas = (LucasFrom)r.ReadByte();
            s.RespiteLethal = r.ReadSingle();
            s.RespiteAny = r.ReadSingle();
            s.OpeningGrace = r.ReadSingle();
            s.TrapExpiry = r.ReadSingle();
            s.SeedTimeout = r.ReadSingle();
            s.CountdownSeconds = r.ReadByte();
            if (v >= 2) s.TipOffPercent = r.ReadByte(); // a 1.12 peer's settings (format 1) keep the default
            return s.Clamped();
        }

        /// <summary>The Steam lobby's value (an invite shows the death rule before joining).</summary>
        public string LobbyValue { get { return Death == VersusDeath.KnockedOut ? "knockout" : "loses"; } }

        public static bool TryParseDeath(string v, out VersusDeath d)
        {
            d = VersusDeath.DeathLoses;
            if (string.IsNullOrEmpty(v)) return false;
            switch (v.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", ""))
            {
                case "loses":
                case "deathloses": d = VersusDeath.DeathLoses; return true;
                case "knockout":
                case "knockedout": d = VersusDeath.KnockedOut; return true;
                default: return false;
            }
        }

        /// <summary>One line for the lobby and F8.</summary>
        public string Describe()
        {
            var ci = CultureInfo.InvariantCulture;
            string death = Death == VersusDeath.KnockedOut
                ? "Knocked out (" + KnockoutSeconds.ToString("0", ci) + " s, -" + CoinLossPercent + "% coins, -" + NotesLossPercent + "% notes"
                  + (ForgetKey ? ", one key forgotten" : "") + ")"
                : "Death loses";
            return "Death: " + death + "; " + (SameWeb ? "same web" : "own webs") + "; game threats at " + GameThreatPercent + "%"
                + "; cue " + (Cue ? CueLeadMin.ToString("0.#", ci) + "-" + CueLeadMax.ToString("0.#", ci) + " s, " + NoCuePercent + "% none" : "off")
                + "; Lucas " + (Prices ?? new VersusPrices()).Of(DirectorCard.Lucas) + " coins; police tip-off +" + TipOffPercent + "%";
        }
    }

    /// <summary>
    /// A small deterministic random source (SplitMix64) for what both sides and the tests must agree on: the knock-out penalty and
    /// the cue plan. Not <see cref="System.Random"/> (its algorithm is a runtime detail) and not Unity's.
    /// </summary>
    public sealed class VersusRandom
    {
        ulong state;

        public VersusRandom(ulong seed) { state = seed; }

        /// <summary>The seed of one draw: the race seed, the side, what is drawn and its number.</summary>
        public static VersusRandom For(uint raceSeed, VersusSide side, int purpose, int index)
        {
            ulong s = ((ulong)raceSeed << 32) ^ ((ulong)(byte)side << 24) ^ ((ulong)(purpose & 0xFF) << 16) ^ (uint)index;
            var r = new VersusRandom(s);
            r.NextULong(); // one step so neighbouring seeds part at once
            return r;
        }

        public ulong NextULong()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>0 .. n-1 (0 for n &lt;= 1).</summary>
        public int Next(int n)
        {
            if (n <= 1) return 0;
            return (int)(NextULong() % (ulong)n);
        }

        /// <summary>[0, 1).</summary>
        public double NextDouble() { return (NextULong() >> 11) * (1.0 / (1UL << 53)); }
    }
}
