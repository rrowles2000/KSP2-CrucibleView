using System;
using System.Diagnostics;
using System.IO;

namespace CrucibleView
{
    // Is the game process alive? Linux (Proton): a process whose argv[0] ends in KSP2_x64.exe (the Steam / Proton
    // wrappers only carry it as a later argument). Windows: a process named KSP2_x64. Checked at most every 2 s.
    public static class GameProcess
    {
        static DateTime checkedAt = DateTime.MinValue;
        static int pid;

        public static int Pid()
        {
            lock (typeof(GameProcess))
            {
                if ((DateTime.UtcNow - checkedAt).TotalSeconds < 2) return pid;
                checkedAt = DateTime.UtcNow;
                pid = GameFinder.IsWindows ? FindWindows() : FindProc();
                return pid;
            }
        }

        static int FindWindows()
        {
            try { foreach (var p in Process.GetProcessesByName("KSP2_x64")) return p.Id; } catch (Exception) { }
            return 0;
        }

        static int FindProc()
        {
            try
            {
                foreach (string d in Directory.GetDirectories("/proc"))
                {
                    string name = Path.GetFileName(d);
                    if (name.Length == 0 || name[0] < '0' || name[0] > '9') continue;
                    string cmd;
                    try { cmd = File.ReadAllText(Path.Combine(d, "cmdline")); } catch (Exception) { continue; }
                    int z = cmd.IndexOf('\0');
                    string argv0 = z < 0 ? cmd : cmd.Substring(0, z);
                    if (argv0.EndsWith("KSP2_x64.exe", StringComparison.OrdinalIgnoreCase)) return int.Parse(name);
                }
            }
            catch (Exception) { }
            return 0;
        }
    }
}
