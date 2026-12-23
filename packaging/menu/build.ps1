# Makes the small signed package behind "Open in WorksThere" in the main right-click menu of Windows 11.
# Windows only accepts it from a certificate the PC trusts. Without a real certificate this makes one, uses it once
# and throws its key away. Only the sandbox is told to trust that one, so everywhere else the entry
# stays under "Show more options".
param(
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$TestCertificate, # Where the public part of the one-time certificate goes.
    [string]$SignCommand = $env:WORKSTHERE_SIGN,        # As for the installer. {{file}} stands for the file.
    [string]$Publisher = $env:WORKSTHERE_SIGN_PUBLISHER # The subject of the real certificate, such as "CN=Name".
)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$tools = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object FullName | Select-Object -Last 1
if (-not $tools) { throw 'The Windows SDK is needed to make the right-click menu package.' }

New-Item $Target -ItemType Directory -Force | Out-Null
$library = Join-Path $root 'artifacts/menu-library'
dotnet publish (Join-Path $root 'src/WorksThere.Menu') -c Release -r win-x64 -o $library
if ($LASTEXITCODE -ne 0) { throw 'The right-click menu library could not be built.' }
Copy-Item (Join-Path $library 'WorksThere.Menu.dll') $Target

$isTest = -not $SignCommand
if ($isTest) { $Publisher = 'CN=WorksThere Sandbox Test' }
$parts = Join-Path $root 'artifacts/menu-package'
New-Item $parts -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $PSScriptRoot '*.png') $parts
[xml]$manifest = Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
$manifest.Package.Identity.Version = "$Version.0"
$manifest.Package.Identity.Publisher = $Publisher
$manifest.Save((Join-Path $parts 'AppxManifest.xml'))

$package = Join-Path $Target 'WorksThere.Menu.msix'
& $tools.FullName pack /o /nv /d $parts /p $package | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'The right-click menu package could not be made.' }

if ($isTest) {
    $certificate = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature `
        -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddMonths(6) `
        -TextExtension '2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}'
    try {
        & (Join-Path $tools.DirectoryName 'signtool.exe') sign /fd SHA256 /s My /sha1 $certificate.Thumbprint $package | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'The right-click menu package could not be signed.' }
        Export-Certificate -Cert $certificate -FilePath $TestCertificate | Out-Null
    }
    finally {
        Remove-Item "Cert:\CurrentUser\My\$($certificate.Thumbprint)" -DeleteKey
    }
}
else {
    Invoke-Expression $SignCommand.Replace('{{file}}', "`"$package`"")
    if ($LASTEXITCODE -ne 0) { throw 'The right-click menu package could not be signed.' }
}
