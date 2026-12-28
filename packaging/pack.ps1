# Builds the installer, and the Windows test package around it: sandbox launchers, samples and a practice update.
#   artifacts/release                    the installer and the files that updates need
#   artifacts/WorksThere-<version>-test  a folder ready to zip
#
# Add -Public for the version everyone downloads. It only takes updates from GitHub, so the practice update in the test
# package doesn't work with it.
#
# Add -Store for the Microsoft Store's package instead, in artifacts/store. See store/build.ps1.
#
# To sign, put the signing command in WORKSTHERE_SIGN, with {{file}} where the file's path goes, and the
# certificate's subject in WORKSTHERE_SIGN_PUBLISHER. Without them Windows warns people who open the
# installer, the right-click entry isn't in the main menu of Windows 11, and PCs with Smart App Control on refuse to
# install it at all.
[CmdletBinding()]
param([switch]$Public, [switch]$Store)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.SelectSingleNode('//Version').InnerText
# The Store doesn't take versions that start with 0. Until 1.0, its package can still be tried under that number.
if ($Store -and ([Version]$version).Major -eq 0) { $version = '1.0.0' }
$artifacts = Join-Path $root 'artifacts'
$package = Join-Path $artifacts "WorksThere-$version-test"
$app = Join-Path $artifacts 'app'
$release = Join-Path $artifacts 'release'
$sandbox = Join-Path $package 'sandbox'

foreach ($old in $app, $release, $package, (Join-Path $artifacts 'practice'), (Join-Path $artifacts 'viewer'), (Join-Path $artifacts 'store')) {
    if (Test-Path $old) { Remove-Item $old -Recurse -Force }
}
New-Item $package -ItemType Directory | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'sandbox/*') $package -Recurse
dotnet publish (Join-Path $root 'src/WorksThere.App') -c Release -r win-x64 --self-contained -o $app "-p:PublicVersion=$($Public.IsPresent)" "-p:StoreVersion=$($Store.IsPresent)" "-p:Version=$version"
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Get-ChildItem $app -Filter *.pdb | Remove-Item
if (-not $Store) { & (Join-Path $PSScriptRoot 'menu/build.ps1') -Target (Join-Path $app 'menu') -Version $version -TestCertificate (Join-Path $sandbox 'test-certificate.cer') }

# Licenses. Every library in the build gets a folder, and the script stops if one has no license.
$licenses = Join-Path $app 'licenses'
New-Item $licenses -ItemType Directory | Out-Null
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $licenses 'WorksThere - GPL 3.txt')
$packages = ((dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', '').Trim()
$libraries = (Get-Content (Join-Path $app 'WorksThere.deps.json') -Raw | ConvertFrom-Json -AsHashtable).libraries.Keys
$summary = @('Libraries included in WorksThere, with their authors and licenses.', '')

foreach ($library in $libraries | Sort-Object) {
    $id, $number = $library -split '/'
    if ($id -like 'WorksThere*') { continue }
    $id = $id -replace '^runtimepack\.', ''
    $source = Join-Path $packages "$($id.ToLowerInvariant())/$number"
    [xml]$spec = Get-Content (Get-ChildItem $source -Filter *.nuspec).FullName
    $about = $spec.package.metadata

    $target = Join-Path $licenses $id
    New-Item $target -ItemType Directory | Out-Null
    $texts = @(Get-ChildItem $source -File | Where-Object Name -Match '^(license|notice|third-?party)')
    if ($id -eq 'Magick.NET.Core') { # Its notice ships in the main Magick.NET package.
        $texts = @(Get-Item (Join-Path $packages "magick.net-q8-x64/$number/Notice.txt"))
    }
    $texts | Copy-Item -Destination $target
    # For packages that leave out their license texts.
    $added = Join-Path $PSScriptRoot "licenses/$id.zip"
    if (Test-Path $added) {
        Expand-Archive $added $target
        $texts = @(Get-ChildItem $target)
    }

    $license = $about.SelectSingleNode("*[local-name()='license']")
    $expression = if ($license.type -eq 'expression') { $license.InnerText } else { 'see its folder' }
    if (-not $texts) {
        if ($expression -ne 'MIT') { throw "$id has no license text. Add one before shipping it." }
        $copyright = if ($about.copyright) { $about.copyright } else { "Copyright (c) $($about.authors)" }
        (Get-Content (Join-Path $PSScriptRoot 'MIT.txt') -Raw).Replace('{copyright}', $copyright) |
            Set-Content (Join-Path $target 'LICENSE.txt')
    }
    $summary += "$id $number", "  By $($about.authors). License: $expression", "  $($about.projectUrl)", ''
}

# FFmpeg converts the videos. Its README lists every part in it, and where to get their source code.
$ffmpeg = & (Join-Path $PSScriptRoot 'get-ffmpeg.ps1')
Copy-Item (Join-Path $ffmpeg 'ffmpeg.exe') $app
$target = New-Item (Join-Path $licenses 'FFmpeg') -ItemType Directory
Copy-Item (Join-Path $ffmpeg 'LICENSE'), (Join-Path $ffmpeg 'README.txt') $target
$summary += 'FFmpeg, with x264, x265, libaom, libvpx, Opus and LAME', '  By the FFmpeg developers, VideoLAN, MulticoreWare, the Alliance for Open Media, the WebM project, Xiph.Org and the LAME project. Built by Gyan Doshi. License: GPL 3', '  https://ffmpeg.org', ''

# The fonts of the themes.
Copy-Item (Join-Path $PSScriptRoot 'licenses/fonts') (Join-Path $licenses 'Fonts') -Recurse
$summary += 'Fonts: Arimo, Bitter, Figtree, Fredoka, IBM Plex Mono, IBM Plex Sans, Nunito, Nunito Sans, Sora and Source Serif 4', '  By the authors named in the Fonts folder. License: SIL Open Font License 1.1', '  https://fonts.google.com', ''
$summary | Set-Content (Join-Path $licenses 'Libraries.txt')

# Limits agreed for the finished app: 150 MB to download and 400 MB installed.
$size = (Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
if ($size -gt 400) { throw "The app takes $([Math]::Round($size)) MB, which is more than 400 MB." }

if ($Store) {
    & (Join-Path $PSScriptRoot 'store/build.ps1') -App $app -Target (Join-Path $artifacts 'store') -Version $version
    return
}

function New-Release($number, $folder) {
    $options = @(
        'pack', '--packId', 'WorksThere', '--packVersion', $number, '--packDir', $app, '--mainExe', 'WorksThere.exe', '--outputDir', $folder
        '--packTitle', 'WorksThere', '--packAuthors', 'SaxWe', '--icon', (Join-Path $root 'src/WorksThere.App/Assets/icon.ico'))
    if ($env:WORKSTHERE_SIGN) { $options += '--signTemplate', $env:WORKSTHERE_SIGN }
    dotnet vpk @options | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "The installer for $number could not be made." }
}

Push-Location $root
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'The installer tool could not be downloaded.' }
    New-Release $version $release

    # The same app again under the next number, so updating can be tried without publishing anything.
    $practice = Join-Path $artifacts 'practice'
    Copy-Item $release $practice -Recurse
    $parts = [Version]$version
    $next = "$($parts.Major).$($parts.Minor).$($parts.Build + 1)"
    New-Release $next $practice
}
finally {
    Pop-Location
}
$installer = Get-Item (Join-Path $release 'WorksThere-win-Setup.exe')
if ($installer.Length / 1MB -gt 150) { throw "The installer is $([Math]::Round($installer.Length / 1MB)) MB, which is more than 150 MB." }

# Only the difference between the two versions is needed, because the installer leaves the first one on the PC.
$updates = New-Item (Join-Path $sandbox 'practice-update') -ItemType Directory
Copy-Item (Join-Path $practice "WorksThere-$next-delta.nupkg"), (Join-Path $practice 'releases.win.json') $updates
Copy-Item $installer (Join-Path $package "WorksThere $version Installer.exe")

# The test photo viewer uses the same libraries as the app, so only its own files are
# packed. The sandbox script puts them together, which keeps the app's folder as it ships.
$viewer = Join-Path $artifacts 'viewer'
dotnet publish (Join-Path $root 'tools/PhotoViewer') -c Release -r win-x64 --self-contained -o $viewer
if ($LASTEXITCODE -ne 0) { throw 'The photo viewer build failed.' }
$viewerFiles = New-Item (Join-Path $sandbox 'viewer') -ItemType Directory
foreach ($file in Get-ChildItem $viewer -File | Where-Object Extension -NE '.pdb') {
    if ($file.Name -like 'PhotoViewer.*') { Copy-Item $file.FullName $viewerFiles }
    elseif (-not (Test-Path (Join-Path $app $file.Name))) { throw "The photo viewer needs $($file.Name), which the app doesn't have." }
}
$photos = New-Item (Join-Path $package 'test-photos') -ItemType Directory
Copy-Item (Join-Path $root 'tests/WorksThere.Core.Tests/Samples/sideways.heic') (Join-Path $photos 'sample.heic')
# One made-up file in every format the app opens.
Copy-Item (Join-Path $PSScriptRoot 'samples') $photos -Recurse

Write-Host "Package ready: $package ($([Math]::Round($installer.Length / 1MB)) MB installer, $([Math]::Round($size)) MB installed)"
