<#
.SYNOPSIS
  Starts the published app, waits for its window, closes it the normal way (WM_CLOSE) and checks it exits cleanly
  with no process left behind (the app or any llmfit child). Then does the same from a copy of the published folder
  in a path with spaces under %TEMP%\llmfit-windows-run\shell\.

.DESCRIPTION
  By default the app is started with --quiet: its window opens behind other windows without taking focus, so the
  test never pops over your work. -Activate starts it the normal way instead.
  The run from the published folder gets its own data folder under %TEMP%\llmfit-windows-run\shell\, so nothing
  new is written into the published folder (checked). The run from the copy uses the real launch path with no data
  folder given: single-instance on, and the portable data folder beside the exe, so it checks that logs\ appears
  beside the copy's exe and that the log names the Portable data folder.
  Run it through the shared build lock from outside (it does not take the lock itself):
    & "$env:TEMP\llmfit-windows-run\tools\run-locked.ps1" -Label shell -Exe powershell -ArgList @('-NoProfile','-ExecutionPolicy','Bypass','-File','llmfit-windows\tools\test-launch.ps1')

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File llmfit-windows\tools\test-launch.ps1
#>
param(
    [string]$Folder = '',             # the published folder; default: the one tools\publish.ps1 makes
    [switch]$Activate,
    [switch]$NoSpacesCopy,
    [int]$WindowTimeoutSec = 45,
    [int]$OpenSec = 3
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$exeName = 'LlmFitWindows.exe'
$runRoot = Join-Path $env:TEMP 'llmfit-windows-run\shell'

# The product name is kept once, in publish.ps1; read it from there.
$publishScript = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'publish.ps1')
$line = $publishScript | Where-Object { $_ -match "^\`$ProductName = '(.+)'" } | Select-Object -First 1
if (-not $line) { Write-Host 'FAIL: could not read $ProductName from publish.ps1.'; exit 1 }
$null = $line -match "^\`$ProductName = '(.+)'"
$productName = $Matches[1]
if (-not $Folder) { $Folder = Join-Path $root "publish\$productName" }
if (-not (Test-Path -LiteralPath (Join-Path $Folder $exeName))) { Write-Host "FAIL: $exeName not found in $Folder. Run tools\publish.ps1 first."; exit 1 }

function Get-ProcessesUnder([string]$dir) {
    $full = (Resolve-Path -LiteralPath $dir).Path.TrimEnd('\') + '\'
    @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($full, [StringComparison]::OrdinalIgnoreCase) })
}

function Test-Launch([string]$dir, [string]$label, [bool]$ownDataFolder) {
    $exe = Join-Path $dir $exeName
    $data = Join-Path $runRoot ('launch-data-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    $hadSettings = Test-Path -LiteralPath (Join-Path $dir 'settings.json')
    $hadLogs = Test-Path -LiteralPath (Join-Path $dir 'logs')
    $before = @(Get-ProcessesUnder $dir)
    if ($before.Count -gt 0) { Write-Host "FAIL ($label): $($before.Count) process(es) already running from $dir."; return $false }
    # Start-Process does not quote arguments with spaces, so quote them here.
    $argList = @()
    if ($ownDataFolder) { $argList += @('--data-dir', "`"$data`"") }
    if (-not $Activate) { $argList += '--quiet' }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = if ($argList.Count -gt 0) { Start-Process -FilePath $exe -ArgumentList $argList -PassThru } else { Start-Process -FilePath $exe -PassThru }
    try {
        while ($p.MainWindowHandle -eq 0 -and $sw.Elapsed.TotalSeconds -lt $WindowTimeoutSec -and -not $p.HasExited) {
            Start-Sleep -Milliseconds 200
            $p.Refresh()
        }
        if ($p.HasExited) { Write-Host "FAIL ($label): exited before showing a window (exit code $($p.ExitCode))."; return $false }
        if ($p.MainWindowHandle -eq 0) { Write-Host "FAIL ($label): no main window after $WindowTimeoutSec s."; return $false }
        Write-Host ("{0}: window after {1:N2} s: '{2}'" -f $label, $sw.Elapsed.TotalSeconds, $p.MainWindowTitle)
        if ($p.MainWindowTitle -ne $productName) { Write-Host "FAIL ($label): the window title is '$($p.MainWindowTitle)', not '$productName'."; return $false }
        Start-Sleep -Seconds $OpenSec
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(20000)) { Write-Host "FAIL ($label): did not exit within 20 s of closing."; return $false }
        Write-Host "${label}: exited with code $($p.ExitCode)."
        if ($p.ExitCode -ne 0) { return $false }
        # Nothing of ours may be left: the app or any llmfit child started from this folder.
        $deadline = (Get-Date).AddSeconds(5)
        do { $left = @(Get-ProcessesUnder $dir); if ($left.Count -eq 0) { break }; Start-Sleep -Milliseconds 250 } while ((Get-Date) -lt $deadline)
        if ($left.Count -gt 0) {
            Write-Host "FAIL ($label): left running: $(($left | ForEach-Object { "$($_.Name) ($($_.ProcessId))" }) -join ', ')"
            return $false
        }
        if ($ownDataFolder) {
            if (-not $hadSettings -and (Test-Path -LiteralPath (Join-Path $dir 'settings.json'))) { Write-Host "FAIL ($label): the run wrote settings.json into the app folder."; return $false }
            if (-not $hadLogs -and (Test-Path -LiteralPath (Join-Path $dir 'logs'))) { Write-Host "FAIL ($label): the run wrote logs into the app folder."; return $false }
        }
        else {
            $log = @(Get-ChildItem -LiteralPath (Join-Path $dir 'logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue)
            if ($log.Count -eq 0) { Write-Host "FAIL ($label): no log beside the exe (the portable data folder was not used)."; return $false }
            if (-not (Select-String -LiteralPath $log[0].FullName -Pattern '(Portable)' -SimpleMatch -Quiet)) { Write-Host "FAIL ($label): the log does not name the Portable data folder."; return $false }
            Write-Host "${label}: portable data folder used (log beside the exe)."
        }
        Write-Host "${label}: no process left."
        return $true
    }
    finally {
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; Write-Host "$label`: killed the app (cleanup)." }
        foreach ($q in @(Get-ProcessesUnder $dir)) { Stop-Process -Id $q.ProcessId -Force -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
    }
}

New-Item -ItemType Directory -Force -Path $runRoot | Out-Null
$ok = Test-Launch $Folder 'published folder' $true

if ($ok -and -not $NoSpacesCopy) {
    $copyParent = Join-Path $runRoot 'run with spaces'
    $copy = Join-Path $copyParent $productName
    if (Test-Path -LiteralPath $copyParent) { Remove-Item -LiteralPath $copyParent -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $copyParent | Out-Null
    Copy-Item -LiteralPath $Folder -Destination $copy -Recurse
    try { $ok = Test-Launch $copy 'copy in a path with spaces (real launch path)' $false }
    finally { Remove-Item -LiteralPath $copyParent -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($ok) { Write-Host 'test-launch: PASS'; exit 0 }
Write-Host 'test-launch: FAIL'
exit 1
