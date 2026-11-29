using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>Pass/fail checks plus diagnostic facts, written as a small JSON file.</summary>
    internal sealed class SmokeReport
    {
        sealed class Check
        {
            public string Name;
            public bool Pass;
            public string Detail;
        }

        readonly string scenario;
        readonly List<Check> checks = new List<Check>();
        readonly List<KeyValuePair<string, string>> facts = new List<KeyValuePair<string, string>>();
        readonly DateTime started = DateTime.UtcNow;

        public SmokeReport(string scenario)
        {
            this.scenario = scenario;
        }

        public void Add(string name, bool pass, string detail)
        {
            checks.Add(new Check { Name = name, Pass = pass, Detail = detail ?? "" });
            MpLog.Info("smoke check " + name + ": " + (pass ? "PASS" : "FAIL") + (string.IsNullOrEmpty(detail) ? "" : " - " + detail));
        }

        public void Fact(string key, object value)
        {
            string v = value == null ? "null" : Convert.ToString(value, CultureInfo.InvariantCulture);
            facts.Add(new KeyValuePair<string, string>(key, v));
        }

        public bool AllPass
        {
            get
            {
                if (checks.Count == 0) return false;
                foreach (Check c in checks)
                    if (!c.Pass) return false;
                return true;
            }
        }

        public void Write(string path)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"scenario\": ").Append(Q(scenario)).Append(",\n");
            sb.Append("  \"result\": ").Append(Q(AllPass ? "pass" : "fail")).Append(",\n");
            sb.Append("  \"started_utc\": ").Append(Q(started.ToString("u"))).Append(",\n");
            sb.Append("  \"duration_s\": ").Append((DateTime.UtcNow - started).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"pid\": ").Append(System.Diagnostics.Process.GetCurrentProcess().Id).Append(",\n");
            sb.Append("  \"checks\": [\n");
            for (int i = 0; i < checks.Count; i++)
            {
                Check c = checks[i];
                sb.Append("    { \"name\": ").Append(Q(c.Name)).Append(", \"pass\": ").Append(c.Pass ? "true" : "false")
                  .Append(", \"detail\": ").Append(Q(c.Detail)).Append(" }").Append(i < checks.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  ],\n");
            sb.Append("  \"facts\": {\n");
            for (int i = 0; i < facts.Count; i++)
            {
                sb.Append("    ").Append(Q(facts[i].Key)).Append(": ").Append(Q(facts[i].Value)).Append(i < facts.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  }\n}\n");
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path); // the result file appears complete or not at all
            MpLog.Info("smoke result written: " + path + " (" + (AllPass ? "pass" : "fail") + ")");
        }

        static string Q(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
