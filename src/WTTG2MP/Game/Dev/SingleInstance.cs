using System;
using System.Runtime.InteropServices;

namespace WTTG2MP.Game.Dev
{
    /// <summary>
    /// WTTG2 is built with Unity's "force single instance": the player creates a named mutex
    /// ("...-SingleInstanceMutex-...") at start-up and a second process that finds it quits at once (exit code 0).
    /// For two instances on one PC (smoke pair, tools/two-instances.ps1) the FIRST process closes its own handle to
    /// that mutex, so the next process can start. No game file is changed. Only with -mp-allow-second-instance.
    /// </summary>
    internal static class SingleInstance
    {
        const int ObjectNameInformation = 1;
        const int ObjectTypeInformation = 2;

        [DllImport("ntdll.dll")]
        static extern int NtQueryObject(IntPtr handle, int infoClass, IntPtr info, int length, out int returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        /// <summary>Returns how many single-instance mutex handles were closed.</summary>
        public static int Release()
        {
            int closed = 0;
            IntPtr buf = Marshal.AllocHGlobal(4096);
            try
            {
                for (long h = 4; h < 0x20000; h += 4)
                {
                    var handle = new IntPtr(h);
                    // Only query names of mutexes: name queries on some pipe/file handles can block.
                    if (QueryString(handle, ObjectTypeInformation, buf) != "Mutant") continue;
                    string name = QueryString(handle, ObjectNameInformation, buf);
                    if (name == null || name.IndexOf("SingleInstanceMutex", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (CloseHandle(handle))
                    {
                        closed++;
                        MpLog.Info("closed Unity single-instance mutex '" + name + "' so a second game instance can start");
                    }
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("could not release the single-instance mutex: " + e.Message);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
            if (closed == 0) MpLog.Warn("no Unity single-instance mutex found; a second instance may refuse to start");
            return closed;
        }

        /// <summary>Reads the UNICODE_STRING at the start of an object information block, or null.</summary>
        static string QueryString(IntPtr handle, int infoClass, IntPtr buf)
        {
            int ret;
            if (NtQueryObject(handle, infoClass, buf, 4096, out ret) != 0) return null;
            int lengthBytes = Marshal.ReadInt16(buf, 0) & 0xFFFF;
            IntPtr str = Marshal.ReadIntPtr(buf, IntPtr.Size); // Buffer follows Length/MaximumLength (+ padding on x64)
            if (lengthBytes == 0 || str == IntPtr.Zero) return "";
            return Marshal.PtrToStringUni(str, lengthBytes / 2);
        }
    }
}
