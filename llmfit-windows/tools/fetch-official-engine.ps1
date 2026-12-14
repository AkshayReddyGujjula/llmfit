#Requires -Version 5.1
<#
.SYNOPSIS
Puts the official llmfit v1.1.24 Windows engine into llmfit-windows\engine\, ready to ship.

.DESCRIPTION
Uses the zip given with -Zip, else downloads llmfit-v1.1.24-x86_64-pc-windows-msvc.zip from llmfit's GitHub release
over plain HTTPS (no GitHub API). Nothing is written to engine\ until all of these hold:

  - the zip and the llmfit.exe inside it have the SHA-256 written in this script,
  - llmfit.exe has a valid signature from SignPath Foundation,
  - vcruntime140.dll (the only file llmfit.exe needs that Windows does not bring) has a valid Microsoft signature.

Then it writes engine\llmfit.exe, engine\LICENSE, engine\vcruntime140.dll and engine\engine.json. Only engine.json is
committed. To move to another llmfit release, change the pinned values below.

vcruntime140.dll comes from the Visual Studio redistributable folder (VC\Redist\MSVC\<version>\x64\Microsoft.VC143.CRT)
of any Visual Studio 2022 edition or the Build Tools, or from the file given with -RuntimeDll.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\fetch-official-engine.ps1 -Zip C:\Downloads\llmfit-v1.1.24-x86_64-pc-windows-msvc.zip
#>
[CmdletBinding()]
param(
    [string]$Zip = "",
    [string]$RuntimeDll = "",
    [string]$EngineDir = ""
)

$ErrorActionPreference = "Stop"

# The pinned release.
$Version = "1.1.24"
$Tag = "v$Version"
$TagCommit = "bfb9fc49940a4a86ae4a548e89a707dfaf1514fd"
$ZipSha256 = "24371a56c7359b1ef7fdb701468a73c6ad9815e21177448497039100ec4ed8d8"
$ExeSha256 = "789c546b52ebfe6c745a7727d029da8fb437f9e01f5b3faf0da47aef2220d41a"
$Signer = "SignPath Foundation"

$folderInZip = "llmfit-$Tag-x86_64-pc-windows-msvc"
$zipName = "$folderInZip.zip"
$assetUrl = "https://github.com/AlexsJones/llmfit/releases/download/$Tag/$zipName"
if ($EngineDir -eq "") { $EngineDir = Join-Path (Split-Path $PSScriptRoot -Parent) "engine" }

function Get-Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Assert-Sha256([string]$Path, [string]$Expected) {
    $actual = Get-Sha256 $Path
    if ($actual -ne $Expected) {
        throw "$Path is not the published llmfit $Tag file. SHA-256 expected $Expected, got $actual. engine\ was not changed."
    }
}

function Assert-Signature([string]$Path, [string]$Organisation) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    $subject = if ($signature.SignerCertificate) { $signature.SignerCertificate.Subject } else { "nobody" }
    if ($signature.Status -ne "Valid" -or $subject -notmatch "(^|, )O=$([regex]::Escape($Organisation))(,|$)") {
        throw "$Path does not have a valid $Organisation signature (status $($signature.Status), signed by $subject). engine\ was not changed."
    }
}

$work = Join-Path $env:TEMP ("llmfit-windows-engine-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $work | Out-Null
try {
    # 1. The release zip
    if ($Zip -eq "") {
        $Zip = Join-Path $work $zipName
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Write-Host "Downloading $assetUrl"
        $ProgressPreference = "SilentlyContinue"
        Invoke-WebRequest -Uri $assetUrl -OutFile $Zip -UseBasicParsing
    }
    elseif (-not (Test-Path -LiteralPath $Zip)) { throw "There is no zip at $Zip." }
    Assert-Sha256 $Zip $ZipSha256

    # 2. llmfit.exe
    Expand-Archive -LiteralPath $Zip -DestinationPath $work -Force
    $exe = Join-Path $work "$folderInZip\llmfit.exe"
    $license = Join-Path $work "$folderInZip\LICENSE"
    foreach ($f in $exe, $license) { if (-not (Test-Path -LiteralPath $f)) { throw "The zip has no $(Split-Path $f -Leaf)." } }
    Assert-Sha256 $exe $ExeSha256
    Assert-Signature $exe $Signer

    # 3. The Visual C++ runtime file llmfit.exe loads
    if ($RuntimeDll -eq "") {
        $found = foreach ($programs in ${env:ProgramFiles}, ${env:ProgramFiles(x86)}) {
            Get-ChildItem -Path "$programs\Microsoft Visual Studio\2022\*\VC\Redist\MSVC\*\x64\Microsoft.VC143.CRT\vcruntime140.dll" -ErrorAction SilentlyContinue
        }
        $RuntimeDll = $found | Sort-Object { [version]$_.VersionInfo.FileVersionRaw } | Select-Object -Last 1 -ExpandProperty FullName
        if ($RuntimeDll -eq "") {
            throw "vcruntime140.dll was not found. Install the Visual Studio 2022 Build Tools (C++ build tools), or give the file with -RuntimeDll."
        }
    }
    Assert-Signature $RuntimeDll "Microsoft Corporation"
    $bytes = [IO.File]::ReadAllBytes($RuntimeDll)
    if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3C) + 4) -ne 0x8664) { throw "$RuntimeDll is not a 64-bit (x64) file." }

    # 4. Everything checked: fill engine\
    New-Item -ItemType Directory -Force -Path $EngineDir | Out-Null
    Copy-Item -LiteralPath $exe -Destination (Join-Path $EngineDir "llmfit.exe") -Force
    Copy-Item -LiteralPath $license -Destination (Join-Path $EngineDir "LICENSE") -Force
    Copy-Item -LiteralPath $RuntimeDll -Destination (Join-Path $EngineDir "vcruntime140.dll") -Force
    $shippedExe = Get-Sha256 (Join-Path $EngineDir "llmfit.exe")
    $shippedDll = Get-Sha256 (Join-Path $EngineDir "vcruntime140.dll")
    $dllVersion = (Get-Item -LiteralPath $RuntimeDll).VersionInfo.FileVersionRaw.ToString()
    $json = @"
{
  "version": "$Version",
  "tag": "$Tag",
  "commit": "$TagCommit",
  "source": "official release",
  "assetUrl": "$assetUrl",
  "archiveSha256": "$ZipSha256",
  "sha256": "$shippedExe",
  "signer": "$Signer",
  "runtime": {
    "file": "vcruntime140.dll",
    "version": "$dllVersion",
    "sha256": "$shippedDll"
  }
}
"@
    [IO.File]::WriteAllText((Join-Path $EngineDir "engine.json"), ($json -replace "`r`n", "`n") + "`n", (New-Object Text.UTF8Encoding($false)))
}
finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host "llmfit $Version, official release (commit $TagCommit), signed by $Signer"
Write-Host "  llmfit.exe        $shippedExe"
Write-Host "  vcruntime140.dll  $shippedDll (version $dllVersion)"
Write-Host "  in $EngineDir"
