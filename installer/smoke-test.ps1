# Run on a disposable Windows runner. This exercises the real per-user installer.
param([Parameter(Mandatory)][string] $Installer)
$ErrorActionPreference = 'Stop'
$base = Join-Path $env:LOCALAPPDATA 'Programs/DnsSwitch'
$exe = Join-Path $base 'DnsSwitch.exe'
$settings = Join-Path $env:LOCALAPPDATA 'DnsSwitch/settings.json'
$runKey = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Run'
$uninstallKey = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/LittleSurvival.DnsSwitch_is1'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'DNS Switch.lnk'
function Get-Startup {
    [Microsoft.Win32.Registry]::GetValue('HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run', 'DNS Switch', $null)
}
if ((Test-Path $base) -or (Test-Path $settings) -or (Test-Path $link) -or (Test-Path $uninstallKey) -or (Get-Startup)) {
    throw 'Smoke testing requires a profile without an existing DNS Switch installation.'
}
function Invoke-Setup([string]$Path) {
    $log = Join-Path $env:TEMP ('DnsSwitch-' + [guid]::NewGuid() + '.log')
    $process = Start-Process -FilePath $Path -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$log`"" -PassThru -WindowStyle Hidden
    if (!$process.WaitForExit(180000) -or $process.ExitCode -ne 0) { throw "Installer failed: $Path ($($process.ExitCode))" }
    Get-Content -LiteralPath $log -Tail 15
}
function Stop-TestTray {
    for ($i=0; $i -lt 60; $i++) {
        $tray = Get-Process DnsSwitch -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
        if ($tray -and (Test-Path $settings)) { break }
        Start-Sleep -Milliseconds 500
    }
    if (!$tray -or !(Test-Path $settings) -or $tray.MainWindowHandle -ne 0) { throw 'Background startup failed.' }
    $tray | Stop-Process -Force
    $tray.WaitForExit()
}
Invoke-Setup $Installer
Stop-TestTray
foreach ($path in @($exe, $link, $uninstallKey)) { if (!(Test-Path $path)) { throw "Missing $path" } }
$expectedStartup = '"' + $exe + '" --background'
if ((Get-Startup) -ne $expectedStartup) { throw 'Incorrect startup entry.' }
$state = Get-Content -Raw -Encoding utf8 -LiteralPath $settings | ConvertFrom-Json
if ($state.Owned.Count -ne 0 -or $state.Profile.V4.Preferred.Address -ne '8.8.8.8' -or $state.Profile.V4.Alternate.Address -ne '8.8.4.4') {
    throw 'Incorrect initial DNS state.'
}
$state.Profile.V4.Alternate.Address = '1.1.1.1'
$state | ConvertTo-Json -Depth 16 | Set-Content -Encoding utf8 -LiteralPath $settings
$savedHash = (Get-FileHash $settings).Hash
Remove-ItemProperty -LiteralPath $runKey -Name 'DNS Switch'
Invoke-Setup $Installer
Stop-TestTray
if ((Get-FileHash $settings).Hash -ne $savedHash -or (Get-Startup)) { throw 'Upgrade changed user preferences.' }
Set-ItemProperty -LiteralPath $runKey -Name 'DNS Switch' -Value $expectedStartup
Invoke-Setup (Join-Path $base 'unins000.exe')
foreach ($path in @($exe,$link,$uninstallKey)) { if (Test-Path $path) { throw "Uninstall left $path" } }
if (Get-Startup) { throw "Uninstall left a startup command: $(Get-Startup)" }
if ((Get-FileHash $settings).Hash -ne $savedHash) { throw 'Uninstall changed user preferences.' }
Write-Host 'Install, background launch, upgrade, and uninstall passed.'
