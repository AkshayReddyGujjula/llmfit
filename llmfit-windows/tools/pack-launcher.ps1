<#
.SYNOPSIS
  Makes the one exe the user double-clicks: the launcher (src\Launcher) with a published app folder packed inside.

.DESCRIPTION
  Everything about the product (names, version, icon, texts, colours, the check of the bundled program) is read from one
  file, src\Launcher\launcher.ini. This script holds no product names, so another app can use it with its own file.
  1. Reads the config and checks the app folder: the files under pack.require must be there; the user's own files and
     debug files (pack.exclude) are left out.
  2. Builds the launcher with the product's name, version and icon, and the config inside it. No debug files, no build
     paths.
  3. Packs every file on its own (deflate) after the launcher's bytes, with a list of sizes and sha256 hashes.
  4. Reads the result back, unpacks nothing, and looks for this PC's user name and folder in the launcher's own bytes.
  5. Writes <exe> and <exe>.sha256. An exe that is already there is replaced only at the very end.
  Sign the finished exe if you have a certificate: a signature at the end does not disturb the packed app.
  Run it through the shared build lock from outside (it does not take the lock itself).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack-launcher.ps1 -AppFolder "publish\My App" -Out "publish\My App.exe"
#>
param(
    [Parameter(Mandatory = $true)][string]$AppFolder,   # the published app: a normal folder publish, not a single-file exe
    [Parameter(Mandatory = $true)][string]$Out,         # the exe to make; a folder means <folder>\<exe name of the config>
    [string]$Config = '',                               # default: src\Launcher\launcher.ini
    [string]$Version = ''                               # instead of the version in the config
)
$ErrorActionPreference = 'Stop'
$launcher = (Resolve-Path (Join-Path $PSScriptRoot '..\src\Launcher')).Path
if (-not $Config) { $Config = Join-Path $launcher 'launcher.ini' }

function Fail([string]$m) { Write-Host "pack-launcher: $m" -ForegroundColor Red; exit 1 }
function Full([string]$p) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($p) }

# ---- 1. Config and app folder ----
$Config = Full $Config
$AppFolder = (Full $AppFolder).TrimEnd('\')
if (-not (Test-Path -LiteralPath $Config)) { Fail "no config file at $Config" }
if (-not (Test-Path -LiteralPath $AppFolder -PathType Container)) { Fail "no app folder at $AppFolder" }
$lines = [IO.File]::ReadAllLines($Config)
$ini = @{}
foreach ($l in $lines) { if ($l -match '^\s*([^#=\s][^=]*?)\s*=\s*(.*?)\s*$') { $ini[$Matches[1]] = $Matches[2] } }
foreach ($k in 'key', 'name', 'version', 'exe', 'app.exe', 'local.folder', 'icon') { if (-not $ini[$k]) { Fail "the config has no '$k'" } }
if ($Version) { $ini['version'] = $Version }
if ($ini['version'] -notmatch '^\d+(\.\d+){1,3}$') { Fail "the version must look like 1.0.0, not '$($ini['version'])'" }
if ($ini['key'] -notmatch '^[A-Za-z0-9._-]+$') { Fail "the key may hold only letters, digits and . _ -" }

$base = Split-Path -Parent $Config
$icon = [IO.Path]::GetFullPath([IO.Path]::Combine($base, $ini['icon']))
$logo = if ($ini['logo']) { [IO.Path]::GetFullPath([IO.Path]::Combine($base, $ini['logo'])) } else { '' }
foreach ($f in $icon, $logo) { if ($f -and -not (Test-Path -LiteralPath $f)) { Fail "missing picture $f" } }

$Out = Full $Out
if (Test-Path -LiteralPath $Out -PathType Container) { $Out = Join-Path $Out $ini['exe'] }
if ($Out.StartsWith($AppFolder + '\', [StringComparison]::OrdinalIgnoreCase)) { Fail 'the exe must not be written into the app folder' }

$exclude = @("$($ini['pack.exclude'])".Split(';') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$files = New-Object 'System.Collections.Generic.List[string]'
$left = New-Object 'System.Collections.Generic.List[string]'
foreach ($f in [IO.Directory]::EnumerateFiles($AppFolder, '*', 'AllDirectories')) {
    $rel = $f.Substring($AppFolder.Length + 1)
    $skip = $false
    foreach ($x in $exclude) { if ($rel -like $x) { $skip = $true; break } }
    if ($skip) { $left.Add($rel) } else { $files.Add($rel) }
}
if ($left.Count) { Write-Host "pack-launcher: left out $($left.Count) file(s): $(($left | Select-Object -First 5) -join ', ')" }
foreach ($need in @($ini['app.exe']) + @("$($ini['pack.require'])".Split(';') | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
    if (-not ($files -contains $need)) { Fail "the app folder has no $need" }
}

# Fill in {json:file:field} from the app folder, so the expected version can never differ from the packed program's.
$resolved = foreach ($l in $lines) {
    if ($l -match '^\s*(#|$|icon\s*=|logo\s*=|pack\.)') { continue } # only needed here, not in the exe
    if ($l -match '^\s*version\s*=') { "version = $($ini['version'])"; continue }
    while ($l -match '\{json:([^:}]+):([^:}]+)\}') {
        $whole, $file, $field = $Matches[0], $Matches[1], $Matches[2]
        $value = ([IO.File]::ReadAllText((Join-Path $AppFolder $file)) | ConvertFrom-Json).$field
        if (-not $value) { Fail "$file has no field '$field'" }
        $l = $l.Replace($whole, [string]$value)
    }
    $l
}

# The programs the launcher asks must give the answer it waits for: a wrong line here would stop the app on every PC.
$made = @{}
foreach ($l in $resolved) { if ($l -match '^\s*(check\d+)\.(\w+)\s*=\s*(.*?)\s*$') { if (-not $made[$Matches[1]]) { $made[$Matches[1]] = @{} }; $made[$Matches[1]][$Matches[2]] = $Matches[3] } }
foreach ($c in $made.Values) {
    if (-not ($files -contains $c.file)) { Fail "the app folder has no $($c.file)" }
    $i = New-Object Diagnostics.ProcessStartInfo((Join-Path $AppFolder $c.file), $c.args)
    $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true; $i.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($i)
    $err = $p.StandardError.ReadToEndAsync(); $said = $p.StandardOutput.ReadToEnd() + ' ' + $err.Result
    $p.WaitForExit()
    if ($p.ExitCode -ne 0 -or -not " $(($said -split '\s+') -join ' ') ".Contains(" $($c.expect) ")) { Fail "$($c.file) answered '$($said.Trim())', not '$($c.expect)'" }
}

# ---- 2. Build the launcher (in a folder of its own, so no build output lands in the source) ----
$work = Join-Path ([IO.Path]::GetTempPath()) ('launcher-pack-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $work | Out-Null
$part = "$Out.part"
try {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $src = Join-Path $work 'src'
    New-Item -ItemType Directory -Force -Path $src | Out-Null
    Get-ChildItem -LiteralPath $launcher -File | Copy-Item -Destination $src
    $builtConfig = Join-Path $src 'launcher.ini'
    [IO.File]::WriteAllLines($builtConfig, [string[]]$resolved, (New-Object Text.UTF8Encoding($false)))
    Copy-Item -LiteralPath $icon -Destination (Join-Path $src 'app.ico')
    $props = @('LauncherIcon=app.ico')
    if ($logo) { Copy-Item -LiteralPath $logo -Destination (Join-Path $src 'logo.png'); $props += 'LauncherLogo=logo.png' }
    # MSBuild reads % ; , and quotes in a value as its own signs.
    function Escape([string]$v) { $v.Replace('%', '%25').Replace(';', '%3B').Replace(',', '%2C').Replace('"', '%22') }
    $numbers = @($ini['version'].Split('.')) + '0', '0', '0' | Select-Object -First 4
    $props += "Version=$($ini['version'])", "AssemblyVersion=$($numbers -join '.')", "FileVersion=$($numbers -join '.')",
        "AssemblyTitle=$(Escape $(if ($ini['description']) { $ini['description'] } else { $ini['name'] }))", "Product=$(Escape $ini['name'])", "Company=$(Escape $ini['company'])",
        "Copyright=$(Escape $ini['copyright'])"
    $built = Join-Path $work 'out'
    & dotnet build (Join-Path $src 'Launcher.csproj') -c Release -nologo -v:q -nodeReuse:false -o $built @($props | ForEach-Object { "-p:$_" })
    if ($LASTEXITCODE -ne 0) { Fail 'the launcher did not build' }
    $stub = Join-Path $built 'Launcher.exe'
    Write-Host ("pack-launcher: launcher built in {0:N1} s, {1:N0} KB" -f $sw.Elapsed.TotalSeconds, ((Get-Item -LiteralPath $stub).Length / 1KB))

    # Nothing about this PC in the launcher itself.
    $bytes = [IO.File]::ReadAllBytes($stub)
    $texts = [Text.Encoding]::GetEncoding(28591).GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
    foreach ($private in $env:USERPROFILE, $env:USERNAME, $work, 'Launcher.pdb') {
        foreach ($t in $texts) { if ($private -and $t.IndexOf($private, [StringComparison]::OrdinalIgnoreCase) -ge 0) { Fail "the launcher holds '$private'" } }
    }

    # ---- 3. Pack ----
    $sw.Restart()
    Add-Type -Path (Join-Path $launcher 'PayloadFormat.cs'), (Join-Path $launcher 'Pack\PayloadWriter.cs') -ReferencedAssemblies 'System.Core'
    $folder = Split-Path -Parent $Out
    if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
    $unpacked = [AppLauncher.PayloadWriter]::Write($stub, $AppFolder, $files.ToArray(), $part)

    # ---- 4. Read it back ----
    $s = [IO.File]::OpenRead($part)
    try {
        $at = [AppLauncher.PayloadFormat]::EndOfExe($s)
        $listLength = [long]0; $dataLength = [long]0; $total = [long]0; $count = 0
        $hash = [AppLauncher.PayloadFormat]::ReadHeader([AppLauncher.PayloadFormat]::ReadAt($s, $at, 128), [ref]$listLength, [ref]$dataLength, [ref]$total, [ref]$count)
    }
    finally { $s.Dispose() }
    if ($count -ne $files.Count) { Fail 'the packed exe does not hold all files' }

    # ---- 5. Put it in place ----
    Move-Item -LiteralPath $part -Destination $Out -Force
    $sha = (Get-FileHash -LiteralPath $Out -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$Out.sha256", "$sha *$(Split-Path -Leaf $Out)`n")
    Write-Host ("pack-launcher: packed {0} files, {1:N0} MB into {2:N1} MB in {3:N1} s" -f $count, ($unpacked / 1MB), ((Get-Item -LiteralPath $Out).Length / 1MB), $sw.Elapsed.TotalSeconds)
    Write-Host "pack-launcher: $Out"
    Write-Host "pack-launcher: version $($ini['version']), id $($hash.Substring(0, 8)), sha256 $sha"
}
finally {
    if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part -Force }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
