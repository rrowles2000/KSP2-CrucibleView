#!/usr/bin/env bash
# Builds bin/CrucibleView.exe (net472 console exe) from src/ plus Crucible's report engine (external/Crucible/src/Report).
#   CSC=<compiler>   default: csc if on PATH, else Proton's wine-mono Roslyn csc.exe, else mcs
# Run it: mono bin/CrucibleView.exe   (Windows: bin\CrucibleView.exe)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
ENGINE=external/Crucible/src/Report
[ -f "$ENGINE/Reports.cs" ] || { echo "Crucible engine missing: run  git submodule update --init" >&2; exit 1; }
# The engine must stay free of Unity / game references (it is compiled here without them).
if grep -l "UnityEngine\|using Crucible.Core" $(ls "$ENGINE"/*.cs | grep -v ReportPart.cs) >/dev/null 2>&1; then
  echo "engine file uses Unity / Crucible.Core:" >&2; grep -l "UnityEngine\|using Crucible.Core" $(ls "$ENGINE"/*.cs | grep -v ReportPart.cs) >&2; exit 1
fi
mkdir -p bin obj
SRC=$( (find src -name '*.cs'; ls "$ENGINE"/*.cs | grep -v ReportPart.cs) | sort)
REFS="-r:System.dll -r:System.Core.dll -r:System.IO.Compression.dll"
if [ -n "${CSC:-}" ]; then CMD=($CSC)
elif command -v csc >/dev/null; then CMD=(csc)
else
  R=$(find -L "$HOME/.steam/steam/steamapps/common" -path '*wine/mono*Roslyn/csc.exe' 2>/dev/null | sort | tail -1 || true)
  if [ -n "$R" ]; then CMD=(mono "$R"); else CMD=(mcs); fi
fi
FLAGS="-target:exe -optimize+ -nologo -out:bin/CrucibleView.exe"
case "${CMD[*]}" in *csc*) FLAGS="$FLAGS -langversion:9.0";; esac
"${CMD[@]}" $FLAGS $REFS $SRC
echo "Built bin/CrucibleView.exe (engine: Crucible $(git -C external/Crucible describe --tags --always 2>/dev/null || echo '?'))"
