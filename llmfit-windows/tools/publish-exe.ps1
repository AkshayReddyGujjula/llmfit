<#
.SYNOPSIS
  Makes the one exe for users, with the loading screen: llmfit-windows\publish\<product name>.exe (git-ignored).
.DESCRIPTION
  1. tools\publish.ps1 makes and checks the app folder (engine hashes, licences, smoke test, gate 7 strict).
     Gate 7 (src\LlmFitWindows.Tests\Gates\NoOtherAppScanTests.cs) checks that the source, the folder and the zip
     hold nothing that belongs to another app and no personal data.
  2. tools\pack-launcher.ps1 packs exactly that folder into the launcher.
  3. tools\test-launcher.ps1 tests the launcher (every error and repair case) and the real exe.
  4. Compares the files the exe really unpacked with the folder that passed gate 7, byte for byte.
  The exe in publish\ is replaced only when everything passed. Run it from a short folder path, and not two at the same time.
#>
param(
    [string]$Work = (Join-Path $env:TEMP 'llmfit-windows-exe'),
    [switch]$SkipFolder,      # use the folder that tools\publish.ps1 made just before
    [switch]$SkipStandIn      # only the tests on the real exe
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
function Fail([string]$m) { Write-Host "publish-exe: $m. The exe in publish\ was not changed." -ForegroundColor Red; exit 1 }
function Run([string]$script, [string[]]$with) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $script) @with
    if ($LASTEXITCODE -ne 0) { Fail "$script failed (exit $LASTEXITCODE)" }
}
foreach ($v in 'LLMFIT_WINDOWS_ENGINE', 'LLMFITWINDOWS_DATA_DIR') { if (Test-Path "Env:$v") { Remove-Item "Env:$v" } }
$null = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'publish.ps1') | Where-Object { $_ -match "^\`$ProductName = '(.+)'" } | Select-Object -First 1) -match "'(.+)'"
$product = $Matches[1]
$folder = Join-Path $root "publish\$product"
$run = Join-Path $Work (Get-Date -Format 'yyyyMMdd-HHmmss')
New-Item -ItemType Directory -Force $run | Out-Null
$exe = Join-Path $run "$product.exe"

if (-not $SkipFolder) { Run 'publish.ps1' @() }
if (-not (Test-Path -LiteralPath $folder)) { Fail "no app folder at $folder" }
# The app and the launcher must say the same version.
$appVersion = (Get-Item -LiteralPath (Join-Path $folder 'LlmFitWindows.exe')).VersionInfo.FileVersion
Run 'pack-launcher.ps1' @('-AppFolder', $folder, '-Out', $exe)
$exeVersion = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
if (([version]$appVersion).ToString(3) -ne ([version]$exeVersion).ToString(3)) { Fail "the app is $appVersion but the launcher is $exeVersion" }
if (-not $SkipStandIn) { Run 'test-launcher.ps1' @('-Work', (Join-Path $run 'standin'), '-Part', 'standin') }
Run 'test-launcher.ps1' @('-Work', (Join-Path $run 'real'), '-Part', 'real', '-Exe', $exe, '-AppFolder', $folder, '-Keep')

# What the exe unpacked must be the checked folder: same files, same bytes, nothing more.
$marker = @(Get-ChildItem -LiteralPath (Join-Path $run 'real') -Recurse -Filter 'LlmFitWindows.dll' | Where-Object { $_.FullName -match '\\app\\[^\\]+\\LlmFitWindows\.dll$' })
if ($marker.Count -eq 0) { Fail 'the test left no unpacked copy to compare' }
$unpacked = $marker[0].Directory.FullName
$user = '^(settings\.json|logs\\)'
$a = @{}; Get-ChildItem -LiteralPath $folder -Recurse -File | ForEach-Object { $r = $_.FullName.Substring($folder.Length + 1); if ($r -notmatch $user) { $a[$r] = (Get-FileHash -LiteralPath $_.FullName).Hash } }
$b = @{}; Get-ChildItem -LiteralPath $unpacked -Recurse -File | ForEach-Object { $b[$_.FullName.Substring($unpacked.Length + 1)] = (Get-FileHash -LiteralPath $_.FullName).Hash }
$wrong = @($a.Keys | Where-Object { $b[$_] -ne $a[$_] })
$more = @($b.Keys | Where-Object { -not $a.ContainsKey($_) })
if ($wrong.Count) { Fail "these unpacked files differ from the checked folder: $(($wrong | Select-Object -First 5) -join ', ')" }
if ($more.Count -ne 1 -or $more[0] -ne '.launcher-ready') { Fail "the exe unpacked files that were never checked: $(($more | Select-Object -First 5) -join ', ')" }
Write-Host "publish-exe: the $($a.Count) unpacked files are the ones that passed gate 7 (launcher's own: $($more -join ', '))."

$final = Join-Path $root "publish\$product.exe"
Copy-Item -LiteralPath $exe -Destination "$final.new" -Force
Move-Item -LiteralPath "$final.new" -Destination $final -Force
$hash = (Get-FileHash -LiteralPath $final).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$final.sha256", "$hash *$product.exe`n")
Write-Host ("publish-exe: OK. {0} ({1:N1} MB, version {2}, sha256 {3})" -f $final, ((Get-Item -LiteralPath $final).Length / 1MB), $exeVersion, $hash)
exit 0
