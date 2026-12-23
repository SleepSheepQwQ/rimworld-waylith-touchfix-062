#!/usr/bin/env python3
"""Patch-contract gate for AgentTouchFix.

Parses every Harmony PatchProcessor.Add(...) registration in
mod/Source/AgentTouchFixMod.cs, resolves the target method in the REAL
native DLLs (dlls/<ver>/*.dll) and the patch method in the mod source,
and verifies Harmony signature compatibility.  Emits patch-contract.json
and exits non-zero on any failure so CI can gate on it.

Runs anywhere python3 is available (no dotnet needed): it reads the CLI
metadata directly.  This is option B (reflection against real DLLs).
"""
import json, os, re, struct, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(ROOT, "mod")
SRC = os.path.join(MOD, "Source")
DLLS = os.path.join(ROOT, "dlls")

# ---------------------------------------------------------------- metadata
class DotNetFile:
    def __init__(self, path):
        self.path = path
        d = open(path, "rb").read(); self.d = d
        e = struct.unpack_from("<I", d, 0x3C)[0]
        assert d[e:e+4] == b"PE\x00\x00", "not PE: " + path
        coff = struct.unpack_from("<HHIIIHH", d, e+4)
        nsec, optsize = coff[1], coff[5]
        opt = e + 24
        magic = struct.unpack_from("<H", d, opt)[0]
        ddoff = opt + (112 if magic == 0x20B else 96)
        cli_rva = struct.unpack_from("<I", d, ddoff + 14*8)[0]
        secoff = opt + optsize
        secs = []
        for i in range(nsec):
            s = d[secoff+i*40: secoff+i*40+40]
            vsize, vaddr, rawsize, rawoff = struct.unpack_from("<IIII", s, 8)
            secs.append((vaddr, vsize, rawoff, rawsize))
        self.secs = secs
        def r2o(rva):
            for vaddr, vsize, rawoff, rawsize in secs:
                if vaddr <= rva < vaddr + max(vsize, rawsize):
                    return rawoff + (rva - vaddr)
        self.r2o = r2o
        mo0 = r2o(cli_rva)
        cb = struct.unpack_from("<I", d, mo0)[0]
        meta_rva = struct.unpack_from("<I", d, mo0 + 8)[0]
        mo = r2o(meta_rva)
        assert d[mo:mo+4] == b"BSJB", "no metadata root: " + path
        region = d[mo:mo+0x800]
        streams = {}
        for nm in (b"#~", b"#-", b"#Strings", b"#US", b"#GUID", b"#Blob"):
            idx = region.find(nm + b"\x00")
            if idx < 0:
                idx = region.find(nm)
            if idx < 0:
                continue
            rva, size = struct.unpack_from("<II", region, idx - 8)
            streams[nm.decode()] = r2o(rva)
        self.t_off = streams.get("#~") or streams.get("#-")
        self.s_off = streams["#Strings"]
        self.b_off = streams["#Blob"]
        q = self.t_off
        q += 4 + 2                       # reserved + version
        heapsizes = struct.unpack_from("<I", d, q)[0]; q += 4
        nrows = struct.unpack_from("<I", d, q)[0]; q += 4
        self.strbig = heapsizes & 1
        self.blobbig = heapsizes & 4
        order = [0x00, 0x01, 0x02, 0x04, 0x06]
        counts = {}
        for tid in order:
            if len(counts) >= nrows:
                break
            counts[tid] = struct.unpack_from("<I", d, q)[0]; q += 4
        self.counts = counts
        self.mdb = 4 if counts.get(0x06, 0) >= (1 << 16) else 2
        self.fld = 4 if counts.get(0x04, 0) >= (1 << 16) else 2
        tdr = [0x01, 0x02, 0x1B]
        tdrmax = max(counts.get(t, 0) for t in tdr)
        self.tdo = 4 if tdrmax >= (1 << 14) else 2
        # TypeDef
        self.types = []
        q2 = q
        for _ in range(counts.get(0x02, 0)):
            flags = struct.unpack_from("<I", d, q2)[0]; q2 += 4
            no = struct.unpack_from("<I", d, q2)[0]; q2 += 4 if self.strbig else 2
            ns = struct.unpack_from("<I", d, q2)[0]; q2 += 4 if self.strbig else 2
            ext = struct.unpack_from("<I", d, q2)[0]; q2 += self.tdo
            fl = struct.unpack_from("<I", d, q2)[0]; q2 += self.fld
            ml = struct.unpack_from("<I", d, q2)[0]; q2 += self.mdb
            self.types.append((flags, self._str(no), self._str(ns), ext, fl, ml))
        # skip Field table
        if counts.get(0x04, 0):
            q2 += counts[0x04] * (4 + (4 if self.strbig else 2) + 4 + 4)
        # MethodDef
        self.methods = []
        for _ in range(counts.get(0x06, 0)):
            rva = struct.unpack_from("<I", d, q2)[0]; q2 += 4
            impl = struct.unpack_from("<H", d, q2)[0]; q2 += 2
            mflags = struct.unpack_from("<H", d, q2)[0]; q2 += 2
            no = struct.unpack_from("<I", d, q2)[0]; q2 += 4 if self.strbig else 2
            so = struct.unpack_from("<I", d, q2)[0]; q2 += 4 if self.blobbig else 2
            pl = struct.unpack_from("<I", d, q2)[0]; q2 += self.mdb
            self.methods.append((mflags, self._str(no), so, pl))
        # index methods by type
        self.type_methods = {}
        for i, (flags, nm, ns, ext, fl, ml) in enumerate(self.types):
            full = (ns + "." + nm) if ns else nm
            lo = ml - 1 if i == 0 else self.types[i-1][5]
            hi = ml
            self.type_methods[full] = self.methods[lo:hi] if hi > lo else []

    def _str(self, off):
        base = self.s_off + off
        ln = self.d.index(b"\x00", base)
        return self.d[base:base+ln].decode("utf-8", "replace")

    def blob(self, off):
        b = self.b_off + off
        d = self.d
        if d[b] & 0x80 == 0:
            ln = d[b]; b += 1
        elif d[b] & 0xC0 == 0x80:
            ln = ((d[b] & 0x3F) << 8) | d[b+1]; b += 2
        else:
            ln = ((d[b] & 0x1F) << 24) | (d[b+1] << 16) | (d[b+2] << 8) | d[b+3]; b += 4
        return d[b:b+ln]

PRIMS = {0x01:"void",0x02:"bool",0x03:"char",0x04:"sbyte",0x05:"byte",
         0x06:"short",0x07:"ushort",0x08:"int",0x09:"uint",0x0A:"long",
         0x0B:"ulong",0x0C:"float",0x0D:"double",0x0E:"string",0x10:"ref",
         0x11:"valuetype",0x12:"class",0x13:"var",0x14:"array",0x15:"genericinst",
         0x16:"typedref",0x18:"IntPtr",0x19:"UIntPtr",0x1C:"object",0x1D:"sarray",
         0x1B:"fnptr",0x0F:"ptr"}

def decode_type(buf, df, pos):
    t = buf[pos]; pos += 1
    if t in (0x11, 0x12):
        tok = struct.unpack_from("<H", buf, pos)[0]; pos += 2
        tag = tok >> 14; idx = tok & 0x3FFF
        if tag == 1 and idx-1 < len(df.types):
            f, nm, ns, ext, fl, ml = df.types[idx-1]
            return ((ns + "." + nm) if ns else nm), pos
        return ("TypeRef#%d" % idx), pos
    if t == 0x1D:
        inner, pos = decode_type(buf, df, pos); return inner + "[]", pos
    if t == 0x14:
        inner, pos = decode_type(buf, df, pos)
        rank = buf[pos]; pos += 1; b = buf[pos]; pos += 1
        n = buf[pos]; pos += 1
        for _ in range(n): pos += 4
        b2 = buf[pos]; pos += 1; n2 = buf[pos]; pos += 1
        for _ in range(n2): pos += 4
        return inner + "[,]", pos
    if t in (0x1F, 0x20):
        pos += 2; return decode_type(buf, df, pos)
    if t == 0x15:
        base, pos = decode_type(buf, df, pos)
        ngen = buf[pos]; pos += 1
        args = []
        for _ in range(ngen):
            a, pos = decode_type(buf, df, pos); args.append(a)
        return base + "<" + ",".join(args) + ">", pos
    if t == 0x0F:
        inner, pos = decode_type(buf, df, pos); return inner + "*", pos
    return PRIMS.get(t, hex(t)), pos

def method_sig(df, so):
    buf = df.blob(so); pos = 0
    cc = buf[pos]; pos += 1
    nparams = buf[pos] | (buf[pos+1] << 8); pos += 2
    ret, pos = decode_type(buf, df, pos)
    params = []
    for _ in range(nparams):
        p, pos = decode_type(buf, df, pos); params.append(p)
    return ret, params

# ---------------------------------------------------------------- parse source
def parse_registrations():
    path = os.path.join(SRC, "AgentTouchFixMod.cs")
    text = open(path, encoding="utf-8").read()
    # split off #if blocks that are inactive (DEBUG) — keep them flagged separately
    regs = []
    # find Add( ... ) calls with balanced parens
    for m in re.finditer(r"Add\(\s*Harmony", text):
        start = m.end() - 1
        depth = 0; i = start
        while i < len(text):
            if text[i] == "(":
                depth += 1
            elif text[i] == ")":
                depth -= 1
                if depth == 0:
                    break
            i += 1
        call = text[start:i+1]
        # label = first string arg
        lm = re.search(r'"([^"]*)"', call)
        label = lm.group(1) if lm else "?"
        # target type+method = second arg: "Type", "Method"
        tm = re.search(r'"([^"]+)",\s*"([^"]+)"', call)
        target = tm.group(1) if tm else "?"
        method = tm.group(2) if tm else "?"
        # patch methods = rest string args
        patchers = re.findall(r'"([^"]+)"', call)[2:]
        kind = None
        for p in patchers:
            if p.endswith("_Prefix"): kind = "Prefix"
            elif p.endswith("_Postfix"): kind = "Postfix"
            elif p.endswith("_Transpiler"): kind = "Transpiler"
        regs.append({"label": label, "target": target, "method": method,
                     "patchers": patchers, "kind": kind, "line": text[:m.start()].count("\n")+1})
    return regs

def parse_patch_methods():
    """Collect patch method signatures from all mod source files."""
    methods = {}
    pat = re.compile(r"(?:internal|private|public|protected)?\s*(?:static\s+)?([\w\.\[\]\<\>\?]+)\s+(\w+_(?:Prefix|Postfix|Transpiler))\s*\(([^)]*)\)")
    for fn in sorted(os.listdir(SRC)):
        if not fn.endswith(".cs"):
            continue
        text = open(os.path.join(SRC, fn), encoding="utf-8").read()
        for m in pat.finditer(text):
            rettype = m.group(1).strip()
            name = m.group(2)
            params = [p.strip() for p in m.group(3).split(",") if p.strip()]
            methods[name] = {"return": rettype, "params": params, "file": fn,
                             "line": text[:m.start()].count("\n")+1}
    return methods

# ---------------------------------------------------------------- checks
def asm_for_type(t):
    if t.startswith("PortUI."):
        return "PortUI.dll"
    return "Assembly-CSharp.dll"

def norm(t):
    t = t.strip()
    t = re.sub(r"^ref\s+", "", t)
    t = re.sub(r"^out\s+", "", t)
    return t.split(".")[-1].split("<")[0].strip("[]*")

def compat(patch, target_ret, target_params, target_static):
    issues = []
    pparams = patch["params"]
    # strip Harmony injected params
    core = []
    has_instance = False
    has_args = False
    has_result = False
    for p in pparams:
        pn = p.split()[-1] if p.split() else ""
        if pn == "__instance":
            has_instance = True; continue
        if pn == "__args":
            has_args = True; continue
        if pn == "__result":
            has_result = True; continue
        if pn == "__originalMethod":
            continue
        core.append(p)
    # __instance rule
    if has_instance and target_static:
        issues.append("patch has __instance but target is static")
    if (not has_instance) and (not target_static):
        pass  # ok, instance method patched without instance is fine
    # __result rule
    if has_result and target_ret == "void":
        issues.append("patch has ref __result but target returns void")
    # positional count
    if len(core) != len(target_params):
        issues.append("param count mismatch: patch=%d target=%d" % (len(core), len(target_params)))
    else:
        for a, b in zip(core, target_params):
            na, nb = norm(a), norm(b)
            if na != nb:
                # int vs numeric enum exception
                if {na, nb} == {"int", "Int32"} or (na == "int" and nb.endswith("Enum")):
                    pass
                else:
                    issues.append("param type mismatch: patch=%s target=%s" % (na, nb))
    return issues

def main():
    version = sys.argv[1] if len(sys.argv) > 1 else "0.0.62"
    dll_dir = os.path.join(DLLS, version)
    if not os.path.isdir(dll_dir):
        print("dlls/%s not found" % version); return 2
    files = {}
    for f in os.listdir(dll_dir):
        if f.endswith(".dll"):
            files[f] = DotNetFile(os.path.join(dll_dir, f))
    regs = parse_registrations()
    pm = parse_patch_methods()
    out = []
    fails = 0
    for r in regs:
        t = r["target"]; m = r["method"]
        entry = dict(r)
        entry["status"] = "PASS"; entry["issues"] = []
        asm = asm_for_type(t)
        df = files.get(asm)
        if df is None:
            entry["status"] = "FAIL"; entry["issues"].append("assembly %s missing" % asm)
        else:
            tmethods = df.type_methods.get(t)
            if not tmethods:
                entry["status"] = "FAIL"; entry["issues"].append("type %s not found" % t)
            else:
                tgt = None
                for (mflags, nm, so, pl) in tmethods:
                    if nm == m:
                        tgt = (mflags, nm, so); break
                if tgt is None:
                    entry["status"] = "FAIL"; entry["issues"].append("method %s.%s not found" % (t, m))
                else:
                    mflags, nm, so = tgt
                    static = bool(mflags & 0x0010)
                    ret, params = method_sig(df, so)
                    entry["target_static"] = static
                    entry["target_sig"] = "%s %s(%s)" % (ret, m, ", ".join(params))
                    # patch methods exist
                    for p in r["patchers"]:
                        if p not in pm:
                            entry["status"] = "FAIL"
                            entry["issues"].append("patch method %s not defined in mod source" % p)
                            break
                        issues = compat(pm[p], ret, params, static)
                        if issues:
                            entry["status"] = "FAIL"
                            entry["issues"].extend(issues)
                            break
        if entry["status"] == "FAIL":
            fails += 1
        out.append(entry)
    report = {"version": version, "total": len(out), "failed": fails, "entries": out}
    json.dump(report, open(os.path.join(ROOT, "patch-contract.json"), "w"), indent=2)
    print("patch-contract: %d entries, %d failed" % (len(out), fails))
    for e in out:
        mark = "OK " if e["status"] == "PASS" else "FAIL"
        print("%s %-34s %s.%s" % (mark, e["label"], e["target"], e["method"]))
        for i in e["issues"]:
            print("      - %s" % i)
    return 1 if fails else 0

if __name__ == "__main__":
    sys.exit(main())
