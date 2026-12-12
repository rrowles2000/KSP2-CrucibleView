using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Crucible.Report;

namespace CrucibleView
{
    // Session folders under Crucible's logs/, with digests cached until a file in the folder changes.
    // Only names from this list are ever opened (a request can't name a path of its own).
    public sealed class Sessions
    {
        public readonly string Logs;
        readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();
        sealed class Entry { public long Stamp; public Digest D; public List<Verdict> V; }

        public Sessions(string logs) { Logs = logs; }

        public List<string> Ids() =>
            Program.SessionDirs(Logs).Select(Path.GetFileName).ToList();

        // Folder of a session id, or null when it is not one of ours.
        public string Dir(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id == "latest") { var all = Ids(); return all.Count == 0 ? null : Path.Combine(Logs, all[all.Count - 1]); }
            return Ids().Contains(id) ? Path.Combine(Logs, id) : null;
        }

        public Digest Get(string id, out List<Verdict> verdicts)
        {
            verdicts = null;
            string dir = Dir(id);
            if (dir == null) return null;
            long stamp = Stamp(dir);
            lock (cache)
            {
                if (cache.TryGetValue(dir, out var e) && e.Stamp == stamp) { verdicts = e.V; return e.D; }
            }
            var d = Digest.Load(dir);
            var v = Verdicts.Build(d);
            lock (cache) cache[dir] = new Entry { Stamp = stamp, D = d, V = v };
            verdicts = v;
            return d;
        }

        // Changes whenever any file in the folder is written, added or removed.
        static long Stamp(string dir)
        {
            long s = 17;
            foreach (var f in new DirectoryInfo(dir).GetFiles())
                unchecked { s = s * 31 + f.Length; s = s * 31 + f.LastWriteTimeUtc.Ticks; s = s * 31 + f.Name.GetHashCode(); }
            return s;
        }
    }
}
