"""Replays a recorded Crucible session into LOGS/<id>-replay/ in random byte chunks (lines cut in half, quoted fields
split) while CrucibleView follows it; then checks /api/live saw every perf / hitch row and exception exactly once.
usage: python3 -I tests/replay.py SESSION_DIR LOGS_DIR PORT"""
import json, os, random, shutil, sys, time, urllib.request, csv
src, logs, port = sys.argv[1], sys.argv[2], int(sys.argv[3])
dst = os.path.join(logs, "29991231-000000")
shutil.rmtree(dst, ignore_errors=True); os.makedirs(dst)
names = ["perf.csv", "hitch.csv", "events.csv", "loads.csv", "exceptions.csv"]
data = {n: open(os.path.join(src, n), "rb").read() for n in names if os.path.exists(os.path.join(src, n))}
pos = {n: 0 for n in data}
rnd = random.Random(7)
def api(w=3600):
    return json.load(urllib.request.urlopen(f"http://localhost:{port}/api/live?w={w}"))
polls = 0
while any(pos[n] < len(data[n]) for n in data):
    for n in data:
        k = min(len(data[n]) - pos[n], rnd.randint(1, 4000))
        with open(os.path.join(dst, n), "ab") as f: f.write(data[n][pos[n]:pos[n] + k])
        pos[n] += k
    d = api(); polls += 1
    assert d["id"] == "29991231-000000", d["id"]
d = api()
rows = list(csv.DictReader(open(os.path.join(src, "perf.csv"))))
got = [p[0] for p in d["perf"]]
want = [float(r["t_real"]) for r in rows]
print(f"polls {polls}; perf rows {len(got)} / {len(want)} same: {got == want}")
p95 = [p[3] for p in d["perf"]]; wp95 = [float(r["frame_ms_p95"]) if r["frame_ms_p95"] else None for r in rows]
print("p95 column same:", p95 == wp95)
hits = sum(1 for _ in open(os.path.join(src, "hitch.csv"))) - 1 if "hitch.csv" in data else 0
print(f"hitches {d['hitch_count']} / {hits}")
exc = sum(1 for _ in csv.DictReader(open(os.path.join(src, "exceptions.csv")))) if "exceptions.csv" in data else 0
print(f"exceptions {d['exc_total']} / {exc}; loads {len(d['loads'])}; events kept {len(d['events'])}; status {d['status']['kind']}")
shutil.rmtree(dst)
