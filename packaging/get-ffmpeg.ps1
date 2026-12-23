# Downloads the FFmpeg that WorksThere ships, and stops if it isn't exactly the expected file.
# To update it, change the version and copy the new checksum from https://www.gyan.dev/ffmpeg/builds/
# Returns the folder with ffmpeg.exe, LICENSE and README.txt.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$version = '9.1'
$checksum = '835b9a733445ba7a56a37a26cf7bde84e2f3ce7da2a8ec984276bb2abb1b922c'
$name = "ffmpeg-$version-essentials_build"

$cache = Join-Path (Split-Path $PSScriptRoot) 'obj/ffmpeg'
$folder = Join-Path $cache $name
$archive = Join-Path $cache "$name.7z"
New-Item $cache -ItemType Directory -Force | Out-Null

if (-not (Test-Path $archive)) {
    Invoke-WebRequest "https://github.com/GyanD/codexffmpeg/releases/download/$version/$name.7z" -OutFile $archive
}
$actual = (Get-FileHash $archive -Algorithm SHA256).Hash
if ($actual -ne $checksum) {
    Remove-Item $archive
    throw "FFmpeg's checksum is $actual, not $checksum."
}

if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
& "$env:SystemRoot\System32\tar.exe" -xf $archive -C $cache "$name/bin/ffmpeg.exe" "$name/LICENSE" "$name/README.txt"
if ($LASTEXITCODE -ne 0) { throw 'FFmpeg could not be extracted.' }
Move-Item (Join-Path $folder 'bin/ffmpeg.exe') $folder
$folder
