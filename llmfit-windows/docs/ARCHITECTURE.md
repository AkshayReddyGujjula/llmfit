# Architecture: how the app talks to llmfit

The app never runs Rust in its own process and never starts `llmfit serve`. It runs `llmfit.exe` as a child
process, reads what llmfit prints, and shows it. Every number, verdict and word on screen comes from llmfit.
This file is the public API of `LlmFitWindows.Core` that pages use.

## Projects

| Project | What it holds |
| --- | --- |
| `src\LlmFitWindows.Core` | The engine runner, llmfit's JSON wire types and parsers, the long-command runner, page feature sets. No UI types. |
| `src\LlmFitWindows.Tests` | Unit, contract and live-engine tests, the fake llmfit (`FakeLlmFit\`), fixtures and capture tools. |
| `src\LlmFitWindows.App` | The WinUI 3 app (shell and pages). |

## Finding the engine and the version gate

- `EngineLocator.Resolve()` gives the engine path: the environment variable `LLMFIT_WINDOWS_ENGINE` when set,
  else `<app folder>\engine\llmfit.exe`.
- `EngineProbe.CheckAsync(path?)` runs `llmfit --no-dashboard --version` and returns an `EngineStatus`:
  `Ready`, `Missing`, `Broken` (would not start, crashed, hung, or printed no version) or `TooOld` (older than
  `ProductInfo.MinimumEngineVersion`, compared numerically; a suffix such as `-dev` is ignored). It never throws.
  `Message` is the sentence to show; `VersionText` is exactly what llmfit printed (for About).

```csharp
var status = await EngineProbe.CheckAsync();
if (!status.IsReady) ShowEngineProblem(status.Message);
```

## Quick commands

`LlmFitRunner` runs one command and parses stdout while llmfit writes it. `LlmFitClient` wraps it with one typed
method per command. Pages use the client.

```csharp
using var runner = new LlmFitRunner();            // engine from EngineLocator, read on every call
var client = new LlmFitClient(runner);
var globals = new GlobalOptions { Memory = "24G" }; // llmfit's global flags, or GlobalOptions.None
var r = await client.FitAsync(new FitOptions { Limit = 50, Perfect = true }, globals, ct);
if (r.IsOk) Show(r.Value!.Models); else ShowError(r.Message);
```

| Client method | llmfit command | Value |
| --- | --- | --- |
| `SystemAsync(g)` | `system` | `SystemDocument` (`System`, `Providers["llama.cpp"]`) |
| `HardwareListAsync(g)` | `hardware list` | `HardwareListDocument` |
| `HardwareShowAsync(name, g)` | `hardware show <name>` | `HardwareShowDocument` |
| `HardwarePathAsync(g)` | `hardware path` | `HardwarePathDocument` |
| `DoctorAsync(g)` | `doctor` | `DoctorReport` (Markdown; llmfit ignores `--json` here) |
| `FitAsync(FitOptions, g)` | `fit` | `FitDocument` (`System`, `Models`) |
| `ListAsync(sort, g)` | `list` | `IReadOnlyList<CatalogModel>` (the whole catalogue, about 20 000 entries) |
| `SearchAsync(query, g)` | `search` | `IReadOnlyList<CatalogModel>` (empty list when nothing matches) |
| `InfoAsync(model, codes, g)` | `info` | `FitDocument` with one model |
| `RecommendAsync(RecommendOptions, g)` | `recommend` | `FitDocument` |
| `DiffAsync(DiffOptions, g)` | `diff` | `DiffDocument` |
| `PlanAsync(PlanOptions, g)` | `plan` | `PlanDocument` |
| `ConcurrencyAsync(ConcurrencyOptions, g)` | `concurrency` | `ConcurrencyDocument` |
| `StorageAsync(StorageOptions, g)` | `storage` | `StorageDocument` |
| `HfSearchAsync(query, limit, g)` | `hf-search` | `HfSearchResult` (parsed from llmfit's text table) |

`hf-search` exits 0 in every case, and offline it prints the same "No GGUF models found" line as a search with
no hits (`HfSearchResult.NoResults`). `INetworkStatus` (`WindowsNetworkStatus`) gives Windows' own network
state, an app state a page may show beside it and before download and update.

### What every call does

- Arguments are built by `LlmFitCommands` in one order: `--no-dashboard`, global flags, the subcommand, its
  flags, `--json`, then `--` and the positional values (model names, queries). Flag values are passed as
  `--name=value`, so a value that starts with `-` is never read as a flag. `LlmFitInvocation.Check` refuses
  `serve`, `cluster`, `claim`, `--share` and `--tui` before `--`.
- `GlobalOptions` covers `--memory`, `--memory-percent`, `--ram`, `--ram-percent`, `--cpu-cores`, `--profile`,
  `--llama-cpp-path` and `--max-context`. Values are passed as typed; llmfit validates them, and its usage
  errors come back as results (exit code 2).
- llama.cpp: `LlamaCppLocation.ArgsFor(userPath)` is the one place that decides it. Today it passes
  `--llama-cpp-path` only when the user set a folder, so llmfit behaves exactly as on the command line
  (`--llama-cpp-path`, then `LLAMA_CPP_PATH`, then PATH). A bundled llama.cpp later changes only this method.
- One call at a time per command kind: a second `fit` waits for the first. The caller's token cancels its own
  call, waiting or running. Pages that want "latest wins" cancel their previous token. At most two llmfit
  processes run at once overall.
- Timeout (default 120 s; hf-search 90 s; override with `invocation with { Timeout = ... }`) and cancel kill the
  whole process tree (a kill-on-close Job Object, then `Process.Kill(entireProcessTree)`).
- `LlmFitResult<T>.Status`, decided in this order: `Cancelled`, `Timeout`, `Failed` (non-zero exit), `BadOutput`
  (exit 0 but unreadable output), `Ok`. Also `EngineMissing` and `StartFailed` before a process runs.
  `Message` is a plain sentence that includes llmfit's own error text. `ErrorKind` and `EngineError` carry
  llmfit's `{"error":{"kind","message"}}` document when it prints one (for example `model_not_found`). `Stderr`
  keeps llmfit's warnings even on success. Nothing throws for llmfit's failures.

## Wire types and parsing

- Every type mirrors llmfit's JSON key for key (`[JsonPropertyName]` with llmfit's names). Unknown keys are
  ignored. A key llmfit leaves out or prints as null stays null; show it with `LlmNumber.Show(n)` or
  `LlmFitTerms.Show...`, which give `-`.
- Numbers are `LlmNumber`: `Text` is exactly what llmfit printed (`100.0` stays `100.0`). `Value` (a double) is
  for sorting and charts only; never display it. There are no computed, rounded or derived values anywhere in
  Core.
- llmfit prints its enumerated words in three spellings: display strings on `fit`, `info` and `recommend`
  ("Too Tight", "CPU+GPU", "llama.cpp"), machine codes with `--codes` ("too_tight", "cpu_offload",
  "llamacpp"), and Rust variant names on `diff`, `plan`, `concurrency` and `storage` ("TooTight", "CpuOffload",
  "LlamaCpp"). `LlmFitTerms.ParseFitLevel / ParseRunMode / ParseRuntime` read all three; `FitModel.Fit`, `Mode`
  and `RuntimeKind` use them. `LlmFitTerms.Display(...)` and `Show...(text)` give llmfit's own CLI display
  string. The app calls llmfit without `--codes`.
- `diff --json` uses a different serializer from `fit`: its `system` has `total_cpu_cores`,
  `total_gpu_vram_gb` and unrounded values, and each model nests a catalogue entry under `model`. It has its
  own types (`DiffDocument`, `DiffSystem`, `DiffModel`).
- `list` and `search` print a bare array of catalogue entries (`CatalogModel`), read one entry at a time.
  The full `fit` (about 33 MB) and `list` (about 19 MB) outputs parse in under a second from a pipe; tests check
  time and memory.
- `LlmFitParsers` holds a parser per document (`OutputParser<T>`), usable on a stream, a file
  (`ParseFileAsync`) or bytes (`ParseBytes`, for UI-walk state files).

## Long commands

`download`, `run`, `bench` and `update` go through `LongCommandRunner` (one long command at a time app-wide).
See the "Long commands" section below.

## Tests and fixtures

- `Tests\Fixtures\real\`: outputs captured from the built engine with the app's exact argument lists
  (`Tests\Tools\capture_real_fixtures.py`), with `manifest.json`. User name, home path and machine name are
  scrubbed. `list.json` is the first 20 entries of the full output, cut as text so every byte is llmfit's.
  Fixtures keep llmfit's own text exactly, including characters the project's own writing avoids.
- `Tests\Fixtures\modelled\`: outputs written from llmfit's Rust source for commands that must not run on the
  development laptop (`SOURCES.md` gives the file and line for each).
- `FakeLlmFit`: a test double that plays scenarios (`FAKE_LLMFIT_SCENARIO`) or replays both fixture sets by
  argument match or by case name (`FAKE_LLMFIT_CASE=download/success`).
- Live-engine tests run the contract against the built engine and the official v1.1.22 binary when present,
  through a guard that allows only commands that are safe on the development laptop.
- llmfit's own schemas (`llmfit-core\data\schema.json` for catalogue entries, `llmfit-core\data\hardware\schema.json`
  for profiles) validate the `list`, `search` and `hardware show` fixtures.
