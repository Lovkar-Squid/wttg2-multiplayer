using System;

namespace WTTG2MP.Game
{
    /// <summary>
    /// Command-line switches (plan sections 3 and 5). They never write the config file, so two instances sharing
    /// BepInEx/config can take different roles.
    ///   -mp-smoke=&lt;scenario&gt;     run an in-game smoke scenario and quit (load, newgame, pair-host, pair-guest)
    ///   -mp-autohost=&lt;port&gt;      host as soon as the title screen is up
    ///   -mp-autojoin=&lt;host:port&gt; join as soon as the title screen is up
    ///   -mp-name=&lt;name&gt;          player name for this process
    ///   -mp-password=&lt;pw&gt;        password for autohost/autojoin
    ///   -mp-nosave               never write or delete the save file in this process (smoke hosts)
    ///   -mp-allow-second-instance  release Unity's single-instance lock so another WTTG2.exe can start (dev)
    ///   -mp-soak-minutes=&lt;n&gt;     length of the soak smoke scenario (default 20)
    ///   -mp-soak-keys=&lt;n&gt;        the soak host discovers n keys at the start (arms the hitman and the cult)
    ///   -mp-mode=&lt;ghost|operator&gt;  session mode for autohost/autojoin (default: the config's mode)
    ///   -mp-trace-threats        log every call into the enemy classes (M4 logging run: scene-wired call orders)
    ///   -mp-anomalies=&lt;on|off&gt;  host, mode Operator: the "Operator + anomalies" variant (default: the config's)
    ///   -mp-anomaly-difficulty=&lt;calm|normal|hard&gt;  host: the anomaly preset for this run only (default: the config's;
    ///                            the anomaly and cheats smokes, so a preset left in the shared config does not change them)
    ///   -mp-cheats=&lt;on|off&gt;     host: the session's cheat switch (default: the config's AllowInMultiplayer; the cheats smoke)
    ///   -mp-director-budget=&lt;slow|normal|fast&gt;  host, mode B: the director's budget preset for this run only (the director smoke)
    ///   -mp-versus-death=&lt;loses|knockout&gt;, -mp-versus-knockout=&lt;s&gt;  host, mode D: the death rule and the knock-out time for this run only (the versus smoke)
    /// </summary>
    internal sealed class CommandLine
    {
        public string Smoke;
        public int AutoHostPort;
        public string AutoJoin;
        public string Name;
        public string Password;
        public bool NoSave;
        public bool AllowSecondInstance;
        public bool TraceThreats;
        public float SoakMinutes;
        public int SoakKeys;
        /// <summary>Mode from -mp-mode, null when not given.</summary>
        public WTTG2MP.Core.Protocol.ModeId? Mode;
        /// <summary>-mp-anomalies=on|off, null when not given.</summary>
        public bool? Anomalies;
        /// <summary>-mp-anomaly-difficulty=calm|normal|hard, null when not given.</summary>
        public WTTG2MP.Core.Anomaly.AnomalyDifficulty? AnomalyDifficulty;
        /// <summary>-mp-cheats=on|off, null when not given.</summary>
        public bool? Cheats;
        /// <summary>-mp-guard-death=ends|down (mode A, M6), null when not given; never written to the config.</summary>
        public bool? GuardDeathEndsRun;
        /// <summary>-mp-versus-death=loses|knockout (mode D, the smoke), null when not given; never written to the config.</summary>
        public WTTG2MP.Core.Versus.VersusDeath? VersusDeath;
        /// <summary>-mp-versus-knockout=&lt;seconds&gt; (mode D, the smoke), null when not given; never written to the config.</summary>
        public float? VersusKnockoutSeconds;
        /// <summary>-mp-director-budget=slow|normal|fast (mode B), null when not given; never written to the config.</summary>
        public WTTG2MP.Core.Director.DirectorBudget? DirectorBudget;

        public static CommandLine Parse(string[] args)
        {
            var c = new CommandLine();
            if (args == null) return c;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string v;
                if (TryValue(a, "-mp-smoke", out v)) c.Smoke = v.ToLowerInvariant();
                else if (TryValue(a, "-mp-autohost", out v)) int.TryParse(v, out c.AutoHostPort);
                else if (TryValue(a, "-mp-autojoin", out v)) c.AutoJoin = v;
                else if (TryValue(a, "-mp-name", out v)) c.Name = v;
                else if (TryValue(a, "-mp-password", out v)) c.Password = v;
                else if (TryValue(a, "-mp-soak-keys", out v)) int.TryParse(v, out c.SoakKeys);
                else if (TryValue(a, "-mp-mode", out v))
                {
                    string m = v.ToLowerInvariant();
                    if (m == "operator" || m == "e") c.Mode = WTTG2MP.Core.Protocol.ModeId.Operator;
                    else if (m == "ghost" || m == "ghosttest") c.Mode = WTTG2MP.Core.Protocol.ModeId.GhostTest;
                    else if (m == "guard" || m == "a") c.Mode = WTTG2MP.Core.Protocol.ModeId.Guard;
                    else if (m == "director" || m == "b") c.Mode = WTTG2MP.Core.Protocol.ModeId.Director;
                    else if (m == "versus" || m == "d") c.Mode = WTTG2MP.Core.Protocol.ModeId.Versus;
                }
                else if (TryValue(a, "-mp-anomaly-difficulty", out v))
                {
                    string m = v.ToLowerInvariant();
                    if (m == "calm") c.AnomalyDifficulty = WTTG2MP.Core.Anomaly.AnomalyDifficulty.Calm;
                    else if (m == "normal") c.AnomalyDifficulty = WTTG2MP.Core.Anomaly.AnomalyDifficulty.Normal;
                    else if (m == "hard") c.AnomalyDifficulty = WTTG2MP.Core.Anomaly.AnomalyDifficulty.Hard;
                }
                else if (TryValue(a, "-mp-anomalies", out v))
                {
                    string m = v.ToLowerInvariant();
                    if (m == "on" || m == "1" || m == "true") c.Anomalies = true;
                    else if (m == "off" || m == "0" || m == "false") c.Anomalies = false;
                }
                else if (TryValue(a, "-mp-cheats", out v))
                {
                    string m = v.ToLowerInvariant();
                    if (m == "on" || m == "1" || m == "true") c.Cheats = true;
                    else if (m == "off" || m == "0" || m == "false") c.Cheats = false;
                }
                else if (TryValue(a, "-mp-guard-death", out v))
                {
                    string m = v.ToLowerInvariant();
                    if (m == "ends" || m == "end" || m == "run") c.GuardDeathEndsRun = true;
                    else if (m == "down" || m == "respawn") c.GuardDeathEndsRun = false;
                }
                else if (TryValue(a, "-mp-director-budget", out v))
                {
                    WTTG2MP.Core.Director.DirectorBudget b;
                    if (WTTG2MP.Core.Director.DirectorSettings.TryParseBudget(v, out b)) c.DirectorBudget = b;
                }
                else if (TryValue(a, "-mp-versus-death", out v))
                {
                    WTTG2MP.Core.Versus.VersusDeath d;
                    if (WTTG2MP.Core.Versus.VersusSettings.TryParseDeath(v, out d)) c.VersusDeath = d;
                }
                else if (TryValue(a, "-mp-versus-knockout", out v))
                {
                    float k;
                    if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out k)) c.VersusKnockoutSeconds = k;
                }
                else if (TryValue(a, "-mp-soak-minutes", out v)) float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c.SoakMinutes);
                else if (string.Equals(a, "-mp-nosave", StringComparison.OrdinalIgnoreCase)) c.NoSave = true;
                else if (string.Equals(a, "-mp-allow-second-instance", StringComparison.OrdinalIgnoreCase)) c.AllowSecondInstance = true;
                else if (string.Equals(a, "-mp-trace-threats", StringComparison.OrdinalIgnoreCase)) c.TraceThreats = true;
            }
            return c;
        }

        static bool TryValue(string arg, string name, out string value)
        {
            value = null;
            if (!arg.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return false;
            value = arg.Substring(name.Length + 1).Trim('"');
            return true;
        }
    }
}
