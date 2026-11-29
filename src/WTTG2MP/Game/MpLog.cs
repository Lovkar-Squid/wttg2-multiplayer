using System;
using System.IO;
using BepInEx.Logging;

namespace WTTG2MP.Game
{
    /// <summary>
    /// Logs to the BepInEx log and to a per-process file BepInEx/wttg2mp/log-&lt;pid&gt;.txt (a second game instance may
    /// not get LogOutput.log when the first one holds it).
    /// </summary>
    internal static class MpLog
    {
        static ManualLogSource source;
        static StreamWriter file;
        static readonly object Sync = new object();

        public static string FilePath { get; private set; }

        public static void Init(ManualLogSource logSource, string dir)
        {
            source = logSource;
            try
            {
                Directory.CreateDirectory(dir);
                FilePath = Path.Combine(dir, "log-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".txt");
                file = new StreamWriter(FilePath, false);
                file.AutoFlush = true;
            }
            catch (Exception e)
            {
                logSource.LogWarning("could not open the mod log file: " + e.Message);
            }
        }

        public static void Info(string msg)
        {
            if (source != null) source.LogInfo(msg);
            Write("INFO", msg);
        }

        public static void Warn(string msg)
        {
            if (source != null) source.LogWarning(msg);
            Write("WARN", msg);
        }

        public static void Error(string msg)
        {
            if (source != null) source.LogError(msg);
            Write("ERROR", msg);
        }

        static void Write(string level, string msg)
        {
            lock (Sync)
            {
                if (file == null) return;
                try
                {
                    file.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + msg);
                }
                catch (Exception) { }
            }
        }
    }
}
