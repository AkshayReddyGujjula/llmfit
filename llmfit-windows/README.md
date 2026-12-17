# LLMfit For Windows

A native app (WinUI 3) for Windows 10 and 11 that puts a graphical interface on [llmfit](https://github.com/AlexsJones/llmfit).
llmfit detects a computer's hardware and scores which local AI models will run on it. This app runs `llmfit.exe` as a
child process, reads its JSON output and shows it. Every feature, number and verdict comes from llmfit itself; the app
adds nothing llmfit does not do. One thing does not go through llmfit: "Chat in a terminal" opens llama.cpp's `llama-cli`
directly, because llmfit 1.1.24 starts it with `-cnv`, which newer llama.cpp versions refuse.

**Community app. Not part of the llmfit project.** It is built on llmfit by Alex Jones, which is licensed under the MIT
License (see the `LICENSE` file at the root of this repository). The app ships llmfit's licence beside the engine and
lists its other third-party parts in `THIRD-PARTY-NOTICES.txt`.

## What is in this folder

| Path | What |
| --- | --- |
| `src/LlmFitWindows.App/` | The WinUI 3 app (self-contained; runs from a plain folder or inside an MSIX package). Exe: `LlmFitWindows.exe` |
| `src/LlmFitWindows.Core/` | The llmfit runner, llmfit's JSON wire types, parsing and settings. No UI types |
| `src/LlmFitWindows.Tests/` | Unit, contract and gate tests, and the fake llmfit used by them |
| `tests/ui-states/` | States for the UI walk |
| `engine/` | The llmfit engine: the official llmfit 1.1.24 release. `engine.json` is committed, `llmfit.exe` and `vcruntime140.dll` are not |
| `src/Launcher/` | The one exe's loading screen: unpacks the app, checks it and starts it. Names and texts are in `launcher.ini` |
| `tools/` | `fetch-official-engine.ps1` (the engine), `publish-exe.ps1` (the one exe, main entry point), `publish.ps1` (the app folder and zip), `pack-launcher.ps1` (packs the folder into the one exe), `test-launcher.ps1` (used by `publish-exe.ps1`), `publish-single.ps1` (plain single exe), `publish-store.ps1` (Store package), `test-launch.ps1` (manual start test), `make-icon.ps1` (draws the app icon and logos) |
| `docs/` | How the app talks to llmfit (`ARCHITECTURE.md`) and the llmfit feature contract (`feature-inventory.md`) |
| `assets/icon/` | The app icon and logos |
| `assets/logo-screen/` | The 1920 x 1080 logo screen picture and the page that makes it (`logo-screen.png`, `logo-screen.html`, `README.md`) |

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

## Publish (one exe)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish-exe.ps1
```

`publish-exe.ps1` makes `llmfit-windows\publish\LLMfit For Windows.exe` (git-ignored) and its `.sha256`. It is the only
file a user needs: no install, no .NET and no other download. It runs from any folder, a USB stick included.

- **First start:** a loading screen shows while the exe unpacks the app to
  `%LOCALAPPDATA%\LlmFitWindows\app\<version>-<id>\`, checks the SHA-256 of every file and checks that llmfit answers. It
  says "Everything is ready" only after all of that. Later starts only check that the files are there and whole.
- **Not signed:** the exe has no code signature yet, so Windows may warn about a downloaded copy. llmfit itself is Alex
  Jones's signed file.
- **Steps:** `publish.ps1` makes and checks the app folder, `pack-launcher.ps1` packs it into the launcher
  (`src\Launcher`), `test-launcher.ps1` tests the result. The exe in `publish\` is replaced only when all of it passed.

`publish.ps1` on its own still makes a portable folder and zip, and `publish-single.ps1` a plain single exe without the
loading screen. Windows cannot load the app from a very long folder path; keep the folder path well under 200 characters.

The product name lives in `ProductInfo.ProductName` (Core), in the `$ProductName` variable at the top of
`tools\publish.ps1`, in `src\Launcher\launcher.ini`, in `tools\store-identity.json`, in `assets\logo-screen\`,
in this README and in `.github\README.md`. Renaming the app changes those places, and the pictures in `.github\images\`
are taken again.
The people, the publisher, the copyright line, the support address and the website that the app shows are in
`ProductInfo` too, each in one place.
The sentence "Community app. Not part of the llmfit project." lives in `ProductInfo.CommunityNotice`. A test checks that
the launcher, the notices file and this README say the same.

## Package for the Microsoft Store

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish-store.ps1
```

`publish-store.ps1` packs the app folder of `publish.ps1` as an MSIX package in `llmfit-windows\publish\store\`
(git-ignored), with its `.sha256`. It is the same app as the one exe, without the launcher. It needs no certificate: the
Store signs the package after the upload. Nothing is uploaded.

- **The names** are in `tools\store-identity.json`, with test values. The real ones come from Partner Center
  (Product management, Product identity). The manifest is `tools\store\AppxManifest.template.xml`, the pictures are in
  `tools\store\Images\`. The version is the app's own, with a 0 as the fourth number.
- **To try it** on a PC with developer mode on: `Add-AppxPackage -Register <folder>\layout\AppxManifest.xml`, then start it
  from the Start menu. A direct start of the exe in that folder runs it as a normal app, not as a package. Remove it with
  `Get-AppxPackage LLMFitWindows.StoreTest | Remove-AppxPackage`.
- **Private folders:** Windows keeps a new folder that a packaged app makes under `AppData` private to the app and deletes
  it with the app. Programs outside the package, such as llama.cpp, cannot read it. So when llmfit has no models folder
  yet, the packaged app gives it `%USERPROFILE%\llmfit\models` (`LLMFIT_MODELS_DIR`). Models there stay after an uninstall.

## Where the app keeps its settings

The app's own settings are the light or dark theme, the colour-blind friendly colours and the engine options on the
Settings page: the llama.cpp folder and server address, a custom models file, the addresses of Ollama, LM Studio, Docker
Model Runner, vLLM, MLX, RamaLama and Ferrum, and the LM Studio key (encrypted for this Windows user). They are in
`settings.json` beside the exe you start when that folder can be written to, so a USB stick keeps its settings.
Otherwise they go to `%LOCALAPPDATA%\LlmFitWindows\settings.json`. The packaged app keeps them in its own folder,
`%LOCALAPPDATA%\Packages\<package family name>\LocalState\settings.json`, which Windows removes together with the app.
Logs go to a `logs` folder beside the settings and are kept 7 days.
Nothing is written until it is needed. llmfit keeps its own cache, configuration and benchmark results where llmfit
puts them; the app never edits them, it only runs llmfit commands.

## The UI walk

`LlmFitWindows.exe --walk "<folder>"` draws every state in `tests\ui-states\` at 960x540, 1366x768, 1920x1080 and
3840x2160, in light and dark, off-screen and without taking focus, and fails on clipped text, overlap, content past the
page column or an off-centre page. See `src/LlmFitWindows.App/UI-GUIDE.md`.
