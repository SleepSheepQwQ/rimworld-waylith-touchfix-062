#!/usr/bin/env python3
"""Extract host-input decompiled members into docs/host/*.md (brace-aware).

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
    for path in glob.glob(os.path.join(decompiled, "**", "*.cs"), recursive=True):
        text = read(path)
        if text and needle in text:
            return path, text
    return None, None


TYPE_START = re.compile(
    r"^\s*(?:public|internal|private|protected|static|\s)*"
    r"(?:sealed\s+|abstract\s+|partial\s+|ref\s+|unsafe\s+)*"
    r"(class|struct|interface|enum)\s+([A-Za-z_][A-Za-z0-9_.]*)",
    re.MULTILINE,
)


def member_block(text, start_line):
    """Expand from start_line (0-based) to the matching closing brace."""
    lines = text.splitlines()
    depth = 0
    started = False
    out = []
    for i in range(start_line, len(lines)):
        line = lines[i]
        out.append(line)
        depth += line.count("{") - line.count("}")
        if "{" in line:
            started = True
        if started and depth <= 0:
            break
    return "\n".join(out).strip()


def extract_member(decompiled, needle, kind):
    """kind: 'type' or 'method'."""
    path, text = find_file(decompiled, needle)
    if not path:
        return None, f"_NOT FOUND (`{needle}` in {decompiled})"
    lines = text.splitlines()
    if kind == "type":
        pat = re.compile(
            r"^\s*(?:public|internal|private|protected|static|\s)*"
            r"(?:sealed\s+|abstract\s+|partial\s+|ref\s+|unsafe\s+)*"
            r"(class|struct|interface|enum)\s+" + re.escape(needle.split(".")[-1]) + r"\b"
        )
    else:
        pat = re.compile(r"^\s*(?:public|private|protected|internal|static|\s)*\b[\w<>\[\],.\s]*\b" + re.escape(needle) + r"\s*\(")
    for idx, line in enumerate(lines):
        if pat.search(line):
            block = member_block(text, idx)
            return block, f"`{os.path.relpath(path)}`"
    return None, f"signature not found for `{needle}` in `{os.path.relpath(path)}`"


def section(decompiled, needle, kind, heading, dll_hint):
    block, src = extract_member(decompiled, needle, kind)
    if block is None:
        return f"### {heading}\n\n{src}\n"
    return f"### {heading}\n\nFrom `{dll_hint}` ({src})\n\n```csharp\n{block}\n```\n"


def main():
    if len(sys.argv) != 3:
        print("usage: extract_host_docs.py <decompiled-dir> <docs-host-dir>", file=sys.stderr)
        return 2
    decompiled, outdir = sys.argv[1], sys.argv[2]
    os.makedirs(outdir, exist_ok=True)

    stubs = "\n".join(
        section(decompiled, t, "type", h, "UnityStubs.dll")
        for t, h in [("Input", "UnityEngine.Input (UnityStubs.dll)")]
    )

    def waylith(needle, kind, heading, dll_hint):
        return section(decompiled, needle, kind, heading, dll_hint)

    waylith_doc = "\n".join([
        waylith("InputState", "type", "Waylith.InputState", "Waylith.dll"),
        waylith("IsGamePointer", "method", "Waylith.IsGamePointer", "Waylith.dll / Waylith.Windowing.dll"),
        waylith("OnButton", "method", "Waylith.OnButton", "Waylith.dll / Waylith.Windowing.dll"),
        waylith("PointerEvent", "type", "Waylith.Windowing.PointerEvent", "Waylith.Windowing.dll"),
    ])

    with open(os.path.join(outdir, "input-stubs.md"), "w", encoding="utf-8") as fh:
        fh.write("# Host input stubs — decompiled (v0.0.62)\n\n"
                 "Decompiled from `dlls/0.0.62/UnityStubs.dll` via ilspycmd.\n\n" + stubs + "\n")

    with open(os.path.join(outdir, "waylith-input.md"), "w", encoding="utf-8") as fh:
        fh.write("# Waylith input — decompiled (v0.0.62)\n\n"
                 "Decompiled from `dlls/0.0.62/Waylith.dll` and `dlls/0.0.62/Waylith.Windowing.dll` via ilspycmd.\n\n" + waylith_doc + "\n")

    print("wrote docs/host/input-stubs.md and docs/host/waylith-input.md")
    return 0


if __name__ == "__main__":
    sys.exit(main())
