# Installs WorksThere, lets it use every feature by itself, updates it, uninstalls it, and makes a report.
# Runs inside the sandbox. The results folder is the only place on the real PC that it can write to.
param([string]$Package = 'C:\WorksThereTest', [string]$Results = 'C:\WorksThereResults', [switch]$NoOpen)

$ErrorActionPreference = 'Stop'
$lines = Join-Path $Results 'results.jsonl'
$log = Join-Path $env:TEMP 'WorksThere-results'
New-Item $Results, $log -ItemType Directory -Force | Out-Null
$local = Join-Path $log 'results.jsonl'
Set-Content $local $null
$script:app = $null

function Step([string]$Group, [string]$Name, [scriptblock]$Check) {
    Write-Host "$Group`: $Name"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $result = 'Passed'
    try { $note = [string](& $Check) }
    catch { $result = 'Failed'; $note = $_.Exception.Message }
    $row = [ordered]@{ Group = $Group; Name = $Name; Result = $result; Note = $note; Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 1); Picture = $null }
    Add-Content $local ($row | ConvertTo-Json -Compress) -Encoding UTF8
}

function Wait-Until([scriptblock]$Done, [int]$Seconds, [string]$Problem) {
    for ($i = 0; $i -lt $Seconds * 2; $i++) {
        if (& $Done) { return }
        Start-Sleep -Milliseconds 500
    }
    throw $Problem
}

# Word and PowerPoint files need LibreOffice. It's installed first if its .msi is with the test files.
$office = Get-ChildItem (Join-Path $Package 'test-photos') -Filter '*.msi' | Select-Object -First 1
if ($office) {
    Step 'Installing' 'LibreOffice, for Word and PowerPoint files' {
        Write-Host 'This takes a few minutes.'
        $copy = Copy-Item $office.FullName $env:TEMP -PassThru
        Unblock-File $copy.FullName
        $process = Start-Process msiexec.exe -ArgumentList "/i `"$($copy.FullName)`" /qn /norestart" -Wait -PassThru
        if ($process.ExitCode -notin 0, 3010) { throw "Its installer stopped with code $($process.ExitCode)." }
        $office.Name
    }
}

$folder = Join-Path $env:LOCALAPPDATA 'WorksThere'
Step 'Installing' 'The installer' {
    $script:app = & (Join-Path $PSScriptRoot 'install.ps1') -Package $Package -Silent
    (Get-Item (Join-Path $Package 'WorksThere * Installer.exe')).BaseName
}
Step 'Installing' 'The app is in the Start menu and on the desktop' {
    foreach ($place in 'Programs', 'Desktop') {
        if (-not (Test-Path (Join-Path ([Environment]::GetFolderPath($place)) 'WorksThere.lnk'))) { throw "There is no shortcut in $place." }
    }
}

if ($script:app) {
    $samples = Join-Path $Package 'test-photos\samples'
    $process = Start-Process $script:app -ArgumentList '--test-everything', "`"$samples`"", "`"$log`"" -PassThru
    $null = $process.Handle # Or Windows PowerShell forgets the exit code.
    # The app writes a line after every step. If none comes for five minutes, it's stuck.
    $seen = 0
    $quiet = 0
    while (-not $process.HasExited -and $quiet -lt 300) {
        Start-Sleep -Seconds 1
        $rows = @(Get-Content $local -Encoding UTF8 -ErrorAction SilentlyContinue)
        $quiet++
        if ($rows.Count -gt $seen) {
            $rows[$seen..($rows.Count - 1)] | ForEach-Object { $row = $_ | ConvertFrom-Json; Write-Host "$($row.Group): $($row.Name) - $($row.Result)" }
            $seen = $rows.Count
            $quiet = 0
        }
    }
    Step 'Updates' 'The app finished every step and closed' {
        if (-not $process.HasExited) { $process.Kill(); throw 'It stopped responding.' }
        if ($process.ExitCode -notin 0, 1) { throw "It closed with code $($process.ExitCode)." }
    }
    Step 'Updates' 'The new version is installed after closing' {
        $feed = Get-Content (Join-Path $Package 'sandbox\practice-update\releases.win.json') -Raw | ConvertFrom-Json
        $next = ($feed.Assets.Version | Sort-Object { [Version]$_ } | Select-Object -Last 1)
        $file = Join-Path $folder 'current\sq.version'
        Wait-Until { (Test-Path $file) -and (Get-Content $file -Raw) -like "*<version>$next</version>*" } 120 "Version $next was not installed."
        Wait-Until { -not (Get-Process Update -ErrorAction SilentlyContinue) } 60 'The updater did not close.'
        "Version $next"
    }
    Step 'Updates' 'The updated app opens' {
        $process = Start-Process $script:app -PassThru
        try {
            Wait-Until { $process.Refresh(); $process.HasExited -or $process.MainWindowTitle -eq 'WorksThere' } 60 'No window appeared.'
            Start-Sleep -Seconds 3
            $process.Refresh()
            if ($process.HasExited) { throw 'It closed by itself.' }
        }
        finally {
            if (-not $process.HasExited) { $null = $process.CloseMainWindow(); $null = $process.WaitForExit(20000) }
        }
    }
    Step 'Uninstalling' 'Everything is removed' {
        # With the right-click entry on, to see that it goes too.
        New-Item "$env:APPDATA\WorksThere" -ItemType Directory -Force | Out-Null
        '{"ExplorerMenu":true}' | Set-Content "$env:APPDATA\WorksThere\settings.json"
        $process = Start-Process $script:app -PassThru
        $entry = 'HKCU:\Software\Classes\SystemFileAssociations\.heic\shell\WorksThere.Open'
        Wait-Until { (Get-AppxPackage SaxWe.WorksThere.Menu) -or (Test-Path $entry) } 90 'The right-click entry was not added.'
        Start-Sleep -Seconds 5
        $null = $process.CloseMainWindow()
        $null = $process.WaitForExit(20000)

        Start-Process (Join-Path $folder 'Update.exe') -ArgumentList '--uninstall', '--silent' -Wait
        Wait-Until { -not (Test-Path (Join-Path $folder 'current')) } 60 'The app is still there.'
        if (Get-AppxPackage SaxWe.WorksThere.Menu) { throw 'The entry is still in the main right-click menu.' }
        if (Test-Path $entry) { throw 'The right-click entry is still there.' }
        if (Test-Path "$env:APPDATA\WorksThere") { throw 'The settings are still there.' }
        if (Test-Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'WorksThere.lnk')) { throw 'The shortcut is still there.' }
        'The app, its settings, its shortcuts and the right-click entry'
    }
}

& (Join-Path $PSScriptRoot 'report.ps1') -Folder $log
Copy-Item "$log\*" $Results -Recurse -Force
Write-Host "The report is ready: $Results\report.html"
if (-not $NoOpen) { Start-Process (Join-Path $log 'report.html') }
