# Starts a copy of the TapHome Windows app with the TapHome Claude startup hook loaded.
#
# The Store app itself is never modified: its folder is copied to %LOCALAPPDATA%\TapHomeClaude\app
# (again whenever the Store app's version changes), and the copy runs with DOTNET_STARTUP_HOOKS
# pointing at the hook. Close the Store TapHome app first: the copy behaves as a second instance
# and exits silently while it runs.

$ErrorActionPreference = 'Stop'

# Warnings go to a message box too: the desktop shortcut runs this script minimized.
function Show-Warning([string]$msg) {
    Write-Warning $msg
    (New-Object -ComObject WScript.Shell).Popup($msg, 0, 'TapHome Claude', 48) | Out-Null
}
trap { Show-Warning "TapHome Claude sa nepodarilo spustiť: $_"; exit 1 }

$root    = $PSScriptRoot
$appDir  = Join-Path $env:LOCALAPPDATA 'TapHomeClaude\app'
$hookDll = Join-Path $root 'hook\bin\Release\net10.0\TapHome.Claude.Hook.dll'

$pkg = Get-AppxPackage TapHome.TapHome
if (-not $pkg) { throw 'The TapHome app (Microsoft Store) is not installed.' }
$src = Join-Path $pkg.InstallLocation 'TapHome.Client.Desktop.Avalonia'

$store = Get-Process | Where-Object { $_.Path -like '*\WindowsApps\TapHome.TapHome_*' }
if ($store) {
    Show-Warning 'Najprv zatvor TapHome appku zo Storu, inak sa TapHome Claude hneď ukončí.'
    exit 1
}
$copy = Get-Process | Where-Object { $_.Path -like "$appDir\*" }
if ($copy) {
    Show-Warning 'TapHome Claude už beží. Zatvor ho, ak ho chceš spustiť znova.'
    exit 1
}

$stamp = Join-Path $appDir '.store-version'
$have  = if (Test-Path $stamp) { Get-Content $stamp } else { '' }
$buildArgs = @()
if ($have -ne $pkg.Version) {
    Write-Host "Copying TapHome $($pkg.Version) to $appDir ..."
    if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
    New-Item -ItemType Directory -Force $appDir | Out-Null
    robocopy $src $appDir /E /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }
    Set-Content $stamp $pkg.Version
    $buildArgs = @('--no-incremental')   # Avalonia may have changed: rebuild against the new copy
}

# Always build (incremental, about a second), so a restart picks up changes to the hook.
dotnet build (Join-Path $root 'hook') -c Release -nologo -v q @buildArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Hook build failed.' }

$env:DOTNET_STARTUP_HOOKS = $hookDll
Start-Process (Join-Path $appDir 'TapHome.Client.Desktop.exe') -WorkingDirectory $appDir
Write-Host "Started. Log: $env:LOCALAPPDATA\TapHomeClaude\hook.log"
