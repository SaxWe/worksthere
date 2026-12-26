# Makes the package for the Microsoft Store from the app that pack.ps1 -Store built.
#
# For the Store, put the name and publisher that Partner Center gives the app (under "Product identity") in
# WORKSTHERE_STORE_NAME and WORKSTHERE_STORE_PUBLISHER. That package isn't signed, because Microsoft signs it.
# Without them this makes a test package. It's signed with a one-time certificate, whose public part is put next to it.
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$Version,
    [string]$Name = $env:WORKSTHERE_STORE_NAME,
    [string]$Publisher = $env:WORKSTHERE_STORE_PUBLISHER
)

$ErrorActionPreference = 'Stop'
if ([bool]$Name -ne [bool]$Publisher) { throw 'Give both the name and the publisher from Partner Center, or neither.' }
$isTest = -not $Name
if ($isTest) {
    $Name = 'SaxWe.WorksThere.StoreTest'
    $Publisher = 'CN=WorksThere Store Test'
}
elseif (([Version]$Version).Major -eq 0) { throw "The Store doesn't take versions that start with 0, such as $Version." }

$tools = (Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object FullName | Select-Object -Last 1).DirectoryName
if (-not $tools) { throw 'The Windows SDK is needed to make the package.' }
function Invoke-Tool([string]$Tool) {
    & (Join-Path $tools $Tool) @args | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed." }
}

$library = Join-Path (Split-Path $App) 'menu-library'
dotnet publish (Join-Path $PSScriptRoot '../../src/WorksThere.Menu') -c Release -r win-x64 -o $library | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'The right-click menu library could not be built.' }
New-Item (Join-Path $App 'menu') -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $library 'WorksThere.Menu.dll') (Join-Path $App 'menu')
Copy-Item (Join-Path $PSScriptRoot 'assets') $App -Recurse

[xml]$manifest = Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
$manifest.Package.Identity.Name = $Name
$manifest.Package.Identity.Publisher = $Publisher
$manifest.Package.Identity.Version = "$Version.0"
[xml]$menu = Get-Content (Join-Path $PSScriptRoot '../menu/AppxManifest.xml') -Raw
$entry = $manifest.ImportNode($menu.Package.Applications.Application.Extensions, $true)
$entry.GetElementsByTagName('com:Class')[0].SetAttribute('Path', 'menu\WorksThere.Menu.dll')
$manifest.Package.Applications.Application.AppendChild($entry) | Out-Null
$manifest.Save((Join-Path $App 'AppxManifest.xml'))

# The index that lets Windows pick the right size of each logo.
$settings = Join-Path (Split-Path $App) 'priconfig.xml'
Invoke-Tool makepri.exe createconfig /cf $settings /dq en-us /o
Invoke-Tool makepri.exe new /pr $App /cf $settings /mn (Join-Path $App 'AppxManifest.xml') /of (Join-Path $App 'resources.pri') /o

New-Item $Target -ItemType Directory -Force | Out-Null
$package = Join-Path $Target "WorksThere-$Version-store$(if ($isTest) { '-test' }).msix"
Invoke-Tool makeappx.exe pack /o /d $App /p $package

if ($isTest) {
    $certificate = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature `
        -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddMonths(6) `
        -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}'
    try {
        Invoke-Tool signtool.exe sign /fd SHA256 /s My /sha1 $certificate.Thumbprint $package
        Export-Certificate -Cert $certificate -FilePath (Join-Path $Target 'test-certificate.cer') | Out-Null
    }
    finally {
        Remove-Item "Cert:\CurrentUser\My\$($certificate.Thumbprint)" -DeleteKey
    }
}
Write-Host "Store package ready: $package ($([Math]::Round((Get-Item $package).Length / 1MB)) MB)"
