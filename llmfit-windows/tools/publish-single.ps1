<#
.SYNOPSIS
  Publishes the app as one plain .NET single-file exe: llmfit-windows\publish\single\<product name>.exe (git-ignored).
.DESCRIPTION
  The simple fallback of the exe with the loading screen. It unpacks itself into %TEMP%\.net before it can show a
  window. The script checks the files it really unpacks, then starts it quietly and reads its log: the engine must
  answer, the data folder must be beside the exe, and nothing may be left running.
  Run it through the shared build lock from outside (it does not take the lock itself).
#>
param([string]$Work = (Join-Path $env:TEMP 'llmfit-windows-single'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$repo = (Resolve-Path (Join-Path $root '..')).Path
$null = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'publish.ps1') | Where-Object { $_ -match "^\`$ProductName = '(.+)'" } | Select-Object -First 1) -match "'(.+)'"
$product = $Matches[1]
function Fail([string]$m) { Write-Host "publish-single: $m" -ForegroundColor Red; exit 1 }
$run = Join-Path $Work ([Guid]::NewGuid().ToString('N').Substring(0, 8))
$extra = Join-Path $run 'extra'; $build = Join-Path $run 'build'; $try = Join-Path $run 'usb stick'; $unpack = Join-Path $run 'unpack'
foreach ($d in "$extra\engine", "$extra\licenses", $build, $try, $unpack) { New-Item -ItemType Directory -Force $d | Out-Null }

# What goes inside beside the app: the checked engine and every licence.
$manifest = Get-Content -LiteralPath (Join-Path $root 'engine\engine.json') -Raw | ConvertFrom-Json
$hash = (Get-FileHash -LiteralPath (Join-Path $root 'engine\llmfit.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
if (-not $manifest.sha256 -or $hash -ne $manifest.sha256) { Fail 'engine\llmfit.exe does not match engine\engine.json.' }
Get-ChildItem -LiteralPath (Join-Path $root 'engine') -File | Where-Object { $_.Extension -in '.exe', '.dll', '.json' } | Copy-Item -Destination "$extra\engine"
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination "$extra\engine\LICENSE"
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination "$extra\LICENSE"
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
@{ 'WindowsAppSDK-license.txt' = 'microsoft.windowsappsdk.winui\2.7.0\license.txt'; 'WindowsAppSDK-NOTICE.txt' = 'microsoft.windowsappsdk.winui\2.7.0\NOTICE.txt'
   'WebView2-LICENSE.txt' = 'microsoft.web.webview2\1.0.3719.77\LICENSE.txt'; 'WebView2-NOTICE.txt' = 'microsoft.web.webview2\1.0.3719.77\NOTICE.txt' }.GetEnumerator() |
    ForEach-Object { Copy-Item -LiteralPath (Join-Path $nuget $_.Value) -Destination "$extra\licenses\$($_.Key)" }

& dotnet publish (Join-Path $root 'src\LlmFitWindows.App\LlmFitWindows.App.csproj') -c Release -r win-x64 -p:Platform=x64 "-p:Product=$product" "-p:AssemblyTitle=$product (community app)" `
    -p:DebugType=none -p:DebugSymbols=false -p:PublishSingleFile=true "-p:LlmFitExtraFiles=$extra" -nodeReuse:false -nologo -v:q -o $build
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed.' }
$made = @(Get-ChildItem -LiteralPath $build -Recurse -File)
if ($made.Count -ne 1) { Fail "expected one file, got: $($made.Name -join ', ')" }
$exe = Join-Path $try "$product.exe"
Copy-Item -LiteralPath $made[0].FullName -Destination $exe

# Start it twice, quietly, from a folder with a space in its name. Nothing from this shell may point it elsewhere.
foreach ($v in 'LLMFIT_WINDOWS_ENGINE', 'LLMFITWINDOWS_DATA_DIR') { if (Test-Path "Env:$v") { Remove-Item "Env:$v" } }
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $unpack
try {
    foreach ($n in 1, 2) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $exe -ArgumentList '--quiet' -PassThru
        while ($p.MainWindowHandle -eq 0 -and -not $p.HasExited -and $sw.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Milliseconds 50; $p.Refresh() }
        if ($p.HasExited -or $p.MainWindowHandle -eq 0) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }; Fail "start ${n}: no window (exit $($p.ExitCode); 4 means another copy is open)." }
        Write-Host ("publish-single: start {0}: window after {1:N1} s." -f $n, $sw.Elapsed.TotalSeconds)
        Start-Sleep -Seconds 8
        [void]$p.CloseMainWindow()
        if (-not $p.WaitForExit(20000)) { Stop-Process -Id $p.Id -Force; Fail "start ${n}: did not close." }
        if ($p.ExitCode -ne 0) { Fail "start ${n}: exit code $($p.ExitCode)." }
    }
}
finally { Remove-Item Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR }
Start-Sleep -Seconds 1
$left = @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($run, [StringComparison]::OrdinalIgnoreCase) })
if ($left.Count) { $left | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; Fail "left running: $($left.Name -join ', ')" }
$log = Get-ChildItem -LiteralPath (Join-Path $try 'logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $log) { Fail 'no log beside the exe.' }
$text = Get-Content -LiteralPath $log.FullName -Raw
if ([regex]::Matches($text, 'State = Ready').Count -ne 2) { Fail "the engine did not answer in both starts. See $($log.FullName)" }
if ([regex]::Matches($text, [regex]::Escape("Data folder $try (Portable)")).Count -ne 2) { Fail "the data folder is not beside the exe. See $($log.FullName)" }

$files = @(Get-ChildItem -LiteralPath $unpack -Recurse -File)
$bad = @($files | Where-Object { $_.Extension -in '.xaml', '.md', '.pdb', '.log' -or $_.Name -eq 'settings.json' -or $_.FullName -match '\\ui-states\\' })
if ($bad.Count) { Fail "these must not be inside: $(($bad | Select-Object -First 8 -ExpandProperty Name) -join ', ')" }
$payload = @($files | Where-Object { $_.Name -eq 'llmfit.exe' })[0].Directory.Parent.FullName
foreach ($need in 'engine\llmfit.exe', 'engine\engine.json', 'engine\LICENSE', 'engine\vcruntime140.dll', 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'licenses\WebView2-LICENSE.txt',
    'licenses\WebView2-NOTICE.txt', 'licenses\WindowsAppSDK-license.txt', 'licenses\WindowsAppSDK-NOTICE.txt', 'Assets\AppIcon.ico', 'resources.pri') {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $need))) { Fail "$need is missing inside." }
}
$out = Join-Path $root 'publish\single'
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item -LiteralPath $exe -Destination $out -Force
$final = Join-Path $out "$product.exe"
Write-Host ("publish-single: OK. {0} ({1:N1} MB, {2} files inside, sha256 {3})" -f $final, ((Get-Item -LiteralPath $final).Length / 1MB), $files.Count, (Get-FileHash -LiteralPath $final).Hash.ToLowerInvariant())
Write-Host "publish-single: unpacked copy for checks: $unpack"
exit 0
