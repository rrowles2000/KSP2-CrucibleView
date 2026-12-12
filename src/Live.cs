using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Crucible.Report;

namespace CrucibleView
{
    // Follows one session folder while the game writes it (Crucible flushes every second): reads only the new bytes
    // of each CSV, only up to the last complete line (and never inside a quoted field), opened with full sharing.
    public sealed class Live
    {
        public readonly string Dir, Id;
        readonly Tail perf, hitch, events, loads, excs;
        public readonly List<double[]> Perf = new List<double[]>();   // t, fps, p50, p95, max, gpu_wait, mono, vram, load
        public readonly List<string[]> Events = new List<string[]>(); // t, kind, detail, load
        public readonly List<double[]> Hitches = new List<double[]>(); // t, ms, load
        public readonly List<string[]> Loads = new List<string[]>();   // load, to, seconds, worst, gpu wait, mono before, mono after, vram after
        public readonly Dictionary<string, int[]> ExcCount = new Dictionary<string, int[]>(); // key mod|type|message -> count
        public readonly List<string> ExcOrder = new List<string>();
        public int ExcTotal;
        public DateTime PerfGrewAt = DateTime.UtcNow; // wall clock of the last new perf row
        const int MaxPerf = 3600, MaxEvents = 2000, MaxHitches = 2000;

        public Live(string dir)
        {
            Dir = dir; Id = Path.GetFileName(dir);
            perf = new Tail(Path.Combine(dir, "perf.csv")); hitch = new Tail(Path.Combine(dir, "hitch.csv"));
            events = new Tail(Path.Combine(dir, "events.csv")); loads = new Tail(Path.Combine(dir, "loads.csv"));
            excs = new Tail(Path.Combine(dir, "exceptions.csv"));
        }

        // A followed file got shorter: it was replaced, so everything read from it so far is stale.
        public bool Shrunk()
        {
            foreach (var t in new[] { perf, hitch, events, loads, excs }) if (t.Shrunk()) return true;
            return false;
        }

        public void Poll()
        {
            var t = perf.Read();
            if (t != null && t.Rows.Count > 0)
            {
                int cT = t.Col("t_real"), cF = t.Col("fps"), c50 = t.Col("frame_ms_p50", "ft_p50_ms"), c95 = t.Col("frame_ms_p95", "ft_p95_ms"),
                    cMx = t.Col("frame_ms_max", "ft_max_ms"), cG = t.Col("gpu_wait_ms", "other_ms"), cM = t.Col("mono_mb"), cV = t.Col("vram_mb"), cL = t.Col("load");
                foreach (var r in t.Rows)
                    Perf.Add(new[] { Table.N(r, cT), Table.N(r, cF), Table.N(r, c50), Table.N(r, c95), Table.N(r, cMx), Table.N(r, cG), Table.N(r, cM), Table.N(r, cV), Table.N(r, cL) });
                if (Perf.Count > MaxPerf) Perf.RemoveRange(0, Perf.Count - MaxPerf);
                PerfGrewAt = DateTime.UtcNow;
            }
            t = hitch.Read();
            if (t != null)
            {
                int cT = t.Col("t_real"), cM = t.Col("ft_ms"), cL = t.Col("load");
                foreach (var r in t.Rows) Hitches.Add(new[] { Table.N(r, cT), Table.N(r, cM), Table.N(r, cL) });
                if (Hitches.Count > MaxHitches) Hitches.RemoveRange(0, Hitches.Count - MaxHitches);
            }
            t = events.Read();
            if (t != null)
            {
                int cT = t.Col("t_real"), cK = t.Col("kind"), cD = t.Col("detail"), cL = t.Col("load");
                foreach (var r in t.Rows) Events.Add(new[] { Table.S(r, cT), Table.S(r, cK), Table.S(r, cD), Table.S(r, cL) });
                if (Events.Count > MaxEvents) Events.RemoveRange(0, Events.Count - MaxEvents);
            }
            t = loads.Read();
            if (t != null)
            {
                int[] c = { t.Col("load"), t.Col("to"), t.Col("seconds"), t.Col("worst_frame_first10s_ms"), t.Col("first_gpu_wait_ms"), t.Col("mono_mb_before"), t.Col("mono_mb_after"), t.Col("vram_mb_after") };
                foreach (var r in t.Rows) Loads.Add(c.Select(i => Table.S(r, i)).ToArray());
            }
            t = excs.Read();
            if (t != null)
            {
                int cM = t.Col("mod"), cY = t.Col("type"), cS = t.Col("message");
                foreach (var r in t.Rows)
                {
                    string k = Table.S(r, cM) + "\u0001" + Table.S(r, cY) + "\u0001" + Table.S(r, cS);
                    if (!ExcCount.TryGetValue(k, out var n)) { ExcCount[k] = n = new int[1]; ExcOrder.Add(k); }
                    n[0]++; ExcTotal++;
                }
            }
        }

        // Reads what was appended to a CSV since the last call. The header is kept from the first read.
        sealed class Tail
        {
            readonly string path;
            long offset;
            string header;
            public Tail(string p) { path = p; }
            public bool Shrunk()
            {
                try { return offset > 0 && (!File.Exists(path) || new FileInfo(path).Length < offset); } catch (Exception) { return false; }
            }

            public Table Read()
            {
                if (!File.Exists(path)) return null;
                byte[] buf;
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length == offset) return null;
                        fs.Position = offset;
                        buf = new byte[Math.Min(fs.Length - offset, 64L << 20)];
                        int got = 0;
                        while (got < buf.Length) { int n = fs.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
                        if (got < buf.Length) Array.Resize(ref buf, got);
                    }
                }
                catch (Exception) { return null; }
                // last newline that is outside quotes ('"' and '\n' are single bytes in UTF-8)
                int end = -1; bool inQ = false;
                for (int i = 0; i < buf.Length; i++)
                {
                    if (buf[i] == (byte)'"') inQ = !inQ;
                    else if (buf[i] == (byte)'\n' && !inQ) end = i;
                }
                if (end < 0) return null;
                offset += end + 1;
                string text = Encoding.UTF8.GetString(buf, 0, end + 1);
                if (header == null)
                {
                    int nl = text.IndexOf('\n');
                    header = text.Substring(0, nl).TrimEnd('\r');
                    text = text.Substring(nl + 1);
                }
                return Table.Parse(header + "\n" + text);
            }
        }
    }

    // Live state of the session being followed, as JSON for the live page.
    public sealed class LiveFeed
    {
        // Seconds without a new perf.csv row. Measured 12 Dec (loads flight): the first frame of a scene load is 8-9 s
        // long and Crucible can only write load_start after it, so 5 s alone gave a false alarm at every load.
        const int StallS = 5, HungS = 20, HungLoadingS = 90;
        readonly Sessions sessions;
        readonly Outside outside;
        Live live;
        public LiveFeed(Sessions s, Outside o) { sessions = s; outside = o; }

        public string Json(string want, double window)
        {
            Live l;
            lock (this)
            {
                string dir = sessions.Dir(string.IsNullOrEmpty(want) ? "latest" : want);
                if (dir == null) return "{\"id\":null}";
                if (live == null || live.Dir != dir || live.Shrunk()) live = new Live(dir);
                l = live;
                l.Poll();
                return Build(l, want, window);
            }
        }

        string Build(Live l, string want, double window)
        {
            var j = new Json();
            j.Open();
            j.Str("id", l.Id); j.Bool("following", string.IsNullOrEmpty(want));
            double last = l.Perf.Count > 0 ? l.Perf[l.Perf.Count - 1][0] : double.NaN;
            j.Num("t_last", last);

            // status
            bool ended = false; bool? clean = null;
            string sj = Table.ReadText(Path.Combine(l.Dir, "session.json"));
            if (sj != null)
            {
                try
                {
                    var o = MiniJson.Parse(sj);
                    ended = !string.IsNullOrEmpty(MiniJson.Text(MiniJson.Find(o, "ended")));
                    string ce = MiniJson.Text(MiniJson.Find(o, "clean_exit"));
                    if (ce == "True" || ce == "true") clean = true; else if (ce == "False" || ce == "false") clean = false;
                }
                catch (Exception) { }
            }
            int pid = GameProcess.Pid();
            double quiet = (DateTime.UtcNow - l.PerfGrewAt).TotalSeconds;
            bool newer = sessions.Dir("latest") != l.Dir;
            string loadingSince = null;
            for (int i = l.Events.Count - 1; i >= 0; i--)
            {
                string k = l.Events[i][1];
                if (k == "load_end") break;
                if (k == "load_start") { loadingSince = l.Events[i][0]; break; }
            }
            // A heap census pauses the game on purpose (Crucible: toast "Heap census 'x' running ..." then a heap event).
            bool census = false;
            for (int i = l.Events.Count - 1; i >= 0; i--)
            {
                string k = l.Events[i][1], dt = l.Events[i][2];
                if (k == "heap" || (k == "toast" && dt.StartsWith("Heap census", StringComparison.Ordinal) && dt.Contains(" done"))) break;
                if (k == "toast" && dt.StartsWith("Heap census", StringComparison.Ordinal) && dt.Contains(" running")) { census = true; break; }
            }
            string kind, text;
            if (ended && clean == true) { kind = "ended"; text = "Session ended: the game closed cleanly."; }
            else if (ended) { kind = "died"; text = "Session ended without a clean exit."; }
            else if (newer) { kind = "ended"; text = "A newer session exists; this one is over."; }
            else if (pid == 0) { kind = "died"; text = "The game is not running, and this session has no clean exit: it crashed, was killed, or lost power. The last data is below."; }
            else if (census && quiet <= 600) { kind = "loading"; text = "Paused for a heap census (Crucible's own pause, can take minutes): " + quiet.ToString("0", CultureInfo.InvariantCulture) + " s so far."; }
            else if (quiet > (loadingSince != null ? HungLoadingS : HungS))
            { kind = "hung"; text = "GAME NOT RESPONDING: no new frame data for " + quiet.ToString("0", CultureInfo.InvariantCulture) + " s" + (loadingSince != null ? " (during a scene load)" : "") + ". The process is still alive."; }
            else if (quiet > StallS)
            { kind = "stall"; text = "No new frame data for " + quiet.ToString("0", CultureInfo.InvariantCulture) + " s: one long frame so far (a scene load starts with a frame of up to ~9 s). 'Not responding' after " + (loadingSince != null ? HungLoadingS : HungS) + " s."; }
            else if (loadingSince != null) { kind = "loading"; text = "Loading a scene..."; }
            else { kind = "running"; text = "Game running."; }
            j.Key("status"); j.Open(); j.Str("kind", kind); j.Str("text", text); j.Num("quiet_s", quiet); j.Num("pid", pid); j.Close();

            // perf in the window
            j.Key("perf"); j.Arr();
            foreach (var p in l.Perf) if (double.IsNaN(last) || p[0] >= last - window) j.Row(p);
            j.EndArr();
            j.Key("events"); j.Arr();
            int from = Math.Max(0, l.Events.Count - 60);
            for (int i = 0; i < l.Events.Count; i++)
            {
                var e = l.Events[i];
                bool line = e[1] == "load_start" || e[1] == "load_end" || e[1] == "mark";
                double t = Table.N(e, 0);
                if (i >= from || (line && !double.IsNaN(last) && t >= last - window)) j.Row(e);
            }
            j.EndArr();
            double worst = 0; foreach (var h in l.Hitches) worst = Math.Max(worst, h[1]);
            j.Num("hitch_count", l.Hitches.Count); j.Num("hitch_worst", l.Hitches.Count > 0 ? worst : double.NaN);
            j.Key("hitches"); j.Arr();
            foreach (var h in l.Hitches.Skip(Math.Max(0, l.Hitches.Count - 15))) j.Row(h);
            j.EndArr();
            j.Key("loads"); j.Arr(); foreach (var r in l.Loads) j.Row(r); j.EndArr();
            j.Num("exc_total", l.ExcTotal);
            j.Key("exc"); j.Arr();
            foreach (var k in l.ExcOrder.OrderByDescending(x => l.ExcCount[x][0]).Take(30))
            {
                var parts = k.Split('\u0001');
                j.Row(new[] { parts[0], parts[1], parts[2], l.ExcCount[k][0].ToString(CultureInfo.InvariantCulture) });
            }
            j.EndArr();
            // readings from outside the game (CPU per thread, GPU)
            var os = outside.Snapshot(l.Id);
            j.Key("outside"); j.Open();
            j.Str("status", os.Status); j.Str("gpu", os.Gpu);
            j.Key("pts"); j.Arr();
            foreach (var p in os.Pts)
                if (double.IsNaN(last) || p.T >= last - window - 2)
                    j.Row(new[] { p.T, p.Main, p.ProcCores, p.Job, p.Gfx, p.SysCores, p.GpuUtil, p.Vram, p.Temp, p.Clock, p.Power });
            j.EndArr();
            j.Key("top"); j.Arr();
            foreach (var t in os.Top) j.Row(new[] { t.Item1.ToString("0.0", CultureInfo.InvariantCulture), t.Item2.ToString(CultureInfo.InvariantCulture), t.Item3 });
            j.EndArr();
            j.Close();
            j.Close();
            return j.ToString();
        }
    }

    // Minimal JSON writer (net472 has none without extra assemblies).
    sealed class Json
    {
        readonly StringBuilder b = new StringBuilder();
        bool first = true;
        void Sep() { if (!first) b.Append(','); first = false; }
        public void Open() { Sep(); b.Append('{'); first = true; }
        public void Close() { b.Append('}'); first = false; }
        public void Arr() { b.Append('['); first = true; }
        public void EndArr() { b.Append(']'); first = false; }
        public void Key(string k) { Sep(); Q(k); b.Append(':'); first = true; }
        public void Str(string k, string v) { Key(k); if (v == null) b.Append("null"); else Q(v); first = false; }
        public void Bool(string k, bool v) { Key(k); b.Append(v ? "true" : "false"); first = false; }
        public void Num(string k, double v) { Key(k); N(v); first = false; }
        public void Row(double[] r) { Sep(); b.Append('['); for (int i = 0; i < r.Length; i++) { if (i > 0) b.Append(','); N(r[i]); } b.Append(']'); }
        public void Row(string[] r) { Sep(); b.Append('['); for (int i = 0; i < r.Length; i++) { if (i > 0) b.Append(','); Q(r[i] ?? ""); } b.Append(']'); }
        void N(double v) { b.Append(double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("R", CultureInfo.InvariantCulture)); }
        void Q(string s)
        {
            b.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < 0x20 || c == '<' || c == '>' || c == '&' || c == '\u2028' || c == '\u2029') b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            b.Append('"');
        }
        public override string ToString() => b.ToString();
    }
}
