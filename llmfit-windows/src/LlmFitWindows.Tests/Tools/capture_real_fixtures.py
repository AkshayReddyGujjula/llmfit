"""Captures the real llmfit fixtures used by the contract tests and the fake engine.

Usage (run with python -I):
    python -I capture_real_fixtures.py <llmfit.exe> <raw out dir> [<committed fixtures dir>]

Every command is run with exactly the argument list the app builds (LlmFitCommands), so the fake can replay a
fixture for the app's own call. Only commands that are safe on this laptop are run: no download, run, bench,
update, serve, cluster, claim or --share.

The raw output (unchanged) goes to <raw out dir>. When a committed fixtures dir is given, a scrubbed copy goes
there with manifest.json: the user's name, home path and machine name are replaced. The full-size list and fit
outputs stay only in the raw dir; the committed list fixture is the first LIST_KEEP entries, cut as text so every
byte llmfit printed for those entries is kept.
"""

import json
import os
import re
import subprocess
import sys

M1 = "Qwen/Qwen2.5-7B-Instruct"
M2 = "meta-llama/Llama-3.2-1B-Instruct"
MH = "meta-llama/Llama-3.1-405B-Instruct"
NONE = "zzzz-no-such-model-zzzz"
LIST_KEEP = 20

# name, kind, args after --no-dashboard (the app's order: globals, subcommand, flags, --json, --, positionals),
# stdout format, note
FIXTURES = [
    ("system", "System", ["system", "--json"], "json", ""),
    ("system-memory-8g", "System", ["--memory=8G", "system", "--json"], "json", ""),
    ("hardware-list", "HardwareList", ["hardware", "list", "--json"], "json", ""),
    ("hardware-show", "HardwareShow", ["hardware", "show", "--json", "--", "nvidia-rtx-4090"], "json", ""),
    ("hardware-show-unknown", "HardwareShow", ["hardware", "show", "--json", "--", "no-such-profile"], "json",
     "exit 1, stderr only"),
    ("hardware-path", "HardwarePath", ["hardware", "path", "--json"], "json", "path scrubbed"),
    ("doctor", "Doctor", ["doctor", "--json"], "text", "Markdown even with --json"),
    ("fit-n5", "Fit", ["fit", "--limit=5", "--json"], "json", ""),
    ("fit-n5-codes", "Fit", ["fit", "--limit=5", "--codes", "--json"], "json", ""),
    ("fit-perfect-n3", "Fit", ["fit", "--perfect", "--limit=3", "--json"], "json", ""),
    ("fit-memory-8g-n3", "Fit", ["--memory=8G", "fit", "--limit=3", "--json"], "json", ""),
    ("fit-profile-n3", "Fit", ["--profile=nvidia-rtx-4090", "fit", "--limit=3", "--json"], "json", ""),
    ("fit-incompatible-n3", "Fit", ["fit", "--show-incompatible", "--limit=3", "--sort=tps", "--json"], "json", ""),
    ("fit-providers-n2", "Fit", ["fit", "--providers=unsloth,bartowski", "--limit=2", "--json"], "json", ""),
    ("fit-incompatible-mixed", "Fit", ["fit", "--show-incompatible", "--providers=rednote-hilab,openmose,mapika,fractalgpt",
                                      "--json"], "json", "runnable rows, rows too large to run (runnable false) and unsupported-runtime rows"),
    ("list", "List", ["list", "--json"], "json-list-trimmed", f"first {LIST_KEEP} entries of the full output"),
    ("search-qwen", "Search", ["search", "--json", "--", "Qwen2.5-7B"], "json", ""),
    ("search-none", "Search", ["search", "--json", "--", NONE], "json", ""),
    ("info", "Info", ["info", "--json", "--", M1], "json", ""),
    ("info-codes", "Info", ["info", "--codes", "--json", "--", M1], "json", ""),
    ("info-huge", "Info", ["info", "--json", "--", MH], "json", "Too Tight"),
    ("info-unknown", "Info", ["info", "--json", "--", NONE], "json", "exit 1, JSON error document"),
    ("recommend", "Recommend", ["recommend", "--limit=5", "--json"], "json", ""),
    ("recommend-coding", "Recommend", ["recommend", "--limit=3", "--use-case=coding", "--min-fit=good", "--json"], "json", ""),
    ("recommend-llamacpp", "Recommend", ["recommend", "--limit=2", "--output-llamacpp", "--json"], "json", ""),
    ("recommend-llamacpp-n5", "Recommend", ["recommend", "--limit=5", "--output-llamacpp", "--json"], "json",
     "at least one llamacpp_command is set on the capture machine"),
    ("recommend-bad-usecase", "Recommend", ["recommend", "--use-case=nonsense", "--json"], "json", "exit 1, stderr only"),
    ("diff-two", "Diff", ["diff", "--json", "--", M1, M2], "json", ""),
    ("diff-top3", "Diff", ["diff", "--limit=3", "--json"], "json", ""),
    ("diff-huge", "Diff", ["diff", "--json", "--", M1, MH], "json", "TooTight in Rust spelling"),
    ("plan", "Plan", ["plan", "--context=4096", "--json", "--", M1], "json", ""),
    ("plan-quant", "Plan", ["plan", "--context=8192", "--quant=Q4_K_M", "--json", "--", M1], "json", ""),
    ("plan-target-tps", "Plan", ["plan", "--context=4096", "--target-tps=5", "--json", "--", M1], "json", ""),
    ("plan-infeasible", "Plan", ["plan", "--context=8192", "--quant=Q4_K_M", "--target-tps=20", "--json", "--", M1], "json",
     "exit 1, JSON error document"),
    ("plan-huge", "Plan", ["plan", "--context=4096", "--json", "--", MH], "json", ""),
    ("concurrency", "Concurrency", ["concurrency", "--json", "--", M1], "json", ""),
    ("concurrency-users", "Concurrency", ["concurrency", "--context=4096", "--users=4", "--json", "--", M1], "json", ""),
    ("concurrency-huge", "Concurrency", ["concurrency", "--json", "--", MH], "json", ""),
    ("storage", "Storage", ["storage", "--json"], "json", ""),
    ("storage-keep5-largest", "Storage", ["storage", "--keep=5", "--selection=largest", "--json"], "json", ""),
    ("storage-none", "Storage", ["storage", f"--search={NONE}", "--json"], "json", "no models match"),
    ("hf-search", "HfSearch", ["hf-search", "--limit=3", "--json", "--", "qwen"], "text", "text even with --json; needs the network"),
    ("hf-search-none", "HfSearch", ["hf-search", "--limit=3", "--json", "--", "zzzzqqqq-no-such-model-zzzz"], "text", ""),
    ("usage-error", "Fit", ["fit", "--bogus-flag", "--json"], "json", "exit 2, clap usage error"),
    ("profile-memory-conflict", "Fit", ["--memory=8G", "--profile=nvidia-rtx-4090", "fit", "--limit=1", "--json"], "json",
     "exit 2"),
    ("bad-memory-value", "Fit", ["--memory=lots", "fit", "--limit=1", "--json"], "json", "exit 2"),
]

FULL = [
    ("list-full", "List", ["list", "--json"]),
    ("fit-full", "Fit", ["fit", "--json"]),
]

FORBIDDEN = {"download", "run", "bench", "update", "serve", "cluster", "claim"}


def check_safe(args):
    for a in args:
        if a == "--":
            break
        if a in FORBIDDEN or a.startswith("--share") or a == "--tui":
            raise SystemExit(f"refusing unsafe argument {a}")


def run(exe, args):
    full = ["--no-dashboard"] + args
    check_safe(full)
    p = subprocess.run([exe] + full, capture_output=True, timeout=600)
    return full, p.returncode, p.stdout, p.stderr


def scrubber():
    home = os.path.expanduser("~")
    user = os.path.basename(home)
    machine = os.environ.get("COMPUTERNAME", "")
    pairs = []
    for h in {home, home.replace("\\", "/")}:
        pairs.append((h.replace("\\", "\\\\").encode(), b"C:\\\\Users\\\\user"))
        pairs.append((h.encode(), b"C:\\Users\\user"))
    pairs.append((user.encode(), b"user"))
    if machine:
        pairs.append((machine.encode(), b"COMPUTER"))
        pairs.append((machine.lower().encode(), b"computer"))
    uuid = re.compile(rb"(deviceUUID|driverUUID)(\s*=\s*)[0-9a-fA-F-]{36}")

    def scrub(data: bytes) -> bytes:
        for old, new in pairs:
            data = data.replace(old, new)
        return uuid.sub(rb"\1\g<2>00000000-0000-0000-0000-000000000000", data)

    return scrub


def trim_list(data: bytes, keep: int) -> bytes:
    """Keeps the first `keep` entries of llmfit's pretty-printed top-level array, byte for byte."""
    text = data.decode("utf-8")
    nl = "\r\n" if "\r\n" in text else "\n"
    ends = [m.end() for m in re.finditer(r"^  },?" + re.escape(nl), text, flags=re.M)]
    if len(ends) < keep:
        return data
    cut = text[: ends[keep - 1]]
    cut = cut.rstrip()
    if cut.endswith(","):
        cut = cut[:-1]
    out = cut + nl + "]" + nl
    json.loads(out)  # still valid JSON
    return out.encode("utf-8")


def main():
    exe, raw_dir = sys.argv[1], sys.argv[2]
    committed = sys.argv[3] if len(sys.argv) > 3 else None
    full_runs = os.environ.get("CAPTURE_FULL", "0") == "1"
    # CAPTURE_ONLY=name1,name2 captures just those fixtures and merges them into the existing manifest, so the
    # others keep their committed bytes.
    only = {n for n in os.environ.get("CAPTURE_ONLY", "").split(",") if n}
    os.makedirs(raw_dir, exist_ok=True)
    version = subprocess.run([exe, "--no-dashboard", "--version"], capture_output=True, timeout=60).stdout.decode().strip()
    with open(os.path.join(raw_dir, "version.txt"), "w", encoding="utf-8") as f:
        f.write(version + "\n")
    scrub = scrubber()
    entries = []
    for name, kind, args, fmt, note in FIXTURES:
        if only and name not in only:
            continue
        full, code, out, err = run(exe, args)
        ext = "txt" if fmt == "text" else "json"
        with open(os.path.join(raw_dir, f"{name}.{ext}"), "wb") as f:
            f.write(out)
        with open(os.path.join(raw_dir, f"{name}.stderr.txt"), "wb") as f:
            f.write(err)
        with open(os.path.join(raw_dir, f"{name}.exit"), "w", encoding="utf-8") as f:
            f.write(f"{code}\n")
        print(f"{name:28} exit {code}  {len(out)} bytes")
        if committed:
            os.makedirs(committed, exist_ok=True)
            data = trim_list(out, LIST_KEEP) if fmt == "json-list-trimmed" else out
            entry = {"name": name, "kind": kind, "args": full, "exit": code, "format": "text" if fmt == "text" else "json"}
            if data:
                with open(os.path.join(committed, f"{name}.{ext}"), "wb") as f:
                    f.write(scrub(data))
                entry["stdout"] = f"{name}.{ext}"
            if err:
                with open(os.path.join(committed, f"{name}.stderr.txt"), "wb") as f:
                    f.write(scrub(err))
                entry["stderr"] = f"{name}.stderr.txt"
            if fmt == "json-list-trimmed":
                entry["trimmed"] = True
            if note:
                entry["note"] = note
            entries.append(entry)
    if full_runs:
        for name, kind, args in FULL:
            full, code, out, err = run(exe, args)
            with open(os.path.join(raw_dir, f"{name}.json"), "wb") as f:
                f.write(out)
            print(f"{name:28} exit {code}  {len(out)} bytes")
    if committed and only:
        path = os.path.join(committed, "manifest.json")
        with open(path, encoding="utf-8") as f:
            manifest = json.load(f)
        names = [e["name"] for e in entries]
        kept = [e for e in manifest["fixtures"] if e["name"] not in names]
        order = [name for name, *_ in FIXTURES]
        manifest["fixtures"] = sorted(kept + entries, key=lambda e: order.index(e["name"]) if e["name"] in order else len(order))
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(manifest, f, indent=2)
            f.write("\n")
    elif committed:
        manifest = {
            "engine": version,
            "source": "Captured from the engine built on branch windows-gui (v1.1.22 plus the PR 1307 fix) on an Intel "
                      "Core Ultra 7 258V laptop with Arc 140V integrated graphics. User name, home path and machine "
                      "name scrubbed; Vulkan device and driver UUIDs zeroed.",
            "fixtures": entries,
        }
        with open(os.path.join(committed, "manifest.json"), "w", encoding="utf-8", newline="\n") as f:
            json.dump(manifest, f, indent=2)
            f.write("\n")


if __name__ == "__main__":
    main()
