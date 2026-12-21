#!/usr/bin/env bash
set -euo pipefail

REPO="SleepSheepQwQ/rimworld-waylith-dlls"
DLLS=("PortUI.dll" "ModCompatibility.dll")

for VER in 0.0.58 0.0.62; do
  DIR="dlls/${VER}"
  mkdir -p "${DIR}"
  for DLL in "${DLLS[@]}"; do
    URL="https://github.com/${REPO}/releases/download/v${VER}/${DLL}"
    echo "Downloading ${URL}"
    curl -fL --retry 3 --connect-timeout 30 -o "${DIR}/${DLL}" "${URL}"
  done
done

echo "Fetched DLLs:"
find dlls -type f -name '*.dll' -exec ls -l {} \;
