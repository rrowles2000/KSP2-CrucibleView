using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace CrucibleView
{
    // Finds the KSP2 folder and Crucible's logs folder. Order: --logs, --game, KSP2 env var, Steam libraries.
    public static class GameFinder
    {
        const string GameDir = "Kerbal Space Program 2";

        public static bool IsWindows => Path.DirectorySeparatorChar == '\\';

        public static string FindLogs(string logsArg, string gameArg)
        {
            if (!string.IsNullOrEmpty(logsArg)) return logsArg;
            string game = FindGame(gameArg);
            return game == null ? null : Path.Combine(game, "mods", "Crucible", "logs");
        }

        public static string FindGame(string gameArg)
        {
            if (!string.IsNullOrEmpty(gameArg)) return gameArg;
            string env = Environment.GetEnvironmentVariable("KSP2");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            foreach (string lib in SteamLibraries())
            {
                string g = Path.Combine(lib, "steamapps", "common", GameDir);
                if (Directory.Exists(g)) return g;
            }
            return null;
        }

        // Every Steam library: the Steam roots themselves plus the "path" entries of libraryfolders.vdf.
        public static List<string> SteamLibraries()
        {
            var roots = new List<string>();
            if (IsWindows)
            {
                foreach (var v in new[] { "ProgramFiles(x86)", "ProgramFiles" })
                {
                    string pf = Environment.GetEnvironmentVariable(v);
                    if (!string.IsNullOrEmpty(pf)) roots.Add(Path.Combine(pf, "Steam"));
                }
                roots.Add(@"C:\Program Files (x86)\Steam");
            }
            else
            {
                string home = Environment.GetEnvironmentVariable("HOME") ?? "";
                roots.Add(Path.Combine(home, ".steam", "steam"));
                roots.Add(Path.Combine(home, ".local", "share", "Steam"));
                roots.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
            }
            var libs = new List<string>();
            foreach (string r in roots)
            {
                if (!Directory.Exists(r)) continue;
                Add(libs, r);
                string vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        Add(libs, m.Groups[1].Value.Replace("\\\\", "\\"));
                }
                catch (Exception) { }
            }
            return libs;
        }

        static void Add(List<string> libs, string p)
        {
            string full;
            try { full = Path.GetFullPath(p).TrimEnd('/', '\\'); } catch (Exception) { return; }
            foreach (string l in libs) if (string.Equals(l, full, IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;
            libs.Add(full);
        }
    }
}
