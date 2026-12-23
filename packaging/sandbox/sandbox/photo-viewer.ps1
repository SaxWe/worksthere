# Windows Sandbox has no app set up for opening photos, so a double-click tries to print them.
# This opens JPG, PNG, TIFF and BMP in Windows Photo Viewer and WebP and AVIF in Edge.
# Only for the sandbox: it changes how the current user's Windows opens photos.
$classes = 'HKCU:\Software\Classes'

function Set-Opener([string]$Extension, [string]$Command) {
    # Adding "open" to the file type Windows already uses avoids its "choose an app" question.
    $key = [Microsoft.Win32.Registry]::ClassesRoot.OpenSubKey($Extension)
    $type = if ($key) { $key.GetValue('') }
    if (-not $type) {
        $type = "WorksThereTest$Extension"
        New-Item "$classes\$Extension" -Value $type -Force | Out-Null
    }
    New-Item "$classes\$type\shell" -Value 'open' -Force | Out-Null
    New-Item "$classes\$type\shell\open\command" -Value $Command -Force | Out-Null
}

$viewer = Join-Path $env:ProgramFiles 'Windows Photo Viewer\PhotoViewer.dll'
$edge = Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'
# Photo Viewer expects the file name without quotes, even when it has spaces.
$viewerCommand = "$env:SystemRoot\System32\rundll32.exe `"$viewer`", ImageView_Fullscreen %1"
$edgeCommand = "`"$edge`" --no-first-run `"%1`""

foreach ($extension in '.jpg', '.jpeg', '.png', '.tif', '.tiff', '.bmp') {
    if (Test-Path $viewer) { Set-Opener $extension $viewerCommand }
    elseif (Test-Path $edge) { Set-Opener $extension $edgeCommand }
}
foreach ($extension in '.webp', '.avif') {
    if (Test-Path $edge) { Set-Opener $extension $edgeCommand }
}
