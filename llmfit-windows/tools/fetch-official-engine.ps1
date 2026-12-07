#Requires -Version 5.1
<#
.SYNOPSIS
Fetches the official llmfit v1.1.22 Windows engine and checks its SHA-256.

.DESCRIPTION
Downloads llmfit-v1.1.22-x86_64-pc-windows-msvc.zip and its .sha256 from the
GitHub release over plain HTTPS (no GitHub API), checks the archive against the
published hash, and extracts it.

If the zip is already present and its hash matches, nothing is downloaded. Use
-Force to download it again.
#>
[CmdletBinding()]
param(
    [string]$Version = "v1.1.22",
    [string]$TargetDir = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

if ($TargetDir -eq "") {
    $TargetDir = Join-Path $env:TEMP "llmfit-windows-run\official-v1.1.22"
}

$zipName = "llmfit-$Version-x86_64-pc-windows-msvc.zip"
$baseUrl = "https://github.com/AlexsJones/llmfit/releases/download/$Version"
$zipUrl = "$baseUrl/$zipName"
$zipPath = Join-Path $TargetDir $zipName
$shaPath = "$zipPath.sha256"
$extractDir = Join-Path $TargetDir "extracted"
$extractedExe = Join-Path (Join-Path $extractDir "llmfit-$Version-x86_64-pc-windows-msvc") "llmfit.exe"

[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

function Get-RemoteFile {
    param(
        [Parameter(Mandatory = $true)][string]$Uri,
        [Parameter(Mandatory = $true)][string]$OutFile
    )
    Write-Host "Downloading $Uri"
    Invoke-WebRequest -Uri $Uri -OutFile $OutFile -UseBasicParsing
}

New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

if ($Force) {
    Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $shaPath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path -LiteralPath $zipPath)) {
    Get-RemoteFile -Uri $zipUrl -OutFile $zipPath
}
else {
    Write-Host "Using existing archive: $zipPath"
}

if (-not (Test-Path -LiteralPath $shaPath)) {
    Get-RemoteFile -Uri "$zipUrl.sha256" -OutFile $shaPath
}

$shaText = Get-Content -LiteralPath $shaPath -Raw
$expectedMatch = [regex]::Match($shaText, "(?i)\b[0-9a-f]{64}\b")
if (-not $expectedMatch.Success) {
    throw "No SHA-256 hash found in $shaPath"
}
$expected = $expectedMatch.Value.ToLowerInvariant()
$actual = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()

if ($actual -ne $expected) {
    Write-Host "SHA-256 mismatch for $zipName" -ForegroundColor Red
    Write-Host "  expected: $expected" -ForegroundColor Red
    Write-Host "  actual:   $actual" -ForegroundColor Red
    Write-Host "  file:     $zipPath" -ForegroundColor Red
    throw "SHA-256 mismatch. The archive is not the published v1.1.22 release. Re-run with -Force to download it again."
}
Write-Host "SHA-256 verified: $actual"

if (-not (Test-Path -LiteralPath $extractedExe)) {
    Write-Host "Extracting to $extractDir"
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir -Force
}

if (-not (Test-Path -LiteralPath $extractedExe)) {
    throw "Extraction finished but $extractedExe is missing"
}

Write-Host "Official engine: $extractedExe"
