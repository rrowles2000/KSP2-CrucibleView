using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Crucible.Report;
using static Crucible.Report.Html;

namespace CrucibleView
{
    // What a session looked like at its end: the last 30 s of every file (game clock t_real), the last exceptions with
    // their stacks, and the outside readings up to the end. For a game that died or hung; works on any session.
    // Bug bundle: one zip of the session folder + the viewer's outside CSVs + the report + this page.
    public static class Crash
    {
        public const double WindowS = 30;
        // Files with no game clock column: the last rows of each are shown.
        const int TailRows = 10, TailLines = 30, LastExceptions = 20;

        // The newest game time found in any of the session's time-stamped CSVs.
        public static double EndTime(string dir)
        {
            double end = double.NaN;
            foreach (string f in Csvs(dir))
            {
                var t = Table.Read(f);
                if (t == null) continue;
                int c = t.Col("t_real");
                if (c < 0) continue;
                foreach (var r in t.Rows) { double v = Table.N(r, c); if (!double.IsNaN(v) && (double.IsNaN(end) || v > end)) end = v; }
            }
            return end;
        }

        static IEnumerable<string> Csvs(string dir) =>
            Directory.GetFiles(dir, "*.csv").Where(f => !Path.GetFileName(f).StartsWith("scripts-", StringComparison.Ordinal))
                .OrderBy(f => Order(Path.GetFileName(f))).ThenBy(f => f, StringComparer.Ordinal);

        // Most telling first.
        static int Order(string name)
        {
            switch (name)
            {
                case "events.csv": return 0;
                case "exceptions.csv": return 1;
                case "hitch.csv": return 2;
                case "perf.csv": return 3;
                case "loads.csv": return 4;
                case "flight.csv": return 5;
                case "leaks.csv": return 6;
                default: return 9;
            }
        }

        public static string View(Sessions sessions, string dir, bool forBundle = false)
        {
            string id = Path.GetFileName(dir);
            var b = new StringBuilder(Style);
            if (!forBundle)
                b.Append("<p class=\"bar\"><a href=\"/\">&larr; Sessions</a><a href=\"/report?s=" + Uri.EscapeDataString(id) + "\">Full report</a>"
                    + "<a href=\"/live?s=" + Uri.EscapeDataString(id) + "\">Live page</a>"
                    + "<a class=\"btn\" href=\"/bundle?s=" + Uri.EscapeDataString(id) + "\">Save bug bundle (zip)</a></p>");
            b.Append("<h1>End of session " + Esc(id) + "</h1>");

            Digest d = null;
            try { d = Digest.Load(dir); } catch (Exception) { }
            double end = EndTime(dir);
            string state;
            bool running = !forBundle && d?.CleanExit == null && GameProcess.Pid() != 0 && sessions.Dir("latest") == dir;
            if (d?.CleanExit == true) state = "<span class=\"good\">The game closed cleanly.</span>";
            else if (d?.CleanExit == false) state = "<span class=\"bad\">The session ended without a clean exit.</span>";
            else if (running) state = "<span class=\"warn\">The game is still running (this is the newest session): the page shows its latest 30 s, not an end.</span>";
            else state = "<span class=\"bad\">No end recorded: the game crashed, was killed, hung and was closed, or lost power.</span>";
            b.Append("<p class=\"sub\">" + state + " Last data at game time " + Esc(Clock(end)) + " (" + F(end, "0.0") + " s).</p>");
            if (d != null)
            {
                b.Append("<p class=\"mut\">" + Esc(string.Join(", ", d.Ver.Select(kv => kv.Key + " " + kv.Value))) + "</p>");
                var v = Verdicts.Build(d).Where(x => x.Sev <= 1).ToList();
                if (v.Count > 0)
                {
                    var vt = new Tbl("", "Verdict");
                    foreach (var x in v) vt.Row(x.Sev == 0 ? "<span class=\"bad\">problem</span>" : "<span class=\"warn\">warning</span>",
                        (string.IsNullOrEmpty(x.Mod) ? "" : "<b>[" + Esc(x.Mod) + "]</b> ") + Esc(x.Text));
                    b.Append("<h2>Verdicts</h2>").Append(vt);
                }
            }
            if (double.IsNaN(end)) { b.Append(Missing("No time-stamped data in this session.")); return Page("End of " + id, b.ToString()); }
            double from = end - WindowS;

            // Last exceptions, whole stacks: usually the best lead for a crash.
            var ex = Table.Read(Path.Combine(dir, "exceptions.csv"));
            if (ex != null && ex.Rows.Count > 0)
            {
                b.Append("<h2>Last exceptions</h2><p class=\"mut\">" + ex.Rows.Count + " in the session; the last " + Math.Min(LastExceptions, ex.Rows.Count) + ", newest first.</p>");
                int cT = ex.Col("t_real"), cM = ex.Col("mod"), cY = ex.Col("type"), cS = ex.Col("message"), cK = ex.Col("first_frame_of_stack", "stack");
                var et = new Tbl("Game time", "Mod", "Type", "Message", "Stack");
                foreach (var r in ex.Rows.Skip(Math.Max(0, ex.Rows.Count - LastExceptions)).Reverse())
                    et.RowCls(Table.N(r, cT) >= from ? "recent" : null, Esc(Clock(Table.N(r, cT))), "<b>" + Esc(Table.S(r, cM)) + "</b>", Esc(Table.S(r, cY)),
                        "<span class=\"mono\">" + Esc(Table.S(r, cS)) + "</span>", "<pre>" + Esc(Table.S(r, cK)) + "</pre>");
                b.Append(et);
            }

            b.Append("<h2>Last " + WindowS.ToString("0", CultureInfo.InvariantCulture) + " s of every file</h2><p class=\"mut\">Game time "
                + Esc(Clock(from)) + " to " + Esc(Clock(end)) + ". Files with no game time column: their last rows.</p>");
            foreach (string f in Csvs(dir))
            {
                string name = Path.GetFileName(f);
                if (name == "exceptions.csv") continue;
                var t = Table.Read(f);
                if (t == null) continue;
                int c = t.Col("t_real");
                List<string[]> rows;
                string note;
                if (c >= 0) { rows = t.Rows.Where(r => Table.N(r, c) >= from).ToList(); note = rows.Count + " of " + t.Rows.Count + " rows"; }
                else if (name == "bindings.csv")
                {
                    int cs = t.Col("status");
                    rows = t.Rows.Where(r => Table.S(r, cs) != "OK").ToList(); note = rows.Count + " of " + t.Rows.Count + " bindings not OK";
                }
                else { rows = t.Rows.Skip(Math.Max(0, t.Rows.Count - TailRows)).ToList(); note = "last " + rows.Count + " of " + t.Rows.Count + " rows"; }
                b.Append("<h3>" + Esc(name) + " <span class=\"mut\">(" + Esc(note) + ")</span></h3>");
                b.Append(rows.Count == 0 ? Missing("Nothing in this window.") : Grid(t.Cols, rows));
            }
            foreach (string f in Directory.GetFiles(dir, "*.txt").OrderBy(x => x, StringComparer.Ordinal))
            {
                string text = Table.ReadText(f) ?? "";
                var lines = text.Replace("\r", "").TrimEnd('\n').Split('\n');
                b.Append("<h3>" + Esc(Path.GetFileName(f)) + " <span class=\"mut\">(last " + Math.Min(TailLines, lines.Length) + " lines)</span></h3><pre>"
                    + Esc(string.Join("\n", lines.Skip(Math.Max(0, lines.Length - TailLines)))) + "</pre>");
            }

            // Outside readings: they keep going after the game's own files stop (a hang), so their own end is used.
            string od = Path.Combine(Outside.DataDir(), "sessions", id);
            b.Append("<h2>Readings from outside the game</h2>");
            bool any = false;
            foreach (string name in new[] { "threads.csv", "gpu.csv" })
            {
                var t = Table.Read(Path.Combine(od, name));
                if (t == null || t.Rows.Count == 0) continue;
                any = true;
                int c = t.Col("t_game");
                double oend = double.NaN;
                foreach (var r in t.Rows) { double v = Table.N(r, c); if (!double.IsNaN(v) && (double.IsNaN(oend) || v > oend)) oend = v; }
                var rows = t.Rows.Where(r => Table.N(r, c) >= Math.Min(from, oend - WindowS)).ToList();
                string after = !double.IsNaN(oend) && oend > end + 2 ? ", sampled " + F(oend - end, "0") + " s past the game's last data (the process was alive)" : "";
                b.Append("<h3>" + Esc(name) + " <span class=\"mut\">(" + rows.Count + " of " + t.Rows.Count + " rows" + Esc(after) + ")</span></h3>");
                string[] cols = t.Cols;
                if (name == "threads.csv") cols = cols.Where(x => x != "top").ToArray();
                b.Append(Grid(t.Cols, rows, cols));
            }
            if (!any) b.Append(Missing("None: CrucibleView was not running while this session was recorded."));
            return Page("End of " + id, b.ToString());
        }

        static string Grid(string[] cols, List<string[]> rows, string[] show = null)
        {
            show = show ?? cols;
            var idx = show.Select(s => Array.IndexOf(cols, s)).ToArray();
            var sb = new StringBuilder("<div class=\"scroll\"><table class=\"grid\"><thead><tr>");
            foreach (var s in show) sb.Append("<th>" + Esc(s) + "</th>");
            sb.Append("</tr></thead><tbody>");
            foreach (var r in rows)
            {
                sb.Append("<tr>");
                foreach (int i in idx)
                {
                    string v = Table.S(r, i);
                    sb.Append(v.Length > 200 ? "<td title=\"" + Esc(v) + "\">" + Esc(v.Substring(0, 200)) + "...</td>" : "<td>" + Esc(v) + "</td>");
                }
                sb.Append("</tr>");
            }
            return sb.Append("</tbody></table></div>").ToString();
        }

        const string Style = "<style>a{color:var(--note)}.bar{font-size:13px;margin:0 0 10px}.bar a{margin-right:14px}"
            + ".btn{padding:3px 10px;border:1px solid var(--line);border-radius:4px;background:var(--card);text-decoration:none}"
            + ".scroll{overflow-x:auto;max-width:100%}table.grid td,table.grid th{font-size:11px;white-space:nowrap;padding:1px 6px}"
            + "pre{white-space:pre-wrap;font-size:11px;margin:0}tr.recent td{background:color-mix(in srgb,var(--bad) 10%,transparent)}h3{font-size:14px;margin:16px 0 4px}.warn{color:var(--warn);font-weight:600}</style>";

        public const string Readme =
@"Crucible bug bundle
===================
Made by CrucibleView from one KSP2-Crucible session.

session/     every file Crucible wrote for this session (CSV files, session.json, flight logs, the game's report.html if any)
outside/     CPU per thread (threads.csv) and GPU (gpu.csv), sampled from outside the game by CrucibleView, if it was running
report.html  the full report, made by Crucible's own report engine
end.html     the last 30 s of every file, the last exceptions with stacks, and the outside readings up to the end

Open the .html files in any web browser. Nothing in here was sent anywhere; share the zip yourself if you want to.
What it holds: frame timings, memory, scene loads, exceptions (with stack frames), the mod list and versions,
the game and OS version. No saves, no screenshots, no personal files.
";

        public static string BundleName(string dir) => "crucible-bundle-" + Path.GetFileName(dir) + ".zip";

        // Writes the zip to a stream (never into the game's folders). Files are read with full sharing, so a session
        // that is still being written can be bundled.
        public static void WriteBundle(Sessions sessions, string dir, Stream to)
        {
            string id = Path.GetFileName(dir);
            using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            {
                Text(zip, "README.txt", Readme.Replace("\r", "").Replace("\n", "\r\n"));
                foreach (string f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
                    Copy(zip, "session/" + Path.GetFileName(f), f);
                string od = Path.Combine(Outside.DataDir(), "sessions", id);
                if (Directory.Exists(od))
                    foreach (string f in Directory.GetFiles(od).OrderBy(x => x, StringComparer.Ordinal))
                        Copy(zip, "outside/" + Path.GetFileName(f), f);
                string rep;
                try { rep = Reports.Render(dir, null); } catch (Exception e) { rep = Page("Report failed", Esc(e.GetType().Name + ": " + e.Message)); }
                Text(zip, "report.html", rep);
                string end;
                try { end = View(sessions, dir, true); } catch (Exception e) { end = Page("End view failed", Esc(e.GetType().Name + ": " + e.Message)); }
                Text(zip, "end.html", end);
            }
        }

        static void Text(ZipArchive zip, string name, string text)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = e.Open()) { var bytes = new UTF8Encoding(false).GetBytes(text); s.Write(bytes, 0, bytes.Length); }
        }

        static void Copy(ZipArchive zip, string name, string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                    e.LastWriteTime = File.GetLastWriteTime(path);
                    using (var s = e.Open()) fs.CopyTo(s);
                }
            }
            catch (Exception ex) { Text(zip, name + ".unreadable.txt", ex.GetType().Name + ": " + ex.Message); }
        }
    }
}
