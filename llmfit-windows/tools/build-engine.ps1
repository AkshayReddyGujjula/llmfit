#Requires -Version 5.1
<#
.SYNOPSIS
Builds the fixed llmfit engine from this branch and records what was built.

.DESCRIPTION
Runs `cargo build --release -p llmfit` through the shared build lock, copies
target\release\llmfit.exe and the repo root LICENSE into llmfit-windows\engine,
and writes llmfit-windows\engine\engine.json.

engine.json holds no timestamps, so a second run with unchanged sources writes
an identical file. The commit is the last commit that touched the engine
sources, not HEAD, so committing engine.json does not make it stale.
#>
[CmdletBinding()]
param(
    [int]$Jobs = 4
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$engineDir = Join-Path (Join-Path $repoRoot "llmfit-windows") "engine"
$cargoBin = Join-Path $env:USERPROFILE ".cargo\bin"
if ($env:PATH -notlike "*$cargoBin*") { $env:PATH = "$cargoBin;$env:PATH" }

$lockScript = Join-Path $env:TEMP "llmfit-windows-run\tools\run-locked.ps1"
if (-not (Test-Path -LiteralPath $lockScript)) {
    throw "Build lock not found at $lockScript. Cargo builds must run through it."
}

function Invoke-Git {
    param([Parameter(Mandatory = $true)][string[]]$GitArgs)
    $out = & git -C $repoRoot @GitArgs
    if ($LASTEXITCODE -ne 0) {
        throw "git $($GitArgs -join ' ') failed with exit code $LASTEXITCODE"
    }
    return (($out | Out-String).Trim())
}

# Keep the builder's home folder and checkout path out of the shipped exe. Rust embeds source paths
# (panic locations, dependency paths), which would otherwise carry the local user name. The encoded form
# keeps paths with spaces intact. The last matching rule wins, so the more specific repo root comes last.
$sep = [char]0x1f
$env:CARGO_ENCODED_RUSTFLAGS = "--remap-path-prefix=$($env:USERPROFILE)=~" + $sep + "--remap-path-prefix=$repoRoot=llmfit"
Remove-Item Env:RUSTFLAGS -ErrorAction SilentlyContinue

Write-Host "Building llmfit (release, -j $Jobs) through the build lock..."
Push-Location $repoRoot
try {
    & $lockScript -Label "engine" -Exe "cargo" -ArgList @("build", "--release", "-p", "llmfit", "-j", "$Jobs")
    $buildExitCode = $LASTEXITCODE
}
finally {
    Pop-Location
}
if ($buildExitCode -ne 0) {
    throw "cargo build failed with exit code $buildExitCode"
}

$builtExe = Join-Path $repoRoot "target\release\llmfit.exe"
if (-not (Test-Path -LiteralPath $builtExe)) {
    throw "cargo build finished but $builtExe is missing"
}

# Version as the engine itself reports it.
$versionText = ((& $builtExe --version | Out-String).Trim())
if ($LASTEXITCODE -ne 0) {
    throw "llmfit.exe --version failed with exit code $LASTEXITCODE"
}
$versionMatch = [regex]::Match($versionText, "llmfit\s+(\S+)")
if (-not $versionMatch.Success) {
    throw "Could not parse a version from '$versionText'"
}
$version = $versionMatch.Groups[1].Value

# The last commit that touched the engine sources. Not HEAD: app commits and
# this script's own engine.json commit must not change the recorded commit.
$engineCommit = Invoke-Git @("log", "-1", "--format=%H", "--", "llmfit-core", "llmfit-tui", "Cargo.toml", "Cargo.lock")

$baseTag = "v1.1.22"
$baseCommit = Invoke-Git @("rev-parse", "$baseTag^{commit}")

# Non-merge commits between the base tag and the engine commit that touched
# llmfit-core or llmfit-tui. The merge commit that brought them in is skipped.
$fixCommits = @(
    (Invoke-Git @("rev-list", "--no-merges", "$baseTag..$engineCommit", "--", "llmfit-core", "llmfit-tui")) -split "`n" |
        Where-Object { $_.Trim() -ne "" } |
        ForEach-Object { $_.Trim() }
)
if ($fixCommits.Count -eq 0) {
    throw "No engine commits found between $baseTag and $engineCommit"
}

New-Item -ItemType Directory -Force -Path $engineDir | Out-Null
$engineExe = Join-Path $engineDir "llmfit.exe"
$licenseSource = Join-Path $repoRoot "LICENSE"
if (-not (Test-Path -LiteralPath $licenseSource)) {
    throw "LICENSE not found at $licenseSource"
}
Copy-Item -LiteralPath $builtExe -Destination $engineExe -Force
Copy-Item -LiteralPath $licenseSource -Destination (Join-Path $engineDir "LICENSE") -Force

# Hash the copy that ships, not the build output.
$sha256 = (Get-FileHash -LiteralPath $engineExe -Algorithm SHA256).Hash.ToLowerInvariant()

$cargoVersion = ((& cargo --version | Out-String).Trim())
if ($LASTEXITCODE -ne 0) { throw "cargo --version failed with exit code $LASTEXITCODE" }
$rustcVersion = ((& rustc --version | Out-String).Trim())
if ($LASTEXITCODE -ne 0) { throw "rustc --version failed with exit code $LASTEXITCODE" }

$engineInfo = [ordered]@{
    version    = $version
    commit     = $engineCommit
    baseTag    = $baseTag
    baseCommit = $baseCommit
    fixCommits = @($fixCommits)
    sha256     = $sha256
    cargo      = $cargoVersion
    rustc      = $rustcVersion
}

$json = ($engineInfo | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"
$engineJson = Join-Path $engineDir "engine.json"
[System.IO.File]::WriteAllText($engineJson, $json + "`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Engine version: $version"
Write-Host "Engine commit:  $engineCommit"
Write-Host "Base tag:       $baseTag ($baseCommit)"
Write-Host "Fix commits:    $($fixCommits.Count)"
$fixCommits | ForEach-Object { Write-Host "  $_" }
Write-Host "SHA-256:        $sha256"
Write-Host "Wrote:          $engineJson"
