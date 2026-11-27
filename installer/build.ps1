[CmdletBinding()]
param(
    [ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')]
    [string] $Version = '1.0.0',
    [string] $Iscc
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$project = Split-Path -Parent $PSScriptRoot
if (!$Iscc) {
    $paths = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe')
        (Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe')
    )
    $Iscc = $paths | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$Iscc) { throw 'Install Inno Setup 6 or pass -Iscc with the compiler path.' }
$output = Join-Path $project 'artifacts'
# Start with an empty payload for each build so stale runtime files cannot enter a release.
$payload = Join-Path ([IO.Path]::GetTempPath()) ('DnsSwitch-publish-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $payload | Out-Null
try {
    dotnet publish (Join-Path $project 'DnsSwitch.csproj') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $payload
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
    & $Iscc '/Qp' "/O$output" "/DAppVersion=$Version" "/DPayload=$payload" (Join-Path $PSScriptRoot 'DnsSwitch.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
} finally {
    $dir = Get-Item -LiteralPath $payload
    if ($dir.Parent.FullName.TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        $dir.Name -match '^DnsSwitch-publish-[0-9a-f-]{36}$' -and !($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
Get-Item -LiteralPath (Join-Path $output 'installer.exe')
