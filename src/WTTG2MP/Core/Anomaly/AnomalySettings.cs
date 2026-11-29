using System;
using System.Globalization;
using System.IO;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>
    /// The host's settings of mode E's variant (plan "Rules", decisions R50): the variant, the difficulty preset and the
    /// owner's three switches. They travel at the end of Welcome, in the Steam lobby data and at the start of every
    /// AnomalySnapshot; the guest never chooses them.
    /// </summary>
    public sealed class AnomalySettings
    {
        public const byte FormatVersion = 1;
        public const int MaxCoins = 50;
        public const int DefaultCoins = 10;
        /// <summary>The lock after a wrong report with switch 1 on (owner).</summary>
        public const float LockSeconds = 30f;

        public OperatorVariant Variant = OperatorVariant.Classic;
        public AnomalyDifficulty Difficulty = AnomalyDifficulty.Normal;
        /// <summary>Switch 1: a correct report removes the anomaly, a wrong one locks reporting for 30 s.</summary>
        public bool ReportsClear = true;
        /// <summary>Switch 2: DOS coins per correct report (0 = off, 1-50).</summary>
        public int CoinsPerReport;
        /// <summary>Switch 3: the score card at the end of the run.</summary>
        public bool ShowScore = true;

        public bool On { get { return Variant == OperatorVariant.Anomalies; } }

        public PresetRules Rules { get { return PresetRules.For(Difficulty); } }

        public AnomalySettings Clone()
        {
            return new AnomalySettings { Variant = Variant, Difficulty = Difficulty, ReportsClear = ReportsClear, CoinsPerReport = CoinsPerReport, ShowScore = ShowScore };
        }

        public bool SameAs(AnomalySettings o)
        {
            return o != null && o.Variant == Variant && o.Difficulty == Difficulty && o.ReportsClear == ReportsClear
                && o.CoinsPerReport == CoinsPerReport && o.ShowScore == ShowScore;
        }

        public static int ClampCoins(int c) { return Math.Max(0, Math.Min(MaxCoins, c)); }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write((byte)Variant);
            w.Write((byte)Difficulty);
            w.Write(ReportsClear);
            w.Write((byte)ClampCoins(CoinsPerReport));
            w.Write(ShowScore);
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad anomaly settings version " + v);
            Variant = AnomalyCodec.ReadEnum<OperatorVariant>(r, (int)OperatorVariant.Anomalies);
            Difficulty = AnomalyCodec.ReadEnum<AnomalyDifficulty>(r, (int)AnomalyDifficulty.Hard);
            ReportsClear = r.ReadBoolean();
            int c = r.ReadByte();
            if (c > MaxCoins) throw new IOException("coins per report out of range: " + c);
            CoinsPerReport = c;
            ShowScore = r.ReadBoolean();
            // Do not append fields here: in Welcome this block is followed by the cheat switch (protocol 1.6), so a longer
            // block would be misread by a 1.6 peer. New settings go after the last field of the message that carries them.
        }

        // ---- Steam lobby data

        public const string KeyVariant = "variant";
        public const string KeySettings = "anomaly";
        public const string VariantClassic = "classic";
        public const string VariantAnomalies = "anomalies";

        /// <summary>"variant" value: "classic" or "anomalies".</summary>
        public string LobbyVariant { get { return On ? VariantAnomalies : VariantClassic; } }

        /// <summary>"anomaly" value: difficulty, switch 1, coins, switch 3 ("1,1,10,1").</summary>
        public string LobbyValue
        {
            get
            {
                return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", (int)Difficulty, ReportsClear ? 1 : 0, ClampCoins(CoinsPerReport), ShowScore ? 1 : 0);
            }
        }

        /// <summary>Reads the lobby's two keys; false when the variant key is missing or unknown (an older host = Classic).</summary>
        public static bool TryParseLobby(string variant, string value, out AnomalySettings s)
        {
            s = new AnomalySettings();
            variant = (variant ?? "").Trim();
            if (variant == VariantClassic) return true;
            if (variant != VariantAnomalies) return false;
            s.Variant = OperatorVariant.Anomalies;
            string[] p = (value ?? "").Split(',');
            int d, rc, coins, score;
            if (p.Length >= 4
                && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 2
                && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out rc)
                && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out coins)
                && int.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out score))
            {
                s.Difficulty = (AnomalyDifficulty)d;
                s.ReportsClear = rc != 0;
                s.CoinsPerReport = ClampCoins(coins);
                s.ShowScore = score != 0;
            }
            return true;
        }

        /// <summary>One line for the lobby window and the log.</summary>
        public string Describe()
        {
            if (!On) return "Classic";
            return "Operator + anomalies, " + AnomalyText.Difficulty(Difficulty)
                + (ReportsClear ? ", reports clear (30 s lock)" : ", reports confirm")
                + (CoinsPerReport > 0 ? ", " + CoinsPerReport + " DOS per report" : ", no coins")
                + (ShowScore ? ", score" : ", no score");
        }
    }
}
