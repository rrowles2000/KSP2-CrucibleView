#!/usr/bin/env bash
# Builds CrucibleView and writes dist/CrucibleView-<version>.zip (version from src/Program.cs).
# The zip holds one folder, CrucibleView/: the exe (Windows, mono, Proton), run-proton.sh, README, LICENSE, INSTALL.txt.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
VER="$(sed -n 's/.*const string Version = "\([^"]*\)".*/\1/p' src/Program.cs | head -1)"
[ -n "$VER" ] || { echo "no Version in src/Program.cs" >&2; exit 1; }
./build.sh
STAGE="obj/package/CrucibleView"
rm -rf obj/package; mkdir -p "$STAGE" dist
cp bin/CrucibleView.exe run-proton.sh README.md LICENSE "$STAGE/"
chmod +x "$STAGE/run-proton.sh"
cat > "$STAGE/INSTALL.txt" <<EOT
CrucibleView $VER - outside viewer for KSP2-Crucible sessions

Needs: KSP2 Redux with Crucible installed (it writes the sessions this reads). Put this folder anywhere, not in the game.

Windows (untested so far - reports welcome): double-click CrucibleView.exe. Needs .NET Framework 4.7.2+ (part of Windows 10 / 11).
Linux:   mono CrucibleView.exe        (mono-complete from your distribution)
     or  ./run-proton.sh             (no mono: uses a Proton from your Steam libraries, own prefix)

It opens http://localhost:8650/ in your browser: every session, reports, compare, the live page, and after a
crash or hang the end view and "Save bug bundle". Command line: CrucibleView.exe --help. Full instructions: README.md.
EOT
ZIP="dist/CrucibleView-$VER.zip"
rm -f "$ZIP"
if command -v zip >/dev/null; then (cd obj/package && zip -qr "../../$ZIP" CrucibleView)
else python3 -I - "$ZIP" <<'PY'
import sys, os, zipfile
with zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED) as z:
    for root, _, files in os.walk("obj/package"):
        for f in sorted(files):
            p = os.path.join(root, f); i = zipfile.ZipInfo.from_file(p, os.path.relpath(p, "obj/package"))
            if f.endswith(".sh"): i.external_attr = 0o755 << 16
            with open(p, "rb") as fh: z.writestr(i, fh.read(), zipfile.ZIP_DEFLATED)
PY
fi
echo "Packaged $ZIP ($(du -h "$ZIP" | cut -f1))"
