# Runs inside the sandbox. Installs LibreOffice if its installer is there, and returns the installer's name.
param([string]$Package = 'C:\WorksThereTest', [string]$Folder = 'C:\WorksThereOffice', [switch]$Silent)

$ErrorActionPreference = 'Stop'
$installer = Get-ChildItem $Folder, (Join-Path $Package 'test-photos') -Filter '*.msi' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $installer) { return }
$copy = Copy-Item $installer.FullName $env:TEMP -PassThru
Unblock-File $copy.FullName
$window = if ($Silent) { '/qn' } else { '/qb-' } # A small window with its progress.
$process = Start-Process msiexec.exe -ArgumentList "/i `"$($copy.FullName)`" $window /norestart" -Wait -PassThru
if ($process.ExitCode -notin 0, 3010) { throw "The LibreOffice installer stopped with code $($process.ExitCode)." }
Remove-Item $copy.FullName
$installer.Name
