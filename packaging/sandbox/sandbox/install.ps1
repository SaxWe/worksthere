# Installs WorksThere the way the installer does it for everyone, in this Windows. Used by both sandbox launchers.
param([Parameter(Mandatory)][string]$Package, [switch]$Silent)

$ErrorActionPreference = 'Stop'
# Windows only shows the entry in its main right-click menu for a signed package. This makes the sandbox, and
# only the sandbox, trust the one-time certificate of this test version. A signed release won't need it.
$certificate = Join-Path $Package 'sandbox\test-certificate.cer'
foreach ($store in 'Cert:\LocalMachine\TrustedPeople', 'Cert:\CurrentUser\TrustedPeople') {
    # Without it, only the main right-click menu is missing. The rest can still be tried.
    try { Import-Certificate -FilePath $certificate -CertStoreLocation $store | Out-Null; break }
    catch { Write-Host "Could not trust the test certificate in $store`: $($_.Exception.Message)" }
}

try { Write-Host (& (Join-Path $PSScriptRoot 'allow-test-version.ps1')) }
catch { Write-Host $_.Exception.Message } # The installer says so if Windows refuses it.

# Updating is practiced with a folder. The app reads this instead of going online.
$env:WORKSTHERE_UPDATES = Join-Path $Package 'sandbox\practice-update'
[Environment]::SetEnvironmentVariable('WORKSTHERE_UPDATES', $env:WORKSTHERE_UPDATES, 'User')

# A copy, because Windows asks before it opens a downloaded program from a shared folder.
$installer = (Copy-Item (Join-Path $Package 'WorksThere * Installer.exe') $env:TEMP -PassThru).FullName
Unblock-File $installer
$options = @{ FilePath = $installer; PassThru = $true }
if ($Silent) { $options.ArgumentList = '--silent' }
try { $process = Start-Process @options }
catch {
    $state = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction SilentlyContinue).VerifiedAndReputablePolicyState
    throw "$($_.Exception.Message) (Smart App Control: $(if ($null -eq $state) { 'none' } else { $state }))"
}
if (-not $process.WaitForExit(300000)) { throw 'The installer took longer than 5 minutes.' }
if ($process.ExitCode -ne 0) { throw "The installer stopped with code $($process.ExitCode)." }
$app = Join-Path $env:LOCALAPPDATA 'WorksThere\current\WorksThere.exe'
if (-not (Test-Path $app)) { throw 'The installer finished, but the app is not there.' }
$app
