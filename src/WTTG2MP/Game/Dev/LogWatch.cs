using System.Collections.Generic;
using UnityEngine;

namespace WTTG2MP.Game.Dev
{
    /// <summary>
    /// Counts exceptions Unity logs in this process (game code included), so smoke runs can show whether skipped
    /// scheduler methods or mirror calls break scene-wired code on the guest (plan M2 risk).
    /// </summary>
    internal static class LogWatch
    {
        static readonly List<string> first = new List<string>();

        public static int Exceptions { get; private set; }
        public static IList<string> First { get { return first; } }

        public static void Init()
        {
            Application.logMessageReceived += OnLog;
        }

        public static void Reset()
        {
            Exceptions = 0;
            first.Clear();
        }

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception) return;
            Exceptions++;
            if (first.Count < 8)
            {
                string at = stackTrace ?? "";
                int nl = at.IndexOf('\n');
                if (nl > 0) at = at.Substring(0, nl);
                first.Add(condition + (at.Length > 0 ? " @ " + at.Trim() : ""));
            }
        }
    }
}
