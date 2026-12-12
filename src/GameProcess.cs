using System;
using System.Diagnostics;
using System.IO;

namespace CrucibleView
{
    // Is the game process alive? Linux (Proton): a process whose argv[0] ends in KSP2_x64.exe (the Steam / Proton
    // wrappers only carry it as a later argument); also under Proton, via Z:\\proc. Windows: a process named KSP2_x64. Checked at most every 2 s.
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
                pid = GameFinder.LinuxProcs ? FindProc() : FindWindows();
                return pid;
            }
        }

        static int FindWindows()
        {
            try { foreach (var p in Process.GetProcessesByName("KSP2_x64")) return p.Id; } catch (Exception) { }
            return 0;
        }

        // The game process with the most memory if several match (threads.py find_game).
        static int FindProc()
        {
            int best = 0; long bestRss = -1;
            try
            {
                foreach (string d in Directory.GetDirectories(GameFinder.Proc))
                {
                    string name = Path.GetFileName(d);
                    if (name.Length == 0 || name[0] < '0' || name[0] > '9') continue;
                    try
                    {
                        string cmd = File.ReadAllText(Path.Combine(d, "cmdline"));
                        int z = cmd.IndexOf('\0');
                        string argv0 = (z < 0 ? cmd : cmd.Substring(0, z)).TrimEnd();
                        if (!argv0.EndsWith("KSP2_x64.exe", StringComparison.OrdinalIgnoreCase)) continue;
                        long rss = long.Parse(File.ReadAllText(Path.Combine(d, "statm")).Split(' ')[1]);
                        if (rss > bestRss) { bestRss = rss; best = int.Parse(name); }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return best;
        }
    }
}
