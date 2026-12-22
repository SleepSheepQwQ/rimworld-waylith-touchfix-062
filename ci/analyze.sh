#!/usr/bin/env bash
set -euo pipefail

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

ILSPY_VERSION="${ILSPY_VERSION:-11.2.0.10050}"
ILSPY="$HOME/.dotnet/tools/ilspycmd"

echo "Installing ilspycmd ${ILSPY_VERSION}..."
dotnet tool install --global ilspycmd --version "${ILSPY_VERSION}"

declare -A OUTDIR=([0.0.58]=058 [0.0.62]=062)

# Touch-related DLLs decompiled by default. Assembly-CSharp.dll is only added
# when FULL is enabled (workflow_dispatch input full=true).
DEFAULT_DLLS=(PortUI ModCompatibility Waylith RimWorld UnityStubs 0Harmony AndroidCompat)

# Select which versions to decompile. `versions` defaults to "both" so that
# push-triggered runs keep the historical behavior.
VERSIONS="${VERSIONS:-both}"
case "${VERSIONS}" in
  both) VERSIONS_LIST=(0.0.58 0.0.62) ;;
  062)  VERSIONS_LIST=(0.0.62) ;;
  058)  VERSIONS_LIST=(0.0.58) ;;
  *)    VERSIONS_LIST=(0.0.58 0.0.62) ;;
esac

# types mode: comma-separated fully-qualified type names. When set, only the
# selected type(s) are extracted from the 062 DLL set via `ilspycmd -t`.
TYPES="${TYPES:-}"
if [ -n "${TYPES}" ]; then
  IFS=',' read -r -a TYPE_LIST <<< "${TYPES}"
fi

decompile_version() {
  local VER="$1"
  local OUT
  OUT="out/${OUTDIR[$VER]}"
  rm -rf "${OUT}"
  mkdir -p "${OUT}"

  shopt -s nullglob
  local DLLS=(dlls/"${VER}"/*.dll)
  shopt -u nullglob
  if [ ${#DLLS[@]} -eq 0 ]; then
    echo "ERROR: no DLLs found in dlls/${VER}; expected ci/fetch-dlls.sh ${VER} dlls/${VER} to have populated it" >&2
    return 1
  fi

  local ALLOWED=("${DEFAULT_DLLS[@]}")
  if [ "${FULL:-0}" = "1" ] || [ "${FULL:-0}" = "true" ]; then
    ALLOWED+=("Assembly-CSharp")
  fi

  local DLL NAME ok a rc NONEMPTY CS COUNT=0
  for DLL in "${DLLS[@]}"; do
    NAME="$(basename "${DLL}" .dll)"
    ok=0
    for a in "${ALLOWED[@]}"; do
      if [ "${a}" = "${NAME}" ]; then ok=1; break; fi
    done
    if [ "${ok}" -eq 0 ]; then
      echo "SKIP ${DLL} (not in decompile set)"
      continue
    fi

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
        return 1
      fi
    elif [ "${rc}" -ne 0 ]; then
      echo "ERROR: ${DLL} decompilation failed with rc=${rc}" >&2
      return 1
    elif [ "${NONEMPTY}" -eq 0 ]; then
      echo "ERROR: ${DLL} decompiled with rc=0 but produced no non-empty .cs in ${OUT}/${NAME}" >&2
      return 1
    fi
    COUNT=$((COUNT+1))
  done

  if [ "${COUNT}" -eq 0 ]; then
    echo "ERROR: no allowed DLLs matched in dlls/${VER}" >&2
    return 1
  fi
}

# Extract a single fully-qualified type from one DLL. Returns 0 on success.
extract_type() {
  local DLL="$1"
  local TYPE="$2"
  local OUTDIR="$3"
  local NAME
  NAME="$(basename "${DLL}" .dll)"
  local DEST="${OUTDIR}/${NAME}"
  mkdir -p "${DEST}"
  local CS="${DEST}/${TYPE}.cs"
  rm -f "${CS}"
  if "${ILSPY}" -t "${TYPE}" "${DLL}" >"${CS}" 2>/dev/null; then
    if [ -s "${CS}" ]; then
      return 0
    fi
  fi
  rm -f "${CS}"
  return 1
}

decompile_types() {
  local VER="$1"
  local OUT
  OUT="out/${OUTDIR[$VER]}"
  rm -rf "${OUT}"
  mkdir -p "${OUT}"

  shopt -s nullglob
  local DLLS=(dlls/"${VER}"/*.dll)
  shopt -u nullglob
  if [ ${#DLLS[@]} -eq 0 ]; then
    echo "ERROR: no DLLs found in dlls/${VER}" >&2
    return 1
  fi

  local TYPE DLL FOUND=0
  local INDEX="${OUT}/index.txt"
  : > "${INDEX}"
  for TYPE in "${TYPE_LIST[@]}"; do
    FOUND=0
    for DLL in "${DLLS[@]}"; do
      if extract_type "${DLL}" "${TYPE}" "${OUT}"; then
        local CS
        CS="out/${OUTDIR[$VER]}/$(basename "${DLL}" .dll)/${TYPE}.cs"
        local LINES
        LINES=$(wc -l < "${CS}" 2>/dev/null || echo 0)
        echo "${TYPE} -> ${CS} (${LINES} lines)" >> "${INDEX}"
        echo "OK: ${TYPE} from $(basename "${DLL}" .dll)"
        FOUND=1
        break
      fi
    done
    if [ "${FOUND}" -eq 0 ]; then
      echo "WARN: type ${TYPE} not found in any DLL of ${VER}" >&2
    fi
  done
  echo "index written: ${INDEX}"
}

run_version() {
  local VER="$1"
  local LOG="out/${OUTDIR[$VER]}-build.log"
  mkdir -p out
  if [ -n "${TYPES}" ]; then
    if decompile_types "${VER}" >"${LOG}" 2>&1; then
      echo "OK: ${VER} types extracted (log: ${LOG})"
    else
      echo "FAIL: ${VER} type extraction failed; dumping log:" >&2
      cat "${LOG}" >&2
      return 1
    fi
  else
    if decompile_version "${VER}" >"${LOG}" 2>&1; then
      echo "OK: ${VER} decompiled (log: ${LOG})"
    else
      echo "FAIL: ${VER} decompilation failed; dumping log:" >&2
      cat "${LOG}" >&2
      return 1
    fi
  fi
}

mkdir -p out

PIDS=()
for VER in "${VERSIONS_LIST[@]}"; do
  run_version "${VER}" &
  PIDS+=($!)
done

FAILED=0
for PID in "${PIDS[@]}"; do
  wait "${PID}" || FAILED=1
done

if [ "${FAILED}" -ne 0 ]; then
  echo "ERROR: one or more versions failed" >&2
  exit 1
fi

if [ "${#VERSIONS_LIST[@]}" -eq 2 ] && [ -z "${TYPES}" ]; then
  echo "Generating diff out/058 vs out/062..."
  diff -ru out/058 out/062 > diff-058-062.txt || true

  if [ ! -s diff-058-062.txt ]; then
    echo "ERROR: diff-058-062.txt is empty; check the decompile set and inputs" >&2
    exit 1
  fi

  echo "Diff summary:"
  wc -l diff-058-062.txt
else
  echo "Skipping diff (single version or types mode selected)"
fi
