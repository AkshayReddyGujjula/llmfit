# LLMFit for Windows

A native Windows 11 app (WinUI 3) that puts a graphical interface on [llmfit](https://github.com/AlexsJones/llmfit).
llmfit detects a computer's hardware and scores which local AI models will run on it. This app runs `llmfit.exe` as a
child process, reads its JSON output and shows it. Every feature, number and verdict comes from llmfit itself; the app
adds nothing llmfit does not do.

**This is not an official llmfit project.** llmfit is by Alex Jones and is licensed under the MIT License (see the
`LICENSE` file at the root of this repository). The app ships llmfit's licence beside the engine and lists its other
third-party parts in `THIRD-PARTY-NOTICES.txt`.

## What is in this folder

| Path | What |
| --- | --- |
| `src/LlmFitWindows.App/` | The WinUI 3 app (unpackaged, self-contained). Exe: `LlmFitWindows.exe` |
| `src/LlmFitWindows.Core/` | The llmfit runner, llmfit's JSON wire types, parsing and settings. No UI types |
| `src/LlmFitWindows.Tests/` | Unit, contract and gate tests, and the fake llmfit used by them |
| `tests/ui-states/` | States for the UI walk |
| `engine/` | The llmfit engine: the official llmfit 1.1.24 release. `engine.json` is committed, `llmfit.exe` and `vcruntime140.dll` are not |
| `tools/` | `fetch-official-engine.ps1`, `publish.ps1`, `test-launch.ps1` |
| `assets/icon/` | The app icon and logos |

## Build and run

Needs Windows 10 or 11 (x64), the .NET 10 SDK and, for one runtime file the engine loads, the Visual Studio 2022 Build
Tools (C++). Rust is not needed: the app ships Alex Jones's own signed llmfit release and does not build llmfit.

```powershell
# 1. The engine: downloads the official llmfit release, checks its SHA-256 and signature, and puts it in engine\.
#    Add -Zip <file> to use a release zip you already have.
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\fetch-official-engine.ps1

# 2. Build and test the app.
dotnet build llmfit-windows\LlmFitWindows.slnx -c Debug
dotnet test llmfit-windows\src\LlmFitWindows.Tests\LlmFitWindows.Tests.csproj -c Debug

# 3. Run the debug build.
llmfit-windows\src\LlmFitWindows.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\LlmFitWindows.exe
```

## Publish (portable folder for a USB stick)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\test-launch.ps1
```

`publish.ps1` makes `llmfit-windows\publish\LLMFit for Windows\` (git-ignored) and `LLMFit for Windows.zip` beside
it. The folder runs with no install from any short folder path, including a USB stick: copy it to a short path (for
example the root of a USB stick) and start `LlmFitWindows.exe`. Windows cannot load the app's runtime from a very long
path (a test found that a 239-character path fails and a 207-character one works). It
holds the app, `engine\llmfit.exe`, `engine\engine.json`, llmfit's `LICENSE` and
`THIRD-PARTY-NOTICES.txt`. `test-launch.ps1` starts the published app, closes it and checks nothing is left running,
from the published folder and from a copy in a path with spaces.

The product name is a working name. It lives in `ProductInfo.ProductName` (Core), in the `$ProductName` variable at
the top of `tools\publish.ps1`, and in this README. Renaming the app changes those three places only.

## Where the app keeps its settings

The app's own settings are the light or dark theme and the engine options on the Settings page: the llama.cpp folder and
server address, a custom models file, the addresses of Ollama, LM Studio, Docker Model Runner, vLLM, MLX, RamaLama and
Ferrum, and the LM Studio key (encrypted for this Windows user). They are in `settings.json` beside `LlmFitWindows.exe` when
that folder can be written to, so a USB stick keeps its settings. Otherwise they go to
`%LOCALAPPDATA%\LlmFitWindows\settings.json`. Logs go to a `logs` folder beside the settings and are kept 7 days.
Nothing is written until it is needed. llmfit keeps its own cache, configuration and benchmark results where llmfit
puts them; the app never edits them, it only runs llmfit commands.

## The UI walk

`LlmFitWindows.exe --walk "<folder>"` draws every state in `tests\ui-states\` at 960x540, 1366x768, 1920x1080 and
3840x2160, in light and dark, off-screen and without taking focus, and fails on clipped text, overlap, content past the
page column or an off-centre page. See `src/LlmFitWindows.App/UI-GUIDE.md`.
