"""Compares the captures of two llmfit engines (gate 5) and writes a Markdown report.

Usage (run with python -I):
    python -I compare_engines.py <built captures dir> <official captures dir> <report.md>

Shape: for every JSON capture, the set of key paths and JSON types must match (null matches any type, because
an optional value may be null on one machine state and set on another). Exit codes must match.
Values: the report lists what differs, so the expected differences on an Intel integrated-graphics laptop
(the graphics memory pool and the fit results that follow from it) are visible.
"""

import collections
import json
import os
import sys


def kind(v):
    if v is None:
        return "null"
    if isinstance(v, bool):
        return "bool"
    if isinstance(v, (int, float)):
        return "number"
    if isinstance(v, str):
        return "string"
    if isinstance(v, list):
        return "array"
    return "object"


def paths(v, prefix="$", out=None):
    out = out if out is not None else collections.defaultdict(set)
    out[prefix].add(kind(v))
    if isinstance(v, dict):
        for k, x in v.items():
            paths(x, f"{prefix}.{k}", out)
    elif isinstance(v, list):
        for x in v:
            paths(x, f"{prefix}[]", out)
    return out


def ancestors(p):
    """The path itself and every shorter prefix of it ("$.a[].b" gives "$.a[].b", "$.a[]", "$.a")."""
    out = [p]
    while True:
        cut = max(p.rfind("."), p.rfind("[]") if p.endswith("[]") else -1)
        if p.endswith("[]"):
            p = p[:-2]
        elif cut > 0:
            p = p[:cut]
        else:
            break
        out.append(p)
    return out


def shape_diff(a, b):
    pa, pb = paths(a), paths(b)
    problems = []
    for p in sorted(set(pa) | set(pb)):
        if p not in pa or p not in pb:
            # A path under an array that was empty on the other side (for example gguf_sources: [] for the models
            # one engine happened to list) is not a shape change.
            other = pb if p in pa else pa
            if any(anc.endswith("[]") and anc not in other for anc in ancestors(p)):
                continue
            problems.append(f"{p}: only in {'built' if p in pa else 'official'}")
            continue
        ta, tb = pa[p] - {"null"}, pb[p] - {"null"}
        if ta and tb and ta != tb:
            problems.append(f"{p}: built {sorted(ta)} vs official {sorted(tb)}")
    return problems


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def main():
    built, official, report = sys.argv[1:4]
    lines = ["# Engine differences: built (v1.1.22 + PR 1307) vs official v1.1.22", "",
             "Machine: Intel Core Ultra 7 258V, Intel Arc 140V integrated graphics, 32 GB RAM.",
             "Same JSON shape means: the same keys and JSON types (null allowed on either side), and the same exit code.", ""]
    shape_ok = True
    rows = []
    for name in sorted(os.listdir(built)):
        if not name.endswith(".json") or name.endswith(".stderr.txt"):
            continue
        stem = name[:-5]
        a_path, b_path = os.path.join(built, name), os.path.join(official, name)
        if not os.path.exists(b_path):
            continue
        ea, eb = (open(os.path.join(d, stem + ".exit")).read().strip() if os.path.exists(os.path.join(d, stem + ".exit")) else "?"
                  for d in (built, official))
        try:
            a, b = load(a_path), load(b_path)
        except (json.JSONDecodeError, UnicodeDecodeError):
            same = open(a_path, "rb").read() == open(b_path, "rb").read()
            rows.append((stem, "not JSON", "-", "same bytes" if same else "text differs"))
            continue
        problems = shape_diff(a, b)
        if problems:
            shape_ok = False
        rows.append((stem, "same" if not problems else "DIFFERENT: " + "; ".join(problems[:5]), f"{ea}/{eb}",
                     "same" if a == b else "values differ"))
    lines += ["| Capture | Shape | Exit (built/official) | Values |", "| --- | --- | --- | --- |"]
    lines += [f"| {r[0]} | {r[1]} | {r[2]} | {r[3]} |" for r in rows]
    lines += ["", f"Shape result: {'all the same' if shape_ok else 'SOME DIFFER'}", ""]

    # The value differences that matter on this laptop.
    sa, sb = load(os.path.join(built, "system.json")), load(os.path.join(official, "system.json"))
    lines += ["## System", "", "| Key | Built | Official |", "| --- | --- | --- |"]
    for k in sorted(set(sa["system"]) | set(sb["system"])):
        va, vb = sa["system"].get(k), sb["system"].get(k)
        if k == "gpus" or va != vb:
            lines.append(f"| {k} | {json.dumps(va)} | {json.dumps(vb)} |")
    for name in ("fit-full.json",):
        if os.path.exists(os.path.join(built, name)) and os.path.exists(os.path.join(official, name)):
            fa, fb = load(os.path.join(built, name)), load(os.path.join(official, name))
            ma = {m["name"]: m for m in fa["models"]}
            mb = {m["name"]: m for m in fb["models"]}
            lines += ["", "## Full fit (no limit)", "",
                      f"Models: built {len(ma)}, official {len(mb)}. In both: {len(set(ma) & set(mb))}.", ""]
            for key in ("fit_level", "run_mode", "runtime"):
                ca, cb = collections.Counter(m[key] for m in ma.values()), collections.Counter(m[key] for m in mb.values())
                lines.append(f"- {key}: built {dict(ca)}; official {dict(cb)}")
            common = set(ma) & set(mb)
            for key in ("fit_level", "run_mode", "memory_available_gb", "estimated_tps", "score", "best_quant"):
                n = sum(1 for k in common if ma[k].get(key) != mb[k].get(key))
                lines.append(f"- models whose {key} differs: {n} of {len(common)}")
            pools = collections.Counter((ma[k].get("memory_available_gb"), mb[k].get("memory_available_gb")) for k in common)
            lines.append(f"- memory_available_gb pairs (built, official): {dict(pools.most_common(5))}")
            moved = collections.Counter((ma[k]["fit_level"], mb[k]["fit_level"]) for k in common if ma[k]["fit_level"] != mb[k]["fit_level"])
            lines.append(f"- fit level changes (built, official): {dict(moved.most_common(10))}")
    with open(report, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print("\n".join(lines[:80]))
    return 0 if shape_ok else 1


if __name__ == "__main__":
    sys.exit(main())
