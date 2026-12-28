# Installs the test package for the Microsoft Store, uses it the way people do, and removes it again.
# For GitHub's Windows machine or a Windows Sandbox, because it tells the PC to trust the package's one-time certificate.
param([Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][string]$Samples, [Parameter(Mandatory)][string]$Results)

$ErrorActionPreference = 'Stop'
$name = 'SaxWe.WorksThere'
Import-Certificate (Join-Path $Folder 'test-certificate.cer') -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
Add-AppxPackage (Get-Item (Join-Path $Folder '*-store-test.msix')).FullName
$package = Get-AppxPackage $name
$start = "shell:AppsFolder\$($package.PackageFamilyName)!WorksThere"
$data = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)"
Write-Host "Installed $($package.PackageFullName), family $($package.PackageFamilyName)"

function Wait-App([scriptblock]$Done, [string]$Problem) {
    for ($i = 0; $i -lt 120; $i++) {
        Start-Sleep -Milliseconds 500
        $app = @(Get-Process WorksThere -ErrorAction SilentlyContinue)
        if ($app.Count -eq 1 -and $app[0].MainWindowHandle -ne 0 -and (& $Done $app[0])) { return $app[0] }
    }
    throw $Problem
}
function Close-App($App) {
    $null = $App.CloseMainWindow()
    if (-not $App.WaitForExit(20000)) { $App.Kill(); throw 'The app did not close.' }
}

# The right-click entry is there right after installing, before the app was ever opened.
$photo = Join-Path $env:TEMP 'right click store.heic'
Copy-Item (Get-ChildItem $Samples -Recurse -Filter *.heic)[0].FullName $photo
$check = Join-Path $PSScriptRoot '..\check-main-menu.ps1'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$button = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Convert 1 File'
& $check -File $photo
$app = Wait-App { param($a) [Windows.Automation.AutomationElement]::FromHandle($a.MainWindowHandle).FindFirst('Descendants', $button) } 'The file did not arrive in the app.'
Close-App $app

# It opens, and keeps its settings where Windows removes them with the app.
Start-Process $start
$app = Wait-App { param($a) $a.MainWindowTitle -eq 'WorksThere' } 'No window appeared.'
if ($app.Path -notlike "$($package.InstallLocation)\*") { throw "Another copy opened: $($app.Path)" }
Close-App $app

# This file is what the switch in Settings leaves when it's turned off.
$off = Join-Path $data 'LocalState\right-click-menu-off.txt'
Set-Content $off $null
$message = ''
try { & $check -File $photo } catch { $message = $_.Exception.Message }
if ($message -notlike '*hidden or off: 2*') { throw "The entry should be hidden when it's off. $message" }
Start-Process $start
$app = Wait-App { -not (Test-Path $off) } 'The entry was not turned on again.'
Close-App $app

# Every feature, by itself.
New-Item $Results -ItemType Directory -Force | Out-Null
$lines = Join-Path $Results 'results.jsonl'
Set-Content $lines $null
Start-Process $start -ArgumentList "--test-everything `"$Samples`" `"$Results`""
$seen = 0
$quiet = 0
Start-Sleep -Seconds 5
while ((Get-Process WorksThere -ErrorAction SilentlyContinue) -and $quiet -lt 300) {
    Start-Sleep -Seconds 1
    $quiet++
    $rows = @(Get-Content $lines -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json })
    if ($rows.Count -gt $seen) {
        $rows[$seen..($rows.Count - 1)] | ForEach-Object { Write-Host "$($_.Group): $($_.Name) - $($_.Result) $(if ($_.Result -ne 'Passed') { $_.Note })" }
        $seen = $rows.Count
        $quiet = 0
    }
}
if ($quiet -ge 300) { throw 'The feature test stopped responding.' }
$rows = @(Get-Content $lines -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json })
if ($rows | Where-Object Result -EQ 'Failed') { throw 'Some features failed.' }
if ($rows.Count -lt 90) { throw "Only $($rows.Count) steps ran." }
# The last step. Without it, the app crashed on the way.
if (-not ($rows | Where-Object Group -EQ 'Updates')) { throw "The app closed after the step: $($rows[-1].Name)" }

# Nothing stays behind.
Set-Content $off $null
Remove-AppxPackage $package.PackageFullName
if (Get-AppxPackage $name) { throw 'The app is still there.' }
if (Test-Path "$env:APPDATA\WorksThere") { throw 'Settings were left behind.' }
if (Test-Path $off) { throw 'The app data is still there.' }
Write-Host 'The Store package installs, works and uninstalls.'
