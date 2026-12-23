# Opens Windows Sandbox with the internet and clipboard sharing off, and this folder read-only.
# Sandbox settings files need the full folder path, so one is made here each time.
param([string]$SettingsFile = (Join-Path $env:TEMP 'WorksThere test.wsb'), [switch]$NoLaunch)

$ErrorActionPreference = 'Stop'
$folder = [Security.SecurityElement]::Escape((Split-Path $PSScriptRoot))

@"
<Configuration>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <PrinterRedirection>Disable</PrinterRedirection>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$folder</HostFolder>
      <SandboxFolder>C:\WorksThereTest</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\WorksThereTest\sandbox\inside.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $SettingsFile -Encoding UTF8

if ($NoLaunch) { return }

if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe") -and -not (Test-Path 'Registry::HKEY_CLASSES_ROOT\.wsb')) {
    Write-Host 'Windows Sandbox is not turned on yet.'
    Write-Host '1. Press Start, type "Turn Windows features on or off" and open it.'
    Write-Host '2. Tick "Windows Sandbox", press OK and restart the PC.'
    Write-Host '3. Open "Try in Windows Sandbox" again.'
    exit 1
}

Start-Process -FilePath $SettingsFile
