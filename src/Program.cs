using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Crucible.Report;

namespace CrucibleView
{
    // CrucibleView: reads Crucible's session folders from outside the game, with Crucible's own report engine
    // (external/Crucible/src/Report, compiled in), so every verdict and report is the same as in the game.
    public static class Program
    {
        public const string Version = "0.1.0";

        const string Usage =
@"CrucibleView " + Version + @" - outside viewer for KSP2-Crucible sessions

usage: CrucibleView [--logs DIR | --game DIR] [COMMAND]
  serve [--port N] [--no-browser] [--no-outside]
                              local web page (the default with no command): sessions, reports, compare, live;
                              while the game runs it also samples CPU per thread + GPU (--no-outside: don't)
  sessions                    list recorded sessions, newest last
  digest [SESSION]            summary + verdicts of one session (default: newest)
  report SESSION [COMPARE]    write the HTML report (as the game's 'Save report') to --out FILE,
                              default <session>/report-view.html (never overwrites the game's report.html)
  bundle [SESSION]            bug bundle zip (session files, outside readings, report, end view) to --out FILE,
                              default crucible-bundle-<session>.zip in the current folder
SESSION = a folder name from 'sessions' (e.g. 20261212-011402), 'latest', or a full path.
The game is found through Steam; override with --game, the KSP2 environment variable, or --logs.";

        public static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception e) { Console.Error.WriteLine("error: " + e.Message); return 1; }
        }

        static int Run(string[] args)
        {
            string logsArg = null, gameArg = null, outArg = null; int port = 8650; bool browser = true, outside = true;
            var rest = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if ((a == "--logs" || a == "--game" || a == "--out") && i + 1 < args.Length)
                {
                    string v = args[++i];
                    if (a == "--logs") logsArg = v; else if (a == "--game") gameArg = v; else outArg = v;
                }
                else if (a == "--port" && i + 1 < args.Length) port = int.Parse(args[++i], CultureInfo.InvariantCulture);
                else if (a == "--no-browser") browser = false;
                else if (a == "--no-outside") outside = false;
                else if (a == "-h" || a == "--help" || a == "help") { Console.WriteLine(Usage); return 0; }
                else if (a == "--version" || a == "-V") { Console.WriteLine("CrucibleView " + Version + " (Crucible report engine inside)"); return 0; }
                else rest.Add(a);
            }
            if (rest.Count == 0) rest.Add("serve");

            string logs = GameFinder.FindLogs(logsArg, gameArg);
            if (logs == null) { Console.Error.WriteLine("KSP2 not found; give --game DIR or --logs DIR"); return 1; }
            if (!Directory.Exists(logs)) { Console.Error.WriteLine("no Crucible logs at " + logs + " (is Crucible installed and has the game run?)"); return 1; }

            switch (rest[0])
            {
                case "serve": return new Server(new Sessions(logs), GameFinder.FindGame(gameArg)).Run(port, browser, outside);
                case "sessions": return SessionsCmd(logs);
                case "digest": return DigestCmd(Resolve(logs, rest.Count > 1 ? rest[1] : "latest"));
                case "report":
                    if (rest.Count < 2) { Console.Error.WriteLine("report needs a SESSION"); return 2; }
                    return ReportCmd(Resolve(logs, rest[1]), rest.Count > 2 ? Resolve(logs, rest[2]) : null, outArg);
                case "bundle": return BundleCmd(logs, Resolve(logs, rest.Count > 1 ? rest[1] : "latest"), outArg);
                default: Console.Error.WriteLine("unknown command: " + rest[0] + "\n\n" + Usage); return 2;
            }
        }

        public static List<string> SessionDirs(string logs) =>
            Directory.GetDirectories(logs).Where(d => File.Exists(Path.Combine(d, "session.json")) || File.Exists(Path.Combine(d, "events.csv")))
                .OrderBy(d => Path.GetFileName(d), StringComparer.Ordinal).ToList();

        static string Resolve(string logs, string s)
        {
            if (s == "latest")
            {
                var all = SessionDirs(logs);
                if (all.Count == 0) throw new Exception("no sessions in " + logs);
                return all[all.Count - 1];
            }
            if (Directory.Exists(s)) return Path.GetFullPath(s);
            string d = Path.Combine(logs, s);
            if (Directory.Exists(d)) return d;
            throw new Exception("no such session: " + s);
        }

        static int SessionsCmd(string logs)
        {
            Console.WriteLine(logs);
            foreach (string dir in SessionDirs(logs))
            {
                Digest d;
                try { d = Digest.Load(dir); } catch (Exception e) { Console.WriteLine("  " + Path.GetFileName(dir) + "  unreadable: " + e.Message); continue; }
                var v = Verdicts.Build(d);
                int p = v.Count(x => x.Sev == 0), w = v.Count(x => x.Sev == 1);
                string exit = d.CleanExit == true ? "clean exit" : d.CleanExit == false ? "NO clean exit" : "running?";
                double secs = d.Perf != null && d.Perf.Count > 0 ? d.Perf[d.Perf.Count - 1].T - d.Perf[0].T : double.NaN;
                Console.WriteLine("  " + d.Id.PadRight(18) + Ver(d, "Crucible").PadRight(8) + Dur(secs).PadRight(8)
                    + ("loads " + (d.Loads?.Count ?? 0)).PadRight(10) + exit.PadRight(15) + p + " problems, " + w + " warnings");
            }
            return 0;
        }

        static int DigestCmd(string dir)
        {
            Console.Write(DigestText(Digest.Load(dir)));
            return 0;
        }

        // Plain-text digest: the same verdicts the game's report puts first.
        public static string DigestText(Digest d)
        {
            var b = new StringBuilder();
            b.AppendLine("Session " + d.Id + "  (" + d.Dir + ")");
            b.AppendLine("  started " + (d.Started ?? "?") + ", ended " + (d.Ended ?? "-") + ", "
                + (d.CleanExit == true ? "clean exit" : d.CleanExit == false ? "NO clean exit" : "no end recorded (running, or the game died)"));
            if (d.Ver.Count > 0) b.AppendLine("  versions: " + string.Join(", ", d.Ver.Select(kv => kv.Key + " " + kv.Value)));
            if (d.Perf != null && d.Perf.Count > 0)
            {
                var fps = d.Perf.Select(p => p.Fps).Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
                b.AppendLine("  recorded " + Dur(d.Perf[d.Perf.Count - 1].T - d.Perf[0].T) + ", median fps " + (fps.Count > 0 ? fps[fps.Count / 2].ToString("0.#", CultureInfo.InvariantCulture) : "-")
                    + ", hitches " + (d.Hitches < 0 ? "-" : d.Hitches.ToString(CultureInfo.InvariantCulture)));
            }
            b.AppendLine("  scene loads " + (d.Loads?.Count ?? 0) + ", exceptions " + d.ExcTotal + ", flights " + d.Flights.Count);
            var v = Verdicts.Build(d);
            b.AppendLine("Verdicts (" + v.Count + "):");
            foreach (var x in v) b.AppendLine("  " + Verdict.SevName(x.Sev).PadRight(8) + (string.IsNullOrEmpty(x.Mod) ? "" : "[" + x.Mod + "] ") + x.Text);
            return b.ToString();
        }

        static int ReportCmd(string dir, string cmp, string outFile)
        {
            string html = Reports.Render(dir, cmp);
            string path = outFile ?? Path.Combine(dir, "report-view.html");
            File.WriteAllText(path, html, new UTF8Encoding(false));
            Console.WriteLine(path);
            return 0;
        }

        static int BundleCmd(string logs, string dir, string outFile)
        {
            string path = outFile ?? Crash.BundleName(dir);
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write)) Crash.WriteBundle(new Sessions(logs), dir, fs);
            Console.WriteLine(Path.GetFullPath(path));
            return 0;
        }

        // A path for showing on a page: the home folder as ~ (screenshots and shared pages then hold no user name).
        public static string Pretty(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            foreach (var h in new[] { GameFinder.Home(), Environment.GetEnvironmentVariable("USERPROFILE") })
                if (!string.IsNullOrEmpty(h) && path.StartsWith(h.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase)
                    && (path.Length == h.TrimEnd('/', '\\').Length || path[h.TrimEnd('/', '\\').Length] == '/' || path[h.TrimEnd('/', '\\').Length] == '\\'))
                    return "~" + path.Substring(h.TrimEnd('/', '\\').Length);
            return path;
        }

        static string Ver(Digest d, string k) => d.Ver.TryGetValue(k, out var v) ? v : "-";

        public static string Dur(double s)
        {
            if (double.IsNaN(s)) return "-";
            int t = (int)Math.Round(s);
            return t >= 3600 ? (t / 3600) + "h" + (t % 3600 / 60).ToString("00") : (t / 60) + "m" + (t % 60).ToString("00") + "s";
        }
    }
}
