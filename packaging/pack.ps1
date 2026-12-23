# Builds the Windows test package: the app, its licenses and the sandbox launcher.
# The result is a folder ready to zip: artifacts/WorksThere-<version>-test
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.SelectSingleNode('//Version').InnerText
$package = Join-Path $root "artifacts/WorksThere-$version-test"
$app = Join-Path $package 'app'

if (Test-Path $package) { Remove-Item $package -Recurse -Force }
dotnet publish (Join-Path $root 'src/WorksThere.App') -c Release -r win-x64 --self-contained -o $app
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Get-ChildItem $app -Filter *.pdb | Remove-Item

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
$summary | Set-Content (Join-Path $licenses 'Libraries.txt')

# Everything needed to try the app safely.
Copy-Item (Join-Path $PSScriptRoot 'sandbox/*') $package -Recurse

# The test photo viewer uses the same libraries as the app, so only its own files are
# packed. The sandbox script puts them together, which keeps the app's folder as it ships.
$viewer = Join-Path $root 'artifacts/viewer'
if (Test-Path $viewer) { Remove-Item $viewer -Recurse -Force }
dotnet publish (Join-Path $root 'tools/PhotoViewer') -c Release -r win-x64 --self-contained -o $viewer
if ($LASTEXITCODE -ne 0) { throw 'The photo viewer build failed.' }
$viewerFiles = New-Item (Join-Path $package 'sandbox/viewer') -ItemType Directory
foreach ($file in Get-ChildItem $viewer -File | Where-Object Extension -NE '.pdb') {
    if ($file.Name -like 'PhotoViewer.*') { Copy-Item $file.FullName $viewerFiles }
    elseif (-not (Test-Path (Join-Path $app $file.Name))) { throw "The photo viewer needs $($file.Name), which the app doesn't have." }
}
Remove-Item $viewer -Recurse -Force
$photos = New-Item (Join-Path $package 'test-photos') -ItemType Directory
Copy-Item (Join-Path $root 'tests/WorksThere.Core.Tests/Samples/sideways.heic') (Join-Path $photos 'sample.heic')

Write-Host "Package ready: $package"
