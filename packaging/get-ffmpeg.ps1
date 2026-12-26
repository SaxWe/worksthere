# Downloads the FFmpeg that WorksThere ships, and stops if it isn't exactly the expected file.
# To update it, change the version and the checksum. The builds are at https://github.com/GyanD/codexffmpeg/releases
# This one is newer than 9.1, because 9.1 has flaws in how it reads H.265. Go back to a normal version once one has the
# fixes "avcodec/hevc/ps: reject layer_id_in_nuh[1] equal to 0" and "avcodec/hevc/mvs: index the motion field of the
# collocated picture with the layout of its own SPS".
# Returns the folder with ffmpeg.exe, LICENSE and README.txt.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$version = '2026-12-24-git-2e805fa820'
$checksum = 'e4032f7fa3f376b913e6736f744bfcf8064c1e70f4fd91830f6842698fb0a537'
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
