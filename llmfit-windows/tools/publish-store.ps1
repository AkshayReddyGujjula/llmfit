<#
.SYNOPSIS
  Packs the app folder that publish.ps1 made as an MSIX package for the Microsoft Store.

.DESCRIPTION
  The package holds the same app files as the one exe, without the launcher (Windows installs and updates the app). It does
  not build the app and does not touch the app folder.
  1. Copies the app folder to <Out>\layout and checks it: the engine must match engine.json, no user files, no pdb files.
  2. Writes AppxManifest.xml from store\AppxManifest.template.xml, with the names of store-identity.json and the app's version.
  3. Makes resources.pri: the app's own resources plus the package pictures in every size. A packaged app reads this file
     instead of LlmFitWindows.pri.
  4. Packs the layout with makeappx, reads the package back and compares every file, and writes its SHA-256.
  The package is not signed: the Store signs it after the upload, and Windows does not install it before that. To try it
  on a PC with developer mode on: Add-AppxPackage -Register <Out>\layout\AppxManifest.xml. Remove it afterwards with
  Get-AppxPackage <name> | Remove-AppxPackage.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish-store.ps1
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\publish-store.ps1 -AppFolder "D:\build\LLMFit for Windows" -Out D:\store
#>
param(
    [string]$AppFolder,     # what publish.ps1 made; default llmfit-windows\publish\LLMFit for Windows
    [string]$Out,           # default llmfit-windows\publish\store (git-ignored)
    [string]$Identity       # default store-identity.json beside this script
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $AppFolder) { $AppFolder = Join-Path $root 'publish\LLMFit for Windows' }
if (-not $Out) { $Out = Join-Path $root 'publish\store' }
if (-not $Identity) { $Identity = Join-Path $PSScriptRoot 'store-identity.json' }
$description = 'See which AI models this PC can run. Community app. Not part of the llmfit project.'

function Fail([string]$m) { Write-Host "publish-store: $m" -ForegroundColor Red; exit 1 }
function Get-Sha256([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Invoke-Tool([string]$exe, [string[]]$list) {
    $text = & $exe @list
    if ($LASTEXITCODE -ne 0) { $text | Select-Object -Last 15 | Write-Host; Fail "$(Split-Path $exe -Leaf) failed ($LASTEXITCODE)." }
}

# The tools: from the build tools package the app already uses, else from an installed Windows SDK.
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$bin = @("$nuget\microsoft.windows.sdk.buildtools\*\bin\*\x64", "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64") |
    ForEach-Object { Get-Item $_ -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Parent.Name } -Descending } |
    Where-Object { (Test-Path "$($_.FullName)\makeappx.exe") -and (Test-Path "$($_.FullName)\makepri.exe") } | Select-Object -First 1
if (-not $bin) { Fail 'makeappx.exe and makepri.exe were not found. Build the app once (dotnet restore brings them), or install the Windows SDK.' }

# The names
if (-not (Test-Path -LiteralPath $Identity)) { Fail "missing $Identity" }
$id = Get-Content -LiteralPath $Identity -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($key in 'name', 'publisher', 'publisherDisplayName', 'displayName') { if (-not $id.$key) { Fail "'$key' is empty in $Identity" } }
if ($id.name -notmatch '^[A-Za-z0-9.-]{3,50}$') { Fail "name '$($id.name)' may hold 3 to 50 letters, digits, dots and hyphens only." }
if ($id.publisher -notmatch '^CN=') { Fail "publisher must start with CN=, as Partner Center shows it." }

# 1. The layout
$AppFolder = (Resolve-Path -LiteralPath $AppFolder).Path
$exe = Join-Path $AppFolder 'LlmFitWindows.exe'
if (-not (Test-Path -LiteralPath $exe)) { Fail "no LlmFitWindows.exe in $AppFolder. Run publish.ps1 first." }
$layout = Join-Path $Out 'layout'
$package = Join-Path $Out 'package.msix'
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path; $layout = Join-Path $Out 'layout'
if (Test-Path -LiteralPath $layout) {
    if (-not (Test-Path -LiteralPath (Join-Path $layout 'AppxManifest.xml'))) { Fail "$layout exists and is not a layout of this script. Delete it first." }
    Remove-Item -LiteralPath $layout -Recurse -Force
}
& robocopy.exe $AppFolder $layout /E /XD (Join-Path $AppFolder 'logs') /XF (Join-Path $AppFolder 'settings.json') /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Fail "copying $AppFolder failed." }
$engine = Get-Content -LiteralPath "$layout\engine\engine.json" -Raw | ConvertFrom-Json
if ((Get-Sha256 "$layout\engine\llmfit.exe") -ne $engine.sha256) { Fail 'engine\llmfit.exe does not match engine\engine.json.' }
if ((Get-Sha256 "$layout\engine\vcruntime140.dll") -ne $engine.runtime.sha256) { Fail 'engine\vcruntime140.dll does not match engine\engine.json.' }
foreach ($must in 'LICENSE', 'engine\LICENSE', 'THIRD-PARTY-NOTICES.txt', 'LlmFitWindows.pri') { if (-not (Test-Path -LiteralPath "$layout\$must")) { Fail "missing $must in the app folder." } }
foreach ($bad in 'ui-states', 'logs', 'settings.json') { if (Test-Path -LiteralPath "$layout\$bad") { Fail "$bad must not be in the package." } }
if (Get-ChildItem -LiteralPath $layout -Recurse -Filter *.pdb) { Fail 'pdb files must not be in the package.' }

# 2. The manifest. The fourth number of a Store version must be 0.
$v = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$version = '{0}.{1}.{2}.0' -f $v.FileMajorPart, $v.FileMinorPart, $v.FileBuildPart
$xml = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'store\AppxManifest.template.xml') -Raw -Encoding UTF8
$words = @{ name = $id.name; publisher = $id.publisher; version = $version; displayName = $id.displayName; publisherDisplayName = $id.publisherDisplayName; description = $description }
foreach ($key in $words.Keys) { $xml = $xml.Replace("{$key}", [Security.SecurityElement]::Escape($words[$key])) }
$xml = $xml -replace '(?s)<!--.*?-->\r?\n', ''
[IO.File]::WriteAllText("$layout\AppxManifest.xml", $xml, (New-Object Text.UTF8Encoding($false)))

# 3. resources.pri: the app's own resource index and the pictures, merged under the app's own resource name.
$work = Join-Path $Out 'pri'
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path "$work\in\Images" | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'store\Images\*.png') "$work\in\Images"
Copy-Item -LiteralPath "$layout\LlmFitWindows.pri" -Destination "$work\in"
Copy-Item -LiteralPath "$work\in\Images" -Destination $layout -Recurse
[IO.File]::WriteAllText("$work\config.xml", @'
<?xml version="1.0" encoding="utf-8"?>
<resources targetOsVersion="10.0.0" majorVersion="1">
  <index root="\" startIndexAt="\">
    <default>
      <qualifier name="Language" value="en-US" />
      <qualifier name="Contrast" value="standard" />
      <qualifier name="Scale" value="200" />
      <qualifier name="HomeRegion" value="001" />
      <qualifier name="TargetSize" value="256" />
      <qualifier name="LayoutDirection" value="LTR" />
      <qualifier name="DXFeatureLevel" value="DX9" />
      <qualifier name="Configuration" value="" />
      <qualifier name="AlternateForm" value="" />
      <qualifier name="Platform" value="UAP" />
    </default>
    <indexer-config type="folder" foldernameAsQualifier="true" filenameAsQualifier="true" qualifierDelimiter="." />
    <indexer-config type="PRI" />
  </index>
</resources>
'@)
Invoke-Tool "$($bin.FullName)\makepri.exe" @('new', '/pr', "$work\in", '/cf', "$work\config.xml", '/in', 'LlmFitWindows', '/of', "$layout\resources.pri", '/o')

# 4. The package, read back
if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Force }
Invoke-Tool "$($bin.FullName)\makeappx.exe" @('pack', '/d', $layout, '/p', $package, '/h', 'SHA256', '/o')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sha = [Security.Cryptography.SHA256]::Create()
$packed = @{}
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($e in $zip.Entries) {
        $s = $e.Open(); try { $packed[[Uri]::UnescapeDataString($e.FullName)] = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
    }
} finally { $zip.Dispose() }
$files = @(Get-ChildItem -LiteralPath $layout -Recurse -File)
$wrong = foreach ($f in $files) {
    $name = $f.FullName.Substring($layout.Length + 1).Replace('\', '/')
    if ($name -eq 'AppxManifest.xml') { continue } # makeappx writes it again in its own form
    $s = [IO.File]::OpenRead($f.FullName); try { $h = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
    if ($packed[$name] -ne $h) { $name }
}
if ($wrong) { Fail "the package does not hold the same files: $(@($wrong)[0..9] -join ', ')" }
$final = Join-Path $Out ('{0}_{1}_x64.msix' -f $id.name, $version)
Move-Item -LiteralPath $package -Destination $final -Force
$hash = Get-Sha256 $final
[IO.File]::WriteAllText("$final.sha256", "$hash *$(Split-Path $final -Leaf)`n")
Remove-Item -LiteralPath $work -Recurse -Force
Write-Host ("publish-store: {0} ({1:N0} bytes, {2} files, version {3})" -f $final, (Get-Item -LiteralPath $final).Length, $files.Count, $version)
Write-Host "publish-store: sha256 $hash"
if ($id.test) { Write-Host 'publish-store: TEST identity. This package cannot be uploaded; put the real values into store-identity.json first.' -ForegroundColor Yellow }
