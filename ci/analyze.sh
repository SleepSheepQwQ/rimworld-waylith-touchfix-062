#!/usr/bin/env bash
set -euo pipefail

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

ILSPY_VERSION="11.2.0.10050"
ILSPY="$HOME/.dotnet/tools/ilspycmd"

echo "Installing ilspycmd ${ILSPY_VERSION}..."
dotnet tool install --global ilspycmd --version "${ILSPY_VERSION}"

declare -A OUTDIR=([0.0.58]=058 [0.0.62]=062)

for VER in 0.0.58 0.0.62; do
  OUT="out/${OUTDIR[$VER]}"
  rm -rf "${OUT}"
  mkdir -p "${OUT}"

  shopt -s nullglob
  DLLS=("dlls/${VER}"/*.dll)
  shopt -u nullglob
  if [ ${#DLLS[@]} -eq 0 ]; then
    echo "ERROR: no DLLs found in dlls/${VER}; expected ci/fetch-dlls.sh ${VER} dlls/${VER} to have populated it" >&2
    exit 1
  fi

  for DLL in "${DLLS[@]}"; do
    NAME="$(basename "${DLL}" .dll)"
    echo "Decompiling ${DLL} -> ${OUT}/${NAME}"
    rc=0
    "${ILSPY}" -o "${OUT}/${NAME}" "${DLL}" || rc=$?

    NONEMPTY=0
    if [ -d "${OUT}/${NAME}" ]; then
      shopt -s nullglob
      for CS in "${OUT}/${NAME}"/*.cs; do
        [ -s "${CS}" ] && NONEMPTY=1
      done
      shopt -u nullglob
    fi

    if [ "${rc}" -eq 70 ]; then
      if [ "${NONEMPTY}" -eq 1 ]; then
        echo "WARN: ${DLL} decompiled with rc=70 (method errors); continuing" >&2
      else
        echo "ERROR: ${DLL} decompiled with rc=70 but produced no non-empty .cs in ${OUT}/${NAME}" >&2
        exit 1
      fi
    elif [ "${rc}" -ne 0 ]; then
      echo "ERROR: ${DLL} decompilation failed with rc=${rc}" >&2
      exit 1
    elif [ "${NONEMPTY}" -eq 0 ]; then
      echo "ERROR: ${DLL} decompiled with rc=0 but produced no non-empty .cs in ${OUT}/${NAME}" >&2
      exit 1
    fi
  done
done

echo "Generating diff out/058 vs out/062..."
diff -ru out/058 out/062 > diff-058-062.txt || true

echo "Diff summary:"
wc -l diff-058-062.txt
