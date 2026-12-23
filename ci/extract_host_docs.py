#!/usr/bin/env python3
"""Extract host-input decompiled snippets into docs/host/*.md.

Usage: extract_host_docs.py <decompiled-dir> <docs-host-dir>
"""
import glob
import os
import re
import sys


def read(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except OSError:
        return None


def find_file(decompiled, needle):
    """Return the first .cs file whose text contains `needle`."""
    for path in glob.glob(os.path.join(decompiled, "**", "*.cs"), recursive=True):
        text = read(path)
        if text and needle in text:
            return path, text
    return None, None


def extract_section(decompiled, needle, heading):
    path, text = find_file(decompiled, needle)
    if not path:
        return f"### {heading}\n\n_NOT FOUND (needle: `{needle}` in {decompiled})\n"
    return f"### {heading}\n\nSource: `{os.path.relpath(path)}`\n\n```csharp\n{text.strip()}\n```\n"


def main():
    if len(sys.argv) != 3:
        print("usage: extract_host_docs.py <decompiled-dir> <docs-host-dir>", file=sys.stderr)
        return 2
    decompiled, outdir = sys.argv[1], sys.argv[2]
    os.makedirs(outdir, exist_ok=True)

    stubs = "\n".join(
        extract_section(
            decompiled,
            needle,
            heading,
        )
        for needle, heading in [
            ("public class Input", "UnityEngine.Input (UnityStubs.dll)"),
        ]
    )
    # Fall back to a looser needle if the exact declaration differs.
    if "_NOT FOUND" in stubs:
        stubs = extract_section(decompiled, "GetMouseButton", "UnityEngine.Input (UnityStubs.dll)")

    waylith = "\n".join(
        extract_section(
            decompiled,
            needle,
            heading,
        )
        for needle, heading in [
            ("class InputState", "Waylith.InputState"),
            ("IsGamePointer", "Waylith.IsGamePointer"),
            ("OnButton", "Waylith.OnButton"),
            ("struct PointerEvent", "Waylith.Windowing.PointerEvent"),
        ]
    )

    stubs_doc = f"""# Host input stubs — decompiled (v0.0.62)

Decompiled from `dlls/0.0.62/UnityStubs.dll` via ilspycmd.

{stubs}
"""
    with open(os.path.join(outdir, "input-stubs.md"), "w", encoding="utf-8") as fh:
        fh.write(stubs_doc)

    waylith_doc = f"""# Waylith input — decompiled (v0.0.62)

Decompiled from `dlls/0.0.62/Waylith.dll` and `dlls/0.0.62/Waylith.Windowing.dll` via ilspycmd.

{waylith}
"""
    with open(os.path.join(outdir, "waylith-input.md"), "w", encoding="utf-8") as fh:
        fh.write(waylith_doc)

    print(f"wrote {outdir}/input-stubs.md and {outdir}/waylith-input.md")
    return 0


if __name__ == "__main__":
    sys.exit(main())
