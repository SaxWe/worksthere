# Turns off Smart App Control inside the sandbox. It's part of Windows 11 and refuses programs that aren't signed and
# that Microsoft doesn't know, like every new test version. The sandbox can have it on even when the PC doesn't.
# Returns what it did, for the report. A signed release won't need it.
$ErrorActionPreference = 'Stop'

# Never on a real PC. Only the sandbox signs in with this account.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { return 'Not in the sandbox, so Smart App Control was left alone' }

$policy = 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy'
$name = 'VerifiedAndReputablePolicyState'
$state = (Get-ItemProperty $policy -ErrorAction SilentlyContinue).$name
if ($state -notin 1, 2) { return 'Smart App Control was off' }

Set-ItemProperty $policy $name 0 -Type DWord
# Makes Windows read the setting again. With -json it doesn't wait for a key.
$answer = & "$env:SystemRoot\System32\CiTool.exe" --refresh -json | Out-String
if ($LASTEXITCODE -ne 0) { throw "Smart App Control could not be turned off in the sandbox: $answer" }
Start-Sleep -Seconds 2
if ($state -eq 1) { 'Smart App Control was on, and was turned off in the sandbox' }
else { 'Smart App Control was evaluating, and was turned off in the sandbox' }
