# Modelled fixtures for commands that must not run on this laptop

These files are written from llmfit's Rust source on branch `windows-gui` (llmfit 1.1.22), not captured from a run. The commands they cover (`download`, `run`, `bench`, `update`) must never run on this machine, and `hf-search` is covered only for its error cases.

How to read them:

- `download`, `update`, `run` and `hf-search` have no JSON output. `--json` is accepted as a global flag and ignored, so the app must parse text. `bench --json` prints one pretty JSON object at the end, never JSON lines.
- Exit codes: 0 success, 1 llmfit failure, 2 clap usage error. A killed process exits with the killer's code; a real Ctrl+C on Windows gives -1073741510 (0xC000013A). No llmfit path prints a final line when killed.
- Download progress is text. llmfit redraws one terminal line with `\r` and `ESC[K` before each update, so a pipe sees one long line. In these fixtures each redraw is on its own line so the fake can stream them; the `\r` and `ESC[K` bytes are kept. A parser should strip both.
- Bench text progress is left as a single line with `\r` separators, which is what a pipe sees.
- `bench --json` builds its document with `serde_json::json!`, and this build does not enable `preserve_order`, so object keys print in alphabetical order inside every object, not struct field order. The JSON fixtures follow that order.
- llmfit's own strings use a dash character (U+2014) in the update banner and messages. They are copied exactly, because the app shows llmfit's text unchanged. This file and the manifest notes avoid it.
- Paths are realistic but not personal: models live in `C:\Users\user\AppData\Local\llmfit\models`, the update cache in `C:\Users\user\AppData\Roaming\llmfit\hf_models_cache.json`.
- The model used throughout is `bartowski/Qwen2.5-0.5B-Instruct-GGUF`, file `Qwen2.5-0.5B-Instruct-Q4_K_M.gguf`, about 0.4 GB.

## Manifest schema

`manifest.json` is a JSON array. Each entry has:

- `command`: the subcommand, also the folder name.
- `case`: the case name, unique within the command.
- `args`: the full argument vector, starting with the subcommand. The app passes `--json --no-dashboard`; they are recorded even where llmfit ignores them.
- `stdout`, `stderr`: paths relative to this folder, or null when the stream is empty.
- `exitCode`: the process exit code for the case.
- `lineDelayMs`: delay between stdout lines when the fake streams the file. 50 for progress cases, 0 otherwise.
- `endsWith`: the state the app should reach, one of `done`, `failed`, `cancelled`.
- `notes`: what the case shows and any trap.

Several cases share the same `args`, because the outcome depends on the machine or the network: for example download success versus mid-stream failure. A player must select a case by `case`, not by matching arguments alone.

## Kill and cancel

- No command installs a Ctrl+C handler. Ctrl+C ends the process at once: stdout and stderr keep whatever was already written, no final line is printed, and the exit code is -1073741510 (0xC000013A). A kill from the app uses the killer's code instead.
- A killed `download` leaves its `*.gguf.part` temp file in the models directory. llmfit only removes it on its own error paths (llmfit-core/src/providers.rs:1698, :1725, :1742, :1755).
- `run` starts llama-cli or llama-server with `std::process::Command::status()` and waits (llmfit-tui/src/main.rs:3153, :3186). The child is not tied to llmfit's lifetime, so killing llmfit.exe alone can leave the llama.cpp process running. The app must kill the whole process tree.
- `bench` makes one blocking HTTP request at a time with a 300 s timeout (llmfit-core/src/bench.rs:206). A kill loses the current run and prints no JSON.

| File | Stream | Exit | Modelled on | Note |
| --- | --- | --- | --- | --- |
| download/success.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:2905, :2917, :2926; llmfit-core/src/providers.rs:1629 | Full success. Progress redraws, then the check mark line and the llama.cpp install hints because llama-cli is absent. |
| download/success-llamacpp.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:2956 | Same run when llama-cli is found: offers `llmfit run` and the direct command. |
| download/progress.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:2917; llmfit-core/src/providers.rs:1703 | Streaming progress only, no final line. Shared by progress, mid-stream-failure and truncated. |
| download/disk-error.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:2905; llmfit-core/src/providers.rs:1629, :1658 | Preamble plus the first two progress events, for a failure before bytes arrive. |
| download/mid-stream-failure.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2978; llmfit-core/src/providers.rs:1724 | Read error during the transfer. Starts with the two newlines llmfit writes. |
| download/truncated.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2978; llmfit-core/src/providers.rs:1741 | Content-length mismatch check. |
| download/disk-error.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2978; llmfit-core/src/providers.rs:1681 | The .gguf.part file cannot be created. |
| download/network-error.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:2800 | The repo file listing is the first network call. |
| download/network-error.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2802; llmfit-core/src/providers.rs:1414 | An empty listing is reported as a missing repo, so offline and 404 look the same. |
| download/search-no-results.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:2776 | Name search runs only when the argument is not a repo id and not a known tag. |
| download/search-no-results.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2782 | Two lines, the second points at `hf-search`. |
| download/quant-not-found.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:2800 | Listing succeeded, the requested quant is absent. |
| download/quant-not-found.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2833 | Lists the available files with sizes. |
| download/output-dir-missing.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:2753 | Checked before any network call. |
| download/bad-arguments.stderr.txt | stderr | 2 | llmfit-tui/src/main.rs:864 (clap) | Captured from llmfit.exe 1.1.22 with `--bogus`. |
| bench/success-ollama.stdout.json | stdout | 0 | llmfit-tui/src/main.rs:3664; llmfit-core/src/bench.rs:33, :42 | One object under `result`. Ollama runs have ttft_ms. |
| bench/success-ollama.stderr.txt | stderr | 0 | llmfit-tui/src/main.rs:3692 | Save hint, printed even with --json. Not part of the JSON document. |
| bench/success-llamacpp.stdout.json | stdout | 0 | llmfit-tui/src/main.rs:3664; llmfit-core/src/bench.rs:180 | OpenAI-compatible provider: ttft_ms and avg_ttft_ms are null. |
| bench/success-llamacpp.stderr.txt | stderr | 0 | llmfit-tui/src/main.rs:3692 | Same hint with a different pending count. |
| bench/success-text.stdout.txt | stdout | 0 | llmfit-core/src/bench.rs:1028 | Text result block used without --json. |
| bench/success-text.stderr.txt | stderr | 0 | llmfit-tui/src/main.rs:3594, :3692 | Progress burst with CR, then the save hint. |
| bench/provider-not-running.stderr.txt | stderr | 1 | llmfit-core/src/bench.rs:729; llmfit-tui/src/main.rs:3888 | Auto detection found nothing. stdout stays empty even with --json. |
| bench/ollama-not-running.stderr.txt | stderr | 1 | llmfit-core/src/bench.rs:165, :209 | Explicit provider is not probed up front, so the warmup fails with the connection error. |
| bench/lmstudio-not-running.stderr.txt | stderr | 1 | llmfit-core/src/bench.rs:904; llmfit-tui/src/main.rs:3841 | Endpoint did not identify as LM Studio. |
| bench/model-not-found.stderr.txt | stderr | 1 | llmfit-core/src/bench.rs:597, :734 | Provider list joined into one line with the provider name prefix. |
| bench/warmup-failed.stderr.txt | stderr | 1 | llmfit-core/src/bench.rs:165, :209 | Ollama answered 404, which is an unloaded model. |
| bench/all-no-providers.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3567 | `bench --all` with nothing running. No `Error: ` prefix on this path. |
| bench/all-empty.stdout.json | stdout | 0 | llmfit-tui/src/main.rs:3621 | Providers found, every target failed. Errors are dropped and the exit code stays 0. |
| bench/bad-arguments.stderr.txt | stderr | 2 | llmfit-tui/src/main.rs:1047 (clap) | Captured from llmfit.exe 1.1.22 with `--runs abc`. |
| bench/cancel.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3589 | Killed during the first counted run. |
| update/success.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3055-3075; llmfit-core/src/update.rs:916-991 | Banner, four pipelines for trending and downloads, save, summary. |
| update/up-to-date.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3067 | Fetch worked, nothing new. |
| update/network-error.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:3060; llmfit-core/src/update.rs:931, :955 | One warning per pipeline, all on stdout. |
| update/network-error.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3078; llmfit-core/src/update.rs:964 | The only line on stderr. |
| update/write-error.stdout.txt | stdout | 1 | llmfit-core/src/update.rs:989 | Reaches the save step. |
| update/write-error.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3078; llmfit-core/src/update.rs:110 | Cache file could not be written. |
| update/status.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3020 | `--status` path, three aligned lines. |
| update/clear.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3037 | `--clear` path. A delete failure also exits 0, with `Error: ` on stderr. |
| update/bad-arguments.stderr.txt | stderr | 2 | llmfit-tui/src/main.rs:923 (clap) | Captured from llmfit.exe 1.1.22 with `--trending abc`. |
| run/success.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3185 | Chat mode. llama-cli takes over after this line and its output is not modelled. |
| run/server-running.stdout.txt | stdout | 1 | llmfit-tui/src/main.rs:3148 | Server mode prints one line then waits. The process ends only when stopped. |
| run/llamacpp-missing.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3178 | Three lines. The brew hint is llmfit's own text on Windows too. |
| run/server-missing.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3141 | Same check for llama-server. |
| run/model-not-found.stderr.txt | stderr | 1 | llmfit-tui/src/main.rs:3128 | The model path is resolved before the llama.cpp check. |
| run/bad-arguments.stderr.txt | stderr | 2 | llmfit-tui/src/main.rs:971 (clap) | Captured from llmfit.exe 1.1.22 with no model. |
| hf-search/success.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3087-3105 | Text table. The second column is the repo pipeline_tag. |
| hf-search/no-results.stdout.txt | stdout | 0 | llmfit-tui/src/main.rs:3093 | No results is a success exit, and the message is on stdout. |
| hf-search/no-network.stdout.txt | stdout | 0 | llmfit-core/src/providers.rs:1387; llmfit-tui/src/main.rs:3093 | A failed request is swallowed, so this looks identical to no results. |
| hf-search/http-error.stdout.txt | stdout | 0 | llmfit-core/src/providers.rs:1395; llmfit-tui/src/main.rs:3093 | Non-2xx or a bad body also gives the empty result text and exit 0. |
| hf-search/bad-arguments.stderr.txt | stderr | 2 | llmfit-tui/src/main.rs:910 (clap) | Captured from llmfit.exe 1.1.22 with no query. |
