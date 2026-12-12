using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Crucible.Report;

namespace CrucibleView
{
    // Readings the game can't take of itself, sampled from outside once a second while the game runs:
    // CPU per thread (Linux /proc/<pid>/task, Windows Process.Threads) and the GPU (nvidia-smi, if present).
    // Saved in the viewer's own folder (never the game's): <data>/sessions/<session id>/threads.csv, gpu.csv.
    // Ported from ksp2-redux tools/liveview/threads.py (same columns and groups).
    public sealed class Outside
    {
        // CRUCIBLEVIEW_DATA overrides (run-proton.sh sets it: Wine passes neither HOME nor XDG_DATA_HOME on, and
        // mono and Proton runs then share one folder). Else Linux $XDG_DATA_HOME or ~/.local/share, Windows %LOCALAPPDATA%.
        public static string DataDir()
        {
            string over = Environment.GetEnvironmentVariable("CRUCIBLEVIEW_DATA");
            if (!string.IsNullOrEmpty(over)) return over.StartsWith("/", StringComparison.Ordinal) ? GameFinder.Unix(over) : over;
            string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME"), home = GameFinder.Home();
            string b = GameFinder.IsWindows && !GameFinder.IsWine ? Environment.GetEnvironmentVariable("LOCALAPPDATA")
                : !string.IsNullOrEmpty(xdg) && xdg.StartsWith("/", StringComparison.Ordinal) ? GameFinder.Unix(xdg)
                : home != null ? Path.Combine(home, ".local", "share") : Environment.GetEnvironmentVariable("LOCALAPPDATA");
            return Path.Combine(b ?? ".", "CrucibleView");
        }

        static bool Alive(int pid)
        {
            if (GameFinder.LinuxProcs) return Directory.Exists(Path.Combine(GameFinder.Proc, pid.ToString(CultureInfo.InvariantCulture)));
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch (Exception) { return false; }
        }

        static readonly (string Name, Regex Rx)[] Groups =
        {
            ("job", new Regex(@"Job\.?Worker|JobWorker|^Worker ?\d|Background ?Job", RegexOptions.IgnoreCase)),
            ("physx", new Regex("PhysX|Physics", RegexOptions.IgnoreCase)),
            ("gfx", new Regex("Gfx|Render|UnityGfx|Graphics", RegexOptions.IgnoreCase)),
            ("dxvk", new Regex("^dxvk|^vkd3d|^dxgi|^nv|threaded-ml|^vk", RegexOptions.IgnoreCase)),
            ("loading", new Regex("Load|AsyncRead|Preload|Asset|Streaming", RegexOptions.IgnoreCase)),
            ("audio", new Regex("Audio|FMOD|Wwise|^PulseHot|^pulse|^alsa", RegexOptions.IgnoreCase)),
            ("gc", new Regex("GC|Finalizer|BDWGC|Boehm", RegexOptions.IgnoreCase)),
        };
        static readonly string[] GroupNames = Groups.Select(g => g.Name).Concat(new[] { "other" }).ToArray();
        public static readonly string[] ThreadCols = new[] { "utc", "t_game", "pid", "threads", "proc_cores", "main_pct", "main_tid", "main_cpu", "main_migr",
            "busiest_name", "busiest_tid", "busiest_pct", "job_n", "job_active" }.Concat(GroupNames.Select(g => g + "_pct")).Concat(new[] { "sys_busy_cores", "top" }).ToArray();
        public static readonly string[] GpuCols = { "utc", "t_game", "gpu_util_pct", "vram_used_mb", "vram_total_mb", "temp_c", "clock_mhz", "power_w" };

        // latest values for the live page
        public sealed class Point { public double T = double.NaN, Main = double.NaN, ProcCores = double.NaN, Job = double.NaN, Gfx = double.NaN, SysCores = double.NaN, GpuUtil = double.NaN, Vram = double.NaN, Temp = double.NaN, Clock = double.NaN, Power = double.NaN; }
        readonly object gate = new object();
        readonly List<Point> points = new List<Point>();
        string pointsSession;
        List<(double Pct, int Tid, string Name)> top = new List<(double, int, string)>();
        public string Status = "starting", GpuStatus = "starting";

        readonly Sessions sessions;
        Thread thread;
        Gpu gpu;

        public Outside(Sessions s) { sessions = s; }

        public void Start()
        {
            thread = new Thread(Loop) { IsBackground = true, Name = "outside" };
            thread.Start();
        }

        // Points of one session (game time), and the busiest threads now.
        public (List<Point> Pts, List<(double, int, string)> Top, string Status, string Gpu) Snapshot(string sessionId)
        {
            lock (gate)
            {
                if (pointsSession != sessionId) return (LoadSaved(sessionId), new List<(double, int, string)>(), Status, GpuStatus);
                return (points.ToList(), top.ToList(), Status, GpuStatus);
            }
        }

        // ------------------------------------------------------------------ sampling loop
        void Loop()
        {
            ThreadReader reader = null; int readerPid = 0;
            CsvOut tcsv = null, gcsv = null; string csvSession = null;
            while (true)
            {
                var next = DateTime.UtcNow.AddSeconds(1);
                try
                {
                    int pid = GameProcess.Pid();
                    if (pid == 0)
                    {
                        Status = "the game is not running";
                        reader = null; readerPid = 0;
                    }
                    else
                    {
                        if (gpu == null) gpu = new Gpu();
                        gpu.Query();
                        GpuStatus = gpu.Status;
                        if (readerPid != pid) { reader = GameFinder.LinuxProcs ? (ThreadReader)new ProcThreads(pid) : new WinThreads(pid); readerPid = pid; }
                        var s = reader.Sample();
                        // session being written now = newest, not ended
                        string sid = null; double tOff = double.NaN;
                        string dir = sessions.Dir("latest");
                        if (dir != null && !Ended(dir)) { sid = Path.GetFileName(dir); tOff = GameClockOffset(dir); }
                        if (sid != csvSession)
                        {
                            tcsv?.Close(); gcsv?.Close(); tcsv = gcsv = null; csvSession = sid;
                            if (sid != null)
                            {
                                string od = Path.Combine(DataDir(), "sessions", sid);
                                Directory.CreateDirectory(od);
                                tcsv = new CsvOut(Path.Combine(od, "threads.csv"), ThreadCols);
                                gcsv = new CsvOut(Path.Combine(od, "gpu.csv"), GpuCols);
                            }
                            lock (gate) { points.Clear(); pointsSession = sid; }
                        }
                        DateTime now = DateTime.UtcNow;
                        double tg = double.IsNaN(tOff) ? double.NaN : (now - Epoch).TotalSeconds - tOff;
                        string utc = now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
                        var p = new Point { T = tg };
                        if (s != null)
                        {
                            Status = "sampling " + s.Rows.Count + " threads of process " + pid;
                            var row = Summarise(pid, s, reader.MainTid(pid, s), out var pt);
                            p = pt; p.T = tg;
                            tcsv?.Write(new[] { utc, F(tg, "0.000") }.Concat(row));
                            lock (gate) top = s.Rows.Take(12).Select(r => (r.Pct, r.Tid, r.Name)).ToList();
                        }
                        var g = gpu.Latest;
                        if (g != null)
                        {
                            p.GpuUtil = g[0]; p.Vram = g[1]; p.Temp = g[3]; p.Clock = g[4]; p.Power = g[5];
                            gcsv?.Write(new[] { utc, F(tg, "0.000") }.Concat(g.Select(v => F(v, "0.##"))));
                        }
                        if (s != null || g != null)
                            lock (gate) { points.Add(p); if (points.Count > 7200) points.RemoveRange(0, points.Count - 7200); }
                    }
                }
                catch (Exception e)
                {
                    // the process list is checked every 2 s: a game that just ended fails here first
                    Status = readerPid != 0 && !Alive(readerPid) ? "the game process ended" : "error: " + e.Message;
                    if (Status == "the game process ended") { reader = null; readerPid = 0; }
                }
                var wait = next - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) Thread.Sleep(wait);
            }
        }

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static bool Ended(string dir)
        {
            string sj = Table.ReadText(Path.Combine(dir, "session.json"));
            if (sj == null) return false;
            try { return !string.IsNullOrEmpty(MiniJson.Text(MiniJson.Find(MiniJson.Parse(sj), "ended"))); } catch (Exception) { return false; }
        }

        // Unix seconds at game time 0: session.json "started" (UTC, whole seconds) is the wall clock of Crucible's
        // "start" event, whose t_real is game time. Error under 1 s (the start time has no fraction).
        static readonly Dictionary<string, double> offsets = new Dictionary<string, double>();
        static double GameClockOffset(string dir)
        {
            lock (offsets) if (offsets.TryGetValue(dir, out var o)) return o;
            try
            {
                var sj = MiniJson.Parse(Table.ReadText(Path.Combine(dir, "session.json")));
                var started = DateTime.Parse(MiniJson.Text(MiniJson.Find(sj, "started")), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                var ev = Table.Read(Path.Combine(dir, "events.csv"));
                int cT = ev.Col("t_real"), cK = ev.Col("kind");
                var st = ev.Rows.FirstOrDefault(r => Table.S(r, cK) == "start");
                if (st == null) return double.NaN;
                double off = (started - Epoch).TotalSeconds - Table.N(st, cT);
                lock (offsets) offsets[dir] = off;
                return off;
            }
            catch (Exception) { return double.NaN; }
        }

        static List<Point> LoadSaved(string sid)
        {
            var res = new List<Point>();
            if (sid == null) return res;
            string od = Path.Combine(DataDir(), "sessions", sid);
            var t = Table.Read(Path.Combine(od, "threads.csv"));
            var g = Table.Read(Path.Combine(od, "gpu.csv"));
            var byT = new SortedDictionary<double, Point>();
            Point At(double tg) { if (!byT.TryGetValue(tg, out var p)) byT[tg] = p = new Point { T = tg }; return p; }
            if (t != null)
            {
                int cT = t.Col("t_game"), cM = t.Col("main_pct"), cP = t.Col("proc_cores"), cJ = t.Col("job_pct"), cG = t.Col("gfx_pct"), cD = t.Col("dxvk_pct"), cS = t.Col("sys_busy_cores");
                foreach (var r in t.Rows) { double tg = Table.N(r, cT); if (double.IsNaN(tg)) continue; var p = At(tg); p.Main = Table.N(r, cM); p.ProcCores = Table.N(r, cP); p.Job = Table.N(r, cJ); p.Gfx = Table.N(r, cG) + Table.N(r, cD); p.SysCores = Table.N(r, cS); }
            }
            if (g != null)
            {
                int cT = g.Col("t_game"), cU = g.Col("gpu_util_pct"), cV = g.Col("vram_used_mb"), cTe = g.Col("temp_c"), cC = g.Col("clock_mhz"), cW = g.Col("power_w");
                foreach (var r in g.Rows)
                {
                    double tg = Table.N(r, cT); if (double.IsNaN(tg)) continue;
                    // a gpu row is written in the same second as its thread row: join on the nearest thread time
                    var key = byT.Keys.Where(k => Math.Abs(k - tg) < 0.5).DefaultIfEmpty(tg).First();
                    var p = At(key); p.GpuUtil = Table.N(r, cU); p.Vram = Table.N(r, cV); p.Temp = Table.N(r, cTe); p.Clock = Table.N(r, cC); p.Power = Table.N(r, cW);
                }
            }
            res.AddRange(byT.Values);
            return res;
        }

        // ------------------------------------------------------------------ summary row (threads.py summarise)
        static IEnumerable<string> Summarise(int pid, Sample s, int main, out Point pt)
        {
            var groups = GroupNames.ToDictionary(g => g, g => 0.0);
            int jobN = 0, jobActive = 0;
            (double Pct, int Tid, string Name, int Cpu, long Migr)? m = null;
            foreach (var r in s.Rows)
            {
                if (r.Tid == main) { m = r; continue; }
                string g = GroupOf(r.Name);
                groups[g] += r.Pct;
                if (g == "job") { jobN++; if (r.Pct > 5) jobActive++; }
            }
            var b = s.Rows.Count > 0 ? s.Rows[0] : (0.0, 0, "", -1, -1L);
            double procCores = s.Rows.Sum(r => r.Pct) / 100;
            pt = new Point { Main = m?.Pct ?? double.NaN, ProcCores = procCores, Job = groups["job"], Gfx = groups["gfx"] + groups["dxvk"], SysCores = s.SysBusyCores };
            string topS = string.Join("|", s.Rows.Take(8).Select(r => r.Name.Replace("|", "/") + "#" + r.Tid + ":" + r.Pct.ToString("0", CultureInfo.InvariantCulture)));
            return new[] { pid.ToString(CultureInfo.InvariantCulture), s.Rows.Count.ToString(CultureInfo.InvariantCulture), F(procCores, "0.00"),
                    m == null ? "" : F(m.Value.Pct, "0.0"), main == 0 ? "" : main.ToString(CultureInfo.InvariantCulture),
                    m == null || m.Value.Cpu < 0 ? "" : m.Value.Cpu.ToString(CultureInfo.InvariantCulture), m == null || m.Value.Migr < 0 ? "" : m.Value.Migr.ToString(CultureInfo.InvariantCulture),
                    b.Item3, b.Item2.ToString(CultureInfo.InvariantCulture), F(b.Item1, "0.0"), jobN.ToString(CultureInfo.InvariantCulture), jobActive.ToString(CultureInfo.InvariantCulture) }
                .Concat(GroupNames.Select(g => F(groups[g], "0.0")))
                .Concat(new[] { F(s.SysBusyCores, "0.00"), topS });
        }

        static string GroupOf(string name)
        {
            foreach (var g in Groups) if (g.Rx.IsMatch(name)) return g.Name;
            return "other";
        }

        static string F(double v, string fmt) => double.IsNaN(v) ? "" : v.ToString(fmt, CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ thread readers
        sealed class Sample { public List<(double Pct, int Tid, string Name, int Cpu, long Migr)> Rows; public double SysBusyCores = double.NaN; }

        abstract class ThreadReader
        {
            public abstract Sample Sample();
            public abstract int MainTid(int pid, Sample s);
        }

        // Linux: /proc/<pid>/task/<tid>/stat (utime + stime in clock ticks, 100 per second on every usual kernel).
        sealed class ProcThreads : ThreadReader
        {
            const double Hz = 100;
            readonly int pid;
            Dictionary<int, (string Name, long Ticks, int Cpu, long Migr)> prev;
            long prevBusy, prevTotal; DateTime prevAt;
            public ProcThreads(int p) { pid = p; }

            public override Sample Sample()
            {
                var now = DateTime.UtcNow;
                var th = new Dictionary<int, (string, long, int, long)>();
                string bse = Path.Combine(GameFinder.Proc, pid.ToString(CultureInfo.InvariantCulture), "task");
                foreach (string d in Directory.GetDirectories(bse))
                {
                    string raw;
                    try { raw = File.ReadAllText(Path.Combine(d, "stat")); } catch (Exception) { continue; } // thread ended
                    int a = raw.IndexOf('('), z = raw.LastIndexOf(')');
                    if (a < 0 || z < a) continue;
                    string name = raw.Substring(a + 1, z - a - 1);
                    var f = raw.Substring(z + 2).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    long ticks = long.Parse(f[11], CultureInfo.InvariantCulture) + long.Parse(f[12], CultureInfo.InvariantCulture);
                    int cpu = f.Length > 36 ? int.Parse(f[36], CultureInfo.InvariantCulture) : -1;
                    long migr = -1;
                    try
                    {
                        foreach (string line in File.ReadLines(Path.Combine(d, "sched")))
                            if (line.StartsWith("se.nr_migrations", StringComparison.Ordinal)) { migr = long.Parse(line.Substring(line.IndexOf(':') + 1).Trim(), CultureInfo.InvariantCulture); break; }
                    }
                    catch (Exception) { }
                    th[int.Parse(Path.GetFileName(d), CultureInfo.InvariantCulture)] = (name, ticks, cpu, migr);
                }
                var sysLine = File.ReadLines(Path.Combine(GameFinder.Proc, "stat")).First().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => long.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                long idle = sysLine[3] + (sysLine.Length > 4 ? sysLine[4] : 0), total = sysLine.Sum(), busy = total - idle;
                var p = prev; var pa = prevAt; long pb = prevBusy, pt = prevTotal;
                prev = th; prevAt = now; prevBusy = busy; prevTotal = total;
                if (p == null) return null;
                double dt = (now - pa).TotalSeconds;
                if (dt <= 0) return null;
                var rows = new List<(double, int, string, int, long)>();
                foreach (var kv in th)
                {
                    p.TryGetValue(kv.Key, out var o);
                    bool had = p.ContainsKey(kv.Key);
                    long dticks = had ? kv.Value.Item2 - o.Ticks : 0;
                    long dmigr = had && kv.Value.Item4 >= 0 && o.Migr >= 0 ? kv.Value.Item4 - o.Migr : -1;
                    rows.Add((100.0 * dticks / Hz / dt, kv.Key, kv.Value.Item1, kv.Value.Item3, dmigr));
                }
                rows.Sort((x, y) => y.Item1 != x.Item1 ? y.Item1.CompareTo(x.Item1) : y.Item2.CompareTo(x.Item2));
                double db = busy - pb, dtot = total - pt;
                return new Sample { Rows = rows, SysBusyCores = dtot > 0 ? Environment.ProcessorCount * db / dtot : double.NaN };
            }

            // Under Proton the first thread (tid == pid) is Unity's main thread; others can carry its name too.
            public override int MainTid(int pid, Sample s)
            {
                if (s.Rows.Any(r => r.Tid == pid)) return pid;
                foreach (var r in s.Rows) if (r.Name.StartsWith("Unity Main", StringComparison.Ordinal) || r.Name == "UnityMain") return r.Tid;
                return 0;
            }
        }

        // Windows: Process.Threads; names from GetThreadDescription (Windows 10 1607+), else "thread". Untested so far.
        sealed class WinThreads : ThreadReader
        {
            readonly int pid;
            Dictionary<int, double> prev; DateTime prevAt; int mainTid;
            readonly Dictionary<int, string> names = new Dictionary<int, string>();
            public WinThreads(int p) { pid = p; }

            [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenThread(int access, bool inherit, int tid);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
            [DllImport("kernel32.dll")] static extern int GetThreadDescription(IntPtr h, out IntPtr desc);
            [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

            static string Name(int tid)
            {
                try
                {
                    IntPtr h = OpenThread(0x0800 /* THREAD_QUERY_LIMITED_INFORMATION */, false, tid);
                    if (h == IntPtr.Zero) return "thread";
                    try
                    {
                        if (GetThreadDescription(h, out var d) >= 0 && d != IntPtr.Zero)
                        {
                            string s = Marshal.PtrToStringUni(d); LocalFree(d);
                            if (!string.IsNullOrEmpty(s)) return s;
                        }
                    }
                    finally { CloseHandle(h); }
                }
                catch (Exception) { }
                return "thread";
            }

            public override Sample Sample()
            {
                var now = DateTime.UtcNow;
                var cur = new Dictionary<int, double>();
                DateTime earliest = DateTime.MaxValue;
                using (var proc = Process.GetProcessById(pid))
                    foreach (ProcessThread t in proc.Threads)
                    {
                        try
                        {
                            cur[t.Id] = t.TotalProcessorTime.TotalSeconds;
                            if (!names.ContainsKey(t.Id)) names[t.Id] = Name(t.Id);
                            var st = t.StartTime; if (st < earliest) { earliest = st; mainTid = t.Id; }
                        }
                        catch (Exception) { }
                    }
                var p = prev; var pa = prevAt; prev = cur; prevAt = now;
                if (p == null) return null;
                double dt = (now - pa).TotalSeconds;
                if (dt <= 0) return null;
                var rows = cur.Select(kv => (100.0 * (p.TryGetValue(kv.Key, out var o) ? kv.Value - o : 0) / dt, kv.Key, names.TryGetValue(kv.Key, out var n) ? n : "thread", -1, -1L)).ToList();
                rows.Sort((x, y) => y.Item1 != x.Item1 ? y.Item1.CompareTo(x.Item1) : y.Item2.CompareTo(x.Item2));
                return new Sample { Rows = rows };
            }

            public override int MainTid(int pid, Sample s) => mainTid;
        }

        // ------------------------------------------------------------------ nvidia-smi (one short call per sample: nothing left running)
        sealed class Gpu
        {
            public double[] Latest; // util %, used MB, total MB, temp C, clock MHz, power W
            public string Status = "starting";
            bool missing;

            // Under Proton the Linux nvidia-smi is started by its Z: path (Wine runs Linux programs it is given).
            const string Query_ = "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu,clocks.gr,power.draw --format=csv,noheader,nounits";

            public void Query()
            {
                Latest = null;
                if (missing) return;
                try
                {
                    string line = GameFinder.IsWine ? QueryWine() : QueryNative();
                    if (line == null) return;
                    var f = line.Split('\n')[0].Split(',').Select(x => double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
                    if (f.Length >= 6) { Latest = f.Take(6).ToArray(); Status = "nvidia-smi"; }
                    else Status = "nvidia-smi gave no readings";
                }
                catch (Exception) { missing = true; Status = "no nvidia-smi (GPU readings need an NVIDIA card and its driver tools)"; }
            }

            string QueryNative()
            {
                var psi = new ProcessStartInfo("nvidia-smi", Query_) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(3000)) { try { p.Kill(); } catch (Exception) { } Status = "nvidia-smi did not answer in 3 s"; return null; }
                    return outTask.Result ?? "";
                }
            }

            // Under Wine a Linux program runs, but its output does not come back through a pipe: the Linux shell writes it
            // to a file in the viewer's folder (renamed when complete), read from drive Z:.
            string QueryWine()
            {
                if (!File.Exists(GameFinder.Unix("/bin/sh"))) { missing = true; Status = "no /bin/sh under Wine"; return null; }
                string dir = DataDir(); Directory.CreateDirectory(dir);
                string win = Path.Combine(dir, "nvidia-smi.txt");
                string unix = win.StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? win.Substring(2).Replace('\\', '/') : null;
                if (unix == null) { missing = true; Status = "viewer folder not on drive Z:"; return null; }
                try { File.Delete(win); } catch (Exception) { }
                string q = "'" + unix.Replace("'", "'\\''") + "'";
                string cmd = "command -v nvidia-smi >/dev/null || { echo NONE > " + q + "; exit; }; nvidia-smi " + Query_ + " > " + q + ".part 2>/dev/null; mv " + q + ".part " + q;
                using (var p = Process.Start(new ProcessStartInfo(GameFinder.Unix("/bin/sh"), "-c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                    p.WaitForExit(3000);
                // the Linux process is not the one Wine waits on: give the file up to 3 s
                for (int i = 0; i < 60 && !File.Exists(win); i++) System.Threading.Thread.Sleep(50);
                if (!File.Exists(win)) { Status = "nvidia-smi did not answer in 3 s"; return null; }
                string text = File.ReadAllText(win);
                if (text.StartsWith("NONE", StringComparison.Ordinal)) { missing = true; Status = "no nvidia-smi (GPU readings need an NVIDIA card and its driver tools)"; return null; }
                return text;
            }
        }

        // ------------------------------------------------------------------ CSV writer (append; header when new)
        sealed class CsvOut
        {
            readonly StreamWriter w;
            public CsvOut(string path, string[] cols)
            {
                bool fresh = !File.Exists(path) || new FileInfo(path).Length == 0;
                w = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
                if (fresh) w.WriteLine(string.Join(",", cols));
            }
            public void Write(IEnumerable<string> cells) => w.WriteLine(string.Join(",", cells.Select(Q)));
            static string Q(string s) => s == null ? "" : s.IndexOfAny(new[] { ',', '"', '\n' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
            public void Close() { try { w.Dispose(); } catch (Exception) { } }
        }
    }
}
