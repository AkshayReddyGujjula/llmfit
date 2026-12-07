<#
.SYNOPSIS
  Starts the published app, waits for its window, closes it the normal way (WM_CLOSE) and checks it exits cleanly
  with no process left behind (the app or any llmfit child). Then does the same from a copy of the published folder
  in a path with spaces under %TEMP%\llmfit-windows-run\shell\.

.DESCRIPTION
  By default the app is started with --quiet: its window opens behind other windows without taking focus, so the
  test never pops over your work. The test checks that: the app's window never owns the foreground while it runs, and
  a second --quiet launch beside the running copy exits with code 4 without bringing anything forward. A --quiet
  launch never hands off to a copy you have open; when one runs, the test stops and says so. -Activate starts the app
  the normal way instead (no foreground checks).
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

Add-Type -Namespace LaunchTest -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
'@

# The process that owns the foreground window now (0 when none).
function Get-ForegroundPid {
    $fg = [LaunchTest.Win]::GetForegroundWindow()
    if ($fg -eq [IntPtr]::Zero) { return 0 }
    $fpid = [uint32]0
    [void][LaunchTest.Win]::GetWindowThreadProcessId($fg, [ref]$fpid)
    return [int]$fpid
}

# Waits $seconds, checking every 100 ms that none of $pids owns the foreground window. Returns the offending pid or 0.
function Watch-Foreground([int[]]$pids, [double]$seconds) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $f = Get-ForegroundPid
        if ($pids -contains $f) { return $f }
        Start-Sleep -Milliseconds 100
    } while ($sw.Elapsed.TotalSeconds -lt $seconds)
    return 0
}

function Get-ProcessesUnder([string]$dir) {
    $full = (Resolve-Path -LiteralPath $dir).Path.TrimEnd('\') + '\'
    @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($full, [StringComparison]::OrdinalIgnoreCase) })
}

function Test-Launch([string]$dir, [string]$label, [bool]$ownDataFolder, [bool]$secondQuiet = $false) {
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
        $quiet = -not $Activate
        while ($p.MainWindowHandle -eq 0 -and $sw.Elapsed.TotalSeconds -lt $WindowTimeoutSec -and -not $p.HasExited) {
            if ($quiet -and (Watch-Foreground @($p.Id) 0.2)) { Write-Host "FAIL ($label): the quiet launch took the foreground while starting."; return $false }
            $p.Refresh()
        }
        if ($p.HasExited) {
            if ($p.ExitCode -eq 4) { Write-Host "FAIL ($label): another copy of the app is running (exit code 4, the quiet launch left it alone). Close it and run this again." }
            else { Write-Host "FAIL ($label): exited before showing a window (exit code $($p.ExitCode))." }
            return $false
        }
        if ($p.MainWindowHandle -eq 0) { Write-Host "FAIL ($label): no main window after $WindowTimeoutSec s."; return $false }
        Write-Host ("{0}: window after {1:N2} s: '{2}'" -f $label, $sw.Elapsed.TotalSeconds, $p.MainWindowTitle)
        if ($p.MainWindowTitle -ne $productName) { Write-Host "FAIL ($label): the window title is '$($p.MainWindowTitle)', not '$productName'."; return $false }
        if ($secondQuiet) {
            # A second quiet launch must leave the running copy alone: exit 4, no window, nobody brought forward.
            $b = Start-Process -FilePath $exe -ArgumentList @('--quiet') -PassThru
            $stole = 0
            $bsw = [Diagnostics.Stopwatch]::StartNew()
            while (-not $b.HasExited -and $bsw.Elapsed.TotalSeconds -lt 20) {
                $stole = Watch-Foreground @($p.Id, $b.Id) 0.2
                if ($stole) { break }
            }
            if (-not $b.HasExited) { Stop-Process -Id $b.Id -Force; Write-Host "FAIL ($label): a second quiet launch did not exit within 20 s."; return $false }
            if ($stole) { Write-Host "FAIL ($label): a second quiet launch brought a window to the front (pid $stole)."; return $false }
            if ($b.ExitCode -ne 4) { Write-Host "FAIL ($label): a second quiet launch exited with $($b.ExitCode), not 4 (left the running copy alone)."; return $false }
            Write-Host "${label}: a second quiet launch left the running copy alone (exit 4, no foreground change)."
        }
        if ($quiet) {
            $stole = Watch-Foreground @($p.Id) $OpenSec
            if ($stole) { Write-Host "FAIL ($label): the quiet window took the foreground."; return $false }
            Write-Host "${label}: the quiet window never took the foreground."
        }
        else { Start-Sleep -Seconds $OpenSec }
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
            # The close went through the shutdown path, on its own dispatcher turn (not inside the Closing event).
            if (-not (Select-String -LiteralPath $log[0].FullName -Pattern 'Shutting down.' -SimpleMatch -Quiet)) { Write-Host "FAIL ($label): the log has no 'Shutting down.' (the close skipped the shutdown path)."; return $false }
            if (Select-String -LiteralPath $log[0].FullName -Pattern "Shutdown ran inside the window's Closing event." -SimpleMatch -Quiet) { Write-Host "FAIL ($label): the window was closed from inside its own Closing event."; return $false }
            Write-Host "${label}: closed through the shutdown path, after the Closing event returned."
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
    try { $ok = Test-Launch $copy 'copy in a path with spaces (real launch path)' $false (-not $Activate) }
    finally { Remove-Item -LiteralPath $copyParent -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($ok) { Write-Host 'test-launch: PASS'; exit 0 }
Write-Host 'test-launch: FAIL'
exit 1
