#!/usr/bin/env bash
# Fetch the runtime DLLs from the released rimworld-waylith-dlls repo into ./dlls.
# CI calls this before building; local developers may run it once when preparing a checkout.
# Usage: fetch-dlls.sh [TAG] [DEST]   (DEST defaults to ./dlls)
set -euo pipefail

REPO=SleepSheepQwQ/rimworld-waylith-dlls
TAG=${1:-v0.0.62}
DEST=${2:-dlls}
FILES=(
  0Harmony.dll
  AndroidCompat.dll
  Assembly-CSharp.dll
  ModCompatibility.dll
  PortUI.dll
  RimWorld.dll
  UnityStubs.dll
  Waylith.dll
)
if [ "$TAG" = v0.0.62 ]; then
  FILES+=(Waylith.Windowing.dll)
  if [ "${3:-}" = host ]; then
    FILES+=(
      Brutal.Core.{Collections,Common,Logging,Memory,Numerics,Strings}.dll
      Brutal.Vulkan{,.Abstractions,.Vma}.dll
      Brutal.Texture.dll
    )
  fi
fi

mkdir -p "$DEST"
for f in "${FILES[@]}"; do
  if [ -s "$DEST/$f" ]; then
    continue
  fi
  tmp=$(mktemp "$DEST/.$f.XXXXXX")
  if ! curl -fsSL --retry 3 --retry-delay 2 -o "$tmp" \
      "https://github.com/$REPO/releases/download/$TAG/$f"; then
    rm -f "$tmp"
    echo "ERROR: failed to fetch $f from $REPO@$TAG" >&2
    exit 1
  fi
  mv "$tmp" "$DEST/$f"
done

for f in "${FILES[@]}"; do
  [ -s "$DEST/$f" ] || { echo "ERROR: missing $DEST/$f" >&2; exit 1; }
done
ls -l "$DEST"
echo "runtime DLLs ready: ${#FILES[@]} from $REPO@$TAG -> $DEST"
