<#
.SYNOPSIS
  Tests the one-file launcher: a made exe with the real app inside, and a small stand-in app for the failure cases.

.DESCRIPTION
  Nothing shows on your screen and nothing takes the focus: windows open on a desktop of their own that is never
  switched to, or the launch is --quiet (then it is checked that no window of ours ever owns the foreground). The app is
  unpacked under -Work, never in the real %LOCALAPPDATA% (the launcher's test switch APP_LAUNCHER_TEST_LOCALAPPDATA, which
  turns no check off). Two parts, choose with -Part:
    standin  packs a small stand-in app with its own config, so this also proves that the launcher holds no product names.
             Tests every stop, damage and error message. Takes about a minute.
    real     needs -Exe (made by tools\pack-launcher.ps1) and -AppFolder (the folder it was packed from).
  Pictures of the loading window go to <Work>\shots, drawn by the window itself.
  Run it through the shared build lock from outside (it does not take the lock itself).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-launcher.ps1 -Work C:\tmp\launcher-test -Part standin
#>
param(
    [Parameter(Mandatory = $true)][string]$Work,       # a scratch folder; its "run" folder is emptied
    [ValidateSet('standin', 'real', 'gallery', 'all')][string]$Part = 'all',
    [string]$Exe = '',
    [string]$AppFolder = '',
    [string]$Only = '',                                # run only the cases whose name matches
    [switch]$Keep                                      # keep the run folder
)
$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$Work = [IO.Path]::GetFullPath($Work)
$run = Join-Path $Work 'run'
$shots = Join-Path $Work 'shots'
$utf8 = New-Object Text.UTF8Encoding($false)

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// Starts programs on a desktop that is never shown, and finds, clicks and closes their windows there.
public static class LauncherTest
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SI { public int cb; public string r; public string desktop; public string title; public int x, y, xs, ys, xc, yc, fa, fl; public short sw, r2; public IntPtr r3, i, o, e; }
    [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr process, thread; public int pid, tid; }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string n, IntPtr a, IntPtr b, int f, uint acc, IntPtr s);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr d);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr d, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, StringBuilder line, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref SI si, out PI pi);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static IntPtr desk;
    static string name;
    static readonly Dictionary<int, IntPtr> handles = new Dictionary<int, IntPtr>();

    static void Desk()
    {
        if (desk != IntPtr.Zero) return;
        name = "LauncherTest" + System.Diagnostics.Process.GetCurrentProcess().Id;
        desk = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desk == IntPtr.Zero) throw new Win32Exception();
    }

    public static int Start(string exe, string args, string dir, bool hidden)
    {
        Desk();
        var si = new SI(); si.cb = Marshal.SizeOf(si);
        if (hidden) si.desktop = "WinSta0\\" + name;
        PI pi;
        if (!CreateProcessW(null, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref si, out pi)) throw new Win32Exception();
        CloseHandle(pi.thread);
        handles[pi.pid] = pi.process;
        return pi.pid;
    }

    public static bool Wait(int pid, int ms) { return WaitForSingleObject(handles[pid], (uint)ms) == 0; }
    public static int ExitCode(int pid) { int c; GetExitCodeProcess(handles[pid], out c); return c; }
    public static void Kill(int pid) { TerminateProcess(handles[pid], 99); }

    static void OnDesk(ThreadStart work)
    {
        Desk();
        Exception error = null;
        var t = new Thread(delegate() { try { if (!SetThreadDesktop(desk)) throw new Win32Exception(); work(); } catch (Exception e) { error = e; } });
        t.Start(); t.Join();
        if (error != null) throw error;
    }

    /// Visible windows on the hidden desktop: "handle|pid|title".
    public static string[] Windows()
    {
        var found = new List<string>();
        OnDesk(delegate()
        {
            EnumDesktopWindows(desk, delegate(IntPtr h, IntPtr l)
            {
                int pid; GetWindowThreadProcessId(h, out pid);
                var s = new StringBuilder(300); GetWindowTextW(h, s, 300);
                if (IsWindowVisible(h) && s.Length > 0) found.Add(h.ToInt64() + "|" + pid + "|" + s);
                return true;
            }, IntPtr.Zero);
        });
        return found.ToArray();
    }

    public static void Close(long window) { OnDesk(delegate() { PostMessageW(new IntPtr(window), 0x10, IntPtr.Zero, IntPtr.Zero); }); }

    /// Presses the button with this text. False when there is none.
    public static bool Click(long window, string text)
    {
        var hit = false;
        OnDesk(delegate()
        {
            EnumChildWindows(new IntPtr(window), delegate(IntPtr h, IntPtr l)
            {
                var s = new StringBuilder(300); GetWindowTextW(h, s, 300);
                if (s.ToString() != text || !IsWindowVisible(h)) return true;
                PostMessageW(h, 0xF5, IntPtr.Zero, IntPtr.Zero);
                hit = true;
                return false;
            }, IntPtr.Zero);
        });
        return hit;
    }

    public static int ForegroundPid() { int pid; var h = GetForegroundWindow(); if (h == IntPtr.Zero) return 0; GetWindowThreadProcessId(h, out pid); return pid; }
}
'@

# ---- Small helpers ----

$script:results = New-Object 'System.Collections.Generic.List[object]'
$script:case = ''
function Check([string]$what, $ok, [string]$more = '') {
    $script:results.Add([pscustomobject]@{ Case = $script:case; What = $what; Ok = [bool]$ok })
    if ($ok) { Write-Host "    ok    $what" } else { Write-Host "    FAIL  $what $more" -ForegroundColor Red }
}
function Set-Hook([string]$name, $value) { [Environment]::SetEnvironmentVariable("APP_LAUNCHER_TEST_$name", $value) }
$hooks = 'LOCALAPPDATA', 'DELAY_MS', 'FREE_BYTES', 'THREADS', 'THEME', 'SHOTS', 'GALLERY', 'HOME', 'SCALE'

# One case in folders of its own: $c.Home (where the user's exe is) and $c.Local (instead of %LOCALAPPDATA%).
function Case([string]$name, [scriptblock]$body, [string]$homeName = 'exe', [string]$localName = 'local') {
    if ($Only -and $name -notmatch $Only) { return }
    $script:case = $name
    Write-Host "  $name"
    $dir = Join-Path $run ([Guid]::NewGuid().ToString('N').Substring(0, 6))
    $c = [pscustomobject]@{ Home = (Join-Path $dir $homeName); Local = (Join-Path $dir $localName); Exe = ''; Root = ''; Pids = (New-Object System.Collections.ArrayList) }
    New-Item -ItemType Directory -Force -Path $c.Home, $c.Local | Out-Null
    $c.Exe = Join-Path $c.Home (Split-Path -Leaf $script:exe)
    $c.Root = Join-Path $c.Local "$($script:ini['local.folder'])\app"
    Copy-Item -LiteralPath $script:exe -Destination $c.Exe
    foreach ($h in $hooks) { Set-Hook $h $null }
    Set-Hook 'LOCALAPPDATA' $c.Local
    $env:STANDIN = ''; $env:STANDIN_CHECK = ''
    try { & $body $c }
    catch { Check "no unexpected error" $false "$_ $($_.InvocationInfo.PositionMessage)" }
    finally {
        foreach ($p in $c.Pids) { if (-not [LauncherTest]::Wait($p, 0)) { [LauncherTest]::Kill($p) } }
        foreach ($p in Running $c) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
        foreach ($h in $hooks) { Set-Hook $h $null }
        if (-not $Keep) { Start-Sleep -Milliseconds 200; Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

function Start-It($c, [string]$arguments = '', [switch]$OnScreen, [string]$exe = '') {
    if (-not $exe) { $exe = $c.Exe }
    $p = [LauncherTest]::Start($exe, $arguments, $c.Home, (-not $OnScreen))
    [void]$c.Pids.Add($p)
    $p
}
# Programs running from the case's folders.
function Running($c) {
    $root = (Split-Path -Parent $c.Home) + '\'
    @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($root, 'OrdinalIgnoreCase') })
}
function Until([scriptblock]$what, [int]$seconds = 30) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $seconds) { $r = & $what; if ($r) { return $r }; Start-Sleep -Milliseconds 50 }
    $null
}
# The visible window of a process on the hidden desktop; of any process but $notPid when $pid_ is 0.
function Window([int]$pid_, [int]$notPid = 0) {
    foreach ($w in [LauncherTest]::Windows()) {
        $p = $w.Split('|', 3)
        if (($pid_ -and [int]$p[1] -eq $pid_) -or (-not $pid_ -and [int]$p[1] -ne $notPid -and $p[2] -eq $script:ini['name'])) { return [pscustomobject]@{ Handle = [long]$p[0]; Pid = [int]$p[1]; Title = $p[2] } }
    }
}
function Text-Of([string]$file) { if (Test-Path -LiteralPath $file) { $s = New-Object IO.StreamReader((New-Object IO.FileStream($file, 'Open', 'Read', 'ReadWrite, Delete'))); try { $s.ReadToEnd() } finally { $s.Dispose() } } else { '' } }
function Log-Of($c) { (Text-Of (Join-Path $c.Home 'logs\launcher.log')) + (Text-Of (Join-Path (Split-Path -Parent $c.Root) 'logs\launcher.log')) }
function Finished-Folder($c) { @(Get-ChildItem -LiteralPath $c.Root -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName '.launcher-ready') }) | Select-Object -First 1 }
function Leftovers($c) { @(Get-ChildItem -LiteralPath $c.Root -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '.unpack-*' }) }

# Every packed file is in the unpacked folder with the same sha256, and nothing else is.
function Same-Files([string]$from, [string]$to) {
    $sha = [Security.Cryptography.SHA256Cng]::Create()
    $hash = { param($f) $s = New-Object IO.FileStream($f, 'Open', 'Read', 'ReadWrite, Delete'); try { [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() } }
    $exclude = @($script:ini['pack.exclude'].Split(';'))
    $want = @{}
    foreach ($f in [IO.Directory]::EnumerateFiles($from, '*', 'AllDirectories')) {
        $rel = $f.Substring($from.Length + 1)
        if (-not ($exclude | Where-Object { $rel -like $_ })) { $want[$rel] = $f }
    }
    $extra = @(); $n = 0
    foreach ($f in [IO.Directory]::EnumerateFiles($to, '*', 'AllDirectories')) {
        $rel = $f.Substring($to.Length + 1)
        if ($rel -eq '.launcher-ready') { continue }
        if (-not $want.ContainsKey($rel)) { $extra += $rel; continue }
        if ((& $hash $f) -ne (& $hash $want[$rel])) { return "different: $rel" }
        $n++
    }
    if ($extra.Count) { return "extra: $($extra -join ', ')" }
    if ($n -ne $want.Count) { return "$n of $($want.Count) files" }
    ''
}
# The exe with one byte changed, or cut short. $at: 0 to 1 through the packed data.
function Change-Byte([string]$file, [double]$at) {
    $s = [IO.File]::Open($file, 'Open', 'ReadWrite')
    try { $s.Position = [long](600000 + ($s.Length - 700000) * $at); $b = $s.ReadByte(); $s.Position--; $s.WriteByte($b -bxor 0x55) } finally { $s.Dispose() }
}
function Cut([string]$file, [double]$part) { $s = [IO.File]::Open($file, 'Open', 'ReadWrite'); try { $s.SetLength([long]($s.Length * $part)) } finally { $s.Dispose() } }

# Starts, expects the given problem, and returns the window. "Details" of it are in the log.
function Expect-Problem($c, [int]$p, [string]$kind) {
    $got = Until { (Log-Of $c) -match "Problem \($kind\)" }
    Check "says: $($script:ini["error.$kind.title"])" $got (Log-Of $c)
    # A problem found at once is in the log before the window is there: wait until it is drawn, as a user does.
    $w = Until { if ((Log-Of $c) -match 'Loading window drawn') { Window $p } } 20
    Start-Sleep -Milliseconds 250
    Check 'the message is in a window' ($w -and $w.Title -eq $script:ini['name']) $w.Title
    Check 'the app was not started' ((Log-Of $c) -notmatch 'App started' -or $kind -in 'start', 'slow')
    $w
}
function Expect-App($c, [int]$launcher, [int]$seconds = 60) {
    $w = Until { Window 0 $launcher } $seconds
    Check "the app's window opens" $w (Log-Of $c)
    Check 'the launcher closes by itself' ([LauncherTest]::Wait($launcher, 15000))
    Check 'the launcher ends with code 0' ([LauncherTest]::ExitCode($launcher) -eq 0)
    Check 'it waited for the window' ((Log-Of $c) -match "The app's window is showing")
    $w
}
function Close-App($c, $w) {
    if (-not $w) { return }
    [LauncherTest]::Close($w.Handle)
    Check 'nothing is left running' (Until { (Running $c).Count -eq 0 } 25) ((Running $c | ForEach-Object Name) -join ', ')
}
function Read-Ini([string]$file) { $h = @{}; foreach ($l in [IO.File]::ReadAllLines($file)) { if ($l -match '^\s*([^#=\s][^=]*?)\s*=\s*(.*?)\s*$') { $h[$Matches[1]] = $Matches[2] } }; $h }
function Pack([string]$config, [string]$folder, [string]$out, [string]$version = '') {
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $tools 'pack-launcher.ps1'), '-AppFolder', $folder, '-Out', $out, '-Config', $config)
    if ($version) { $a += '-Version', $version }
    $o = & powershell @a
    if ($LASTEXITCODE -ne 0) { throw "pack-launcher failed: $o" }
}

if (Test-Path -LiteralPath $run) { Remove-Item -LiteralPath $run -Recurse -Force }
New-Item -ItemType Directory -Force -Path $run, $shots | Out-Null

# ---- The stand-in app: two tiny programs and some files ----
function Make-StandIn {
    $script:standin = Join-Path $run 'standin'
    $bin = Join-Path $standin 'bin'
    New-Item -ItemType Directory -Force -Path $bin, (Join-Path $standin 'data\deep') | Out-Null
    # STANDIN: "" a normal app; "crash" ends with code 3; "silent" shows no window; "handover" ends with code 0 at once;
    # "failed" says that it cannot start.
    Add-Type -OutputType WindowsApplication -OutputAssembly (Join-Path $standin 'StandIn.exe') -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
using System; using System.IO; using System.Text; using System.Threading; using System.Windows.Forms; using System.Runtime.InteropServices;
static class StandIn {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetCommandLineW();
    [STAThread] static int Main(string[] args) {
        var home = Environment.GetEnvironmentVariable("APP_LAUNCHER_HOME");
        var mode = Environment.GetEnvironmentVariable("STANDIN");
        var local = Environment.GetEnvironmentVariable("APP_LAUNCHER_TEST_LOCALAPPDATA");
        var said = "home=" + home + "\ncwd=" + Environment.CurrentDirectory + "\nline=" + Marshal.PtrToStringUni(GetCommandLineW()) + "\nargs=" + string.Join("|", args);
        // Two stand-ins may start in the same moment and write this file together.
        for (var i = 0; ; i++) { try { File.WriteAllText(Path.Combine(local, "standin.txt"), said, new UTF8Encoding(false)); break; } catch (IOException) { if (i == 20) throw; Thread.Sleep(50); } }
        if (mode == "crash") return 3;
        if (mode == "handover") return 0;
        if (mode == "failed") { EventWaitHandle f2; if (EventWaitHandle.TryOpenExisting(Environment.GetEnvironmentVariable("APP_LAUNCHER_READY") + ".Failed", out f2)) f2.Set(); Thread.Sleep(500); return 1; }
        if (Array.IndexOf(args, "--quiet") >= 0) { Thread.Sleep(300); return 7; }
        if (mode == "silent") { Thread.Sleep(4000); }
        var f = new Form { Text = "Stand-in app & more", Width = 400, Height = 300 };
        f.Shown += delegate { EventWaitHandle e; if (EventWaitHandle.TryOpenExisting(Environment.GetEnvironmentVariable("APP_LAUNCHER_READY"), out e)) e.Set(); };
        Application.Run(f);
        return 0;
    }
}
'@
    # STANDIN_CHECK: "" answers; "wrong" another version; "hang" never answers.
    Add-Type -OutputType ConsoleApplication -OutputAssembly (Join-Path $bin 'tool.exe') -TypeDefinition @'
using System; static class Tool { static int Main() { var m = Environment.GetEnvironmentVariable("STANDIN_CHECK"); if (m == "hang") System.Threading.Thread.Sleep(60000); Console.WriteLine(m == "wrong" ? "tool 2.5.10" : "tool 2.5.1"); return 0; } }
'@
    [IO.File]::WriteAllText((Join-Path $bin 'tool.json'), '{ "version": "2.5.1" }')
    [IO.File]::WriteAllText((Join-Path $standin 'settings.json'), '{ "private": true }')
    [IO.File]::WriteAllBytes((Join-Path $standin 'data\empty.txt'), (New-Object byte[] 0))
    $random = New-Object Random 5
    for ($i = 0; $i -lt 40; $i++) {
        $b = New-Object byte[] (200000 + 13000 * $i); $random.NextBytes($b)
        if ($i % 2) { [Array]::Clear($b, 0, $b.Length / 2) }   # half of them can be made smaller
        [IO.File]::WriteAllBytes((Join-Path $standin "data\deep\file $i.bin"), $b)
    }
    $config = Join-Path $run 'standin.ini'
    $own = Get-Content -LiteralPath (Join-Path $tools '..\src\Launcher\launcher.ini') -Encoding UTF8
    $icons = (Resolve-Path (Join-Path $tools '..\src\Launcher')).Path
    $set = [ordered]@{
        'key' = 'LauncherStandIn'; 'name' = 'Stand-in app & more'; 'version' = '2.5'; 'company' = 'Tests, 100%'; 'exe' = 'Stand-in app.exe'; 'app.exe' = 'StandIn.exe'
        'local.folder' = 'LauncherStandIn'; 'pack.require' = 'bin\tool.exe'; 'start.timeout' = '2'; 'check1.file' = 'bin\tool.exe'
        'check1.expect' = 'tool {json:bin\tool.json:version}'; 'check1.timeout' = '2'
    }
    $out = foreach ($l in $own) {
        if ($l -match '^\s*([^#=\s][^=]*?)\s*=\s*(.*?)\s*$') {
            $k = $Matches[1]; $v = $Matches[2]
            if ($set.Contains($k)) { $v = $set[$k] } elseif ($k -in 'icon', 'logo') { $v = Join-Path $icons $v }
            "$k = $v"
        } else { $l }
    }
    [IO.File]::WriteAllLines($config, [string[]]$out, $utf8)
    Pack $config $standin (Join-Path $run 'Stand-in app.exe')
    $script:exe = Join-Path $run 'Stand-in app.exe'
    $script:ini = Read-Ini $config
    $script:standinConfig = $config
}

# ---- Cases that both the stand-in and the real app go through ----
function Shared-Cases([string]$payload, [string]$prefix) {
    Case "$prefix first start, then second start" {
        param($c)
        Set-Hook 'SHOTS' (Join-Path $shots "$prefix")
        Set-Hook 'THEME' 'light'
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-It $c # a fresh copy of the exe, so this includes the antivirus scan before Windows starts it
        $seen = Until { Window $p } 20
        $ms = [int]$sw.ElapsedMilliseconds
        $w = Expect-App $c $p
        $log = Log-Of $c
        Check "loading window within 1 second of the double-click ($ms ms)" ($seen -and $ms -lt 1000)
        Check 'the bundled program answered' ($log -match 'answered "')
        $f = Finished-Folder $c
        Check 'one finished folder' ($f -and @(Get-ChildItem -LiteralPath $c.Root -Force).Count -eq 1)
        Check 'every file is the same as what was packed, and nothing more' (-not ($d = Same-Files $payload $f.FullName)) $d
        Close-App $c $w
        if ($prefix -eq 'real') {
            Check "the app's log is beside the user's exe" (@(Get-ChildItem -LiteralPath (Join-Path $c.Home 'logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue).Count -eq 1)
            Check 'no settings or logs in the unpack folder' (-not (Test-Path -LiteralPath (Join-Path $f.FullName 'logs')) -and -not (Test-Path -LiteralPath (Join-Path $f.FullName 'settings.json')))
            Check 'nothing of ours in the per-user folder but the app' (-not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $c.Root) 'logs')))
        }
        $before = (Log-Of $c).Length
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-It $c
        $w = Expect-App $c $p
        Write-Host ("          second start: window after {0:N2} s" -f $sw.Elapsed.TotalSeconds)
        Check 'the second start unpacks nothing' ((Log-Of $c).Substring($before) -notmatch 'Making version')
        Close-App $c $w
    }
    Case "$prefix stopped half way, then started again" {
        param($c)
        Set-Hook 'DELAY_MS' '40'
        $p = Start-It $c
        $dir = Until { $l = Leftovers $c | Where-Object PSIsContainer; if ($l -and @(Get-ChildItem -LiteralPath $l[0].FullName -Recurse -File).Count -gt 5) { $l[0] } }
        Check 'it was unpacking' $dir
        [LauncherTest]::Kill($p); [void][LauncherTest]::Wait($p, 5000)
        Check 'a half folder is left behind' ((Leftovers $c).Count -ge 1 -and -not (Finished-Folder $c))
        Set-Hook 'DELAY_MS' $null
        $p = Start-It $c
        $w = Expect-App $c $p
        Check 'the half folder is gone' ((Leftovers $c).Count -eq 0)
        $f = Finished-Folder $c
        Check 'all files are right' ($f -and -not (Same-Files $payload $f.FullName))
        Close-App $c $w
    }
    Case "$prefix a file deleted, a file with another size" {
        param($c)
        $p = Start-It $c '--quiet' -OnScreen
        Until { Finished-Folder $c } 60 | Out-Null
        Start-Sleep -Milliseconds 500
        if ($prefix -eq 'real') { Stop-Quiet $c $p } else { [void][LauncherTest]::Wait($p, 20000) }
        $f = Finished-Folder $c
        $some = @(Get-ChildItem -LiteralPath $f.FullName -Recurse -File | Where-Object { $_.Length -gt 100000 -and $_.Extension -ne '.exe' } | Select-Object -First 2)
        Remove-Item -LiteralPath $some[0].FullName -Force
        Cut $some[1].FullName 0.5
        $before = (Log-Of $c).Length
        $p = Start-It $c
        $w = Expect-App $c $p
        Check 'two files were unpacked again' ((Log-Of $c).Substring($before) -match 'Unpacking 2 of')
        Check 'all files are right' (-not ($d = Same-Files $payload $f.FullName)) $d
        Close-App $c $w
    }
}

function Stop-Quiet($c, [int]$p) {
    # A --quiet run opens on the user's screen without focus, behind other windows: close it the normal way.
    $app = Until { Running $c | Where-Object { $_.Name -eq $script:ini['app.exe'] } | Select-Object -First 1 } 60
    if (-not $app) { return $null }
    $q = Get-Process -Id $app.ProcessId
    Until { $q.Refresh(); $q.MainWindowHandle -ne 0 } 60 | Out-Null
    Start-Sleep -Milliseconds 800
    [void]$q.CloseMainWindow()
    [void][LauncherTest]::Wait($p, 25000)
}

# ---- Failure cases, with the stand-in ----
function StandIn-Cases {
    Case 'a power cut: a file with the right size and no content, seen after a restart' {
        param($c)
        $p = Start-It $c '--quiet' -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        $f = Finished-Folder $c
        $victim = Get-Item -LiteralPath (Join-Path $f.FullName 'data\deep\file 7.bin')
        [IO.File]::WriteAllBytes($victim.FullName, (New-Object byte[] $victim.Length))
        $marker = Join-Path $f.FullName '.launcher-ready'
        [IO.File]::WriteAllText($marker, ([IO.File]::ReadAllText($marker) -replace 'boot=\d+', 'boot=1000'))
        $p = Start-It $c; $w = Expect-App $c $p
        Check 'the bad file was unpacked again' ((Log-Of $c) -match 'Unpacking 1 of')
        Check 'all files are right' (-not (Same-Files $standin $f.FullName))
        Close-App $c $w
        [IO.File]::WriteAllText($marker, ([IO.File]::ReadAllText($marker) -replace 'boot=\d+', 'boot=1000'))
        $p = Start-It $c '--quiet' -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        Check 'a good copy is read once and then trusted' ([IO.File]::ReadAllText($marker) -match 'settled=yes')
    }
    Case 'stopped after the rename, before the checks' {
        param($c)
        $p = Start-It $c '--quiet' -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        $f = Finished-Folder $c
        Remove-Item -LiteralPath (Join-Path $f.FullName '.launcher-ready') -Force
        $p = Start-It $c; $w = Expect-App $c $p
        Check 'the marker is back' (Finished-Folder $c)
        Check 'nothing was unpacked again' ((Log-Of $c) -notmatch 'files again')
        Close-App $c $w
    }
    # A message at the very start, at each scaling: at 100% the window once failed to draw it.
    foreach ($scale in 100, 150, 200) {
        Case "the exe is cut short, screen at $scale%" {
            param($c)
            Cut $c.Exe 0.6
            Set-Hook 'SCALE' $scale
            Set-Hook 'SHOTS' (Join-Path $shots "problems-$scale")
            $p = Start-It $c
            $w = Expect-Problem $c $p 'damaged'
            Check 'nothing was written' (-not (Finished-Folder $c) -and (Leftovers $c).Count -eq 0)
            [LauncherTest]::Close($w.Handle)
            Check 'Close ends it' ([LauncherTest]::Wait($p, 10000))
            Check 'exit code 100' ([LauncherTest]::ExitCode($p) -eq 100)
        }
    }
    Case 'the exe has one changed byte' {
        param($c)
        foreach ($at in 0.02, 0.5, 0.97) {
            $one = Join-Path $c.Home "changed $at.exe" # a new file each time: Windows can hold a closed exe a little longer
            Copy-Item -LiteralPath $script:exe -Destination $one
            Change-Byte $one $at
            $p = Start-It $c '--quiet' -OnScreen -exe $one
            [void][LauncherTest]::Wait($p, 20000)
            Check "found at $($at * 100)%" ([LauncherTest]::ExitCode($p) -eq 100) ([LauncherTest]::ExitCode($p))
            Check 'nothing is left of it' (-not (Finished-Folder $c) -and (Leftovers $c).Count -eq 0)
        }
    }
    Case 'the exe carries a signature at its end' {
        param($c)
        # As signing does: more bytes after the packed app. Nothing may depend on the end of the file.
        $s = [IO.File]::Open($c.Exe, 'Append'); $s.Write((New-Object byte[] 9000), 0, 9000); $s.Dispose()
        $p = Start-It $c '--quiet' -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        Check 'starts as usual' ([LauncherTest]::ExitCode($p) -eq 7)
    }
    Case 'not enough disk space, then Try again' {
        param($c)
        Set-Hook 'FREE_BYTES' '3000000'
        Set-Hook 'SHOTS' (Join-Path $shots 'problems')
        $p = Start-It $c
        $w = Expect-Problem $c $p 'space'
        [void][LauncherTest]::Click($w.Handle, $script:ini['text.retry'])
        Check 'Try again looks again' (Until { ([regex]::Matches((Log-Of $c), 'Problem \(space\)')).Count -eq 2 } 10)
        [void](Until { [LauncherTest]::Click($w.Handle, $script:ini['text.close']) } 3)
        Check 'the Close button ends it with code 101' ([LauncherTest]::Wait($p, 10000) -and [LauncherTest]::ExitCode($p) -eq 101)
    }
    Case 'the folder for the app cannot be written to, then Try again after it is allowed' {
        param($c)
        $product = Split-Path -Parent $c.Root
        [IO.File]::WriteAllText($product, 'a file where the folder should be')
        Set-Hook 'SHOTS' (Join-Path $shots 'problems')
        $p = Start-It $c
        $w = Expect-Problem $c $p 'folder'
        Remove-Item -LiteralPath $product -Force
        Check 'Try again is there' ([LauncherTest]::Click($w.Handle, $script:ini['text.retry']))
        $w = Expect-App $c $p
        Close-App $c $w
    }
    Case 'the bundled program gives another answer, none, or is gone' {
        param($c)
        Set-Hook 'SHOTS' (Join-Path $shots 'problems')
        $env:STANDIN_CHECK = 'wrong'
        $p = Start-It $c
        $w = Expect-Problem $c $p 'check'
        Check 'not marked as ready' (-not (Finished-Folder $c))
        [void][LauncherTest]::Click($w.Handle, $script:ini['text.retry'])
        Check 'Try again asks the program again' (Until { ([regex]::Matches((Log-Of $c), 'Problem \(check\)')).Count -eq 2 } 10)
        Check 'and does not read the files again' ((Log-Of $c) -match 'only the checks run again')
        $env:STANDIN_CHECK = 'hang'
        $q = Start-It $c '--quiet' -OnScreen # waits for the first one, which is still open
        [LauncherTest]::Close($w.Handle)
        Check 'no answer: code 104' ([LauncherTest]::Wait($q, 30000) -and [LauncherTest]::ExitCode($q) -eq 104) ([LauncherTest]::ExitCode($q))
        Check 'the program that hung was stopped' (@(Running $c | Where-Object Name -eq 'tool.exe').Count -eq 0)
        $env:STANDIN_CHECK = ''
        $half = Get-ChildItem -LiteralPath $c.Root -Directory | Select-Object -First 1
        Remove-Item -LiteralPath (Join-Path $half.FullName 'bin\tool.exe') -Force # as an antivirus does
        $p = Start-It $c; $w = Expect-App $c $p; Close-App $c $w
    }
    Case 'the app says itself that it cannot start' {
        param($c)
        $p = Start-It $c; Close-App $c (Expect-App $c $p)
        $env:STANDIN = 'failed'
        $p = Start-It $c
        Check 'code 105 and no message of the launcher' ([LauncherTest]::Wait($p, 20000) -and [LauncherTest]::ExitCode($p) -eq 105 -and (Log-Of $c) -notmatch 'Problem')
        Check 'the next start reads every file' (-not (Finished-Folder $c))
    }
    Case 'the app ends at once, then Try again' {
        param($c)
        Set-Hook 'SHOTS' (Join-Path $shots 'problems')
        $env:STANDIN = 'crash'
        $p = Start-It $c
        $w = Expect-Problem $c $p 'start'
        [void][LauncherTest]::Click($w.Handle, $script:ini['text.retry'])
        Check 'Try again reads all files, then starts it again' (Until { ([regex]::Matches((Log-Of $c), 'Problem \(start\)')).Count -eq 2 } 15)
        Check 'that check ran' ((Log-Of $c) -match 'CheckOnce')
        [LauncherTest]::Close($w.Handle)
        Check 'exit code 105' ([LauncherTest]::Wait($p, 10000) -and [LauncherTest]::ExitCode($p) -eq 105)
    }
    Case 'the app is slow, then Keep waiting' {
        param($c)
        Set-Hook 'SHOTS' (Join-Path $shots 'problems')
        $env:STANDIN = 'silent'
        $p = Start-It $c
        $w = Expect-Problem $c $p 'slow'
        Check 'Keep waiting is there' ([LauncherTest]::Click($w.Handle, $script:ini['text.wait']))
        $w = Expect-App $c $p
        Check 'it was started only once' (([regex]::Matches((Log-Of $c), 'App started')).Count -eq 1)
        Close-App $c $w
        Set-Hook 'SHOTS' (Join-Path $shots 'standin')
        $p = Start-It $c # a slow later start shows the small window
        $w = Until { Window $p } 3
        Check 'a slow later start shows a window' $w
        Check 'the small one' ((Until { (Log-Of $c) -match '\(small\)' } 3))
        [LauncherTest]::Close($w.Handle)
        $w = Until { Window 0 $p } 10
        Check 'closing it leaves the app alone' $w
        Close-App $c $w
    }
    Case 'the app is slow, and opens while the message shows' {
        param($c)
        $env:STANDIN = 'silent'
        $p = Start-It $c
        [void](Expect-Problem $c $p 'slow')
        $w = Expect-App $c $p # nobody presses a button: the loading window goes by itself
        Check 'it was started only once' (([regex]::Matches((Log-Of $c), 'App started')).Count -eq 1)
        Close-App $c $w
    }
    Case 'the app hands over to a copy that is open' {
        param($c)
        $env:STANDIN = 'handover'
        $p = Start-It $c
        Check 'the launcher closes with code 0 and no message' ([LauncherTest]::Wait($p, 20000) -and [LauncherTest]::ExitCode($p) -eq 0 -and (Log-Of $c) -notmatch 'Problem')
    }
    Case 'the app hands over to another version that is open, then Try again' {
        param($c)
        $p = Start-It $c; $w = Expect-App $c $p          # 2.5 stays open
        $new = Join-Path $c.Home 'new.exe'
        Pack $script:standinConfig $standin $new '2.6'
        $env:STANDIN = 'handover'
        $q = Start-It $c '' -exe $new
        Check 'says that another version is open' (Until { (Log-Of $c) -match 'Problem \(older\)' })
        $m = Until { Window $q }
        Check 'the message is in a window' $m
        [LauncherTest]::Close($w.Handle)
        Until { @(Running $c | Where-Object Name -eq 'StandIn.exe').Count -eq 0 } 15 | Out-Null
        $env:STANDIN = ''
        [void][LauncherTest]::Click($m.Handle, $script:ini['text.retry'])
        Check 'Try again starts the app once more' (Until { ([regex]::Matches((Log-Of $c), 'App started')).Count -eq 3 } 10)
        [LauncherTest]::Close($m.Handle); [void][LauncherTest]::Wait($q, 10000)
    }
    Case 'a second start while the first unpacks' {
        param($c)
        Set-Hook 'DELAY_MS' '150'
        $p = Start-It $c
        $w = Until { Window $p } 5
        Check 'the first shows its window' $w
        $q = Start-It $c
        Check 'the second ends within 5 seconds' ([LauncherTest]::Wait($q, 5000))
        Check 'it showed the first window instead' ((Log-Of $c) -match 'Already being made ready')
        Check 'the second has no window' (-not (Window $q))
        Set-Hook 'DELAY_MS' $null
        $w = Expect-App $c $p
        Check 'the app was started once' (([regex]::Matches((Log-Of $c), 'App started')).Count -eq 1)
        Close-App $c $w
    }
    Case 'a double-click while a start without a window unpacks' {
        param($c)
        Set-Hook 'DELAY_MS' '600'
        $p = Start-It $c '--quiet'
        Start-Sleep -Milliseconds 300
        Set-Hook 'DELAY_MS' $null
        $q = Start-It $c # its own small window must not be taken for the other launcher's
        $w = Expect-App $c $q
        Check 'it did not stop before the app was open' ((Log-Of $c) -notmatch 'Already being made ready')
        [void][LauncherTest]::Wait($p, 20000)
        Close-App $c $w
    }
    Case 'closed by the user while it unpacks' {
        param($c)
        Set-Hook 'DELAY_MS' '150'
        $p = Start-It $c
        $w = Until { Window $p } 5
        Start-Sleep -Milliseconds 300
        [LauncherTest]::Close($w.Handle)
        Check 'it ends with code 107' ([LauncherTest]::Wait($p, 10000) -and [LauncherTest]::ExitCode($p) -eq 107)
        Check 'nothing is left behind' ((Leftovers $c).Count -eq 0 -and -not (Finished-Folder $c))
    }
    Case 'arguments, current folder and exit code go through' {
        param($c)
        $line = '--quiet "two words" a\"b c:\x\ "c:\with space\\" --empty "" *.txt'
        $p = Start-It $c $line -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        $said = [IO.File]::ReadAllText((Join-Path $c.Local 'standin.txt'))
        Check 'the arguments are exactly as typed' ($said -match ('line="[^"]+" ' + [regex]::Escape($line) + '(\n|$)')) $said
        Check 'the current folder is the same' ($said.Contains("cwd=$($c.Home)`n"))
        Check "the app's exit code comes back" ([LauncherTest]::ExitCode($p) -eq 7)
        Check "the app gets the folder of the user's exe" ($said.Contains("home=$($c.Home)`n"))
        Set-Hook 'HOME' 'E:\'
        $p = Start-It $c '--quiet' -OnScreen; [void][LauncherTest]::Wait($p, 20000)
        Check 'a drive root arrives whole' ([IO.File]::ReadAllText((Join-Path $c.Local 'standin.txt')).Contains("home=E:\`n"))
    }
    Case 'spaces, other alphabets and a long path' {
        param($c)
        $p = Start-It $c; $w = Expect-App $c $p
        $said = [IO.File]::ReadAllText((Join-Path $c.Local 'standin.txt'))
        Check "the app gets the folder of the user's exe" ($said.Contains("home=$($c.Home)`n")) $said
        Check 'the log is beside the exe' (Test-Path -LiteralPath (Join-Path $c.Home 'logs\launcher.log'))
        Close-App $c $w
    } -homeName ("My PC tools & more\" + (([string][char]0x00FC) * 60) + '\' + ('long folder name ' * 4).Trim()) -localName ("J" + [char]0x00FC + "rgen " + [char]0x0141 + [char]0x6D4B + [char]0x8BD5)
    Case 'a read-only folder beside the exe' {
        param($c)
        $acl = Get-Acl -LiteralPath $c.Home
        $me = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $deny = New-Object Security.AccessControl.FileSystemAccessRule($me, 'CreateFiles,CreateDirectories', 'ContainerInherit,ObjectInherit', 'None', 'Deny')
        $acl.AddAccessRule($deny); Set-Acl -LiteralPath $c.Home -AclObject $acl
        try {
            $p = Start-It $c; $w = Expect-App $c $p
            Check 'nothing was written beside the exe' (@(Get-ChildItem -LiteralPath $c.Home -Force).Count -eq 1)
            Check 'the log is in the per-user folder' (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $c.Root) 'logs\launcher.log'))
            Close-App $c $w
        }
        finally { $acl = Get-Acl -LiteralPath $c.Home; [void]$acl.RemoveAccessRule($deny); Set-Acl -LiteralPath $c.Home -AclObject $acl }
    }
    Case 'a new version replaces the old one, and only that' {
        param($c)
        $p = Start-It $c; $w = Expect-App $c $p          # 2.5 stays open
        $old = Finished-Folder $c
        $product = Split-Path -Parent $c.Root
        [IO.File]::WriteAllText((Join-Path $product 'settings.json'), '{}')
        New-Item -ItemType Directory -Force -Path (Join-Path $c.Root 'something else'), (Join-Path $c.Root '9.0-00000000') | Out-Null
        [IO.File]::WriteAllText((Join-Path $c.Root '9.0-00000000\.launcher-ready'), "key=LauncherStandIn`r`n")
        $new = Join-Path $c.Home 'new.exe'
        Pack $script:standinConfig $standin $new '2.6'
        $q = Start-It $c '' -exe $new
        $w2 = Until { [LauncherTest]::Windows() | ForEach-Object { $x = $_.Split('|', 3); if ([int]$x[1] -ne $w.Pid -and [int]$x[1] -ne $q -and $x[2] -eq $script:ini['name']) { [pscustomobject]@{ Handle = [long]$x[0]; Pid = [int]$x[1] } } } | Select-Object -First 1 }
        Check 'the new version opens' $w2
        [void][LauncherTest]::Wait($q, 15000)
        Check 'the old version stays while it runs' (Test-Path -LiteralPath $old.FullName)
        [LauncherTest]::Close($w.Handle); [LauncherTest]::Close($w2.Handle)
        Until { (Running $c).Count -eq 0 } 15 | Out-Null
        $q = Start-It $c '' -exe $new
        $w2 = Until { Window 0 $q } 20
        [void][LauncherTest]::Wait($q, 15000)
        Check 'the old version is removed later' (-not (Test-Path -LiteralPath $old.FullName))
        Check 'a newer version, other folders and the settings are left alone' ((Test-Path -LiteralPath (Join-Path $c.Root '9.0-00000000')) -and (Test-Path -LiteralPath (Join-Path $c.Root 'something else')) -and (Test-Path -LiteralPath (Join-Path $product 'settings.json')))
        Close-App $c $w2
    }
    Case 'a damaged copy is put right while the app is open' {
        param($c)
        $p = Start-It $c; $w = Expect-App $c $p
        $f = Finished-Folder $c
        Remove-Item -LiteralPath (Join-Path $f.FullName 'data\deep\file 3.bin') -Force
        $q = Start-It $c '--quiet' -OnScreen
        Check 'the second start works' ([LauncherTest]::Wait($q, 20000) -and [LauncherTest]::ExitCode($q) -eq 7) ([LauncherTest]::ExitCode($q))
        Check 'all files are right' (-not (Same-Files $standin $f.FullName))
        Close-App $c $w
    }
}

# ---- Cases with the real app only ----
function Real-Cases {
    Case 'real quiet start: no focus, exit code, read-only folder' {
        param($c)
        $acl = Get-Acl -LiteralPath $c.Home
        $me = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $deny = New-Object Security.AccessControl.FileSystemAccessRule($me, 'CreateFiles,CreateDirectories', 'ContainerInherit,ObjectInherit', 'None', 'Deny')
        $acl.AddAccessRule($deny); Set-Acl -LiteralPath $c.Home -AclObject $acl
        try {
            $p = Start-It $c '--quiet' -OnScreen
            $app = $null; $stole = $false; $sw = [Diagnostics.Stopwatch]::StartNew()
            while ($sw.Elapsed.TotalSeconds -lt 60) {
                if (-not $app) { $app = Running $c | Where-Object { $_.Name -eq $script:ini['app.exe'] } | Select-Object -First 1 }
                $f = [LauncherTest]::ForegroundPid()
                if ($f -eq $p -or ($app -and $f -eq $app.ProcessId)) { $stole = $true; break }
                if ($app) { $q = Get-Process -Id $app.ProcessId -ErrorAction SilentlyContinue; if ($q -and $q.MainWindowHandle -ne 0) { if (-not $seen) { $seen = $sw.Elapsed.TotalSeconds }; if ($sw.Elapsed.TotalSeconds - $seen -gt 3) { break } } }
                Start-Sleep -Milliseconds 50
            }
            Check 'the window opened' $seen
            Check 'it never took the focus' (-not $stole)
            Check 'the launcher shows no window and waits' (-not [LauncherTest]::Wait($p, 0))
            $b = Start-It $c '--quiet' -OnScreen
            Check 'a second quiet start leaves the open copy alone (code 4)' ([LauncherTest]::Wait($b, 30000) -and [LauncherTest]::ExitCode($b) -eq 4) ([LauncherTest]::ExitCode($b))
            Stop-Quiet $c $p | Out-Null
            Check 'the exit code comes back' ([LauncherTest]::ExitCode($p) -eq 0) ([LauncherTest]::ExitCode($p))
            Check 'nothing is left running' (Until { (Running $c).Count -eq 0 } 25)
            Check 'nothing was written beside the exe' (@(Get-ChildItem -LiteralPath $c.Home -Force).Count -eq 1)
            Check "the app's log is in the per-user folder" (@(Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $c.Root) 'logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue).Count -eq 1)
            Check 'no settings or logs in the unpack folder' (-not (Test-Path -LiteralPath (Join-Path (Finished-Folder $c).FullName 'logs')))
        }
        finally { $acl = Get-Acl -LiteralPath $c.Home; [void]$acl.RemoveAccessRule($deny); Set-Acl -LiteralPath $c.Home -AclObject $acl }
    } -homeName 'read only folder'
    Case 'real second start while the app is open hands over' {
        param($c)
        $p = Start-It $c; $w = Expect-App $c $p
        $q = Start-It $c
        Check 'the second launcher ends with code 0' ([LauncherTest]::Wait($q, 30000) -and [LauncherTest]::ExitCode($q) -eq 0)
        Check 'the open copy got the message' (Until { (Get-ChildItem -LiteralPath (Join-Path $c.Home 'logs') -Filter 'app-*.log' | ForEach-Object { Text-Of $_.FullName }) -match 'Second launch' } 5)
        Check 'one copy runs' (@(Running $c | Where-Object Name -eq $script:ini['app.exe']).Count -eq 1)
        Close-App $c $w
    } -homeName 'run with spaces'
    Case 'real picture tool run' {
        param($c)
        $p = Start-It $c '--snapshot about "my picture.png" --theme Dark' -OnScreen
        Check 'it ends with code 0' ([LauncherTest]::Wait($p, 90000) -and [LauncherTest]::ExitCode($p) -eq 0) ([LauncherTest]::ExitCode($p))
        Check 'the picture is in the current folder' (Test-Path -LiteralPath (Join-Path $c.Home 'my picture.png'))
        Check 'no log beside the exe' (-not (Test-Path -LiteralPath (Join-Path $c.Home 'logs')))
    }
}

$total = [Diagnostics.Stopwatch]::StartNew()
$old = @{}; foreach ($h in 'STANDIN', 'STANDIN_CHECK') { $old[$h] = [Environment]::GetEnvironmentVariable($h) }
try {
    if ($Part -in 'standin', 'all') {
        Write-Host 'stand-in app'
        Make-StandIn
        Shared-Cases $standin 'standin'
        StandIn-Cases
    }
    if ($Part -in 'real', 'all') {
        if (-not $Exe -or -not $AppFolder) { throw '-Part real needs -Exe and -AppFolder' }
        $script:exe = (Resolve-Path -LiteralPath $Exe).Path
        $AppFolder = (Resolve-Path -LiteralPath $AppFolder).Path.TrimEnd('\')
        $script:ini = Read-Ini (Join-Path $tools '..\src\Launcher\launcher.ini')
        $open = @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($ini['app.exe'])) -ErrorAction SilentlyContinue)
        if ($open.Count) { throw "$($ini['name']) is open on this PC. Close it and run this again." }
        Write-Host "real app: $script:exe"
        Shared-Cases $AppFolder 'real'
        Real-Cases
    }
    if ($Part -in 'gallery', 'all') {
        if (-not $Exe) { $Exe = $script:exe }
        Set-Hook 'GALLERY' (Join-Path $shots 'gallery')
        $p = [LauncherTest]::Start($Exe, '', $Work, $true)
        $script:case = 'gallery'
        Check 'all pictures drawn' ([LauncherTest]::Wait($p, 120000) -and [LauncherTest]::ExitCode($p) -eq 0)
    }
}
finally {
    foreach ($h in $hooks) { Set-Hook $h $null }
    foreach ($h in $old.Keys) { [Environment]::SetEnvironmentVariable($h, $old[$h]) }
    if (-not $Keep) { Remove-Item -LiteralPath $run -Recurse -Force -ErrorAction SilentlyContinue }
}
$bad = @($results | Where-Object { -not $_.Ok })
Write-Host ("test-launcher: {0} checks in {1} cases, {2} failed, {3:N0} s. Pictures: {4}" -f $results.Count, @($results | Select-Object -ExpandProperty Case -Unique).Count, $bad.Count, $total.Elapsed.TotalSeconds, $shots)
foreach ($b in $bad) { Write-Host "  FAILED: $($b.Case): $($b.What)" }
if ($bad.Count -or -not $results.Count) { exit 1 }
exit 0
