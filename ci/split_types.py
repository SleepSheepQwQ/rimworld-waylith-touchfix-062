#!/usr/bin/env python3
"""Split a decompiled assembly .cs into per-type files under types/.
Usage: split_types.py <out-dir>   (splits every *.cs in <out-dir>/*.cs)
"""
import os, re, sys

TYPE_RE = re.compile(
    r'^\s*(?:\[[^\]]*\]\s*)*'
    r'(?:(?:public|internal|private|protected|static|sealed|abstract|partial|'
    r'readonly|ref|unsafe|new)\s+)*'
    r'(class|struct|interface|enum|record)\s+'
    r'([A-Za-z_][\w<>,\. ]*)'
)

def split_file(path, outdir):
    with open(path, encoding='utf-8', errors='ignore') as f:
        lines = f.read().split('\n')
    header = []
    chunks = {}
    depth = 0
    i = 0
    n = len(lines)
    while i < n:
        m = TYPE_RE.match(lines[i])
        if m and depth <= 1:
            name = m.group(2).split('<')[0].split(' ')[0].split('.')[0]
            start = i
            d0 = depth
            while i < n:
                depth += lines[i].count('{') - lines[i].count('}')
                i += 1
                if depth <= d0 and '{' in ''.join(lines[start:i]):
                    break
            chunks.setdefault(name, []).append('\n'.join(lines[start:i]))
            continue
        depth += lines[i].count('{') - lines[i].count('}')
        if not chunks and depth == 0:
            header.append(lines[i])
        i += 1

    os.makedirs(outdir, exist_ok=True)
    hdr = '\n'.join(l for l in header if l.strip().startswith('using'))
    total = 0
    for name, parts in chunks.items():
        with open(os.path.join(outdir, name + '.cs'), 'w', encoding='utf-8') as f:
            f.write(hdr + '\n\n' + '\n\n'.join(parts) + '\n')
        total += 1
    return total

def main():
    base = sys.argv[1] if len(sys.argv) > 1 else 'out'
    total = 0
    for dll in sorted(os.listdir(base)):
        d = os.path.join(base, dll)
        if not os.path.isdir(d):
            continue
        for cs in sorted(os.listdir(d)):
            if not cs.endswith('.cs'):
                continue
            total += split_file(os.path.join(d, cs), os.path.join(d, 'types'))
    print('split_types: %d type files written' % total)

if __name__ == '__main__':
    main()
