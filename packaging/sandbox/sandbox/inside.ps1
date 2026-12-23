# Runs inside the sandbox. The shared folder is read-only, and WorksThere saves next to
# the originals, so everything is copied to the sandbox's own desktop first.
& (Join-Path $PSScriptRoot 'photo-viewer.ps1')

$desktop = [Environment]::GetFolderPath('Desktop')
$copy = Join-Path $desktop 'WorksThere test'
Copy-Item 'C:\WorksThereTest' $copy -Recurse
Get-ChildItem $copy -Recurse -File | Unblock-File
Start-Process explorer.exe -ArgumentList "`"$(Join-Path $copy 'test-photos')`""
Start-Process (Join-Path $copy 'app\WorksThere.exe')
