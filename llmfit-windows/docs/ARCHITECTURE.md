# Architecture: how the app talks to llmfit

The app never runs Rust in its own process and never starts `llmfit serve`. It runs `llmfit.exe` as a child
process, reads what llmfit prints, and shows it. Every number, verdict and word on screen comes from llmfit.
This file is the public API of `LlmFitWindows.Core` that pages use.

## Start here: EngineHost.Shared

Pages reach llmfit only through `EngineHost.Shared`. They never create an `LlmFitRunner` or a
`LongCommandRunner` themselves. One shared host means one quick-command runner (one call at a time per command
kind, at most two llmfit processes app-wide) and one long-command runner (one download, run, bench or update in
the whole app).

| Member | What it is |
| --- | --- |
| `EngineHost.Shared.Client` | `LlmFitClient`: one typed method per quick command (see the table below). |
| `EngineHost.Shared.Long` | `LongCommandRunner`: download, run, bench, update. `IsRunning` tells the shell to ask before closing. |
| `EngineHost.Shared.UseDefaults(provider)` | The app shell calls this once at startup. The provider is read on every call. |
| `EngineHost.Shared.Defaults` | The settings the next call will get. |
| `EngineHost.Shared.CheckEngineAsync(ct)` | `EngineProbe.CheckAsync` for the engine the host uses. |
| `EngineHost.Shared.Dispose()` | The app shell calls this once on close: cancels calls, kills every llmfit the host started. |

```csharp
// App startup (shell), once:
EngineHost.Shared.UseDefaults(() =>
{
    var env = new Dictionary<string, string?>();
    if (!string.IsNullOrWhiteSpace(userOllamaHost)) env["OLLAMA_HOST"] = userOllamaHost; // add only what the user set
    return new EngineDefaults
    {
        LlamaCppPath = userLlamaFolder,                           // null: llmfit finds llama.cpp itself
        Environment = env,
    };
});

// Any page:
var fit = await EngineHost.Shared.Client.FitAsync(new FitOptions { Limit = 50 }, ct: ct);

// Plan's what-if: per call only. Other pages' calls never see these flags.
var plan = await EngineHost.Shared.Client.PlanAsync(opts, new GlobalOptions { Ram = "64G", Profile = "rtx-4090" }, ct);

// Long commands:
if (EngineHost.Shared.Long.TryStart(LlmFitCommands.Update(), e => dispatcher.TryEnqueue(() => Show(e)), out var cmd, out var why)) ...
```

What the user's settings add to every call (`EngineDefaults`, applied by both runners just before llmfit starts):

- `LlamaCppPath`: passed as `--llama-cpp-path=<folder>` (built by `LlamaCppLocation`, the one place that decides
  how llama.cpp is found) when the call set none. A call's own `GlobalOptions.LlamaCppPath` wins for that call.
- `Environment`: set in the llmfit child's environment. Left out = inherited from the app (what the user has in
  Windows); a blank value = left out; null = removed from the child's environment. A call can
  add or replace entries for itself only with `invocation with { Environment = ... }`. Only the names in
  `EngineDefaults.Variables` are ever passed: exactly the "app" env rows of `docs\feature-inventory.md` (a test
  checks this). Tokens for result sharing (`GITHUB_TOKEN`, `GH_TOKEN`, `LLMFIT_GH_CLIENT_ID`) are never set.
  Environment values never appear in `LlmFitInvocation.ToString()` or the argument list.
- The provider is read again on every call, so a setting changed in Settings reaches the next call. A provider
  that returns null or throws gives `EngineDefaults.None`; a settings problem never stops a call.
- Per-call `GlobalOptions` (`--memory`, `--ram`, `--profile`, `--max-context` and the rest) are never stored:
  they belong to the one invocation they were passed with.

Tests and tools build their own `new EngineHost(exePath, defaults)`; the app uses `Shared` only.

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
method per command. Pages use `EngineHost.Shared.Client`; the lines below show the parts underneath.

```csharp
using var runner = new LlmFitRunner();            // engine from EngineLocator, read on every call
var client = new LlmFitClient(runner);            // pages: EngineHost.Shared.Client instead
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

`download`, `run`, `bench` and `update` go through `LongCommandRunner`. The app holds one runner, so only one
long command runs at a time app-wide.

```csharp
var longRunner = new LongCommandRunner();         // one for the whole app
if (longRunner.TryStart(LlmFitCommands.Download(new DownloadOptions { Model = repo }),
        e => dispatcher.TryEnqueue(() => Show(e)), out var cmd, out var why))
{
    var outcome = await cmd!.Completion;           // Done, Failed or Cancelled, exactly once
}
else ShowError(why);                               // another long task runs, engine missing, ...
// Cancel button: cmd.Cancel(). Stop for a model started with run: cmd.Stop() (the same: kills the tree).
// On window close: if (longRunner.IsRunning) ask the user; then longRunner.Dispose() cancels it.
```

- Events arrive on a background thread, in order: `OutputLineEvent` for every line (escape codes removed,
  otherwise as printed; `\r` redraws become separate lines), `ProgressEvent` for download percent lines,
  `RunStartedEvent` when llmfit says where the model runs, and last, once, `EndedEvent` with the outcome.
- `LongCommandOutcome`: `State`, `ExitCode`, `Message` (with llmfit's own error text), `EngineError`,
  `StdoutLines`, `StderrLines`, and per command: `Bench` (the `bench --json` document), `SavedTo` (download),
  `Run` (run).
- The state is decided in this order: Cancelled (the user's Cancel or Stop, or the app closing), Failed on a
  timeout (only when the invocation sets one; long commands have none by default), Failed on a non-zero exit,
  Failed when bench's JSON cannot be read, else Done.
- `LongCommandRunner.IsRunning`, `Current` and `RunningChanged` let the shell ask before closing.

What llmfit prints (read in `llmfit-tui\src\main.rs`; `--json` is passed always and ignored where noted):

| Command | stdout | stderr | How it ends |
| --- | --- | --- | --- |
| `download` | Text. Preamble lines, then progress redrawn on one line as `\r ESC[K  NN.N% - status` (main.rs:2919), then `✓ Download complete!` (:2927) and `  Saved to: PATH` (:2954) or `  Saved N shards to: DIR`, then llama.cpp hints. `--json` is ignored. | `✗ Download failed: ...` (:2979) or `✗ Download channel closed unexpectedly` (:2983). | Exit 0 done; exit 1 failed. A kill leaves llmfit's `.part` file. |
| `run` | Text. `Starting llama-server on port N with PATH...` (:3149) or `Running PATH with llama-cli...` (:3185). Then llama.cpp's own output, because llmfit starts it with `status()` (:3165, :3197) and waits. | llama.cpp's output; `llama-cli not found in PATH.` and similar when missing. | Runs until llama.cpp exits; llmfit returns its exit code. Killing llmfit alone does not stop llama.cpp, so Stop kills the whole tree (Job Object). llmfit prints no URL; the port is in its start line. |
| `bench --json` | One pretty JSON document at the end: `{"result":...}` (:3664), `{"results":[...]}` with `--all` (:3622), `{"quality_results":...}` with `--quality` (:4064, :4074), or the tool-probe object. No progress lines with `--json`. | `Results saved locally ...` hint on success (:3693); `Error: ...` on failure. Progress (`Warming up...`, `\r  Run i/N...`, :3648, :3650) only without `--json`. | Exit 0 with the document; exit 1 with empty stdout. |
| `update` | Text. Banner (:3056), one line per step from the update callback (:3060), then the summary. `--json` is ignored. | `Update failed: ...` (:3078). | Exit 0 done; exit 1 failed. `--status` and `--clear` exit 0. |
| `hf-search` | Text table (:3084), see Quick commands. | None. | Always exit 0. Runs as a quick command through `LlmFitClient.HfSearchAsync` (cancellable, 90 s timeout). |

`run` without `--server` starts llama-cli's interactive chat. The app closes llmfit's stdin and has no console, so
the chat has no input (not tried on this laptop); pages should offer `run --server`, where the model runs until
Stop.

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

## Page feature sets (gate 6)

Each page declares the inventory ids it implements in `Core\Features\<Page>Features.cs`:

```csharp
public sealed class ThisPcFeatures : IPageFeatureSet
{
    public AppPage Page => AppPage.ThisPc;
    public IReadOnlyCollection<string> FeatureIds { get; } = ["cmd-system", "cmd-hardware-list", "cmd-doctor"];
}
```

`PageFeatureSets.Discover()` finds every non-abstract class in Core that implements `IPageFeatureSet` and has a
parameterless constructor. `Tests\Features\FeatureInventoryGateTests` reads the table in
`docs\feature-inventory.md` (the one under the `| Id | Feature | Kind | Status | Page | Reason |` header) and fails when:

- the table is malformed (duplicate id, id prefix not matching the kind, status not `app` or `left-out`, an app
  row whose page is not an `AppPage` name, a left-out row whose page is not `-`, an empty reason);
- a page has two feature sets, or an id is declared twice;
- a page declares an id that is not an app row, or is an app row of another page;
- an app row is not declared by its page. While page lanes are still adding feature sets, this check covers only
  pages that have a set; rows of pages without one are listed in the test output. It becomes strict for every page
  once every page with app rows has a set, or when `LLMFIT_WINDOWS_GATE6=strict` is set (the final gate run).
