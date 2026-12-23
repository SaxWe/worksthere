# Windows Sandbox has no app for opening photos, so a double-click tries to print them.
# This opens JPG, PNG, TIFF and BMP in Windows Photo Viewer and WebP and AVIF in Edge.
# Only for the sandbox: it changes how the current user's Windows opens photos.
$classes = 'HKCU:\Software\Classes'

function Set-Opener([string]$Name, [string]$Command, [string[]]$Extensions) {
    New-Item "$classes\$Name\shell\open\command" -Value $Command -Force | Out-Null
    foreach ($extension in $Extensions) {
        New-Item "$classes\$extension" -Value $Name -Force | Out-Null
    }
}

$viewer = Join-Path $env:ProgramFiles 'Windows Photo Viewer\PhotoViewer.dll'
$edge = Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'
$photos = '.jpg', '.jpeg', '.png', '.tif', '.tiff', '.bmp'
$webPhotos = '.webp', '.avif'

if (Test-Path $edge) {
    Set-Opener 'WorksThereTest.Edge' "`"$edge`" --no-first-run `"%1`"" $webPhotos
}
if (Test-Path $viewer) {
    # Photo Viewer expects the file name without quotes, even when it has spaces.
    Set-Opener 'WorksThereTest.Viewer' "$env:SystemRoot\System32\rundll32.exe `"$viewer`", ImageView_Fullscreen %1" $photos
}
elseif (Test-Path $edge) {
    Set-Opener 'WorksThereTest.Edge' "`"$edge`" --no-first-run `"%1`"" $photos
}
