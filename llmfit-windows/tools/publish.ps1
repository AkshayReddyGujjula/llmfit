<#
.SYNOPSIS
  Publishes the app as a portable folder, llmfit-windows\publish\<product name>\ (git-ignored), and zips it.

.DESCRIPTION
  The folder runs with no install, from any folder, including a USB stick. It holds the app (self-contained, so no
  .NET or Windows App SDK install is needed), engine\llmfit.exe, engine\engine.json, llmfit's LICENSE and
  THIRD-PARTY-NOTICES.txt. The working published folder is replaced only after the new one has been checked:
  1. dotnet publish (Release, win-x64, self-contained, unpackaged, not trimmed) into a staging folder.
  2. Adds the engine: engine\llmfit.exe, engine\engine.json and engine\LICENSE from llmfit-windows\engine\ (made by
     tools\build-engine.ps1; run it first when engine\llmfit.exe is missing). The exe's sha256 must match engine.json.
     Only when neither file is there, it copies target\release\llmfit.exe and warns that engine.json is missing.
  3. Adds LICENSE (llmfit's, from the repo root), THIRD-PARTY-NOTICES.txt and licenses\ (the Windows App SDK and
     WebView2 licence and notice files, from the NuGet cache). No pdb files and no debug paths are published.
  4. Checks the staging folder: key runtime files, engine, licences; no ui-states\ folder, no settings.json, no logs\.
  5. Starts the staged exe once with --snapshot (its own temp data folder, off-screen) and checks exit code 0.
  6. Swaps the staging folder in, then writes <product name>.zip beside it (entry names with '/', the zip standard).
  7. Runs gate 7 (src\LlmFitWindows.Tests\Gates\NoOtherApp*) with LLMFIT_WINDOWS_GATE7=strict over the new folder and
     zip: no trace of the other app, no personal data, and the zip matches the folder. When the gate fails, the folder
     and zip are renamed to "<product name>.gate-failed" so they cannot be shipped by mistake, and the script exits 1.
  Run it through the shared build lock from outside (it does not take the lock itself):
    & "$env:TEMP\llmfit-windows-run\tools\run-locked.ps1" -Label shell -Exe powershell -ArgList @('-NoProfile','-ExecutionPolicy','Bypass','-File','llmfit-windows\tools\publish.ps1')

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish.ps1
#>
param(
    [switch]$NoSmokeTest,
    [switch]$NoZip,
    [switch]$NoGate     # skip gate 7 (only for a quick local try; the script then says the output is not checked)
)

# The product name, in one place for this script (the app's own copy is ProductInfo.ProductName in Core).
$ProductName = 'LLMFit for Windows'

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path          # llmfit-windows
$repo = (Resolve-Path (Join-Path $root '..')).Path                  # the llmfit repo
$project = Join-Path $root 'src\LlmFitWindows.App\LlmFitWindows.App.csproj'
$publishRoot = Join-Path $root 'publish'
$out = Join-Path $publishRoot $ProductName
$staging = "$out.staging"
$old = "$out.old"
$zip = "$out.zip"
$exeName = 'LlmFitWindows.exe'

function Fail([string]$m) { Write-Host "publish: $m" -ForegroundColor Red; exit 1 }
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }

# 1. Publish into a clean staging folder
New-Item -ItemType Directory -Force -Path $publishRoot | Out-Null
foreach ($d in $staging, $old) { if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force } }
$sw = [Diagnostics.Stopwatch]::StartNew()
# No debug information in the published build: a pdb and the dll's debug entry would carry this PC's build path.
& dotnet publish $project -c Release -r win-x64 -p:Platform=x64 "-p:Product=$ProductName" -p:DebugType=none -p:DebugSymbols=false -nodeReuse:false -nologo -v:q -o $staging
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed. The published app was not changed.' }
Write-Host ("publish: dotnet publish took {0:N1} s" -f $sw.Elapsed.TotalSeconds)

# 2. The engine
$engineDir = Join-Path $staging 'engine'
New-Item -ItemType Directory -Force -Path $engineDir | Out-Null
$engineExe = Join-Path $root 'engine\llmfit.exe'
$engineJson = Join-Path $root 'engine\engine.json'
if ((Test-Path -LiteralPath $engineExe) -and (Test-Path -LiteralPath $engineJson)) {
    $want = ((Get-Content -LiteralPath $engineJson -Raw | ConvertFrom-Json).sha256).ToLowerInvariant()
    $have = Get-Sha256 $engineExe
    if ($want -ne $have) { Fail "engine\llmfit.exe (sha256 $have) does not match engine\engine.json ($want). Run tools\build-engine.ps1 again." }
    Copy-Item -LiteralPath $engineExe -Destination $engineDir
    Copy-Item -LiteralPath $engineJson -Destination $engineDir
    Write-Host "publish: engine from llmfit-windows\engine (sha256 $have)."
}
else {
    $built = Join-Path $repo 'target\release\llmfit.exe'
    if (-not (Test-Path -LiteralPath $built)) { Fail 'no engine: neither llmfit-windows\engine\llmfit.exe nor target\release\llmfit.exe exists. Run tools\build-engine.ps1.' }
    Copy-Item -LiteralPath $built -Destination $engineDir
    Write-Warning 'publish: engine\engine.json is not there yet (tools\build-engine.ps1 writes it). Copied target\release\llmfit.exe without it.'
}

# 3. Licences and notices
$license = Join-Path $repo 'LICENSE'
if (-not (Test-Path -LiteralPath $license)) { Fail 'the llmfit LICENSE file is missing at the repo root.' }
Copy-Item -LiteralPath $license -Destination (Join-Path $staging 'LICENSE')
# engine\LICENSE is the one build-engine.ps1 copied beside the engine, else the same repo root file.
$engineLicense = Join-Path $root 'engine\LICENSE'
if (-not (Test-Path -LiteralPath $engineLicense)) { $engineLicense = $license }
Copy-Item -LiteralPath $engineLicense -Destination (Join-Path $engineDir 'LICENSE')
Copy-Item -LiteralPath (Join-Path $root 'src\LlmFitWindows.App\THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $staging 'THIRD-PARTY-NOTICES.txt')
# The licence and notice files of the packages that ship under their own terms, from the NuGet cache.
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$licDir = Join-Path $staging 'licenses'
New-Item -ItemType Directory -Force -Path $licDir | Out-Null
$licFiles = [ordered]@{
    'WindowsAppSDK-license.txt' = 'microsoft.windowsappsdk.winui\2.7.0\license.txt'
    'WindowsAppSDK-NOTICE.txt'  = 'microsoft.windowsappsdk.winui\2.7.0\NOTICE.txt'
    'WebView2-LICENSE.txt'      = 'microsoft.web.webview2\1.0.3719.77\LICENSE.txt'
    'WebView2-NOTICE.txt'       = 'microsoft.web.webview2\1.0.3719.77\NOTICE.txt'
}
foreach ($name in $licFiles.Keys) {
    $src = Join-Path $nuget $licFiles[$name]
    if (-not (Test-Path -LiteralPath $src)) { Fail "the licence file $src is missing (restore the packages first)." }
    Copy-Item -LiteralPath $src -Destination (Join-Path $licDir $name)
}

# 4. Check the staging folder
$problems = New-Object System.Collections.Generic.List[string]
$mustHave = @($exeName, 'LlmFitWindows.dll', 'LlmFitWindows.Core.dll', 'LlmFitWindows.pri', 'Assets\AppIcon.ico', 'Assets\logo-light.png', 'Assets\logo-dark.png',
    'Microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll', 'Microsoft.WindowsAppRuntime.Bootstrap.dll',
    'Microsoft.UI.Xaml.Controls.pri', 'coreclr.dll', 'hostfxr.dll',
    'engine\llmfit.exe', 'engine\LICENSE', 'LICENSE', 'THIRD-PARTY-NOTICES.txt',
    'licenses\WindowsAppSDK-license.txt', 'licenses\WindowsAppSDK-NOTICE.txt', 'licenses\WebView2-LICENSE.txt', 'licenses\WebView2-NOTICE.txt')
foreach ($m in $mustHave) { if (-not (Test-Path -LiteralPath (Join-Path $staging $m))) { $problems.Add("$m (missing)") } }
if (@(Get-ChildItem -LiteralPath $staging -Filter '*.pdb' -Recurse).Count -gt 0) { $problems.Add('*.pdb files must not be published') }
foreach ($bad in 'ui-states', 'settings.json', 'logs') {
    if (Test-Path -LiteralPath (Join-Path $staging $bad)) { $problems.Add("$bad must not be in the published folder") }
}
if ($problems.Count -gt 0) {
    Fail ("the new build is incomplete; the published app was not changed. Problems:`n  - " + ($problems -join "`n  - "))
}
Write-Host 'publish: staging folder checked (runtime files, engine, licences, nothing left from test runs).'

# 5. Smoke test: the staged exe starts and draws a page (off-screen, its own temp data folder).
if (-not $NoSmokeTest) {
    $smokeDir = Join-Path $env:TEMP ('llmfit-windows-run\shell\publish-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $smokeDir | Out-Null
    try {
        $png = Join-Path $smokeDir 'smoke.png'
        # Start-Process does not quote arguments with spaces, so quote them here.
        $p = Start-Process -FilePath (Join-Path $staging $exeName) -PassThru -WindowStyle Hidden -ArgumentList @(
            '--snapshot', 'about', "`"$png`"", '--data-dir', "`"$(Join-Path $smokeDir 'data')`"")
        if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id -Force; Fail 'the staged app did not finish its smoke test in 90 s. The published app was not changed.' }
        if ($p.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $png)) {
            $log = Join-Path $smokeDir 'smoke.log'
            if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log | ForEach-Object { Write-Host "  $_" } }
            Fail "the staged app failed its smoke test (exit $($p.ExitCode)). The published app was not changed."
        }
        Write-Host 'publish: smoke test passed (the staged app started and drew a page).'
    }
    finally { Remove-Item -LiteralPath $smokeDir -Recurse -Force -ErrorAction SilentlyContinue }
    foreach ($bad in 'settings.json', 'logs') {
        if (Test-Path -LiteralPath (Join-Path $staging $bad)) { Fail "the smoke test wrote $bad into the staging folder." }
    }
}

# 6. Swap, then zip
$running = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($out + '\', [StringComparison]::OrdinalIgnoreCase) }
if ($running) { Fail "the app is running from $out. Close it, then run this again. The new build is in $staging." }
$hadOld = Test-Path -LiteralPath $out
try {
    if ($hadOld) { Rename-Item -LiteralPath $out -NewName (Split-Path $old -Leaf) }
    Rename-Item -LiteralPath $staging -NewName (Split-Path $out -Leaf)
}
catch {
    if ($hadOld -and -not (Test-Path -LiteralPath $out) -and (Test-Path -LiteralPath $old)) { Rename-Item -LiteralPath $old -NewName (Split-Path $out -Leaf) }
    Fail "could not swap in the new build ($($_.Exception.Message)). The previous published app is still in place."
}
if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue }

if (-not $NoZip) {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    # ZipFile.CreateFromDirectory in Windows PowerShell writes '\' into entry names, which some unzip tools keep as
    # part of the file name. Write each entry by hand with '/', under one top folder named like the product.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $stream = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
    try {
        $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($f in Get-ChildItem -LiteralPath $out -Recurse -File) {
                $entryName = $ProductName + '/' + $f.FullName.Substring($out.Length + 1).Replace('\', '/')
                $entry = $archive.CreateEntry($entryName, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $f.LastWriteTime
                $to = $entry.Open()
                try { $from = [IO.File]::OpenRead($f.FullName); try { $from.CopyTo($to) } finally { $from.Dispose() } }
                finally { $to.Dispose() }
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $stream.Dispose() }
    Write-Host ("publish: zip {0} ({1:N1} MB)" -f $zip, ((Get-Item -LiteralPath $zip).Length / 1MB))
}

# 7. Gate 7 over the new folder and zip, inside the same build lock as this script.
if ($NoGate) {
    Write-Host 'publish: gate 7 was NOT run (-NoGate). Do not ship this folder before running it.' -ForegroundColor Yellow
}
elseif ($NoZip) {
    Write-Host 'publish: gate 7 was NOT run: it needs the zip (-NoZip was given). Do not ship this folder.' -ForegroundColor Yellow
}
else {
    $tests = Join-Path $root 'src\LlmFitWindows.Tests\LlmFitWindows.Tests.csproj'
    $env:LLMFIT_WINDOWS_GATE7 = 'strict'
    try {
        & dotnet test $tests -c Debug -nodeReuse:false --nologo --filter 'FullyQualifiedName~Gates.NoOtherApp'
        $gateExit = $LASTEXITCODE
    }
    finally { Remove-Item Env:LLMFIT_WINDOWS_GATE7 -ErrorAction SilentlyContinue }
    if ($gateExit -ne 0) {
        $failed = Join-Path $publishRoot "$ProductName.gate-failed"
        foreach ($p in $failed, "$failed.zip") { if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force } }
        Rename-Item -LiteralPath $out -NewName (Split-Path $failed -Leaf)
        if (Test-Path -LiteralPath $zip) { Rename-Item -LiteralPath $zip -NewName (Split-Path "$failed.zip" -Leaf) }
        Fail "gate 7 failed (see the test output above). The folder and zip were renamed to $failed so they are not shipped."
    }
    Write-Host 'publish: gate 7 passed (no trace of the other app, no personal data, the zip matches the folder).'
}

$files = Get-ChildItem -LiteralPath $out -Recurse -File
$mb = ($files | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("publish: OK. {0} files, {1:N1} MB in {2}" -f $files.Count, $mb, $out)
exit 0
