# Runs on the real PC, before the sandbox opens. Downloads the official LibreOffice installer once and keeps it for
# later test versions. Returns the folder it's in, or nothing. It is never installed on this PC.
param([switch]$Yes)

$ErrorActionPreference = 'Stop'
# To use a newer version, change both.
$version = '26.8.4'
$checksum = ''
$name = "LibreOffice_${version}_Win_x86-64.msi"
$address = "https://download.documentfoundation.org/libreoffice/stable/$version/win/x86_64/$name"
$folder = Join-Path $env:LOCALAPPDATA 'WorksThere Test Files'
$file = Join-Path $folder $name

function Test-Installer([string]$Path) {
    if ($checksum) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $checksum }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    $signature.Status -eq 'Valid' -and $signature.SignerCertificate.Subject -like '*The Document Foundation*'
}

$isHere = Test-Path -LiteralPath $file
if (-not $Yes) {
    Write-Host ''
    Write-Host 'Word and PowerPoint files need LibreOffice. It can be installed in the sandbox for you.'
    if ($isHere) { Write-Host 'It is already downloaded. Installing it in the sandbox takes a few minutes each time.' }
    else {
        Write-Host 'The first time, this downloads it from libreoffice.org (about 350 MB). It is kept for next time in:'
        Write-Host "  $folder"
    }
    Write-Host 'Without it, you can test what WorksThere does on a PC that has no office app.'
    if ((Read-Host 'Use LibreOffice in the sandbox? Press Enter for yes, or type N for no') -match '^\s*n') { return }
}

if ($isHere -and (Test-Installer $file)) { return $folder }

New-Item $folder -ItemType Directory -Force | Out-Null
$part = "$file.part"
Write-Host "Downloading $address"
# Comes with Windows 10 and 11, and shows its progress.
& "$env:SystemRoot\System32\curl.exe" --location --fail --retry 3 --output $part $address | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'LibreOffice could not be downloaded.' }
Write-Host 'Checking the download...'
if (-not (Test-Installer $part)) {
    Remove-Item -LiteralPath $part
    throw 'The download is not the official LibreOffice installer, so it was deleted.'
}
Move-Item -LiteralPath $part -Destination $file -Force
# Older ones are no longer needed.
Get-ChildItem -LiteralPath $folder -Filter 'LibreOffice_*.msi' | Where-Object Name -NE $name | Remove-Item
$folder
