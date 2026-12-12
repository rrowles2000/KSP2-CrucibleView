using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Crucible.Report;
using static Crucible.Report.Html;

namespace CrucibleView
{
    // HTML pages, in Crucible's own page style (Html.Page / Html.Css).
    public static class Pages
    {
        const string Extra = "<style>a{color:var(--note)}td a{white-space:nowrap}.bar{font-size:13px;margin:0 0 10px}.bar a{color:var(--note);margin-right:14px}"
            + "button{font:inherit;padding:4px 12px;border:1px solid var(--line);background:var(--card);color:var(--fg);border-radius:4px;cursor:pointer}"
            + "td.c{text-align:center;width:1%}.tops{color:var(--mut);font-size:12px}</style>";

        public static string SessionList(Sessions s, string game)
        {
            var ids = s.Ids();
            ids.Reverse(); // newest first
            var b = new StringBuilder(Extra);
            b.Append("<p class=\"bar\"><a href=\"/live\">Live: follow the game &rarr;</a></p><h1>Crucible sessions</h1>");
            b.Append("<p class=\"sub\">" + ids.Count + " sessions in " + Code(Program.Pretty(s.Logs)) + "</p>");
            if (ids.Count == 0)
            {
                b.Append(Missing("No sessions yet. Start the game with Crucible installed; each game start makes one session."));
                return Page("Crucible sessions", b.ToString());
            }
            b.Append("<form method=\"get\" action=\"/report\">");
            b.Append("<p class=\"mut\">Click a session for its report. To compare two: pick <b>this</b> and a <b>baseline</b>, then Compare.</p>");
            var t = new Tbl("This", "Base", "Session", "Length", ">Loads", "Exit", "Redux build", "Crucible", ">Problems", ">Warnings", "First problem / warning");
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                Digest d; List<Verdict> v;
                try { d = s.Get(id, out v); }
                catch (Exception e) { t.Row("", "", Esc(id), "", "", "", "", "", "", "", "<span class=\"bad\">unreadable: " + Esc(e.Message) + "</span>"); continue; }
                int p = v.Count(x => x.Sev == 0), w = v.Count(x => x.Sev == 1);
                var top = v.FirstOrDefault(x => x.Sev <= 1);
                string exit = d.CleanExit == true ? "<span class=\"good\">clean</span>" : d.CleanExit == false ? "<span class=\"bad\">NOT clean</span>" : "<span class=\"mut\">running / died</span>";
                string endLink = " <a href=\"/end?s=" + Uri.EscapeDataString(id) + "\">end</a> <a href=\"/bundle?s=" + Uri.EscapeDataString(id) + "\">zip</a>";
                if (d.CleanExit != true) exit += endLink;
                double secs = d.Perf != null && d.Perf.Count > 0 ? d.Perf[d.Perf.Count - 1].T - d.Perf[0].T : double.NaN;
                t.Row(
                    "<input type=\"radio\" name=\"s\" value=\"" + Esc(id) + "\"" + (i == 0 ? " checked" : "") + ">",
                    "<input type=\"radio\" name=\"cmp\" value=\"" + Esc(id) + "\"" + (i == 1 ? " checked" : "") + ">",
                    "<a href=\"/report?s=" + Uri.EscapeDataString(id) + "\">" + Esc(id) + "</a>",
                    Esc(Program.Dur(secs)), (d.Loads?.Count ?? 0).ToString(CultureInfo.InvariantCulture), exit,
                    Esc(Ver(d, "Redux build")), Esc(Ver(d, "Crucible")),
                    p == 0 ? "0" : "<span class=\"bad\">" + p + "</span>", w.ToString(CultureInfo.InvariantCulture),
                    top == null ? "" : "<span class=\"tops\">" + (string.IsNullOrEmpty(top.Mod) ? "" : "[" + Esc(top.Mod) + "] ") + Esc(top.Text) + "</span>");
            }
            b.Append(t.ToString());
            b.Append("<p><button type=\"submit\">Compare</button></p></form>");
            b.Append("<p class=\"mut\">CrucibleView reads these folders from outside the game; the reports are made by Crucible's own report engine"
                + " (the same as the game's \"Save report\"). Game: " + Code(Program.Pretty(game) ?? "?") + " &middot; CrucibleView " + Program.Version + "</p>");
            return Page("Crucible sessions", b.ToString());
        }

        // The report with a small bar on top (not in the downloaded copy).
        public static string WithBar(string reportHtml, string id, string cmp)
        {
            string q = "s=" + Uri.EscapeDataString(id) + (cmp == null ? "" : "&amp;cmp=" + Uri.EscapeDataString(cmp));
            string bar = Extra + "<p class=\"bar\"><a href=\"/\">&larr; Sessions</a><a href=\"/report?" + q + "&amp;download=1\">Save as file</a></p>";
            int i = reportHtml.IndexOf("<main>", StringComparison.Ordinal);
            return i < 0 ? bar + reportHtml : reportHtml.Insert(i + 6, bar);
        }

        public static string Error(string title, string text) =>
            Page(title, Extra + "<p class=\"bar\"><a href=\"/\">&larr; Sessions</a></p><h1>" + Esc(title) + "</h1><p>" + Esc(text) + "</p>");

        static string Ver(Digest d, string k) => d.Ver.TryGetValue(k, out var v) ? v : "-";
    }
}
