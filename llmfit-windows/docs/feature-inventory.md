# llmfit feature inventory for the Windows app

This is the feature contract for llmfit 1.1.24, the official release the app ships, on branch `windows-gui`. File and line references below were read in llmfit 1.1.22; 1.1.24 keeps those output forms, and what it adds is listed as `left-out` rows. It covers commands, flags, environment variables read by llmfit, and terminal UI keys and views. The CLI was checked against `--help`, `llmfit-tui/src/main.rs` and `llmfit-tui/src/cluster_cli.rs`. Terminal keys and views follow `llmfit-tui/src/tui_events.rs`, `llmfit-tui/src/tui_app.rs` and `llmfit-tui/src/tui_ui.rs`. Where help or the guides differ from the release code, the code and binary decide.

An `app` row names the responsible `LlmFitWindows.Core.AppPage` and starts with a working CLI form. Angle brackets mark values to supply. Environment rows describe values inherited or passed to the child process. Root options are grouped under `gflag-`. Only the options marked global in clap can appear after a subcommand. The app passes `--json --no-dashboard` on every call and reads plain text for commands that ignore JSON.

The spec also calls for app-owned light and dark themes, a Help link, and static About credits and notices. These are shell requirements. About gets the engine version from `--version` and the release, commit and signer from the packaged `engine.json`. Updates gets cache age from `update --status`.

| Id | Feature | Kind | Status | Page | Reason |
|---|---|---|---|---|---|
| cmd-system | system | command | app | ThisPc | via `system --json --no-dashboard`. CPU, RAM, GPU, backend and llama.cpp detection. |
| cmd-hardware | hardware | command | left-out | - | Parent command. Its four profile actions have their own rows. |
| cmd-hardware-list | hardware list | command | app | ThisPc | via `hardware list --json --no-dashboard`. Lists bundled and user profiles. |
| cmd-hardware-show | hardware show | command | app | ThisPc | via `hardware show <name-or-path> --json --no-dashboard`. Shows profile fields and effective hardware. |
| cmd-hardware-validate | hardware validate | command | app | ThisPc | via `hardware validate <path> --json --no-dashboard`. Reports strict validation results per file, including failures. |
| cmd-hardware-path | hardware path | command | app | ThisPc | via `hardware path --json --no-dashboard`. Shows the directory scanned for user profiles. |
| cmd-hardware-help | hardware help | command | left-out | - | Clap help for hardware commands. |
| cmd-doctor | doctor | command | app | ThisPc | via `doctor --json --no-dashboard`. Shows the Markdown diagnostic report and supports copying it. |
| cmd-claim | claim | command | left-out | - | Kubernetes DRA ResourceClaim generator, a cluster tool. |
| cmd-list | list | command | app | Models | via `list --json --no-dashboard`. Returns the catalogue without fit scores or a limit. |
| cmd-fit | fit | command | app | Models | via `fit --json --no-dashboard`. Returns scored models and installed marks. |
| cmd-search | search | command | app | Models | via `search <query> --json --no-dashboard`. Matches all query terms across model name, provider and parameter size. |
| cmd-info | info | command | app | ModelDetail | via `info <model> --json --no-dashboard`. Returns one model's fit, scores, memory, quantization, runtime and estimate basis. |
| cmd-diff | diff | command | app | Compare | via `diff <model-a> <model-b> --json --no-dashboard`. For auto-compare, use `diff --limit <n> --json --no-dashboard`. |
| cmd-concurrency | concurrency | command | app | Plan | via `concurrency <model> --json --no-dashboard`. Estimates concurrent sessions across a context ladder. |
| cmd-plan | plan | command | app | Plan | via `plan <model> --context <tokens> --json --no-dashboard`. Estimates hardware requirements and upgrade deltas. |
| cmd-storage | storage | command | app | Plan | via `storage --json --no-dashboard`. Estimates SSD capacity for a library of runnable models. |
| cmd-recommend | recommend | command | app | Models | via `recommend --json --no-dashboard`. Returns top picks. JSON is the default. |
| cmd-download | download | command | app | GetModels | via `download <model> --json --no-dashboard`. Downloads GGUF through llama.cpp's provider. Progress is text. Cancel stops the process tree. |
| cmd-hf-search | hf-search | command | app | GetModels | via `hf-search <query> --json --no-dashboard`. Returns a text table of GGUF repositories. |
| cmd-update | update | command | app | Updates | via `update --json --no-dashboard`. Refreshes the Hugging Face model cache and prints progress text. |
| cmd-run | run | command | app | GetModels | via `run <model-or-path> --json --no-dashboard`. Launches llama-cli with inherited terminal I/O; the app opens the same llama-cli itself, without `-cnv` (see `ARCHITECTURE.md`). Use `run <model-or-path> --server --json --no-dashboard` for llama-server. |
| cmd-serve | serve | command | left-out | - | REST API and web dashboard server. The app invokes the CLI directly. |
| cmd-bench | bench | command | app | Benchmark | via `bench <model> --json --no-dashboard`. Returns throughput results. Quality, routing and tool-call probes use their own flags. |
| cmd-cluster | cluster | command | left-out | - | Multi-node cluster configuration. |
| cmd-cluster-init | cluster init | command | left-out | - | Interactive or Ray Dashboard cluster discovery. |
| cmd-cluster-status | cluster status | command | left-out | - | Saved cluster configuration. |
| cmd-cluster-plan | cluster plan | command | left-out | - | Ranks vLLM server layouts for a saved GPU cluster. Servers, not this PC. New in 1.1.24. |
| cmd-cluster-clear | cluster clear | command | left-out | - | Remove the saved cluster configuration. |
| cmd-cluster-help | cluster help | command | left-out | - | Clap help for cluster commands. |
| cmd-help | help | command | left-out | - | Clap help text. The Help entry opens the app's own page in the browser. |
| flag-claim-min-tps | claim --min-tps | flag | left-out | - | Kubernetes claim only. |
| flag-claim-quant | claim --quant | flag | left-out | - | Kubernetes claim only. |
| flag-claim-efficiency | claim --efficiency | flag | left-out | - | Kubernetes claim only. |
| flag-claim-device-class | claim --device-class | flag | left-out | - | Kubernetes claim only. |
| flag-claim-template | claim --template | flag | left-out | - | Kubernetes ResourceClaimTemplate only. |
| flag-claim-name | claim --name | flag | left-out | - | Kubernetes claim only. |
| flag-list-sort | list --sort | flag | left-out | - | `list --json` emits catalogue order. `--sort` only changes the text table. Catalogue sorting in the app is presentation. |
| flag-fit-show-incompatible | fit --show-incompatible | flag | app | Models | via `fit --show-incompatible --json --no-dashboard`. Includes backend-incompatible models with `runnable: false`. |
| flag-fit-perfect | fit --perfect, -p | flag | app | Models | via `fit --perfect --json --no-dashboard`. Perfect fits only. |
| flag-fit-tool-use | fit --tool-use | flag | app | Models | via `fit --tool-use --json --no-dashboard`. Models with tool/function-call capability only. |
| flag-fit-providers | fit --providers | flag | app | Models | via `fit --providers <providers> --json --no-dashboard`. Provider names are comma separated and case insensitive. |
| flag-fit-limit | fit --limit, -n | flag | app | Models | via `fit --limit <n> --json --no-dashboard`. Caps result count. |
| flag-fit-sort | fit --sort | flag | app | Models | via `fit --sort tps --json --no-dashboard`. Sort keys are score, tps, params, mem, ctx, date, use and provider. |
| flag-fit-concurrency | fit --concurrency | flag | left-out | - | `fit --json` omits the text-only concurrency section. Its row labels truncate at 40 characters. Plan uses `concurrency <model> --json --no-dashboard`. |
| flag-diff-sort | diff --sort | flag | app | Compare | via `diff --sort tps --json --no-dashboard`. Sorts candidates for auto-compare. |
| flag-diff-fit | diff --fit | flag | app | Compare | via `diff --fit runnable --json --no-dashboard`. Auto-compare filters are all, perfect, good, marginal, tight and runnable. |
| flag-diff-limit | diff --limit, -n | flag | app | Compare | via `diff --limit <n> --json --no-dashboard`. Auto-compare requires at least two results. |
| flag-concurrency-quant | concurrency --quant | flag | app | Plan | via `concurrency <model> --quant <quant> --json --no-dashboard`. Overrides weight quantization. |
| flag-concurrency-kv-quant | concurrency --kv-quant | flag | app | Plan | via `concurrency <model> --kv-quant q8_0 --json --no-dashboard`. Accepts fp16, fp8, q8_0, q4_0 and tq. |
| flag-concurrency-context | concurrency --context | flag | app | Plan | via `concurrency <model> --context <tokens> --json --no-dashboard`. Uses a single context length. |
| flag-concurrency-users | concurrency --users | flag | app | Plan | via `concurrency <model> --users <n> --json --no-dashboard`. Finds the largest context in the estimate that fits the requested sessions. |
| flag-concurrency-instances | concurrency --instances | flag | left-out | - | Counts separate copies of a model, one server process per user. The Plan page shows sessions that share one copy. New in 1.1.24. |
| flag-concurrency-codes | concurrency --codes | flag | left-out | - | Prints codes instead of names for fit level and run mode. The app reads the names. New in 1.1.24. |
| flag-plan-context | plan --context | flag | app | Plan | via `plan <model> --context <tokens> --json --no-dashboard`. Context length is required. |
| flag-plan-quant | plan --quant | flag | app | Plan | via `plan <model> --context <tokens> --quant <quant> --json --no-dashboard`. Overrides weight quantization. |
| flag-plan-kv-quant | plan --kv-quant | flag | app | Plan | via `plan <model> --context <tokens> --kv-quant q8_0 --json --no-dashboard`. Selects KV cache representation. |
| flag-plan-target-tps | plan --target-tps | flag | app | Plan | via `plan <model> --context <tokens> --target-tps <tok-s> --json --no-dashboard`. Sets the target decode speed. |
| flag-storage-keep | storage --keep | flag | app | Plan | via `storage --keep <n> --json --no-dashboard`. Selects how many distinct runnable models to keep. |
| flag-storage-selection | storage --selection | flag | app | Plan | via `storage --selection largest --json --no-dashboard`. Selects models by `score` or `largest`. |
| flag-storage-os-reserve | storage --os-reserve | flag | app | Plan | via `storage --os-reserve <size> --json --no-dashboard`. Reserves space for the OS, apps and other files. |
| flag-storage-scratch | storage --scratch | flag | app | Plan | via `storage --scratch <size-or-auto> --json --no-dashboard`. Reserves download scratch space. |
| flag-storage-headroom | storage --headroom | flag | app | Plan | via `storage --headroom <percent> --json --no-dashboard`. Sets the percentage of suggested SSD capacity to keep free. |
| flag-storage-perfect | storage --perfect | flag | app | Plan | via `storage --perfect --json --no-dashboard`. Keeps Perfect fits only. |
| flag-storage-search | storage --search | flag | app | Plan | via `storage --search <query> --json --no-dashboard`. Matches model name, provider or parameter size. |
| flag-recommend-limit | recommend --limit, -n | flag | app | Models | via `recommend --limit <n> --json --no-dashboard`. Caps top picks. |
| flag-recommend-use-case | recommend --use-case | flag | app | Models | via `recommend --use-case <category> --json --no-dashboard`. Accepts general, coding, reasoning, chat, multimodal and embedding. |
| flag-recommend-min-fit | recommend --min-fit | flag | app | Models | via `recommend --min-fit <level> --json --no-dashboard`. Accepts perfect, good and marginal. |
| flag-recommend-runtime | recommend --runtime | flag | app | Models | via `recommend --runtime <runtime> --json --no-dashboard`. Accepts mlx, llamacpp, vllm, bitnetcpp and any. |
| flag-recommend-force-runtime | recommend --force-runtime | flag | app | Models | via `recommend --force-runtime <runtime> --json --no-dashboard`. Forces a runtime. Conflicts with `--profile`. |
| flag-recommend-capability | recommend --capability | flag | app | Models | via `recommend --capability <caps> --json --no-dashboard`. Requires all requested capabilities. Accepts vision, tool_use, audio and tts. |
| flag-recommend-license | recommend --license | flag | app | Models | via `recommend --license <licenses> --json --no-dashboard`. Accepts comma-separated license filters. |
| flag-recommend-json | recommend --json | flag | app | Models | via `recommend --json --no-dashboard`. Uses the default JSON output. |
| flag-recommend-output-llamacpp | recommend --output-llamacpp | flag | app | Models | via `recommend --output-llamacpp --json --no-dashboard`. Adds `llamacpp_command` when llmfit can build one for a recommended model. |
| flag-recommend-family | recommend --family | flag | left-out | - | Ranks one model family for vLLM servers with NVIDIA CUDA or AMD ROCm graphics cards. New in 1.1.24. |
| flag-download-quant | download --quant, -q | flag | app | GetModels | via `download <model> --quant <quant> --json --no-dashboard`. Matches the quantization string in a GGUF filename. |
| flag-download-budget | download --budget | flag | app | GetModels | via `download <model> --budget <gb> --json --no-dashboard`. Sets the memory budget for engine-selected quantization. |
| flag-download-list | download --list | flag | app | GetModels | via `download <model> --list --json --no-dashboard`. Prints repository filenames and sizes without downloading. |
| flag-download-output-dir | download --output-dir | flag | app | GetModels | via `download <model> --output-dir <path> --json --no-dashboard`. Uses an existing directory for this download. |
| flag-hf-search-limit | hf-search --limit, -n | flag | app | GetModels | via `hf-search <query> --limit <n> --json --no-dashboard`. Caps the number of results printed. |
| flag-update-trending | update --trending | flag | app | Updates | via `update --trending <n> --json --no-dashboard`. Sets the number of trending models to fetch. |
| flag-update-downloads | update --downloads | flag | app | Updates | via `update --downloads <n> --json --no-dashboard`. Sets the number of top-downloaded models to fetch. Zero skips this list. |
| flag-update-token | update --token | flag | left-out | - | Not used: other programs can read a command line, so the Updates page gives a typed token to that update as HF_TOKEN instead (see env-hf-token). |
| flag-update-status | update --status | flag | app | Updates | via `update --status --json --no-dashboard`. Reports cache status and relative age without fetching. |
| flag-update-clear | update --clear | flag | app | Updates | via `update --clear --json --no-dashboard`. Clears the cached models. The app checks status after the call. |
| flag-run-server | run --server | flag | app | GetModels | via `run <model-or-path> --server --json --no-dashboard`. Starts the llama-server OpenAI-compatible API. |
| flag-run-port | run --port | flag | app | GetModels | via `run <model-or-path> --server --port <port> --json --no-dashboard`. Sets the server port. Default 8080. |
| flag-run-ngl | run --ngl, -g | flag | app | GetModels | via `run <model-or-path> --ngl <layers> --json --no-dashboard`. Sets the GPU layers. The default is -1. |
| flag-run-ctx-size | run --ctx-size, -c | flag | app | GetModels | via `run <model-or-path> --ctx-size <tokens> --json --no-dashboard`. Sets the context size. Default 4096. |
| flag-serve-host | serve --host | flag | left-out | - | Server only. |
| flag-serve-port | serve --port | flag | left-out | - | Server only. |
| flag-serve-unix-socket | serve --unix-socket | flag | left-out | - | Server only, Unix platforms only. |
| flag-serve-mcp | serve --mcp | flag | left-out | - | MCP stdio server mode. |
| flag-serve-send-events | serve --send-events | flag | left-out | - | NATS event publishing. |
| flag-serve-nats-url | serve --nats-url | flag | left-out | - | NATS event publishing. |
| flag-bench-provider | bench --provider | flag | app | Benchmark | via `bench <model> --provider <provider> --json --no-dashboard`. Accepts auto, ollama, vllm, ferrum, lmstudio, mlx and llamacpp. `--all` discovers targets across providers. |
| flag-bench-url | bench --url | flag | app | Benchmark | via `bench <model> --provider <provider> --url <url> --json --no-dashboard`. Overrides the endpoint for an explicit provider. |
| flag-bench-runs | bench --runs | flag | app | Benchmark | via `bench <model> --runs <n> --json --no-dashboard`. Sets the count for throughput or tool-call runs. Default 3. |
| flag-bench-all | bench --all | flag | app | Benchmark | via `bench --all --json --no-dashboard`. Runs against discovered models across providers. |
| flag-bench-json | bench --json | flag | app | Benchmark | via `bench <model> --json --no-dashboard`. Returns JSON for the requested bench and keeps the terminal view closed. |
| flag-bench-quality | bench --quality | flag | app | Benchmark | via `bench <model> --quality --json --no-dashboard`. Returns role-based quality scores and per-test results. |
| flag-bench-routing | bench --routing | flag | app | Benchmark | via `bench --all --routing --json --no-dashboard`. Returns quality scores, routing recommendations and runner-ups. |
| flag-bench-tool-calls | bench --tool-calls | flag | app | Benchmark | via `bench <model> --tool-calls --json --no-dashboard`. Returns a tool-call verdict and attempt details. |
| flag-bench-roles | bench --roles | flag | app | Benchmark | via `bench <model> --quality --roles <roles> --json --no-dashboard`. Runs only the named roles. |
| flag-bench-quality-config | bench --quality-config | flag | app | Benchmark | via `bench <model> --quality --quality-config <path> --json --no-dashboard`. Loads the chosen YAML config. |
| flag-bench-skip | bench --skip | flag | app | Benchmark | via `bench --all --quality --skip <patterns> --json --no-dashboard`. Skips models that match comma-separated substrings in a batch quality run. |
| flag-bench-share | bench --share | flag | left-out | - | Benchmarks can be uploaded as a GitHub pull request. Long run. |
| flag-bench-dry-run | bench --dry-run | flag | left-out | - | Only used by `--share`. Long run. |
| flag-bench-yes | bench --yes | flag | left-out | - | Only used by `--share`. Long run. |
| flag-cluster-init-ray-url | cluster init --ray-url | flag | left-out | - | Cluster only. |
| flag-cluster-init-kubeconfig | cluster init --kubeconfig | flag | left-out | - | Cluster only. New in 1.1.24. |
| flag-cluster-init-kubernetes | cluster init --kubernetes | flag | left-out | - | Cluster only. New in 1.1.24. |
| flag-cluster-init-context | cluster init --context | flag | left-out | - | Cluster only. New in 1.1.24. |
| flag-cluster-init-selector | cluster init --selector | flag | left-out | - | Cluster only. New in 1.1.24. |
| flag-cluster-init-total-capacity | cluster init --total-capacity | flag | left-out | - | Cluster only. New in 1.1.24. |
| flag-cluster-plan-context | cluster plan --context | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-kv-quant | cluster plan --kv-quant | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-users | cluster plan --users | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-precision | cluster plan --precision | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-nodes | cluster plan --nodes | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-min-fit | cluster plan --min-fit | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-limit | cluster plan --limit | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| flag-cluster-plan-csv | cluster plan --csv | flag | left-out | - | `cluster plan` only. New in 1.1.24. |
| gflag-json | --json | global-flag | app | Models | via `fit --json --no-dashboard`. The app passes `--json` on every call. |
| gflag-codes | --codes | global-flag | left-out | - | The app reads the display strings; the parser also accepts codes. Since 1.1.24 `concurrency` accepts it too. |
| gflag-memory | --memory | global-flag | app | Plan | via `fit --memory <size> --json --no-dashboard`. Overrides GPU VRAM. |
| gflag-memory-percent | --memory-percent | global-flag | app | Plan | via `fit --memory-percent <percent> --json --no-dashboard`. Sets a percentage of detected VRAM. |
| gflag-ram | --ram | global-flag | app | Plan | via `fit --ram <size> --json --no-dashboard`. Overrides system RAM. |
| gflag-ram-percent | --ram-percent | global-flag | app | Plan | via `fit --ram-percent <percent> --json --no-dashboard`. Sets a percentage of detected RAM. |
| gflag-cpu-cores | --cpu-cores | global-flag | app | Plan | via `fit --cpu-cores <n> --json --no-dashboard`. Overrides the detected core count. |
| gflag-profile | --profile | global-flag | app | Plan | via `fit --profile <name-or-path> --json --no-dashboard`. Uses a whole hardware profile. This conflicts with the individual sizing overrides. |
| gflag-llama-cpp-path | --llama-cpp-path | global-flag | app | Settings | via `system --llama-cpp-path <path> --json --no-dashboard`. Sets the binary directory for the invocation. |
| gflag-max-context | --max-context | global-flag | app | Plan | via `fit --max-context <tokens> --json --no-dashboard`. Also applies to `concurrency` and `storage`. |
| gflag-tui | --tui | global-flag | left-out | - | The app replaces the terminal UI. |
| gflag-no-dashboard | --no-dashboard | global-flag | left-out | - | Always passed by the runner. There is no dashboard control to expose. |
| gflag-api-key | root --api-key | global-flag | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| gflag-cluster | --cluster | global-flag | left-out | - | Multi-node cluster detection. |
| gflag-no-cluster | --no-cluster | global-flag | left-out | - | Multi-node cluster detection only. |
| gflag-help | --help, -h | global-flag | left-out | - | Terminal help text. |
| gflag-version | root --version, -V | global-flag | app | About | via `--version --json --no-dashboard`. Shows the engine version from one line of text. |
| gflag-perfect | root --perfect, -p | global-flag | app | Models | via `--perfect --json --no-dashboard`. Root fit option. Also available as `fit --perfect`. |
| gflag-concurrency | root --concurrency | global-flag | left-out | - | Root JSON fit has the same text-only concurrency section as `fit --concurrency`. |
| gflag-tool-use | root --tool-use | global-flag | app | Models | via `--tool-use --json --no-dashboard`. Root fit option. Also available as `fit --tool-use`. |
| gflag-limit | root --limit, -n | global-flag | app | Models | via `--limit <n> --json --no-dashboard`. Root fit option. Also available as `fit --limit`. |
| gflag-sort | root --sort | global-flag | app | Models | via `--sort tps --json --no-dashboard`. Root fit option. Also available as `fit --sort`. |
| gflag-cli | root --cli | global-flag | left-out | - | Classic terminal table output. |
| gflag-csv | --csv | global-flag | left-out | - | CSV export is outside the JSON engine contract. |
| env-ollama-host | OLLAMA_HOST | env | app | Settings | via `fit --json --no-dashboard`. Sets the Ollama endpoint for provider detection. |
| env-ollama-context-length | OLLAMA_CONTEXT_LENGTH | env | app | Plan | via `fit --json --no-dashboard`. Also applies to `concurrency` and `storage` when `--max-context` is absent. |
| env-hf-token | HF_TOKEN | env | app | Updates | via `update --json --no-dashboard` with HF_TOKEN set for that llmfit process only, when a token is typed (never in the command line). A typed token wins over both token variables. Blank adds nothing, so llmfit reads HF_TOKEN, then HUGGING_FACE_HUB_TOKEN, from Windows. |
| env-hugging-face-hub-token | HUGGING_FACE_HUB_TOKEN | env | left-out | - | No own control: a token typed on the Updates page goes to that update as HF_TOKEN, which llmfit reads first; llmfit still reads this one from the Windows environment when HF_TOKEN is not set. |
| env-llama-cpp-path | LLAMA_CPP_PATH | env | app | Settings | via `system --json --no-dashboard`. Uses the child environment's llama.cpp directory. A valid `--llama-cpp-path` takes priority. |
| env-llama-server-host | LLAMA_SERVER_HOST | env | app | Settings | via `bench <model> --provider llamacpp --json --no-dashboard`. Sets the full benchmark endpoint unless `--url` is supplied. |
| env-llama-server-port | LLAMA_SERVER_PORT | env | app | Settings | via `bench <model> --provider llamacpp --json --no-dashboard`. Sets the local port when no full benchmark URL is configured. Also affects the local probe in `system`. |
| env-llmfit-models-dir | LLMFIT_MODELS_DIR | env | app | GetModels | via `run <model> --json --no-dashboard`. Sets the GGUF directory for download and model lookup in the child process. `download --output-dir` overrides it for a download. |
| env-llmfit-custom-models | LLMFIT_CUSTOM_MODELS | env | app | Settings | via `list --json --no-dashboard`. Loads the existing model catalogue file named in the child environment. |
| env-llmfit-hardware-profiles | LLMFIT_HARDWARE_PROFILES | env | app | ThisPc | via `hardware list --json --no-dashboard`. Uses the profile directory selected in the child environment. |
| env-llmfit-bench-store | LLMFIT_BENCH_STORE | env | app | Benchmark | via `bench <model> --json --no-dashboard`. Sets the child's local throughput result directory. Fit analysis reads from the same directory. |
| env-llmfit-gh-client-id | LLMFIT_GH_CLIENT_ID | env | left-out | - | GitHub login for `bench --share` only. |
| env-github-token | GITHUB_TOKEN | env | left-out | - | `bench --share` authentication only. |
| env-gh-token | GH_TOKEN | env | left-out | - | `bench --share` authentication only. |
| env-localmaxxing-api-key | LOCALMAXXING_API_KEY | env | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| env-docker-model-runner-host | DOCKER_MODEL_RUNNER_HOST | env | app | Settings | via `fit --json --no-dashboard`. Sets the Docker Model Runner endpoint for installed model detection. |
| env-lmstudio-host | LMSTUDIO_HOST | env | app | Settings | via `fit --json --no-dashboard`. Sets the LM Studio endpoint for installed model detection. |
| env-lmstudio-api-key | LMSTUDIO_API_KEY | env | app | Settings | via `fit --json --no-dashboard`. Sets the LM Studio bearer token for installed model detection. |
| env-vllm-host | VLLM_HOST | env | app | Settings | via `fit --json --no-dashboard`. Sets the vLLM endpoint for installed model detection and `bench`. Wins over `VLLM_PORT`. |
| env-vllm-port | VLLM_PORT | env | app | Settings | via `bench <model> --provider vllm --json --no-dashboard`. Sets the port on this PC for installed model detection and `bench` when `VLLM_HOST` is not set. Default 8000. |
| env-mlx-lm-host | MLX_LM_HOST | env | app | Settings | via `bench <model> --provider mlx --json --no-dashboard`. Sets the MLX server endpoint. Default http://localhost:8080. |
| env-ramalama-host | RAMALAMA_HOST | env | app | Settings | via `fit --json --no-dashboard`. Sets the RamaLama endpoint for installed model detection. |
| env-ferrum-host | FERRUM_HOST | env | app | Settings | via `bench <model> --provider ferrum --json --no-dashboard`. Sets the Ferrum endpoint. Default http://localhost:8000. |
| env-llmfit-dashboard-host | LLMFIT_DASHBOARD_HOST | env | left-out | - | Web dashboard only. |
| env-llmfit-dashboard-port | LLMFIT_DASHBOARD_PORT | env | left-out | - | Web dashboard only. |
| env-nats-url | NATS_URL | env | left-out | - | NATS events only. |
| env-ray-auth-token | RAY_AUTH_TOKEN | env | left-out | - | Ray cluster only. |
| env-ray-auth-token-path | RAY_AUTH_TOKEN_PATH | env | left-out | - | Ray cluster only. |
| env-llmfit-debug | LLMFIT_DEBUG | env | left-out | - | Estimation debug traces on stderr. |
| env-llmfit-ddr-bandwidth | LLMFIT_DDR_BANDWIDTH | env | app | Plan | via `fit --json --no-dashboard`. Reads a positive DDR bandwidth in GB/s from the child environment when the estimate takes the DDR override path and the profile does not supply it. |
| env-path | PATH | env | left-out | - | OS binary lookup. The app inherits PATH. |
| env-home | HOME | env | left-out | - | Looks for the Docker Desktop socket on Linux. |
| env-hf-hub-cache | HF_HUB_CACHE | env | left-out | - | MLX Hugging Face cache lookup. The app inherits it. |
| env-huggingface-hub-cache | HUGGINGFACE_HUB_CACHE | env | left-out | - | Legacy MLX Hugging Face cache lookup. The app inherits it. |
| env-hf-home | HF_HOME | env | left-out | - | MLX cache lookup uses its `hub` subdirectory. The app inherits it. |
| env-xdg-cache-home | XDG_CACHE_HOME | env | left-out | - | MLX cache lookup uses its `huggingface/hub` subdirectory. The app inherits it. |
| env-programfiles | ProgramFiles | env | left-out | - | Windows directory lookup for provider discovery, no user setting. |
| env-localappdata | LOCALAPPDATA | env | left-out | - | Windows directory lookup for provider discovery, no user setting. |
| env-hostname | HOSTNAME | env | left-out | - | Used for node identification by the REST API, MCP and NATS. |
| env-wsl-interop | WSL_INTEROP | env | left-out | - | WSL detection only. |
| env-wsl-distro-name | WSL_DISTRO_NAME | env | left-out | - | WSL detection only. |
| tui-key-up-down | Up and Down, j and k | tui-key | left-out | - | Terminal navigation; the app uses standard Windows controls and keyboard. |
| tui-key-ctrl-u | Ctrl-U | tui-key | app | Models | via `fit --json --no-dashboard`. Clears model search and returns to fit results. In normal mode Ctrl-U moves up five rows. |
| tui-key-ctrl-d | Ctrl-D | tui-key | left-out | - | Terminal navigation; half page down. |
| tui-key-page-up-down | PgUp and PgDn | tui-key | left-out | - | Terminal navigation; scrolls by 10. |
| tui-key-home-end | Home and g, End in provider search | tui-key | left-out | - | Home or g toggles top and bottom. Home and End move the caret in provider search. |
| tui-key-slash | / | tui-key | app | Models | via `search <query> --json --no-dashboard`. Matches name, provider and parameter size only (the box says so); the terminal UI also matches use case, capabilities, licence and GGUF sources. |
| tui-key-enter | Enter | tui-key | app | ModelDetail | via `info <model> --json --no-dashboard`. Shows detail for the selected model. |
| tui-key-esc | Esc | tui-key | left-out | - | Terminal navigation; clears search, closes a view or goes back. |
| tui-key-f | f | tui-key | app | Models | via `fit --perfect --json --no-dashboard`. All uses `fit`. Runnable top picks use `recommend --min-fit marginal`. Exact comparison levels use `diff --fit` on Compare. |
| tui-key-fit-tq | f (TQ+ Fit) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-shift-f | F | tui-key | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. Params and Mem % ranges filter llmfit's printed `params_b` (2 dp) and `utilization_pct` (1 dp); the terminal UI compares unrounded values, so a row within that rounding of a bound can fall on the other side. |
| tui-key-filter-ranges | F parameter and memory ranges | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-sort-direction | Space in F sort direction | tui-key | app | Models | via `fit --sort score --json --no-dashboard`. Sorts returned values in either direction as presentation. llmfit's ascending comparator (fit.rs:2042-2178) is exact for Score, Context, Date, Use, Provider and Params (raw counts); tok/s and Mem % are printed rounded, so ties within that rounding keep llmfit's returned order in blocks. |
| tui-key-a | a | tui-key | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. |
| tui-key-shift-t | T | tui-key | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. |
| tui-key-s | s | tui-key | app | Models | via `fit --sort tps --json --no-dashboard`. Uses llmfit's sort keys. |
| tui-key-v | v | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-shift-v | V | tui-key | left-out | - | Terminal column selection. Each filter and sort action has its own row. |
| tui-key-t | t | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-p | p | tui-key | app | Plan | via `plan <model> --context <tokens> --json --no-dashboard`. Opens the selected model's plan. |
| tui-key-shift-p | P | tui-key | app | Models | via `fit --providers <providers> --json --no-dashboard`. Filters by provider. The picker can search provider labels locally. |
| tui-key-shift-u | U | tui-key | app | Models | via `recommend --use-case <category> --json --no-dashboard`. Selects one use case for top picks. |
| tui-key-shift-c | C | tui-key | app | Models | via `recommend --capability <caps> --json --no-dashboard`. Requires all chosen capabilities. TUI multi-select uses any match. |
| tui-key-shift-l | L | tui-key | app | Models | via `recommend --license <licenses> --json --no-dashboard`. Uses llmfit's license filter for top picks. |
| tui-key-shift-r | R | tui-key | app | Models | via `recommend --runtime <runtime> --json --no-dashboard`. Uses llmfit's runtime filter for top picks. |
| tui-key-shift-s | S | tui-key | app | Plan | via `fit --ram <size> --memory <size> --cpu-cores <n> --json --no-dashboard`. Shows the override results on Plan. |
| tui-key-shift-a | A | tui-key | app | Plan | via `fit --profile <name-or-path> --max-context <tokens> --json --no-dashboard`. Applies an existing profile's estimation settings and an optional context cap. |
| tui-key-advanced-config-edit | Enter and Ctrl-R in Advanced Configuration | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-b | b | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-leaderboard-search | / (in the leaderboard) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-leaderboard-refresh | r (community leaderboard) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-leaderboard-hardware | H (community leaderboard) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-shift-i | I | tui-key | app | Benchmark | via `bench --all --quality --json --no-dashboard`. Runs or reruns quality benchmarks. CLI batch discovery includes all supported providers. The terminal view runs Ollama. |
| tui-key-bench-routing | r (in the inference bench) | tui-key | app | Benchmark | via `bench --all --routing --json --no-dashboard`. Shows the routing matrix from JSON. |
| tui-key-bench-pending | c (in the inference bench) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-bench-skip | Space (in the inference bench) | tui-key | left-out | - | terminal UI only; `bench --skip` is on the Benchmark page. New in 1.1.24. |
| tui-key-bench-only-shown | o (in the inference bench) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands. New in 1.1.24. |
| tui-key-shift-k | K | tui-key | left-out | - | Opens the cluster plan view. Servers, not this PC. New in 1.1.24. |
| tui-key-bench-detail | Enter (Inference Bench) | tui-key | app | Benchmark | via `bench <model> --quality --json --no-dashboard`. Shows per-test results such as TTFT, speed and latency. |
| tui-key-bench-stop | q or Esc, then q or y (Inference Bench) | tui-key | app | Benchmark | via `bench --all --quality --json --no-dashboard`. Cancel stops the child process. CLI quality JSON arrives only at completion. |
| tui-key-bench-offer-confirm | Enter (benchmark offer) | tui-key | left-out | - | No selected-model offer popup from the model list; run benchmarks from the Benchmark page. |
| tui-key-bench-offer-share | Space or s (benchmark offer) | tui-key | left-out | - | Toggles uploading benchmark results. Long run. |
| tui-key-bench-offer-dismiss | Esc, q, n or Enter (benchmark offer dismiss) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-h | h | tui-key | left-out | - | Terminal keybinding help popup. |
| tui-key-m | m | tui-key | app | Compare | via `diff <model-a> <model-b> --json --no-dashboard`. Remembers a selection for named comparison. |
| tui-key-c | c | tui-key | app | Compare | via `diff <model-a> <model-b> --json --no-dashboard`. Opens a named comparison. |
| tui-key-x | x | tui-key | app | Compare | via `diff <model-a> <model-b> --json --no-dashboard`. Clears the pending comparison selection. |
| tui-key-i | i | tui-key | app | Models | via `fit --json --no-dashboard`. Sorts by the `installed` field. |
| tui-key-d | d | tui-key | app | GetModels | via `download <model> --json --no-dashboard`. Starts a GGUF download. The terminal provider picker has its own row. |
| tui-key-shift-d | D | tui-key | app | GetModels | via `download <model> --json --no-dashboard`. Shows active GGUF download status. The models directory uses the child's `LLMFIT_MODELS_DIR`. |
| tui-key-download-delete | x, then y or n (Download Manager) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-download-edit-dir | e (in the download manager) | tui-key | app | GetModels | via `download <model> --output-dir <path> --json --no-dashboard`. Chooses an existing path. `LLMFIT_MODELS_DIR` sets the default for download and run. |
| tui-key-download-dir-confirm | Enter (models directory edit) | tui-key | app | GetModels | via `download <model> --output-dir <path> --json --no-dashboard`. Applies the chosen existing directory to a download. |
| tui-key-download-provider-selection | Enter or Space (download provider popup) | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-r | r | tui-key | app | Models | via `fit --json --no-dashboard`. Reruns installed model detection. |
| tui-key-y | y (model table) | tui-key | app | ModelDetail | via `info <model> --json --no-dashboard`. Copies the returned model `name`. |
| tui-key-q | q | tui-key | left-out | - | Terminal navigation; quits. |
| tui-key-tab | Tab | tui-key | left-out | - | Terminal navigation; moves focus between fields and panes. |
| tui-key-shift-tab | Shift-Tab | tui-key | left-out | - | Terminal navigation; moves focus backwards. |
| tui-key-space | Space | tui-key | app | Models | via `fit --providers <providers> --json --no-dashboard`. Toggles membership in the provider picker. Supported recommend filters use their own flags. |
| tui-key-picker-select-all | a (filter popup) | tui-key | app | Models | via `recommend --json --no-dashboard`. Clears the corresponding CLI filter. The quantization, run-mode and size bucket popups are terminal-only. |
| tui-key-simulation-apply | Enter (simulation popup) | tui-key | app | Plan | Apply refreshes Models on this hardware via `fit -n <limit> --ram <size> --memory <size> --cpu-cores <n> --json --no-dashboard`. |
| tui-key-left-right | Left and Right, h and l in select and multi-compare | tui-key | left-out | - | Terminal navigation; moves the cursor in a field or scrolls compare columns. |
| tui-key-backspace-delete | Backspace and Delete | tui-key | left-out | - | Edits a text field; the app uses standard Windows text boxes. |
| tui-key-ctrl-r | Ctrl-R | tui-key | app | Plan | Reset to this PC refreshes Models on this hardware via `fit -n <limit> --json --no-dashboard`. |
| tui-key-ctrl-a | Ctrl-A | tui-key | app | Models | via `fit --json --no-dashboard`. Omits `--providers` for all providers. |
| tui-key-ctrl-n | Ctrl-N | tui-key | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-key-field-input | Text or number entry in search and edit modes | tui-key | left-out | - | Terminal input handling. The app uses Windows text controls for command inputs. |
| tui-view-model-table | model table | tui-view | app | Models | via `fit --json --no-dashboard`. Shows llmfit's scored rows. |
| tui-view-system-bar | system bar | tui-view | app | ThisPc | via `system --json --no-dashboard`. Shows CPU, RAM, GPU, VRAM and backend. |
| tui-view-search-and-filter-bar | search and filter bar | tui-view | app | Models | via `search <query> --json --no-dashboard`. Fit and recommend controls use the flags in their rows. |
| tui-view-select-mode | Select mode / active column | tui-view | left-out | - | Terminal column focus. CLI-backed column actions have their own rows. |
| tui-view-visual-selection | Visual mode / contiguous comparison selection | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-detail | detail view | tui-view | app | ModelDetail | via `info <model> --json --no-dashboard`. Shows fit and estimate data. The installed mark comes from the original `fit` row. |
| tui-view-compare | compare view | tui-view | app | Compare | via `diff <model-a> <model-b> --json --no-dashboard`. Compares two selected models. |
| tui-view-multi-compare | multi-compare view | tui-view | app | Compare | via `diff --limit <n> --json --no-dashboard`. Auto-compares the top N. The CLI accepts two names for explicit comparison. |
| tui-view-plan | plan view | tui-view | app | Plan | via `plan <model> --context <tokens> --json --no-dashboard`. Uses the CLI plan fields and options. |
| tui-view-provider-popup | provider popup | tui-view | app | Models | via `fit --providers <providers> --json --no-dashboard`. Picks providers for the fit filter. |
| tui-view-use-case-popup | use-case popup | tui-view | app | Models | via `recommend --use-case <category> --json --no-dashboard`. Picks one use case for recommendations. |
| tui-view-capability-popup | capability popup | tui-view | app | Models | via `recommend --capability <caps> --json --no-dashboard`. Picks required capabilities for recommendations. |
| tui-view-quant-popup | quantization popup | tui-view | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. `fit --json` clears `best_quant` for native low-precision repos (serve_shared.rs:129-140; three rows on the test laptop), so a quantisation filter never matches them, while the terminal UI compares its internal value. |
| tui-view-run-mode-popup | run-mode popup | tui-view | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. |
| tui-view-params-bucket-popup | parameter bucket popup | tui-view | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. Buckets use llmfit's raw parameter count from `list --json` (`parameters_raw`), read once when Size is first used; if `list` cannot be read the page says so and uses `fit --json`'s `params_b`, rounded to 2 dp. |
| tui-view-license-popup | license popup | tui-view | app | Models | via `recommend --license <licenses> --json --no-dashboard`. Picks supported license filters for recommendations. |
| tui-view-runtime-popup | runtime popup | tui-view | app | Models | via `recommend --runtime <runtime> --json --no-dashboard`. Picks one runtime for recommendations. |
| tui-view-download-provider-popup | download provider popup | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-help-popup | help popup | tui-view | left-out | - | Terminal keybinding list. |
| tui-view-simulation-popup | simulation popup | tui-view | app | Plan | via `fit --ram <size> --memory <size> --cpu-cores <n> --json --no-dashboard`. Runs against hardware overrides. Use `--profile` by itself for a whole profile. |
| tui-view-advanced-config-popup | advanced config popup | tui-view | app | Plan | via `fit --profile <name-or-path> --max-context <tokens> --json --no-dashboard`. Uses efficiency, run-mode factors and DDR bandwidth from a profile, and an optional context cap. |
| tui-view-advanced-config-editor | In-place advanced config editor | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-download-manager | download manager | tui-view | app | GetModels | via `download <model> --json --no-dashboard`. Shows active GGUF download status and the chosen models directory. |
| tui-view-download-active | Active Download | tui-view | app | GetModels | via `download <model> --json --no-dashboard`. Uses stdout progress and final status. |
| tui-view-download-config | Config (Download Manager) | tui-view | app | GetModels | via `download <model> --output-dir <path> --json --no-dashboard`. Uses a selected existing path or passes `LLMFIT_MODELS_DIR` to the child. |
| tui-view-download-history | History (Download Manager) | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-download-delete-confirm | Download Manager delete confirmation | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-community-leaderboard | community leaderboard | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-bench-hw-picker | leaderboard hardware picker | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-bench-offer-popup | benchmark offer popup | tui-view | left-out | - | No selected-model offer popup from the model list; run benchmarks from the Benchmark page. |
| tui-view-inference-bench | inference bench view | tui-view | app | Benchmark | via `bench --all --quality --json --no-dashboard`. Shows finished role and test results. Use `--routing` for the matrix. |
| tui-view-inference-bench-detail | Inference Bench model detail | tui-view | app | Benchmark | via `bench <model> --quality --json --no-dashboard`. Shows per-role and per-test results. |
| tui-view-routing-matrix | Routing matrix | tui-view | app | Benchmark | via `bench --all --routing --json --no-dashboard`. Shows the engine's routing and runner-up data. |
| tui-view-bench-cache | Inference Bench cache and resume | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-cluster-plan | Cluster plan | tui-view | left-out | - | The terminal view of `cluster plan`. Servers, not this PC. New in 1.1.24. |
| tui-view-filter-popup | filter popup | tui-view | app | Models | via `fit --json --no-dashboard`, then the terminal UI's own filter rule (tui_app.rs apply_filters: same fields, same thresholds) applied to the rows llmfit returned. No new values. |
| tui-view-status-bar | status bar | tui-view | left-out | - | Terminal mode labels and key hints. |
| tui-view-themes | terminal colour themes | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| tui-view-boot | Terminal boot screen | tui-view | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| other-mouse | mouse navigation | other | left-out | - | Terminal mouse handling; the app uses standard Windows pointer controls. |
| other-model-table-sort | Sort returned model columns | other | app | Models | via `fit --sort score --json --no-dashboard`. The app may sort the returned fields and reverse the display order. |
| other-mcp-server | MCP stdio server | other | left-out | - | Agent tool mode, not a desktop feature. 1.1.24 adds `estimate_storage` and more tools to it. |
| other-nats-events | NATS events | other | left-out | - | Cluster and event publishing only. |
| other-web-dashboard | web dashboard | other | left-out | - | The app replaces it. |
| other-rest-api | REST API | other | left-out | - | The `serve` server. The app invokes the CLI directly. |
| other-bench-share | benchmark sharing | other | left-out | - | Uploads results as a pull request; Long run. |
| other-custom-models | custom models file | other | left-out | - | The custom file is read through `list`. There is no CLI action to edit or manage its entries. |
| other-bench-local-store | local benchmark store | other | app | Benchmark | via `bench <model> --json --no-dashboard`. Successful throughput runs are saved by llmfit and can feed later estimates. |
| other-bench-history | List saved local benchmark runs | other | left-out | - | No CLI command lists the saved throughput runs. `fit` can expose a matched measurement. |
| other-localmaxxing-live | Live localmaxxing.com results | other | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| other-measured-estimates | Measured estimates and calibration | other | app | Models | via `fit --json --no-dashboard`. Shows llmfit's `measured_tps` (with its tick) and estimate confidence label in the row, and `estimate_basis` in the row tooltip (and on Model detail). This includes matched local, embedded community and localmaxxing preset data where available. |
| other-installed-detection | installed model detection | other | app | Models | via `fit --json --no-dashboard`. Reports installed marks from Ollama, llama.cpp, MLX, LM Studio, vLLM, Docker Model Runner and RamaLama. |
| other-provider-pulls | Non-GGUF provider download actions | other | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| other-provider-download-capability | Live per-provider download capability | other | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| other-tui-filter-config | Terminal filter config persistence | other | left-out | - | terminal UI only; no llmfit command gives this, and the app only runs llmfit commands |
| other-search-hf-fallback | Automatic remote fallback in text search | other | left-out | - | `search --json` only searches the catalogue. Remote GGUF search uses `hf-search`. |
| other-catalogue-custom-entries | Load custom model entries | other | app | Models | via `list --json --no-dashboard`. llmfit merges the custom model catalogue into its own results. |
| other-tui | terminal UI | other | left-out | - | The app replaces it. |

## Command output forms

JSON success documents go to stdout. Commands that emit structured errors use `{"error":{"kind":"...","message":"..."}}` (display.rs:579). Check stdout, stderr and exit code. A clap argument error exits 2. Below, `main.rs`, `display.rs` and `serve_shared.rs` are under `llmfit-tui/src/`.

- `system`. Returns `system` and `providers["llama.cpp"]`. The provider block includes `available`, `llama_cli_path`, `llama_server_path`, `server_running`, `binary_style` and `detection_hint`. Use `doctor` for OS details. The JSON system fields are defined in serve_shared.rs:4. The provider block is built in main.rs:1565.
- `hardware list`. Returns `profiles` and `errors` arrays. The profile errors can coexist with valid entries (main.rs:1815).
- `hardware show`. Returns `profile`, `origin`, `effective` and `calibration_applied`. Schema v1 records calibration entries and reports `calibration_applied: false` (main.rs:1870).
- `hardware validate`. Returns `ok` and `results`. Each result has `path`, `ok` and either `name` or `error`. Failed validation still emits the report on stdout, then an error on stderr and exit 1 (main.rs:2005, main.rs:2038, main.rs:4350).
- `hardware path`. Returns `path` and `exists`. Text mode prints the path with a stderr note when the directory is missing (main.rs:2047).
- `doctor`. Ignores `--json` and prints the Markdown diagnostic report to stdout. It rejects `--profile` on stderr with exit 1 (main.rs:4330, llmfit-core/src/doctor.rs:210).
- `claim`. JSON has `model`, `claimName`, `quant`, `weightsGb`, `memoryGi`, `minBandwidthGBs`, `minTps`, `efficiencyPct`, `deviceClass` and `resolverVersion`. Text output is YAML with provenance comments (llmfit-core/src/claim.rs:146, llmfit-core/src/claim.rs:172).
- `list`. Returns a bare model array in catalogue order. `--sort` applies to the text table. There is no limit flag (main.rs:4401).
- `fit`. Returns `system` and `models`. The engine prints one complete document, which the app can parse incrementally. `--concurrency` adds a text section only in table mode. The section truncates model names to 40 characters (display.rs:563, main.rs:2158, main.rs:3476).
- `search`. Returns a bare model array. No match returns `[]` and exit 0. The automatic Hugging Face fallback runs in text mode only (main.rs:4440, llmfit-core/src/models.rs:2472).
- `info`. Returns the fit envelope with one model. Bad or ambiguous selectors return a JSON error and exit 1. Use the original `fit` row for installed status because this path does not run installed model detection (main.rs:4473).
- `diff`. Returns `system` and `models` using raw `SystemSpecs` and `ModelFit`. For example, read `system.total_cpu_cores`, `models[].model.name` and enum values from `models[].fit_level` and `models[].run_mode`. Fit uses `system.cpu_cores`, `models[].name` and the display strings. Invalid or ambiguous named selectors emit a JSON error. Bad limits, a single selector, the same model twice and too few auto-compare matches emit plain stderr errors (display.rs:886, display.rs:916, serve_shared.rs:4, main.rs:2323).
- `concurrency`. Returns `model`, `run_mode`, `fit_level`, `target_users`, `max_context_for_target` and `estimate`. Run mode and fit level use Rust Debug names. Errors use the JSON error envelope (main.rs:3406, main.rs:4545).
- `plan`. Returns `PlanEstimate` with `model_name`, `provider`, `context`, `quantization`, `disk_size_gb`, `kv_quant`, `target_tps`, `minimum`, `recommended`, `run_paths`, `current`, `upgrade_deltas`, `kv_alternatives` and `estimate_notice`. Errors use the JSON error envelope (display.rs:1068, main.rs:4564).
- `storage`. Returns `system` and `storage`. `--csv` is unsupported. Errors use the JSON error envelope with `--json` (display.rs:1075, main.rs:3219, main.rs:4575).
- `recommend`. Defaults to the fit JSON envelope. With `--output-llamacpp`, an eligible model may have `llamacpp_command`. Invalid filter values and the conflict between `--profile` and `--force-runtime` print plain stderr errors (main.rs:2551, main.rs:2724, display.rs:593).
- `download`. Ignores `--json`. `--list` prints the repository, `Filename` and `Size` columns. A transfer prints the destination and stdout progress. Percentage updates start with carriage return and ANSI clear-line, then `  {pct}% - {status}`. Status-only updates use newlines. Completion prints `Download complete!` plus a single path or a shard list, then run or install hints. Transfer and channel errors go to stderr with exit 1 (main.rs:2740, main.rs:2801, main.rs:2913).
- `hf-search`. Ignores `--json`. Stdout has a search line, then a table headed `Repository` and `Type`, then download hints. If no results are returned, it prints a message after the search line and exits 0. The underlying search can also return an empty list when the HTTP request fails (main.rs:3084, llmfit-core/src/providers.rs:1385).
- `update`. Ignores `--json`. `--status` prints `Cache file`, `Models` and `Last update`, or a missing-cache message. `Last update` is relative age such as `today` or `3 days ago`. `--clear` prints a removed count or an already-empty message. The status and clear error branches can write to stderr and exit 0. Refresh prints a progress log and summary. A failed refresh exits 1 (main.rs:2996, main.rs:3055).
- `run`. Ignores `--json`. Resolves a path or a GGUF filename from the model directory. Stdout reports the selected path and llama-cli or llama-server launch, then the child inherits stdin, stdout and stderr. Failure to locate the model or binary, or to spawn the child, exits 1. The command propagates a numeric child exit code. Interactive chat requires terminal I/O (main.rs:3108).
- `serve`. Starts the server or MCP mode and produces no one-shot JSON document on stdout (main.rs:4653).
- `bench`. Single-target throughput returns `result`, and `--all` returns `results`. `--quality` returns `quality_results`. `--routing` adds `routing` and `runner_ups`. `--tool-calls` returns one probe object without an envelope (main.rs:3621, main.rs:3664, main.rs:3768, main.rs:4064).
- `bench` progress and persistence. Throughput prints `Warming up...` and run counts to stderr in text mode only. With JSON, collect final results and show progress without a percentage. Batch JSON omits failed targets. The engine attempts to save successful throughput runs and reports save success or failure on stderr. Quality and tool-call modes do not write that store. Bare `bench` without JSON or an action can start the terminal view (main.rs:3589, main.rs:3645, main.rs:3683, main.rs:4713).
- `cluster`. `status --json` uses `cluster_json`. `init --json` uses `init_json` plus `warnings`. `clear --json` reports `removed` (llmfit-tui/src/cluster_cli.rs:152, llmfit-tui/src/cluster_cli.rs:165, llmfit-tui/src/cluster_cli.rs:179).
- `help` and `--version`. Clap writes text to stdout. Root JSON with no command runs the fit path (main.rs:191, main.rs:4766).

## CLI coverage limits

- The terminal model filter logic is in llmfit-tui/src/tui_app.rs:1936. `fit` exposes provider, Perfect, tool-use and compatibility filters. `recommend` adds single use-case and runtime filters, minimum fit, required capabilities and license. `diff --fit` filters auto-compare candidates. There is no CLI filter for GGUF Avail, Installed, quantization, run mode, parameter buckets or ranges, memory utilization ranges, TP=2/3/4 or TQ+ Fit. Keep these as displayed data where llmfit supplies values. The terminal search checks more fields than the CLI search. Multi-select use case and runtime and match-any capability filtering are terminal behavior.
- Advanced Configuration can read efficiency and each run-mode factor from an existing hardware profile, including a user-selected JSON file. It can get DDR bandwidth from the profile or the child environment, and context cap from `--max-context` or `OLLAMA_CONTEXT_LENGTH`. The live editor mutates a terminal `CalcConfig` and has no direct CLI action (llmfit-core/src/hwprofile.rs:327, main.rs:1524, llmfit-tui/src/tui_app.rs:4386).
- The CLI `download` command uses the llama.cpp GGUF provider. The terminal provider picker, live provider capability badges, history and deletion go through terminal code. `download --list` lists files in a remote repository. It does not read local download history (main.rs:2740, llmfit-tui/src/tui_app.rs:2492, llmfit-tui/src/tui_app.rs:4519, llmfit-tui/src/tui_app.rs:4947).
- `fit` can report matched local, embedded llmfit community and localmaxxing preset measurements. The live community board and hardware picker use terminal fetch logic. The root `--api-key` and `LOCALMAXXING_API_KEY` only reach the TUI (llmfit-core/src/analysis.rs:320, main.rs:2457, llmfit-tui/src/tui_app.rs:2953, llmfit-tui/src/tui_app.rs:3108).
- The terminal Inference Bench performs Ollama quality tests, caches completed models and can resume pending models. `bench --all --quality` returns finished quality results across CLI-discovered providers, and `bench --all --routing` returns the matrix. There is no CLI to read or resume the terminal cache. The local throughput store used by `bench <model>` is a different engine path (llmfit-tui/src/tui_app.rs:5152, llmfit-tui/src/tui_app.rs:5263, llmfit-tui/src/tui_app.rs:5397, main.rs:3683, main.rs:3965).
