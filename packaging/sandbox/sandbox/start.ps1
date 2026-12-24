# Opens Windows Sandbox with the internet and clipboard sharing off, and this folder read-only.
# Sandbox settings files need the full folder path, so one is made here each time.
param([string]$SettingsFile = (Join-Path $env:TEMP 'WorksThere test.wsb'), [switch]$NoLaunch, [switch]$TestEverything,
    [string]$OfficeFolder)

$ErrorActionPreference = 'Stop'
$script = 'inside.ps1'
$shared = ''
$opener = ''
if ($TestEverything) {
    # The report has to outlive the sandbox, so the sandbox may write in this one new folder.
    $script = 'test-everything.ps1'
    $opener = 'cmd.exe /c start ' # Shows what it's doing. Otherwise the sandbox hides it.
    $results = Join-Path (Split-Path $PSScriptRoot) "test-results\$(Get-Date -Format 'yyyy-MM-dd HH.mm.ss')"
    New-Item $results -ItemType Directory -Force | Out-Null
    $shared = @"
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($results))</HostFolder>
      <SandboxFolder>C:\WorksThereResults</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
"@
}
if (-not $NoLaunch) {
    if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe") -and -not (Test-Path 'Registry::HKEY_CLASSES_ROOT\.wsb')) {
        Write-Host 'Windows Sandbox is not turned on yet.'
        Write-Host '1. Press Start, type "Turn Windows features on or off" and open it.'
        Write-Host '2. Tick "Windows Sandbox", press OK and restart the PC.'
        Write-Host '3. Open this file again.'
        exit 1
    }
    # Not when the installer is with the test files already.
    if (-not (Test-Path (Join-Path (Split-Path $PSScriptRoot) 'test-photos\*.msi'))) {
        try { $OfficeFolder = & (Join-Path $PSScriptRoot 'get-libreoffice.ps1') }
        catch {
            Write-Host $_.Exception.Message
            Read-Host 'The rest can be tested without it. Press Enter to continue' | Out-Null
        }
    }
}
if ($OfficeFolder) {
    $shared += @"
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($OfficeFolder))</HostFolder>
      <SandboxFolder>C:\WorksThereOffice</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
"@
}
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
$shared
  </MappedFolders>
  <LogonCommand>
    <Command>${opener}powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\WorksThereTest\sandbox\$script</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $SettingsFile -Encoding UTF8

if ($NoLaunch) { return }

Start-Process -FilePath $SettingsFile

if ($TestEverything) {
    Write-Host 'The sandbox is starting. It installs WorksThere and tests every feature by itself.'
    Write-Host 'This takes 10 to 15 minutes. Please leave its window open, and do not click in it.'
    $report = Join-Path $results 'report.html'
    for ($i = 0; $i -lt 3600 -and -not (Test-Path $report); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Path $report)) {
        Write-Host 'No report arrived after an hour. The sandbox may have been closed too early.'
        exit 1
    }
    Start-Sleep -Seconds 2
    Write-Host "Finished. The report stays in: $results"
    Start-Process $report
}
