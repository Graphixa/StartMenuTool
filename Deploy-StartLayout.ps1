# REQUIRES MODIFICATION BEFORE YOU RUN THIS.
# This is a demo RMM script, not a finished payload. Paste YOUR layout JSON below,
# set the switches, then run as Administrator or SYSTEM.
#
# This script only uses the JSON push method. It does not deploy a start2.bin you
# copied by hand. Capture JSON on a reference PC:
#   1. Sign in as the user whose Start menu is the gold image. Pin / arrange apps.
#   2. Run:  StartMenuTool.exe export --json
#   3. Open layout.json and paste the whole object into $JsonPayload below.
# Use the INNER start2.bin JSON (ids like "W~MSEdge" / "P~AppId").
# Export-StartLayout / Intune ConfigureStartPins JSON will be rejected.
#
# The exe is pulled from the latest GitHub Release unless it is already in $WorkDir.
# One-shot: deploy then delete the exe. --enforce: leave exe + files in $WorkDir
# (the logon task runs that exe). Do not use a temp folder with $Enforce = $true.

$ErrorActionPreference = 'Stop'

# --- customize --------------------------------------------------------------

$WorkDir         = 'C:\StartMenuTool'
$DownloadLatest  = $true
$ForceDownload   = $false   # $true = always re-fetch latest, even if exe is cached
$NoDefault       = $false   # $true = skip Default profile (new accounts don't get the deployed start layout)
$Enforce         = $false   # $true = recopy layout at every logon
$RemoveExe       = $true    # ignored when $Enforce is $true
$Repo            = 'Graphixa/StartMenuTool'

# Paste the full object from a reference PC's `export --json` (layout.json).
$JsonPayload = @'
{
  "pinnedList": [
  ]
}
'@

# --- end customize ----------------------------------------------------------

if (-not ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script as Administrator or SYSTEM.'
}

$layout = $JsonPayload | ConvertFrom-Json
if (-not $layout.pinnedList -or @($layout.pinnedList).Count -eq 0) {
    throw 'Replace $JsonPayload with layout JSON from a reference PC (StartMenuTool.exe export --json).'
}

New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$exe  = Join-Path $WorkDir 'StartMenuTool.exe'
$json = Join-Path $WorkDir 'layout.json'

if ($ForceDownload -or ($DownloadLatest -and -not (Test-Path -LiteralPath $exe))) {
    $headers = @{ 'User-Agent' = 'StartMenuTool-RMM' }
    $release = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$Repo/releases/latest"
    $asset = @($release.assets) | Where-Object { $_.name -like 'StartMenuTool-*.exe' } | Select-Object -First 1
    if (-not $asset) { throw "No StartMenuTool-*.exe asset on $Repo latest release." }
    Invoke-WebRequest -Headers $headers -Uri $asset.browser_download_url -OutFile $exe
}

if (-not (Test-Path -LiteralPath $exe)) {
    throw "StartMenuTool.exe not found at $exe. Set `$DownloadLatest = `$true or copy the exe there."
}

Set-Content -LiteralPath $json -Value $JsonPayload -Encoding utf8

$deployArgs = @('deploy', $json)
if ($NoDefault) { $deployArgs += '--no-default' }
if ($Enforce)   { $deployArgs += '--enforce' }

$p = Start-Process -FilePath $exe -ArgumentList $deployArgs -Wait -PassThru -NoNewWindow
if ($p.ExitCode -ne 0) {
    throw "StartMenuTool deploy failed (exit $($p.ExitCode))."
}

if ($RemoveExe -and -not $Enforce) {
    Remove-Item -LiteralPath $exe -Force
}
