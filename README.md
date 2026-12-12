# KSP2-CrucibleView

An outside-the-game viewer for [KSP2-Crucible](https://github.com/rrowles2000/KSP2-Crucible) sessions.

Crucible records each game run into `<KSP2>/mods/Crucible/logs/<session>/`. CrucibleView reads those folders
from outside the game, so it keeps working when the game hangs or crashes, and it costs the game nothing.
It compiles Crucible's own report engine (`external/Crucible`, a git submodule pinned to a Crucible release),
so every verdict and report is the same one the game would give.

Crucible works fully without this. CrucibleView is optional.

## Status

**Early: step 2 of 6.** Local web page for recorded sessions. The live page for a running game comes next. Not tested on Windows yet.

| Step | What | State |
|---|---|---|
| 1 | Repo, build, `sessions` / `digest` / `report` from the command line | done (reports byte-identical to the game's) |
| 2 | Local web page (localhost only): sessions list, report, compare two | done |
| 3 | Live page: follows a running session (frame times, loads, hitches, exceptions) | - |
| 4 | Outside readings: CPU per thread, GPU (nvidia-smi) | - |
| 5 | Hang / crash view + bug bundle zip | - |
| 6 | Windows test, docs, release zip | - |

## Use

Run it with no command: it starts the page at http://localhost:8650/ and opens your browser.
The page lists every session (newest first) with its verdict counts. Click one for its report, or pick two and
Compare. "Save as file" downloads the report as one HTML file to attach to a bug report.

```
CrucibleView [serve] [--port N] [--no-browser]   # the web page (the next free port if 8650 is taken)
CrucibleView sessions                  # every recorded session: length, loads, clean exit, problems / warnings
CrucibleView digest [SESSION]          # summary + verdicts (default: the newest session)
CrucibleView report SESSION [COMPARE]  # HTML report, written to <session>/report-view.html or --out FILE
```

Linux: `mono bin/CrucibleView.exe ...`. Windows: `bin\CrucibleView.exe ...` (needs .NET Framework 4.7.2+,
which Windows 10 and 11 already have).

The game folder is found through Steam's library list. Override with `--game DIR`, the `KSP2` environment
variable, or point straight at the logs with `--logs DIR`.

## Safety

The page listens on this computer only (localhost), answers only requests addressed to localhost, opens only
the session folders it lists itself, and never writes into the game's folders.

## Build

```
git clone --recurse-submodules https://github.com/rrowles2000/KSP2-CrucibleView.git
cd KSP2-CrucibleView
./build.sh                    # Linux: mono (Proton's Roslyn csc if found, else csc, else mcs)
dotnet build -c Release       # Windows / any .NET SDK (untested so far)
```

The build refuses to run if a file of Crucible's report engine starts using Unity or the game. The engine
has to stay plain C# so that it can be compiled here.

## Licence

MIT, as Crucible.
