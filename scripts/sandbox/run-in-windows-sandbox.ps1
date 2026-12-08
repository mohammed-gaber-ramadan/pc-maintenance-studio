# Runs clean-machine-test.ps1 in Windows Sandbox (a fresh, disposable Windows 11 every time) and waits
# for its results. Windows Sandbox must be enabled once: Settings > System > Optional features >
# More Windows features > Windows Sandbox (needs administrator permission and a restart).
param(
    [string]$Version,                    # candidate version; default: the project version
    [string]$PreviousVersion = '1.0.1',
    [int]$TimeoutMinutes = 20
)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $Version) { $Version = ([xml](Get-Content (Join-Path $root 'PcMaintenanceStudio.csproj'))).Project.PropertyGroup.Version }
$sandbox = Join-Path $env:windir 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandbox)) { throw 'Windows Sandbox is not enabled on this PC. Enable it in Optional features (More Windows features > Windows Sandbox), restart, then run this script again.' }

$dist = Join-Path $root 'dist'
$old = Get-ChildItem $dist -Recurse -Filter "PCMaintenanceStudio-$PreviousVersion-x64.msi" | Select-Object -First 1
if (-not $old) { throw "Previous release MSI $PreviousVersion not found under dist." }
$results = Join-Path $root "checks-logs\clean-machine-$Version"
if (Test-Path $results) { Remove-Item $results -Recurse -Force }
New-Item -ItemType Directory -Path $results | Out-Null

# Stage exactly the files under test in one read-only folder.
$stage = Join-Path $root "checks-logs\sandbox-input-$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item $old.FullName, (Join-Path $dist "installer\PCMaintenanceStudio-$Version-x64.msi"), (Join-Path $dist "PCMaintenanceStudio-$Version-win-x64-portable.zip"), (Join-Path $dist 'SHA256SUMS.txt') $stage
Copy-Item (Join-Path $PSScriptRoot 'clean-machine-test.ps1') $stage

$inner = 'C:\pcms-input'; $out = 'C:\pcms-results'
$cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File $inner\clean-machine-test.ps1 -OldMsi $inner\$($old.Name) -NewMsi $inner\PCMaintenanceStudio-$Version-x64.msi -PortableZip $inner\PCMaintenanceStudio-$Version-win-x64-portable.zip -Checksums $inner\SHA256SUMS.txt -ResultsDir $out"
$wsb = @"
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$stage</HostFolder><SandboxFolder>$inner</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$results</HostFolder><SandboxFolder>$out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>$cmd</Command></LogonCommand>
</Configuration>
"@
$config = Join-Path $root "checks-logs\clean-machine-$Version.wsb"
Set-Content -LiteralPath $config -Value $wsb -Encoding utf8
Start-Process $sandbox -ArgumentList "`"$config`""
$deadline = (Get-Date).AddMinutes($TimeoutMinutes)
while (-not (Test-Path (Join-Path $results 'done.txt'))) {
    if ((Get-Date) -gt $deadline) { throw "No results after $TimeoutMinutes minutes; see $results." }
    Start-Sleep -Seconds 10
}
$r = Get-Content (Join-Path $results 'results.json') -Raw | ConvertFrom-Json
$r.Steps | Format-Table Passed, Step, Detail -AutoSize -Wrap | Out-Host
Write-Host ("Clean-machine result: " + ($(if ($r.Passed) { 'PASSED' } else { 'FAILED' })) + " -> $results")
Write-Host 'Close the Windows Sandbox window to discard the test machine.'
if (-not $r.Passed) { exit 1 }
