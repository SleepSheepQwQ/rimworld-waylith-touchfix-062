#!/usr/bin/env python3
"""Extract host-input decompiled type blocks into docs/host/*.md.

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


def extract_type_block(text, type_name):
    """Return the source block for the type whose name matches `type_name`."""
    matches = list(TYPE_START.finditer(text))
    for idx, m in enumerate(matches):
        declared = m.group(2)
        if declared == type_name or declared.split(".")[-1] == type_name.split(".")[-1]:
            start = m.start()
            end = matches[idx + 1].start() if idx + 1 < len(matches) else len(text)
            return text[start:end].strip()
    return None


def extract_enclosing_block(text, needle):
    """Isolate the top-level type block that contains `needle`."""
    pos = text.find(needle)
    if pos == -1:
        return None
    matches = list(TYPE_START.finditer(text))
    enclosing = None
    for m in matches:
        if m.start() <= pos:
            enclosing = m
        else:
            break
    if enclosing is None:
        return None
    idx = matches.index(enclosing)
    end = matches[idx + 1].start() if idx + 1 < len(matches) else len(text)
    return text[enclosing.start():end].strip()


def section(decompiled, type_name, heading, dll_hint):
    path, text = find_file(decompiled, type_name)
    if not path:
        return f"### {heading}\n\n_NOT FOUND (`{type_name}` in {decompiled})\n"
    block = extract_type_block(text, type_name)
    if not block:
        return f"### {heading}\n\nFound `{type_name}` but could not isolate its block in `{os.path.relpath(path)}`.\n"
    return (
        f"### {heading}\n\n"
        f"From `{dll_hint}` (`{os.path.relpath(path)}`)\n\n"
        f"```csharp\n{block}\n```\n"
    )


def main():
    if len(sys.argv) != 3:
        print("usage: extract_host_docs.py <decompiled-dir> <docs-host-dir>", file=sys.stderr)
        return 2
    decompiled, outdir = sys.argv[1], sys.argv[2]
    os.makedirs(outdir, exist_ok=True)

    stubs = "\n".join(
        section(decompiled, t, h, "UnityStubs.dll")
        for t, h in [
            ("Input", "UnityEngine.Input (UnityStubs.dll)"),
        ]
    )

    def waylith_section(type_or_method, heading, dll_hint):
        path, text = find_file(decompiled, type_or_method)
        if not path:
            return f"### {heading}\n\n_NOT FOUND (`{type_or_method}` in {decompiled})\n"
        block = extract_type_block(text, type_or_method) or extract_enclosing_block(text, type_or_method)
        if not block:
            return f"### {heading}\n\nFound `{type_or_method}` but could not isolate its block in `{os.path.relpath(path)}`.\n"
        return (
            f"### {heading}\n\n"
            f"From `{dll_hint}` (`{os.path.relpath(path)}`)\n\n"
            f"```csharp\n{block}\n```\n"
        )

    waylith = "\n".join(
        waylith_section(t, h, dll)
        for t, h, dll in [
            ("InputState", "Waylith.InputState", "Waylith.dll"),
            ("IsGamePointer", "Waylith.IsGamePointer", "Waylith.dll / Waylith.Windowing.dll"),
            ("OnButton", "Waylith.OnButton", "Waylith.dll / Waylith.Windowing.dll"),
            ("PointerEvent", "Waylith.Windowing.PointerEvent", "Waylith.Windowing.dll"),
        ]
    )

    with open(os.path.join(outdir, "input-stubs.md"), "w", encoding="utf-8") as fh:
        fh.write(f"# Host input stubs — decompiled (v0.0.62)\n\n"
                 f"Decompiled from `dlls/0.0.62/UnityStubs.dll` via ilspycmd.\n\n{stubs}\n")

    with open(os.path.join(outdir, "waylith-input.md"), "w", encoding="utf-8") as fh:
        fh.write(f"# Waylith input — decompiled (v0.0.62)\n\n"
                 f"Decompiled from `dlls/0.0.62/Waylith.dll` and `dlls/0.0.62/Waylith.Windowing.dll` via ilspycmd.\n\n{waylith}\n")

    print("wrote docs/host/input-stubs.md and docs/host/waylith-input.md")
    return 0


if __name__ == "__main__":
    sys.exit(main())
