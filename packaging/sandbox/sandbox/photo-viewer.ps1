# Sets up the test photo viewer, and Edge for videos. Windows Sandbox has no app for opening photos, so without
# this a double-click tries to print them. Only for the sandbox: it changes how the
# current user's Windows opens photos.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Viewer, [Parameter(Mandatory)][string]$Target)

# The viewer shares the app's libraries, so it's put together from both folders.
Copy-Item $App $Target -Recurse
Copy-Item (Join-Path $Viewer '*') $Target
Get-ChildItem $Target -Recurse -File | Unblock-File

# Stops Windows from asking which app to use, where it allows that.
foreach ($hive in 'HKLM:', 'HKCU:') {
    $policy = "$hive\SOFTWARE\Policies\Microsoft\Windows\Explorer"
    New-Item $policy -Force -ErrorAction SilentlyContinue | Out-Null
    Set-ItemProperty $policy NoNewAppAlert 1 -Type DWord -ErrorAction SilentlyContinue
}

$classes = 'HKCU:\Software\Classes'
$openPhoto = "`"$(Join-Path $Target 'PhotoViewer.exe')`" `"%1`""
$edge = "`"${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe`" `"%1`""
$photos = '.heic', '.heif', '.avif', '.jpg', '.jpeg', '.png', '.webp', '.tif', '.tiff', '.bmp'
$notepad = "`"$env:SystemRoot\System32\notepad.exe`" `"%1`""
$texts = '.csv', '.md', '.txt'
foreach ($extension in $photos + $texts + '.mp4', '.mov', '.webm', '.gif', '.mp3', '.m4a', '.wav', '.flac', '.ogg', '.opus', '.pdf', '.html') {
    $command = if ($extension -in $photos) { $openPhoto } elseif ($extension -in $texts) { $notepad } else { $edge }
    # Adding "open" to the file type Windows already uses is more dependable than a new type.
    $key = [Microsoft.Win32.Registry]::ClassesRoot.OpenSubKey($extension)
    $type = if ($key) { $key.GetValue('') }
    if (-not $type) {
        $type = "WorksThereTest$extension"
        New-Item "$classes\$extension" -Value $type -Force | Out-Null
    }
    New-Item "$classes\$type\shell" -Value 'open' -Force | Out-Null
    New-Item "$classes\$type\shell\open\command" -Value $command -Force | Out-Null
}
