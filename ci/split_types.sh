#!/usr/bin/env bash
# Split each fully-decompiled assembly into out/<ver>/<DLL>/types/<Type>.cs so
# downstream agents can read one type at a time without grepping huge files.
# Usage: split_types.sh <out-dir>   (e.g. out/062)
set -euo pipefail

BASE="${1:-out}"
shopt -s nullglob
count=0
for dll in "${BASE}"/*/; do
  [ -d "${dll}" ] || continue
  name="$(basename "${dll}")"
  types="${dll}types"
  mkdir -p "${types}"
  for cs in "${dll}"*.cs; do
    [ -e "${cs}" ] || continue
    tname="$(basename "${cs}" .cs)"
    # avoid clobbering an existing split
    if [ -e "${types}/${tname}.cs" ]; then
      continue
    fi
    cp "${cs}" "${types}/${tname}.cs"
    count=$((count+1))
  done
done
echo "split_types: ${count} type files written under types/"
