<#
.SYNOPSIS
  Publishes the app as a portable folder, llmfit-windows\publish\<product name>\ (git-ignored), and zips it.

.DESCRIPTION
  The folder runs with no install from any short folder path, including a USB stick (keep the folder path short;
  Windows cannot load the app's runtime from a very long path near 240 characters). It holds the app (self-contained, so no
  .NET or Windows App SDK install is needed), engine\llmfit.exe with the vcruntime140.dll it loads,
  engine\engine.json, llmfit's LICENSE and THIRD-PARTY-NOTICES.txt. The working published folder and zip are replaced only after the staging pair has been
  checked, zipped and passed gate 7:
  1. dotnet publish (Release, win-x64, self-contained, unpackaged, not trimmed) into a staging folder.
  2. Adds the engine: llmfit.exe, vcruntime140.dll, engine.json and LICENSE from llmfit-windows\engine\ (put there by
     tools\fetch-official-engine.ps1). The sha256 of the exe and of the dll must match engine.json.
  3. Adds LICENSE (llmfit's, from the repo root), THIRD-PARTY-NOTICES.txt and licenses\ (the Windows App SDK and
     WebView2 licence and notice files, from the NuGet cache). No pdb files and no debug paths are published.
  4. Checks the staging folder: key runtime files, engine + matching engine.json, licences; no ui-states\,
     settings.json, or logs\.
  5. Starts the staged exe once with --snapshot (its own temp data folder, off-screen) and checks exit code 0.
  6. Writes the staging zip beside the staging folder (entry names with '/', the zip standard, no user data).
  7. Runs gate 7 (src\LlmFitWindows.Tests\Gates\NoOtherApp*) with LLMFIT_WINDOWS_GATE7=strict over the staging
     folder and staging zip, passing the resolved builder profile and checkout paths. When gate 7 fails, the staging
     pair is renamed to "<product name>.gate-failed" and the previous release folder and zip stay untouched.
  8. Promotes both the staging folder and staging zip together, carrying over any existing portable settings.json
     and logs\ from the previous published folder into the new folder (never into the zip), and keeping the previous
     pair recoverable until promotion succeeds. With -NoZip, any stale release zip is removed on promotion.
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
$ProductName = 'LLMfit For Windows'
# What Windows shows in the exe's details, the taskbar and Task Manager (the launcher's copy is in launcher.ini).
$Description = "$ProductName (community app)"

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path          # llmfit-windows
$repo = (Resolve-Path (Join-Path $root '..')).Path                  # the llmfit repo
$project = Join-Path $root 'src\LlmFitWindows.App\LlmFitWindows.App.csproj'
$publishRoot = Join-Path $root 'publish'
$out = Join-Path $publishRoot $ProductName
$staging = "$out.staging"
$stagingZip = "$out.staging.zip"
$old = "$out.old"
$zip = "$out.zip"
$oldZip = "$zip.old"
$exeName = 'LlmFitWindows.exe'

function Fail([string]$m) { Write-Host "publish: $m" -ForegroundColor Red; exit 1 }
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Verify-EngineManifest([string]$exePath, [string]$jsonPath) {
    if (-not (Test-Path -LiteralPath $exePath)) { return "missing $exePath" }
    if (-not (Test-Path -LiteralPath $jsonPath)) { return "missing $jsonPath" }
    try {
        $manifest = Get-Content -LiteralPath $jsonPath -Raw | ConvertFrom-Json
    }
    catch {
        return "could not parse $jsonPath ($($_.Exception.Message))"
    }
    $want = if ($manifest.sha256) { ([string]$manifest.sha256).Trim().ToLowerInvariant() } else { '' }
    if ($want.Length -ne 64 -or $want -notmatch '^[0-9a-f]{64}$') {
        return "$jsonPath does not contain a valid sha256"
    }
    $have = Get-Sha256 $exePath
    if ($want -ne $have) {
        return "engine\llmfit.exe (sha256 $have) does not match engine\engine.json ($want)"
    }
    # The Visual C++ runtime file llmfit.exe loads; a PC without it could not start the engine.
    $dll = Join-Path (Split-Path $exePath -Parent) 'vcruntime140.dll'
    if (-not (Test-Path -LiteralPath $dll)) { return "missing $dll" }
    if (-not $manifest.runtime -or (Get-Sha256 $dll) -ne $manifest.runtime.sha256) {
        return 'engine\vcruntime140.dll does not match engine\engine.json'
    }
    return $null
}

# 1. Publish into a clean staging folder
New-Item -ItemType Directory -Force -Path $publishRoot | Out-Null
foreach ($d in $staging, $stagingZip, $old, $oldZip) {
    if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }
}
$sw = [Diagnostics.Stopwatch]::StartNew()
# No debug information in the published build: a pdb and the dll's debug entry would carry this PC's build path.
& dotnet publish $project -c Release -r win-x64 -p:Platform=x64 "-p:Product=$ProductName" "-p:AssemblyTitle=$Description" -p:DebugType=none -p:DebugSymbols=false -nodeReuse:false -nologo -v:q -o $staging
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed. The published app was not changed.' }
Write-Host ("publish: dotnet publish took {0:N1} s" -f $sw.Elapsed.TotalSeconds)

# 2. The engine (checked against engine.json; never an unchecked binary)
$engineDir = Join-Path $staging 'engine'
New-Item -ItemType Directory -Force -Path $engineDir | Out-Null
$engineExe = Join-Path $root 'engine\llmfit.exe'
$engineJson = Join-Path $root 'engine\engine.json'
$engineProblem = Verify-EngineManifest $engineExe $engineJson
if ($engineProblem) {
    Fail "engine check failed: $engineProblem. Run tools\fetch-official-engine.ps1 first. The published app was not changed."
}
Copy-Item -LiteralPath $engineExe -Destination $engineDir
Copy-Item -LiteralPath (Join-Path $root 'engine\vcruntime140.dll') -Destination $engineDir
Copy-Item -LiteralPath $engineJson -Destination $engineDir
$engineHash = Get-Sha256 (Join-Path $engineDir 'llmfit.exe')
Write-Host "publish: engine from llmfit-windows\engine (sha256 $engineHash)."

# 3. Licences and notices
$license = Join-Path $repo 'LICENSE'
if (-not (Test-Path -LiteralPath $license)) { Fail 'the llmfit LICENSE file is missing at the repo root.' }
Copy-Item -LiteralPath $license -Destination (Join-Path $staging 'LICENSE')
# engine\LICENSE is the one from the llmfit release, else the same repo root file.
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
    'engine\llmfit.exe', 'engine\vcruntime140.dll', 'engine\engine.json', 'engine\LICENSE', 'LICENSE', 'THIRD-PARTY-NOTICES.txt',
    'licenses\WindowsAppSDK-license.txt', 'licenses\WindowsAppSDK-NOTICE.txt', 'licenses\WebView2-LICENSE.txt', 'licenses\WebView2-NOTICE.txt')
foreach ($m in $mustHave) { if (-not (Test-Path -LiteralPath (Join-Path $staging $m))) { $problems.Add("$m (missing)") } }
$stagedEngineProblem = Verify-EngineManifest (Join-Path $staging 'engine\llmfit.exe') (Join-Path $staging 'engine\engine.json')
if ($stagedEngineProblem) { $problems.Add($stagedEngineProblem) }
if (@(Get-ChildItem -LiteralPath $staging -Filter '*.pdb' -Recurse).Count -gt 0) { $problems.Add('*.pdb files must not be published') }
foreach ($bad in 'ui-states', 'settings.json', 'logs') {
    if (Test-Path -LiteralPath (Join-Path $staging $bad)) { $problems.Add("$bad must not be in the published folder") }
}
$stagedExePath = Join-Path $staging $exeName
if (Test-Path -LiteralPath $stagedExePath) {
    $vi = (Get-Item -LiteralPath $stagedExePath).VersionInfo
    if ($vi.ProductName -ne $ProductName) { $problems.Add("$exeName ProductName is '$($vi.ProductName)' (expected '$ProductName')") }
    if ($vi.FileDescription -ne $Description) { $problems.Add("$exeName FileDescription is '$($vi.FileDescription)' (expected '$Description')") }
}
if ($problems.Count -gt 0) {
    Fail ("the new build is incomplete; the published app was not changed. Problems:`n  - " + ($problems -join "`n  - "))
}
Write-Host 'publish: staging folder checked (runtime files, engine + engine.json, licences, nothing left from test runs).'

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

# 6. Zip the clean staging folder BEFORE touching the previous release folder or zip.
if (-not $NoZip) {
    # ZipFile.CreateFromDirectory in Windows PowerShell writes '\' into entry names, which some unzip tools keep as
    # part of the file name. Write each entry by hand with '/', under one top folder named like the product.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    try {
        $stream = [IO.File]::Open($stagingZip, [IO.FileMode]::CreateNew)
        try {
            $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
            try {
                foreach ($f in Get-ChildItem -LiteralPath $staging -Recurse -File) {
                    $entryName = $ProductName + '/' + $f.FullName.Substring($staging.Length + 1).Replace('\', '/')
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
    }
    catch {
        if (Test-Path -LiteralPath $stagingZip) { Remove-Item -LiteralPath $stagingZip -Force -ErrorAction SilentlyContinue }
        Fail "could not create staging zip ($($_.Exception.Message)). The previous published app and zip are still in place."
    }
    Write-Host ("publish: staging zip {0} ({1:N1} MB)" -f $stagingZip, ((Get-Item -LiteralPath $stagingZip).Length / 1MB))
}

# 7. Gate 7 over the staging pair BEFORE promoting, inside the same build lock as this script.
if ($NoGate) {
    Write-Host 'publish: gate 7 was NOT run (-NoGate). Do not ship this folder before running it.' -ForegroundColor Yellow
}
elseif ($NoZip) {
    Write-Host 'publish: gate 7 was NOT run: it needs the zip (-NoZip was given). Do not ship this folder.' -ForegroundColor Yellow
}
else {
    $tests = Join-Path $root 'src\LlmFitWindows.Tests\LlmFitWindows.Tests.csproj'
    $env:LLMFIT_WINDOWS_GATE7 = 'strict'
    $env:LLMFIT_WINDOWS_GATE7_DIR = $staging
    $env:LLMFIT_WINDOWS_GATE7_ZIP = $stagingZip
    $env:LLMFIT_WINDOWS_GATE7_PROFILE = $env:USERPROFILE
    $env:LLMFIT_WINDOWS_GATE7_CHECKOUT = $repo
    try {
        & dotnet test $tests -c Debug -nodeReuse:false --nologo --filter 'FullyQualifiedName~Gates.NoOtherApp'
        $gateExit = $LASTEXITCODE
    }
    finally {
        foreach ($v in 'LLMFIT_WINDOWS_GATE7', 'LLMFIT_WINDOWS_GATE7_DIR', 'LLMFIT_WINDOWS_GATE7_ZIP', 'LLMFIT_WINDOWS_GATE7_PROFILE', 'LLMFIT_WINDOWS_GATE7_CHECKOUT') {
            Remove-Item "Env:$v" -ErrorAction SilentlyContinue
        }
    }
    if ($gateExit -ne 0) {
        $failed = Join-Path $publishRoot "$ProductName.gate-failed"
        foreach ($p in $failed, "$failed.zip") { if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force } }
        Rename-Item -LiteralPath $staging -NewName (Split-Path $failed -Leaf)
        if (Test-Path -LiteralPath $stagingZip) { Rename-Item -LiteralPath $stagingZip -NewName (Split-Path "$failed.zip" -Leaf) }
        Fail "gate 7 failed (see the test output above). The staging pair was moved to $failed; the previous published app and zip were not changed."
    }
    Write-Host 'publish: gate 7 passed on staging pair (no trace of the other app, no personal data, the zip matches the folder).'
}

# 8. Promote the staging folder and zip together, preserving existing portable settings.json and logs\ (never in the zip).
$running = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($out + '\', [StringComparison]::OrdinalIgnoreCase) }
if ($running) { Fail "the app is running from $out. Close it, then run this again. The new build is in $staging." }
$hadOld = Test-Path -LiteralPath $out
$hadOldZip = Test-Path -LiteralPath $zip
$movedOld = $false
$movedOldZip = $false
$promotedOut = $false
$promotedZip = $false
$copiedSettings = $false
$copiedLogs = $false
try {
    # Move any existing zip out of the way first so a locked old zip fails before touching the release folder.
    if ($hadOldZip) {
        Rename-Item -LiteralPath $zip -NewName (Split-Path $oldZip -Leaf)
        $movedOldZip = $true
    }
    if ($hadOld) {
        Rename-Item -LiteralPath $out -NewName (Split-Path $old -Leaf)
        $movedOld = $true
        $oldSettings = Join-Path $old 'settings.json'
        if (Test-Path -LiteralPath $oldSettings) {
            Copy-Item -LiteralPath $oldSettings -Destination (Join-Path $staging 'settings.json') -Force
            $copiedSettings = $true
        }
        $oldLogs = Join-Path $old 'logs'
        if (Test-Path -LiteralPath $oldLogs) {
            Copy-Item -LiteralPath $oldLogs -Destination (Join-Path $staging 'logs') -Recurse -Force
            $copiedLogs = $true
        }
    }
    if (-not $NoZip) {
        Rename-Item -LiteralPath $stagingZip -NewName (Split-Path $zip -Leaf)
        $promotedZip = $true
    }
    Rename-Item -LiteralPath $staging -NewName (Split-Path $out -Leaf)
    $promotedOut = $true
}
catch {
    if ($promotedOut -and -not (Test-Path -LiteralPath $staging) -and (Test-Path -LiteralPath $out)) {
        Rename-Item -LiteralPath $out -NewName (Split-Path $staging -Leaf) -ErrorAction SilentlyContinue
    }
    if ($promotedZip -and -not (Test-Path -LiteralPath $stagingZip) -and (Test-Path -LiteralPath $zip)) {
        Rename-Item -LiteralPath $zip -NewName (Split-Path $stagingZip -Leaf) -ErrorAction SilentlyContinue
    }
    if ($copiedSettings -and (Test-Path -LiteralPath (Join-Path $staging 'settings.json'))) {
        Remove-Item -LiteralPath (Join-Path $staging 'settings.json') -Force -ErrorAction SilentlyContinue
    }
    if ($copiedLogs -and (Test-Path -LiteralPath (Join-Path $staging 'logs'))) {
        Remove-Item -LiteralPath (Join-Path $staging 'logs') -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($movedOld -and -not (Test-Path -LiteralPath $out) -and (Test-Path -LiteralPath $old)) {
        Rename-Item -LiteralPath $old -NewName (Split-Path $out -Leaf) -ErrorAction SilentlyContinue
    }
    if ($movedOldZip -and -not (Test-Path -LiteralPath $zip) -and (Test-Path -LiteralPath $oldZip)) {
        Rename-Item -LiteralPath $oldZip -NewName (Split-Path $zip -Leaf) -ErrorAction SilentlyContinue
    }
    Fail "could not promote the new build ($($_.Exception.Message)). The previous published app and zip were restored."
}
if ($movedOld -and (Test-Path -LiteralPath $old)) { Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue }
if ($movedOldZip -and (Test-Path -LiteralPath $oldZip)) { Remove-Item -LiteralPath $oldZip -Force -ErrorAction SilentlyContinue }
if ($copiedSettings -or $copiedLogs) {
    $kept = @()
    if ($copiedSettings) { $kept += 'settings.json' }
    if ($copiedLogs) { $kept += 'logs\' }
    Write-Host ("publish: preserved portable user data ({0}) in the release folder (excluded from the zip)." -f ($kept -join ', '))
}
if ($NoZip -and $movedOldZip) {
    Write-Host 'publish: removed stale zip (-NoZip).'
}
if (-not $NoZip) {
    Write-Host ("publish: zip {0} ({1:N1} MB)" -f $zip, ((Get-Item -LiteralPath $zip).Length / 1MB))
}

$files = Get-ChildItem -LiteralPath $out -Recurse -File
$mb = ($files | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("publish: OK. {0} files, {1:N1} MB in {2}" -f $files.Count, $mb, $out)
exit 0
