# KSP2-CrucibleView

An outside-the-game viewer for [KSP2-Crucible](https://github.com/rrowles2000/KSP2-Crucible) sessions.

Crucible records each game run into `<KSP2>/mods/Crucible/logs/<session>/`. CrucibleView reads those folders
from outside the game, so it keeps working when the game hangs or crashes, and it costs the game nothing.
It compiles Crucible's own report engine (`external/Crucible`, a git submodule pinned to a Crucible release),
so every verdict and report is the same one the game would give.

Crucible works fully without this. CrucibleView is optional.

![Live page](docs/live.png)

## Status

**v0.1.0, first release.** Sessions list, reports and compare, a live page that follows the running game, CPU per
thread + GPU readings taken from outside the game, an end view for crashes and hangs, and a bug bundle zip.
Tested on Linux, under mono and under Proton, including a game killed mid-flight.
**Windows: untested.** The same exe is meant to run there as is, but nobody has tried it yet: reports welcome
(open an issue with what you saw, and the output of `CrucibleView.exe --version`).

| Step | What | State |
|---|---|---|
| 1 | Repo, build, `sessions` / `digest` / `report` from the command line | done (reports byte-identical to the game's) |
| 2 | Local web page (localhost only): sessions list, report, compare two | done |
| 3 | Live page: follows a running session (frame times, loads, hitches, exceptions) | done |
| 4 | Outside readings: CPU per thread, GPU (nvidia-smi) | done (Linux; Windows untested) |
| 5 | End view (crash / hang) + bug bundle zip; runs under Proton | done (checked with the game killed mid-flight) |
| 6 | Docs, release zip | done (v0.1.0); Windows test still open |

## Install

Download `CrucibleView-<version>.zip` from [Releases](https://github.com/rrowles2000/KSP2-CrucibleView/releases) and
unzip it anywhere (not into the game). You need KSP2 Redux with [Crucible](https://github.com/rrowles2000/KSP2-Crucible)
installed: Crucible records the sessions, CrucibleView only reads them.

- **Windows** (untested): double-click `CrucibleView.exe`. Needs .NET Framework 4.7.2+, which Windows 10 and 11 have.
- **Linux, mono:** `mono CrucibleView.exe` (package `mono-complete` or your distribution's equivalent).
- **Linux, no mono:** `./run-proton.sh` uses a Proton from your Steam libraries (see below).

It opens http://localhost:8650/ in your browser. Leave it running while you play; close it with Ctrl+C.

![Sessions list](docs/sessions.png)

## Use

Run it with no command: it starts the page at http://localhost:8650/ and opens your browser.
The page lists every session (newest first) with its verdict counts. Click one for its report, or pick two and
Compare. "Save as file" downloads the report as one HTML file to attach to a bug report.

```
CrucibleView [serve] [--port N] [--no-browser]   # the web page (the next free port if 8650 is taken)
CrucibleView sessions                  # every recorded session: length, loads, clean exit, problems / warnings
CrucibleView digest [SESSION]          # summary + verdicts (default: the newest session)
CrucibleView report SESSION [COMPARE]  # HTML report, written to <session>/report-view.html or --out FILE
CrucibleView bundle [SESSION]          # bug bundle zip, written to crucible-bundle-<session>.zip or --out FILE
```

Linux: `mono bin/CrucibleView.exe ...`, or with no mono: `./run-proton.sh ...` (below). Windows: `bin\CrucibleView.exe ...` (needs .NET Framework 4.7.2+,
which Windows 10 and 11 already have).

The game folder is found through Steam's library list. Override with `--game DIR`, the `KSP2` environment
variable, or point straight at the logs with `--logs DIR`.

## Live page

`http://localhost:8650/live` follows the newest session while the game writes it (Crucible saves its files every
second). It shows frame time and memory charts with scene loads marked, the latest figures, scene loads, exceptions
grouped by mod, recent hitches and events. A status line on top says what the game is doing:

| Status | Meaning |
|---|---|
| Game running / Loading a scene | new data is arriving |
| Paused for a heap census | Crucible's own pause (it can take minutes), not a fault |
| No new frame data for N s (amber) | one long frame so far; a scene load starts with a frame of up to ~9 s |
| GAME NOT RESPONDING (red) | no data for 20 s (90 s during a scene load) while the game process is alive |
| The game is not running ... no clean exit (red) | crash, kill or power loss; the last data stays on the page |
| Session ended | the game closed cleanly |

Because the viewer runs outside the game, the page keeps working when the game hangs or crashes.

## When the game crashes or hangs

![End view](docs/end.png)

When the game process is gone without a clean exit, or stops sending data while still alive, the live page turns red
and links to two things (the sessions list has them too, as "end" and "zip", for every session without a clean exit):

- **End view** (`/end?s=SESSION`): the last 30 seconds of every file the session wrote, the last exceptions with their
  stacks, the verdicts, and the outside readings up to the end (on a hang they go on past the game's last data).
- **Bug bundle** (`/bundle?s=SESSION`, or `CrucibleView bundle SESSION`): one zip with every file of the session, the
  viewer's outside readings, the full report and the end view, plus a README saying what is in it. Nothing is sent
  anywhere; attach the zip to a bug report yourself. It holds timings, memory, loads, exceptions, the mod list and the
  game / OS versions: no saves, screenshots or personal files.

## Linux without mono: Proton

`./run-proton.sh [command] [options]` runs the same Windows exe under Proton (the newest "Proton N.N" in your Steam
libraries, or `PROTON=<folder>`). It gets its own Proton prefix in `~/.local/share/CrucibleView/proton-prefix`
(made on the first run), never the game's, so it cannot disturb the running game. Under Proton the viewer still
reads the game process and its threads through Linux's `/proc` and runs Linux's `nvidia-smi`, and it saves its
readings in the same folder as a mono run.

## Readings from outside the game

While the game runs, the viewer also samples, once a second:
- **CPU per thread** (Linux: `/proc`; Windows: the process's thread list): the game's main thread as % of one core,
  the job workers and render / DXVK threads summed, the whole game in cores, and the busiest threads by name.
  A main thread near 100% means the game is waiting on that one thread.
- **GPU** (NVIDIA only, through `nvidia-smi` if it is installed): busy %, memory used, temperature, clock, power.

These go into the viewer's own folder, never the game's: `~/.local/share/CrucibleView/sessions/<session>/` on Linux,
`%LOCALAPPDATA%\CrucibleView\sessions\<session>\` on Windows (`threads.csv`, `gpu.csv`, game time in `t_game`).
Turn it off with `--no-outside`.

## Safety

The page listens on this computer only (localhost), answers only requests addressed to localhost, opens only
the session folders it lists itself, and never writes into the game's folders.

## Build

```
git clone --recurse-submodules https://github.com/rrowles2000/KSP2-CrucibleView.git
cd KSP2-CrucibleView
./build.sh                    # Linux: mono (Proton's Roslyn csc if found, else csc, else mcs)
./package.sh                  # build + dist/CrucibleView-<version>.zip (what the release holds)
dotnet build -c Release       # Windows / any .NET SDK (untested so far)
```

The build refuses to run if a file of Crucible's report engine starts using Unity or the game. The engine
has to stay plain C# so that it can be compiled here.

## Licence

MIT, as Crucible.
