# llmfit feature inventory for LLMFit for Windows

This is the contract for "nothing missing, nothing extra". It covers llmfit 1.1.22 on branch `windows-gui`: every subcommand, every subcommand flag, every global flag, every environment variable the code reads, every terminal UI key and every terminal UI view. Sources: `llmfit --help` and `<cmd> --help` for every command and nested command, `README.md`, `docs/cli.md`, `docs/tui.md`, `docs/providers.md`, `docs/benchmarking.md`, `docs/custom-models.md`, `docs/json-output.md`, `API.md`, `llmfit-tui/src/main.rs`, `llmfit-tui/src/tui_events.rs`, `llmfit-tui/src/tui_app.rs`, `llmfit-tui/src/tui_ui.rs`, and `llmfit-desktop/` (Alex's macOS app shows the system panel, the model table with search and a fit filter, and a model detail modal).

Status `app` means a page must expose the feature. Status `left-out` carries the reason. Rows marked `(check)` are the ones the lead should confirm. Page names are `LlmFitWindows.Core.AppPage` names. The app calls llmfit with `--json --no-dashboard` and never with `--codes`.

| Id | Feature | Kind | Status | Page | Reason |
|---|---|---|---|---|---|
| cmd-system | system | command | app | ThisPc | Detects CPU, RAM, GPU and OS. `system --json` also adds the llama.cpp provider block. |
| cmd-hardware | hardware | command | left-out | - | Parent command only; its four subcommands are the features. |
| cmd-hardware-list | hardware list | command | app | ThisPc | Every selectable bundled and user profile. |
| cmd-hardware-show | hardware show | command | app | ThisPc | One profile's fields and what it would change on this machine. |
| cmd-hardware-validate | hardware validate | command | app | ThisPc | Strict check of a profile file, unknown keys are errors. (check) |
| cmd-hardware-path | hardware path | command | app | ThisPc | Directory scanned for user profiles. |
| cmd-doctor | doctor | command | app | ThisPc | Markdown diagnostic report with a Copy button. `--json` is accepted but ignored, the output is always Markdown. |
| cmd-claim | claim | command | left-out | - | Kubernetes DRA ResourceClaim generator, a cluster tool. |
| cmd-list | list | command | app | Models | Full catalogue without hardware scoring. No limit flag, about 19 MB on this laptop. |
| cmd-fit | fit | command | app | Models | The scored model table. |
| cmd-search | search | command | app | Models | Local catalogue search by name, provider or parameter size. |
| cmd-info | info | command | app | ModelDetail | One model: fit, scores, memory, quantization, runtime and estimate basis. |
| cmd-diff | diff | command | app | Compare | Two named models, or the top N by filter and sort. |
| cmd-concurrency | concurrency | command | app | Plan | Concurrent-session estimate across a context ladder. |
| cmd-plan | plan | command | app | Plan | Hardware needed for one model configuration. |
| cmd-storage | storage | command | app | Plan | SSD capacity for a library of runnable models. |
| cmd-recommend | recommend | command | app | Models | Top picks, JSON by default. |
| cmd-download | download | command | app | GetModels | GGUF download with progress and cancel. No JSON output. |
| cmd-hf-search | hf-search | command | app | GetModels | HuggingFace GGUF repository search. No JSON output. |
| cmd-update | update | command | app | Updates | Refresh the model catalogue cache. No JSON output. |
| cmd-run | run | command | app | GetModels | Start llama-cli chat or llama-server through llmfit. |
| cmd-serve | serve | command | left-out | - | REST API and web dashboard server; the app runs the binary directly. |
| cmd-bench | bench | command | app | Benchmark | Throughput, quality, routing and tool-call benchmarks against running providers. |
| cmd-cluster | cluster | command | left-out | - | Multi-node cluster configuration. |
| cmd-cluster-init | cluster init | command | left-out | - | Interactive or Ray Dashboard cluster discovery. |
| cmd-cluster-status | cluster status | command | left-out | - | Saved cluster configuration. |
| cmd-cluster-clear | cluster clear | command | left-out | - | Remove the saved cluster configuration. |
| cmd-help | help | command | left-out | - | Terminal help text; the Help page opens llmfit's documentation URL. |
| flag-claim-min-tps | claim --min-tps | flag | left-out | - | Kubernetes claim only. |
| flag-claim-quant | claim --quant | flag | left-out | - | Kubernetes claim only. |
| flag-claim-efficiency | claim --efficiency | flag | left-out | - | Kubernetes claim only. |
| flag-claim-device-class | claim --device-class | flag | left-out | - | Kubernetes claim only. |
| flag-claim-template | claim --template | flag | left-out | - | Kubernetes ResourceClaimTemplate only. |
| flag-claim-name | claim --name | flag | left-out | - | Kubernetes claim only. |
| flag-list-sort | list --sort | flag | app | Models | Sort column for the catalogue. |
| flag-fit-show-incompatible | fit --show-incompatible | flag | app | Models | Include backend-incompatible models, marked non-runnable. |
| flag-fit-perfect | fit --perfect, -p | flag | app | Models | Perfect fits only. |
| flag-fit-tool-use | fit --tool-use | flag | app | Models | Models with tool or function-call capability only. |
| flag-fit-providers | fit --providers | flag | app | Models | Provider filter, comma separated and case-insensitive. |
| flag-fit-limit | fit --limit, -n | flag | app | Models | Page size. `fit --json` with no limit is about 33 MB on this laptop. |
| flag-fit-sort | fit --sort | flag | app | Models | Sort column: score, tps, params, mem, ctx, date, use or provider. |
| flag-fit-concurrency | fit --concurrency | flag | app | Models | Adds llmfit's concurrent-session estimate as one column. The Plan page has the full concurrency command. (check) |
| flag-diff-sort | diff --sort | flag | app | Compare | Sort before picking candidates. |
| flag-diff-fit | diff --fit | flag | app | Compare | Fit-level filter before picking candidates. |
| flag-diff-limit | diff --limit, -n | flag | app | Compare | Number of top models for auto-compare, at least 2. |
| flag-concurrency-quant | concurrency --quant | flag | app | Plan | Weight quantization override. |
| flag-concurrency-kv-quant | concurrency --kv-quant | flag | app | Plan | KV cache representation: fp16, fp8, q8_0, q4_0 or tq. |
| flag-concurrency-context | concurrency --context | flag | app | Plan | One context instead of the 4k to 256k ladder. |
| flag-concurrency-users | concurrency --users | flag | app | Plan | Largest context that fits this many sessions. |
| flag-plan-context | plan --context | flag | app | Plan | Context length for the estimate, required. |
| flag-plan-quant | plan --quant | flag | app | Plan | Quantization override. |
| flag-plan-kv-quant | plan --kv-quant | flag | app | Plan | KV cache representation. |
| flag-plan-target-tps | plan --target-tps | flag | app | Plan | Target decode speed in tokens per second. |
| flag-storage-keep | storage --keep | flag | app | Plan | Number of runnable models to keep. |
| flag-storage-selection | storage --selection | flag | app | Plan | Choose models by score or by largest weights. |
| flag-storage-os-reserve | storage --os-reserve | flag | app | Plan | Space reserved for OS, apps and other files. |
| flag-storage-scratch | storage --scratch | flag | app | Plan | Download scratch: auto or a size. |
| flag-storage-headroom | storage --headroom | flag | app | Plan | Percentage of the suggested SSD to keep free. |
| flag-storage-perfect | storage --perfect | flag | app | Plan | Perfect fits only. |
| flag-storage-search | storage --search | flag | app | Plan | Filter the library by name, provider or size. |
| flag-recommend-limit | recommend --limit, -n | flag | app | Models | Number of top picks. |
| flag-recommend-use-case | recommend --use-case | flag | app | Models | Use-case filter: general, coding, reasoning, chat, multimodal or embedding. |
| flag-recommend-min-fit | recommend --min-fit | flag | app | Models | Minimum fit level: perfect, good or marginal. |
| flag-recommend-runtime | recommend --runtime | flag | app | Models | Runtime filter: mlx, llamacpp, vllm, bitnetcpp or any. |
| flag-recommend-force-runtime | recommend --force-runtime | flag | app | Models | Force a runtime instead of automatic selection. |
| flag-recommend-capability | recommend --capability | flag | app | Models | Capability filter: vision, tool_use, audio or tts. |
| flag-recommend-license | recommend --license | flag | app | Models | License filter, comma separated. |
| flag-recommend-output-llamacpp | recommend --output-llamacpp | flag | app | ModelDetail | Adds llmfit's suggested llama.cpp command for each compatible model. (check) |
| flag-download-quant | download --quant, -q | flag | app | GetModels | Specific GGUF quantization. |
| flag-download-budget | download --budget | flag | app | GetModels | Memory budget in GB for quantization selection. |
| flag-download-list | download --list | flag | app | GetModels | List the GGUF files in a repository without downloading. |
| flag-download-output-dir | download --output-dir | flag | app | GetModels | Destination directory for the GGUF file. |
| flag-hf-search-limit | hf-search --limit, -n | flag | app | GetModels | Maximum number of results. |
| flag-update-trending | update --trending | flag | app | Updates | Number of trending models to fetch. |
| flag-update-downloads | update --downloads | flag | app | Updates | Number of top-downloaded models to fetch, 0 to skip. |
| flag-update-token | update --token | flag | app | Updates | HuggingFace API token for higher rate limits. (check) |
| flag-update-status | update --status | flag | app | Updates | Cache file, model count and last update, no fetch. |
| flag-update-clear | update --clear | flag | app | Updates | Delete the cached models and return to the embedded list. (check) |
| flag-run-server | run --server | flag | app | GetModels | OpenAI-compatible API server instead of interactive chat. |
| flag-run-port | run --port | flag | app | GetModels | Server port, default 8080. |
| flag-run-ngl | run --ngl, -g | flag | app | GetModels | GPU layers to offload, -1 is all. |
| flag-run-ctx-size | run --ctx-size, -c | flag | app | GetModels | Context size in tokens, default 4096. |
| flag-serve-host | serve --host | flag | left-out | - | Server only. |
| flag-serve-port | serve --port | flag | left-out | - | Server only. |
| flag-serve-unix-socket | serve --unix-socket | flag | left-out | - | Server only, Unix platforms only. |
| flag-serve-mcp | serve --mcp | flag | left-out | - | MCP stdio server mode. |
| flag-serve-send-events | serve --send-events | flag | left-out | - | NATS event publishing. |
| flag-serve-nats-url | serve --nats-url | flag | left-out | - | NATS event publishing. |
| flag-bench-provider | bench --provider | flag | app | Benchmark | Provider to benchmark: auto, ollama, vllm, ferrum, lmstudio, mlx or llamacpp. |
| flag-bench-url | bench --url | flag | app | Benchmark | Override the provider endpoint. |
| flag-bench-runs | bench --runs | flag | app | Benchmark | Number of counted runs, default 3. |
| flag-bench-all | bench --all | flag | app | Benchmark | Every discovered model across all running providers. |
| flag-bench-quality | bench --quality | flag | app | Benchmark | Role-based quality scoring. |
| flag-bench-routing | bench --routing | flag | app | Benchmark | Routing matrix after quality benchmarks. |
| flag-bench-tool-calls | bench --tool-calls | flag | app | Benchmark | Tool-call probe: ok, flaky or broken. |
| flag-bench-roles | bench --roles | flag | app | Benchmark | Only the named roles, comma separated. |
| flag-bench-quality-config | bench --quality-config | flag | app | Benchmark | Custom quality benchmark config file in YAML. (check) |
| flag-bench-skip | bench --skip | flag | app | Benchmark | Skip models by name substring, comma separated. |
| flag-bench-share | bench --share | flag | left-out | - | Uploads results as a GitHub pull request; Long run. |
| flag-bench-dry-run | bench --dry-run | flag | left-out | - | Only meaningful with `--share`, which is Long run. |
| flag-bench-yes | bench --yes | flag | left-out | - | Only meaningful with `--share`, which is Long run. |
| flag-cluster-init-ray-url | cluster init --ray-url | flag | left-out | - | Cluster only. |
| gflag-json | --json | global-flag | app | Models | The app passes it on every call. |
| gflag-codes | --codes | global-flag | left-out | - | The app reads the display strings; the parser also accepts codes. |
| gflag-memory | --memory | global-flag | app | Plan | GPU VRAM override for the what-if. |
| gflag-memory-percent | --memory-percent | global-flag | app | Plan | Percentage of detected VRAM for the what-if. |
| gflag-ram | --ram | global-flag | app | Plan | System RAM override for the what-if. |
| gflag-ram-percent | --ram-percent | global-flag | app | Plan | Percentage of detected RAM for the what-if. |
| gflag-cpu-cores | --cpu-cores | global-flag | app | Plan | CPU core override for the what-if. |
| gflag-profile | --profile | global-flag | app | Plan | Score against a whole hardware profile instead of this machine. |
| gflag-llama-cpp-path | --llama-cpp-path | global-flag | app | Settings | Directory containing the llama.cpp binaries. |
| gflag-max-context | --max-context | global-flag | app | Plan | Context cap for memory estimation in the what-if. |
| gflag-tui | --tui | global-flag | left-out | - | The app replaces the terminal UI. |
| gflag-no-dashboard | --no-dashboard | global-flag | left-out | - | The app replaces the dashboard and always passes it. |
| gflag-api-key | --api-key | global-flag | app | Benchmark | Key for localmaxxing.com community benchmark data. Falls back to LOCALMAXXING_API_KEY. (check) |
| gflag-cluster | --cluster | global-flag | left-out | - | Multi-node cluster detection. |
| gflag-no-cluster | --no-cluster | global-flag | left-out | - | Multi-node cluster detection only. |
| gflag-help | --help, -h | global-flag | left-out | - | Terminal help text. |
| gflag-version | --version, -V | global-flag | app | About | The app reads it for the version gate and shows the engine version. |
| gflag-perfect | root --perfect, -p | global-flag | app | Models | Root-level fit option, same as `fit --perfect`. |
| gflag-concurrency | root --concurrency | global-flag | app | Models | Root-level fit option, same as `fit --concurrency`. (check) |
| gflag-tool-use | root --tool-use | global-flag | app | Models | Root-level fit option, same as `fit --tool-use`. |
| gflag-limit | root --limit, -n | global-flag | app | Models | Root-level fit option, same as `fit --limit`. |
| gflag-sort | root --sort | global-flag | app | Models | Root-level fit option, same as `fit --sort`. |
| gflag-cli | --cli | global-flag | left-out | - | Classic table output; the app reads JSON. |
| gflag-csv | --csv | global-flag | left-out | - | CSV output; the app reads JSON. |
| env-ollama-host | OLLAMA_HOST | env | app | Settings | Ollama base URL, default http://localhost:11434. |
| env-ollama-context-length | OLLAMA_CONTEXT_LENGTH | env | app | Plan | Default context cap when `--max-context` is not set. (check) |
| env-hf-token | HF_TOKEN | env | app | Updates | HuggingFace token fallback for `update`. (check) |
| env-hugging-face-hub-token | HUGGING_FACE_HUB_TOKEN | env | app | Updates | Second HuggingFace token fallback for `update`. (check) |
| env-llama-cpp-path | LLAMA_CPP_PATH | env | app | Settings | Directory containing llama.cpp binaries, checked before PATH. |
| env-llama-server-host | LLAMA_SERVER_HOST | env | app | Settings | Full URL for llama-server provider detection. |
| env-llama-server-port | LLAMA_SERVER_PORT | env | app | Settings | llama-server port, default 8080. |
| env-llmfit-models-dir | LLMFIT_MODELS_DIR | env | app | GetModels | Overrides the GGUF model directory. (check) |
| env-llmfit-custom-models | LLMFIT_CUSTOM_MODELS | env | left-out | - | No llmfit command manages custom models; the app never edits llmfit's files. (check) |
| env-llmfit-hardware-profiles | LLMFIT_HARDWARE_PROFILES | env | app | ThisPc | Overrides the directory scanned for user profiles. |
| env-llmfit-bench-store | LLMFIT_BENCH_STORE | env | app | Benchmark | Overrides where local benchmark results are stored. (check) |
| env-llmfit-gh-client-id | LLMFIT_GH_CLIENT_ID | env | left-out | - | GitHub login for `bench --share` only. |
| env-github-token | GITHUB_TOKEN | env | left-out | - | `bench --share` authentication only. |
| env-gh-token | GH_TOKEN | env | left-out | - | `bench --share` authentication only. |
| env-localmaxxing-api-key | LOCALMAXXING_API_KEY | env | app | Benchmark | Community benchmark data from localmaxxing.com. (check) |
| env-docker-model-runner-host | DOCKER_MODEL_RUNNER_HOST | env | app | Settings | Docker Model Runner endpoint. |
| env-lmstudio-host | LMSTUDIO_HOST | env | app | Settings | LM Studio endpoint. |
| env-lmstudio-api-key | LMSTUDIO_API_KEY | env | app | Settings | LM Studio bearer token. |
| env-vllm-host | VLLM_HOST | env | app | Settings | vLLM endpoint. |
| env-vllm-port | VLLM_PORT | env | app | Settings | vLLM port, default 8000. |
| env-mlx-lm-host | MLX_LM_HOST | env | app | Settings | MLX server endpoint. |
| env-ramalama-host | RAMALAMA_HOST | env | app | Settings | RamaLama endpoint. |
| env-ferrum-host | FERRUM_HOST | env | app | Settings | Ferrum endpoint, default http://localhost:8000. |
| env-llmfit-dashboard-host | LLMFIT_DASHBOARD_HOST | env | left-out | - | Web dashboard only. |
| env-llmfit-dashboard-port | LLMFIT_DASHBOARD_PORT | env | left-out | - | Web dashboard only. |
| env-nats-url | NATS_URL | env | left-out | - | NATS events only. |
| env-ray-auth-token | RAY_AUTH_TOKEN | env | left-out | - | Ray cluster only. |
| env-ray-auth-token-path | RAY_AUTH_TOKEN_PATH | env | left-out | - | Ray cluster only. |
| env-llmfit-debug | LLMFIT_DEBUG | env | left-out | - | Writes estimation debug lines to stderr. |
| env-llmfit-ddr-bandwidth | LLMFIT_DDR_BANDWIDTH | env | left-out | - | Undocumented DDR bandwidth override for estimates. (check) |
| env-path | PATH | env | left-out | - | Standard OS lookup for runtime binaries; the app inherits the user's PATH and has no setting. |
| env-home | HOME | env | left-out | - | Unix home lookup for the MLX cache; Windows uses APPDATA. |
| env-programfiles | ProgramFiles | env | left-out | - | Windows directory lookup for provider discovery, no user setting. |
| env-localappdata | LOCALAPPDATA | env | left-out | - | Windows directory lookup for provider discovery, no user setting. |
| env-hostname | HOSTNAME | env | left-out | - | Node name for cluster and NATS events only. |
| env-wsl-interop | WSL_INTEROP | env | left-out | - | WSL detection only. |
| env-wsl-distro-name | WSL_DISTRO_NAME | env | left-out | - | WSL detection only. |
| tui-key-up-down | Up and Down, j and k | tui-key | left-out | - | Terminal navigation; the app uses standard Windows controls and keyboard. |
| tui-key-ctrl-u | Ctrl-U | tui-key | app | Models | Clears the search box in search mode; half page up in normal mode. |
| tui-key-ctrl-d | Ctrl-D | tui-key | left-out | - | Terminal navigation; half page down. |
| tui-key-page-up-down | PgUp and PgDn | tui-key | left-out | - | Terminal navigation; scrolls by 10. |
| tui-key-home-end | Home, g and G | tui-key | left-out | - | Terminal navigation; jumps to top or bottom. |
| tui-key-slash | / | tui-key | app | Models | Search mode over name, provider, params and use case. |
| tui-key-enter | Enter | tui-key | app | ModelDetail | Opens the detail view for the selected model. |
| tui-key-esc | Esc | tui-key | left-out | - | Terminal navigation; clears search, closes a view or goes back. |
| tui-key-f | f | tui-key | app | Models | Fit filter: All, Runnable, Perfect, Good, Marginal, Too Tight, TQ+ Fit. |
| tui-key-shift-f | F | tui-key | app | Models | Filter popup: parameter range, memory percent range, sort direction, fit and availability. |
| tui-key-a | a | tui-key | app | Models | Availability filter: All, GGUF Avail, Installed. |
| tui-key-shift-t | T | tui-key | app | Models | Tensor-parallel compatibility filter: All, TP=2, TP=3, TP=4. |
| tui-key-s | s | tui-key | app | Models | Sort column: Score, Params, Mem%, Ctx, Date, Use Case. |
| tui-key-v | v | tui-key | app | Compare | Starts a contiguous selection for multi-model compare. |
| tui-key-shift-v | V | tui-key | left-out | - | Terminal column-select navigation; every filter it opens has its own key and row. |
| tui-key-t | t | tui-key | app | Settings | Theme selection. The app has light and dark; llmfit's ten terminal palettes are terminal-only. |
| tui-key-p | p | tui-key | app | Plan | Plan view for the selected model. |
| tui-key-shift-p | P | tui-key | app | Models | Provider filter popup with fuzzy search. |
| tui-key-shift-u | U | tui-key | app | Models | Use-case filter popup. |
| tui-key-shift-c | C | tui-key | app | Models | Capability filter popup. |
| tui-key-shift-l | L | tui-key | app | Models | License filter popup. |
| tui-key-shift-r | R | tui-key | app | Models | Runtime filter popup: llama.cpp, MLX, vLLM. |
| tui-key-shift-s | S | tui-key | app | Plan | Hardware simulation popup: override RAM, VRAM and CPU cores. |
| tui-key-shift-a | A | tui-key | app | Plan | Advanced config popup: efficiency, run-mode factors and context cap. (check) |
| tui-key-b | b | tui-key | app | Benchmark | Community leaderboard view. (check) |
| tui-key-leaderboard-search | / (in the leaderboard) | tui-key | app | Benchmark | Searches the community results. (check) |
| tui-key-shift-i | I | tui-key | app | Benchmark | Inference bench view; I again reruns. |
| tui-key-bench-routing | r (in the inference bench) | tui-key | app | Benchmark | Switches to the routing matrix view. (check) |
| tui-key-bench-pending | c (in the inference bench) | tui-key | app | Benchmark | Runs only the models that have no result yet. (check) |
| tui-key-h | h | tui-key | left-out | - | Terminal keybinding help popup. |
| tui-key-m | m | tui-key | app | Compare | Marks the selected model for two-model compare. |
| tui-key-c | c | tui-key | app | Compare | Opens the compare view. |
| tui-key-x | x | tui-key | app | Compare | Clears the compare mark. |
| tui-key-i | i | tui-key | app | Models | Installed-first sorting from any detected provider. |
| tui-key-d | d | tui-key | app | GetModels | Downloads the selected model, with a provider picker when several are available. |
| tui-key-shift-d | D | tui-key | app | GetModels | Download manager: active download, config and history. |
| tui-key-download-delete | x then y (in the download manager) | tui-key | app | GetModels | Removes a failed history entry, or deletes a downloaded model. (check) |
| tui-key-download-edit-dir | e (in the download manager) | tui-key | app | GetModels | Edits the GGUF models directory. |
| tui-key-r | r | tui-key | app | Models | Refreshes installed models from runtime providers. |
| tui-key-y | y | tui-key | app | ModelDetail | Copies the selected model id to the clipboard. (check) |
| tui-key-q | q | tui-key | left-out | - | Terminal navigation; quits. |
| tui-key-tab | Tab | tui-key | left-out | - | Terminal navigation; moves focus between fields and panes. |
| tui-key-shift-tab | Shift-Tab | tui-key | left-out | - | Terminal navigation; moves focus backwards. |
| tui-key-space | Space | tui-key | app | Models | Toggles the highlighted value in a filter popup. |
| tui-key-left-right | Left and Right | tui-key | left-out | - | Terminal navigation; moves the cursor in a field or scrolls compare columns. |
| tui-key-backspace-delete | Backspace and Delete | tui-key | left-out | - | Edits a text field; the app uses standard Windows text boxes. |
| tui-key-ctrl-r | Ctrl-R | tui-key | app | Plan | Resets the simulation to the detected hardware. |
| tui-key-ctrl-a | Ctrl-A | tui-key | app | Models | Selects every value in the provider filter popup. |
| tui-key-ctrl-n | Ctrl-N | tui-key | app | Models | Selects no values in the provider filter popup. |
| tui-view-model-table | model table | tui-view | app | Models | Ranked rows with score, tok/s, quant, run mode, memory and use case. |
| tui-view-system-bar | system bar | tui-view | app | ThisPc | CPU, RAM, GPU, VRAM and backend at the top of the screen. |
| tui-view-search-and-filter-bar | search and filter bar | tui-view | app | Models | Search box, active filters and sort indicator. |
| tui-view-detail | detail view | tui-view | app | ModelDetail | Full fit analysis for one model. |
| tui-view-compare | compare view | tui-view | app | Compare | Marked model against the selected model. |
| tui-view-multi-compare | multi-compare view | tui-view | app | Compare | Rows are attributes, columns are models; best values highlighted. |
| tui-view-plan | plan view | tui-view | app | Plan | Editable context, quant and target TPS with minimum and recommended hardware. |
| tui-view-provider-popup | provider popup | tui-view | app | Models | Provider filter list. |
| tui-view-use-case-popup | use-case popup | tui-view | app | Models | Use-case filter list. |
| tui-view-capability-popup | capability popup | tui-view | app | Models | Capability filter list. |
| tui-view-quant-popup | quantization popup | tui-view | app | Models | Quantization filter list. |
| tui-view-run-mode-popup | run-mode popup | tui-view | app | Models | Run-mode filter list: GPU, MoE, CPU+GPU, CPU. |
| tui-view-params-bucket-popup | parameter bucket popup | tui-view | app | Models | Size buckets: under 3B, 3 to 7B, 7 to 14B, 14 to 30B, 30 to 70B, 70B+. |
| tui-view-license-popup | license popup | tui-view | app | Models | License filter list. |
| tui-view-runtime-popup | runtime popup | tui-view | app | Models | Runtime filter list. |
| tui-view-download-provider-popup | download provider popup | tui-view | app | GetModels | Pick which provider downloads the model. |
| tui-view-help-popup | help popup | tui-view | left-out | - | Terminal keybinding list. |
| tui-view-simulation-popup | simulation popup | tui-view | app | Plan | RAM, VRAM and CPU overrides with a SIM badge while active. |
| tui-view-advanced-config-popup | advanced config popup | tui-view | app | Plan | Efficiency, GPU, CPU offload, MoE, tensor parallel and CPU-only factors. (check) |
| tui-view-download-manager | download manager | tui-view | app | GetModels | Active download, models directory and download history. |
| tui-view-community-leaderboard | community leaderboard | tui-view | app | Benchmark | Measured results from other users on the same hardware. (check) |
| tui-view-bench-hw-picker | leaderboard hardware picker | tui-view | app | Benchmark | Browse results for another GPU or chip. (check) |
| tui-view-bench-offer-popup | benchmark offer popup | tui-view | app | Benchmark | Offers to benchmark the selected installed model; the share toggle is Long run. (check) |
| tui-view-inference-bench | inference bench view | tui-view | app | Benchmark | Live TTFT, TPS and latency per installed model, plus the routing matrix. |
| tui-view-filter-popup | filter popup | tui-view | app | Models | The F popup with ranges and sort direction. |
| tui-view-status-bar | status bar | tui-view | left-out | - | Terminal mode labels and key hints. |
| tui-view-themes | colour themes | tui-view | app | Settings | Ten built-in themes. The app uses light and dark. |
| other-mouse | mouse navigation | other | left-out | - | Terminal mouse handling; the app uses standard Windows pointer controls. |
| other-mcp-server | MCP stdio server | other | left-out | - | Agent tool mode, not a desktop feature. |
| other-nats-events | NATS events | other | left-out | - | Cluster and event publishing only. |
| other-web-dashboard | web dashboard | other | left-out | - | The app replaces it. |
| other-rest-api | REST API | other | left-out | - | The `serve` server; the app runs the binary directly. |
| other-bench-share | benchmark sharing | other | left-out | - | Uploads results as a pull request; Long run. |
| other-custom-models | custom models file | other | left-out | - | No llmfit command manages the file; the app never edits llmfit's files. (check) |
| other-bench-local-store | local benchmark store | other | app | Benchmark | Every successful run is saved locally and feeds later estimates. |
| other-installed-detection | installed model detection | other | app | Models | Installed marks from Ollama, llama.cpp, MLX, LM Studio, vLLM, Docker Model Runner and RamaLama. |
| other-tui | terminal UI | other | left-out | - | The app replaces it. |

## Command output forms

All JSON documents are pretty printed with two spaces and a trailing newline. Errors that carry JSON use `{"error":{"kind","message"}}` (`llmfit-tui/src/display.rs:579`). Warnings, cluster banners and most errors go to stderr.

- `system`: one JSON object, `{"providers":{"llama.cpp":{...}},"system":{...}}` (`llmfit-tui/src/main.rs:1565`, print at `:1582`). This is the only command that adds the provider block. Text mode prints the same specs as lines.
- `hardware list`: one JSON object, `{"profiles":[...],"errors":[...]}` (`llmfit-tui/src/main.rs:1815`, print at `:1826`). Unreadable profiles are in `errors` and also on stderr in text mode (`:1859`).
- `hardware show`: one JSON object with `profile`, `origin`, `effective` and `calibration_applied` (`llmfit-tui/src/main.rs:1870` to `:1894`).
- `hardware validate`: one JSON object, `{"ok":bool,"results":[{"path","ok","name"|"error"}]}` (`llmfit-tui/src/main.rs:2005` to `:2028`). On failure it still prints the JSON, then writes `Error: N of M profile file(s) failed validation` to stderr and exits 1 (`:2038`, handler at `:4350`).
- `hardware path`: one JSON object, `{"path","exists"}` (`llmfit-tui/src/main.rs:2052`). Text mode prints the path and a stderr note when it does not exist (`:2062` to `:2066`).
- `doctor`: Markdown text on stdout (`llmfit-tui/src/main.rs:4344`, built by `llmfit-core/src/doctor.rs`). `--json` is ignored. Ends at the end of the report, exit 0.
- `claim`: with `--json`, one object with camelCase keys `model`, `claimName`, `quant`, `weightsGb`, `memoryGi`, `minBandwidthGBs`, `minTps`, `efficiencyPct`, `deviceClass`, `resolverVersion` (`llmfit-core/src/claim.rs:146` to `:165`). Without it, YAML with provenance comments (`llmfit-core/src/claim.rs:172`).
- `list`: one JSON array of model objects, no envelope (`llmfit-tui/src/main.rs:4404`). No limit flag. Roughly 19 MB on this laptop (`lanes.md:42`).
- `fit`: one JSON object, `{"system":{...},"models":[...]}` (`llmfit-tui/src/display.rs:563`, print at `:572`). The whole document is built and printed once, so it is not streamable.
- `search`: one JSON array of model objects, no envelope (`llmfit-tui/src/main.rs:4443`). Exit 0 with an empty array when nothing matches.
- `info`: one JSON object with the same envelope as `fit` and exactly one entry in `models` (`llmfit-tui/src/main.rs:4503`, serializer `llmfit-tui/src/display.rs:563`). A bad or ambiguous selector prints the JSON error envelope and exits 1 (`llmfit-tui/src/main.rs:4481`).
- `diff`: one JSON object `{"system":{...},"models":[...]}`, but from a different serializer: the raw `SystemSpecs` and `ModelFit` structs (`llmfit-tui/src/display.rs:886` to `:899`). Keys therefore differ from `fit` and `info`, for example `system.total_cpu_cores` and `models[].model.name`. Errors are plain text on stderr, not JSON (`llmfit-tui/src/main.rs:2324` to `:2388`).
- `concurrency`: one JSON object `{"model","run_mode","fit_level","target_users","max_context_for_target","estimate":{...}}` (`llmfit-tui/src/main.rs:3406` to `:3418`). Inside this document `run_mode` and `fit_level` are Rust Debug names, not the display strings used by `fit`. Errors use the JSON error envelope (`:4545`).
- `plan`: one JSON object, the serialized `PlanEstimate`: `model_name`, `provider`, `context`, `quantization`, `disk_size_gb`, `kv_quant`, `target_tps`, `minimum`, `recommended`, `run_paths`, `current`, `upgrade_deltas`, `kv_alternatives`, `estimate_notice` (`llmfit-tui/src/display.rs:1068`). Errors use the JSON error envelope (`llmfit-tui/src/main.rs:4564`).
- `storage`: one JSON object `{"system":{...},"storage":{...}}` (`llmfit-tui/src/display.rs:1075`). `--csv` is rejected with exit 1 (`llmfit-tui/src/main.rs:3219`). Errors use the JSON error envelope (`:4575`).
- `recommend`: one JSON object with the same envelope as `fit` (`llmfit-tui/src/main.rs:2726` to `:2731`). `--output-llamacpp` adds one `llamacpp_command` key per compatible model (`llmfit-tui/src/display.rs:593` to `:609`). JSON is the default. A cluster refusal prints the JSON error envelope (`docs/json-output.md:274`).
- `download`: no JSON, `--json` is ignored (`llmfit-tui/src/main.rs:2740` has no json parameter). Progress is stdout: each `PullEvent::Progress` prints a carriage-return line `  {pct}% - {status}`, or `  {status}` when there is no percent (`:2917` to `:2924`). `PullEvent::Done` prints `Download complete!`, the saved path and a run hint (`:2926` to `:2975`). A failed transfer prints `Download failed: ...` to stderr and exits 1 (`:2978`); a failure to start prints `Failed to start download: ...` to stderr and exits 1 (`:2989`).
- `hf-search`: no JSON, `--json` is ignored (`llmfit-tui/src/main.rs:3084`). Prints `Searching HuggingFace ...`, then a two-column text table `Repository` and `Type`, then two hint lines (`:3087` to `:3105`). No results prints one message and exits 0.
- `update`: no JSON, `--json` is ignored (`llmfit-tui/src/main.rs:2996`). `--status` prints `Cache file`, `Models` and `Last update` lines (`:3020` to `:3025`). `--clear` prints a count (`:3034` to `:3039`). A fetch prints a banner, then each progress message from `update_model_cache` on stdout (`:3055` to `:3060`), then a summary block with added count, total and cache path (`:3062` to `:3075`). A failure prints `Update failed: ...` to stderr and exits 1 (`:3077`).
- `run`: no JSON, `--json` is ignored (`llmfit-tui/src/main.rs:3108`). It resolves the model file from a path or the cache (`:3114` to `:3137`), prints `Running ... with llama-cli...` (`:3185`) or `Starting llama-server on port ...` (`:3148`), then runs the child attached to the terminal and proxies its exit code (`:3167` to `:3175`, `:3199` to `:3207`). A missing binary prints two install hint lines to stderr and exits 1 (`:3142`, `:3178`).
- `serve`: no JSON on stdout; it binds the HTTP server and runs until terminated (`llmfit-tui/src/main.rs:4682`).
- `bench`: JSON shapes are in `docs/json-output.md`. A single target prints `{"result":{...}}` (`llmfit-tui/src/main.rs:3664`); `--all` prints `{"results":[...]}` (`:3621` to `:3624`); quality prints `{"quality_results":[...]}` and with `--routing` also `routing` and `runner_ups` (`:4068`, `:4076`); the tool probe prints the probe object with no wrapper (`:3768`). Progress is stderr only: `Warming up...` then `\r  Run i/total...` (`:3645` to `:3653`, `:3589` to `:3597`). Every success is stored locally and a one-line save hint goes to stderr (`:3692` to `:3695`). Bare `bench` with no action flag opens the bench TUI and prints no document (`:4713` to `:4724`).
- `cluster status`: with `--json`, one object from `cluster_json` (`llmfit-tui/src/cluster_cli.rs:165` to `:167`, shape at `:223`). `cluster init` prints `init_json` plus `warnings` (`:152`), `cluster clear` prints `{"removed":true}` (`:179`). All left out.
- `help`: clap help text on stdout, identical to `--help`.
- No subcommand with `--json`: `fit` with the root flags (`llmfit-tui/src/main.rs:4766`).

## Not in the starting map

These are llmfit features the spec's page map does not mention, or mentions only by implication:

- `hardware validate` and `hardware path`, two nested commands the map's "hardware profiles" line does not name.
- The TUI hardware simulation popup (`S`) and its Ctrl-R reset. The map describes the what-if by flags and profiles but names no view.
- The TUI advanced config popup (`A`), which tunes llmfit's own estimation factors.
- The community leaderboard (`b`), its hardware picker (`H`), the localmaxxing.com data and `--api-key` / `LOCALMAXXING_API_KEY`.
- The benchmark offer popup that `b` opens for an installed model.
- The inference bench view (`I`) and its routing matrix.
- `bench --quality`, `--routing`, `--tool-calls`, `--roles`, `--quality-config` and `--skip`.
- `recommend --output-llamacpp` and the `llamacpp_command` field.
- `download --list`, `--budget` and `--output-dir`, plus the download manager's history and delete actions.
- `update --status` and `update --clear`.
- `run --server`, `--port`, `--ngl` and `--ctx-size`.
- The extra TUI filters: availability (`a`), tensor-parallel compatibility (`T`), run mode, parameter buckets, license and runtime popups, the range filter popup (`F`) and sort direction.
- `y` to copy a model id and `i` for installed-first sorting.
- `concurrency --users`, `--context` and `--kv-quant`.
- `storage --os-reserve`, `--scratch`, `--headroom` and `--selection`.
- The custom models file and `LLMFIT_CUSTOM_MODELS`.
- Ten terminal colour themes, against the app's light and dark setting.
