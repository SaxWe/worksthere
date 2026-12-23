# Runs inside the sandbox. The shared folder is read-only, and WorksThere saves next to
# the originals, so everything is copied to the sandbox's own desktop first.
$shared = 'C:\WorksThereTest'
$copy = Join-Path ([Environment]::GetFolderPath('Desktop')) 'WorksThere test'
$photos = Join-Path $copy 'test-photos'
Copy-Item $shared $copy -Recurse
Get-ChildItem $copy -Recurse -File | Unblock-File

& (Join-Path $PSScriptRoot 'photo-viewer.ps1') -Package $shared -Target 'C:\PhotoViewer'

Start-Process explorer.exe -ArgumentList "`"$photos`""
Start-Process 'C:\PhotoViewer\PhotoViewer.exe' -ArgumentList "`"$photos`""
Start-Process (Join-Path $copy 'app\WorksThere.exe')
