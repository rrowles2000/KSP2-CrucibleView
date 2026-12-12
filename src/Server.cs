using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Crucible.Report;

namespace CrucibleView
{
    // Local web page: HttpListener on localhost only. Requests whose Host is not localhost / 127.0.0.1 are refused
    // (a web page elsewhere can't reach it through DNS tricks). Read-only: nothing here writes into the game's folders.
    public sealed class Server
    {
        readonly Sessions sessions;
        readonly string game;
        readonly LiveFeed feed;
        int port;

        public Server(Sessions s, string game) { sessions = s; this.game = game; Outside = new Outside(s); feed = new LiveFeed(s, Outside); }
        public readonly Outside Outside;

        public int Run(int wantPort, bool openBrowser, bool sampleOutside = true)
        {
            HttpListener l = null;
            for (port = wantPort; port < wantPort + 20; port++)
            {
                l = new HttpListener();
                l.Prefixes.Add("http://localhost:" + port + "/");
                try { l.Start(); break; }
                catch (Exception) { try { l.Close(); } catch (Exception) { } l = null; }
            }
            if (l == null) { Console.Error.WriteLine("no free port from " + wantPort + " to " + (wantPort + 19)); return 1; }
            string url = "http://localhost:" + port + "/";
            if (sampleOutside) Outside.Start(); else Outside.Status = "off (--no-outside)";
            Console.WriteLine("CrucibleView " + Program.Version + " at " + url + "  (logs: " + sessions.Logs + ")  Ctrl+C to stop");
            if (openBrowser) OpenBrowser(url);
            while (l.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = l.GetContext(); } catch (Exception) { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
            return 0;
        }

        void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request; var res = ctx.Response;
            try
            {
                string host = (req.Headers["Host"] ?? "").ToLowerInvariant();
                if (host != "localhost:" + port && host != "127.0.0.1:" + port) { Send(res, 403, "text/plain", "forbidden"); return; }
                if (req.HttpMethod != "GET") { Send(res, 405, "text/plain", "GET only"); return; }
                var q = Query(req.Url.Query);
                switch (req.Url.AbsolutePath)
                {
                    case "/": Send(res, 200, "text/html", Pages.SessionList(sessions, game)); return;
                    case "/report": Report(res, q); return;
                    case "/live":
                    {
                        string want = q["s"], dir = string.IsNullOrEmpty(want) ? null : sessions.Dir(want);
                        Send(res, 200, "text/html", LivePage.Html(dir == null ? null : Path.GetFileName(dir)));
                        return;
                    }
                    case "/api/live":
                    {
                        double w = 300; double.TryParse(q["w"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out w);
                        if (w < 30 || w > 3600 || double.IsNaN(w)) w = 300;
                        Send(res, 200, "application/json", feed.Json(q["s"], w));
                        return;
                    }
                    case "/end":
                    {
                        string dir = sessions.Dir(q["s"] ?? "latest");
                        if (dir == null) { Send(res, 404, "text/html", Pages.Error("No such session", q["s"] ?? "(none)")); return; }
                        Send(res, 200, "text/html", Crash.View(sessions, dir));
                        return;
                    }
                    case "/bundle":
                    {
                        string dir = sessions.Dir(q["s"] ?? "latest");
                        if (dir == null) { Send(res, 404, "text/html", Pages.Error("No such session", q["s"] ?? "(none)")); return; }
                        var ms = new MemoryStream();
                        Crash.WriteBundle(sessions, dir, ms);
                        res.AddHeader("Content-Disposition", "attachment; filename=\"" + Crash.BundleName(dir) + "\"");
                        Send(res, 200, "application/zip", ms.ToArray());
                        return;
                    }
                    case "/favicon.ico": Send(res, 404, "text/plain", ""); return;
                    default: Send(res, 404, "text/html", Pages.Error("Not found", req.Url.AbsolutePath)); return;
                }
            }
            catch (Exception e)
            {
                try { Send(res, 500, "text/html", Pages.Error("Error", e.GetType().Name + ": " + e.Message)); } catch (Exception) { }
            }
        }

        void Report(HttpListenerResponse res, NameValueCollection q)
        {
            string id = q["s"], cmp = q["cmp"];
            if (cmp == id) cmp = null;
            string dir = sessions.Dir(id);
            if (dir == null) { Send(res, 404, "text/html", Pages.Error("No such session", id ?? "(none)")); return; }
            string cdir = null;
            if (!string.IsNullOrEmpty(cmp))
            {
                cdir = sessions.Dir(cmp);
                if (cdir == null) { Send(res, 404, "text/html", Pages.Error("No such session", cmp)); return; }
            }
            string html = Reports.Render(dir, cdir);
            string realId = Path.GetFileName(dir), realCmp = cdir == null ? null : Path.GetFileName(cdir);
            if (q["download"] == "1")
            {
                res.AddHeader("Content-Disposition", "attachment; filename=\"crucible-report-" + realId + (realCmp == null ? "" : "-vs-" + realCmp) + ".html\"");
                Send(res, 200, "text/html", html);
            }
            else Send(res, 200, "text/html", Pages.WithBar(html, realId, realCmp));
        }

        static NameValueCollection Query(string qs)
        {
            var q = new NameValueCollection();
            foreach (string part in qs.TrimStart('?').Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                string k = eq < 0 ? part : part.Substring(0, eq), v = eq < 0 ? "" : part.Substring(eq + 1);
                q[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
            }
            return q;
        }

        static void Send(HttpListenerResponse res, int code, string type, string body) =>
            Send(res, code, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body));

        static void Send(HttpListenerResponse res, int code, string type, byte[] bytes)
        {
            res.StatusCode = code;
            res.ContentType = type;
            res.AddHeader("Cache-Control", "no-store");
            res.AddHeader("X-Content-Type-Options", "nosniff");
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
            res.OutputStream.Close();
        }

        static void OpenBrowser(string url)
        {
            try
            {
                if (GameFinder.IsWindows) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                else Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false });
            }
            catch (Exception e) { Console.WriteLine("open " + url + " in your browser (" + e.Message + ")"); }
        }
    }
}
