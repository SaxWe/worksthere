# Runs inside the sandbox. The shared folder is read-only, and WorksThere saves next to
# the originals, so the test files are copied to the sandbox's own desktop first.
$shared = 'C:\WorksThereTest'
$photos = Join-Path ([Environment]::GetFolderPath('Desktop')) 'test-photos'
Copy-Item (Join-Path $shared 'test-photos') $photos -Recurse
Get-ChildItem $photos -Recurse -File | Unblock-File

$app = & (Join-Path $PSScriptRoot 'install.ps1') -Package $shared
& (Join-Path $PSScriptRoot 'photo-viewer.ps1') -App (Split-Path $app) -Viewer (Join-Path $shared 'sandbox\viewer') -Target 'C:\PhotoViewer'

Start-Process explorer.exe -ArgumentList "`"$photos`""
Start-Process 'C:\PhotoViewer\PhotoViewer.exe' -ArgumentList "`"$photos`""

# Last, because it takes a few minutes and everything else can be tried meanwhile.
& (Join-Path $PSScriptRoot 'install-libreoffice.ps1') -Package $shared
