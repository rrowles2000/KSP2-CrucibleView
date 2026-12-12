#!/usr/bin/env bash
# Runs CrucibleView under Proton (Linux, no mono needed): the same Windows exe the release ships.
# It gets its own Proton prefix (never the game's, so it cannot disturb the running game); the game and its threads
# are found through Linux's /proc (drive Z:), readings are saved in the same folder as a mono run.
#   PROTON=<Proton folder>   default: the newest "Proton N.N" in your Steam libraries, else Proton - Experimental
#   CRUCIBLEVIEW_PREFIX=<dir> default: ~/.local/share/CrucibleView/proton-prefix (made on the first run, ~30 s)
# Arguments are passed on: ./run-proton.sh [serve|sessions|digest|report|bundle] [options]
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exe="$here/bin/CrucibleView.exe"; [ -f "$exe" ] || exe="$here/CrucibleView.exe"   # release zip: exe next to the script
[ -f "$exe" ] || { echo "CrucibleView.exe not found (build it: ./build.sh)" >&2; exit 1; }

steam=""
for s in "$HOME/.steam/steam" "$HOME/.local/share/Steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"; do
  [ -d "$s/steamapps" ] && { steam="$s"; break; }
done
[ -n "$steam" ] || { echo "Steam not found" >&2; exit 1; }

if [ -z "${PROTON:-}" ]; then
  libs=("$steam")
  if [ -f "$steam/steamapps/libraryfolders.vdf" ]; then
    while IFS= read -r p; do libs+=("$p"); done < <(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"/\1/p' "$steam/steamapps/libraryfolders.vdf")
  fi
  cands=()
  for l in "${libs[@]}"; do for d in "$l"/steamapps/common/Proton\ [0-9]*; do [ -x "$d/proton" ] && cands+=("$d"); done; done
  if [ ${#cands[@]} -gt 0 ]; then PROTON="$(printf '%s\n' "${cands[@]}" | sort -V | tail -1)"
  else for l in "${libs[@]}"; do [ -x "$l/steamapps/common/Proton - Experimental/proton" ] && PROTON="$l/steamapps/common/Proton - Experimental"; done; fi
fi
[ -n "${PROTON:-}" ] && [ -x "$PROTON/proton" ] || { echo "no Proton found: install one in Steam, or set PROTON=<folder>" >&2; exit 1; }

prefix="${CRUCIBLEVIEW_PREFIX:-${XDG_DATA_HOME:-$HOME/.local/share}/CrucibleView/proton-prefix}"
mkdir -p "$prefix"
export WINEDEBUG="${WINEDEBUG:--all}"
# Make / upgrade the prefix with Proton itself (only when its version changed), then run the exe with Proton's own
# wine directly: 'proton run' does not pass the console output through.
want=$(sed -n 's/^CURRENT_PREFIX_VERSION="\(.*\)"/\1/p' "$PROTON/proton" | head -1)
if [ ! -f "$prefix/pfx/system.reg" ] || [ "$(cat "$prefix/version" 2>/dev/null)" != "$want" ]; then
  echo "Setting up a Proton prefix in $prefix ($(basename "$PROTON"), about 10-30 s) ..." >&2
  STEAM_COMPAT_DATA_PATH="$prefix" STEAM_COMPAT_CLIENT_INSTALL_PATH="$steam" PROTON_LOG=0 \
    "$PROTON/proton" run "$exe" --help >/dev/null 2>&1 || true
fi
export WINEPREFIX="$prefix/pfx"
# Wine does not pass HOME / XDG_DATA_HOME on: name the viewer's folder (same as a mono run's).
export CRUCIBLEVIEW_DATA="${CRUCIBLEVIEW_DATA:-${XDG_DATA_HOME:-$HOME/.local/share}/CrucibleView}"
exec "$PROTON/files/bin/wine" "$exe" "$@" 2> >(grep -v '^wineserver: using server-side' >&2)
