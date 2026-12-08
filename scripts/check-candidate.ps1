# After scripts\build-release.ps1: verify the candidate packages and collect evidence into docs\evidence\<version>.
# Runs: package verification, static upgrade check from the previous release, the packaged program's recovery
# self-test, and a start check (--screenshot). Extra JSON results (UI checks) can be added with -Extra.
param(
    [string]$PreviousMsi,                 # default: dist\v1.0.1-published\PCMaintenanceStudio-1.0.1-x64.msi
    [string[]]$Extra = @()
)
$ErrorActionPreference = 'Stop'
$Extra = @($Extra | ForEach-Object { $_ -split ',' } | Where-Object { $_ })   # powershell -File passes a list as one string
$root = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content (Join-Path $root 'PcMaintenanceStudio.csproj'))).Project.PropertyGroup.Version
if (-not $PreviousMsi) { $PreviousMsi = Join-Path $root 'dist\v1.0.1-published\PCMaintenanceStudio-1.0.1-x64.msi' }
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist "PCMaintenanceStudio-$version-win-x64\PCMaintenanceStudio.exe"
$msi = Join-Path $dist "installer\PCMaintenanceStudio-$version-x64.msi"
$ev = Join-Path $root "docs\evidence\$version"
New-Item -ItemType Directory -Force -Path $ev | Out-Null
$logs = Join-Path $root 'checks-logs'
$summary = [ordered]@{ Version = $version; CheckedUtc = [DateTime]::UtcNow.ToString('u') }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify-packages.ps1') *> (Join-Path $logs "integrity-$version.log")
$summary.PackageVerification = if ($LASTEXITCODE -eq 0) { 'passed' } else { 'FAILED' }
if ($LASTEXITCODE -eq 0) { Copy-Item (Join-Path $logs "package-$version\integrity.json") (Join-Path $ev 'package-integrity.json') -Force }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify-upgrade.ps1') -OldMsi $PreviousMsi -NewMsi $msi *> (Join-Path $logs "upgrade-check-$version.log")
$summary.UpgradeCheckFromPrevious = if ($LASTEXITCODE -eq 0) { 'passed' } else { 'FAILED' }
$upgradeJson = Get-ChildItem $logs -Filter "upgrade-*-to-$version.json" | Select-Object -First 1
if ($upgradeJson) { Copy-Item $upgradeJson.FullName (Join-Path $ev 'upgrade-from-previous.json') -Force }

$self = Join-Path $ev 'selftest-packaged-exe.json'
$p = Start-Process $exe -ArgumentList '--self-test', "`"$self`"" -Wait -PassThru
$summary.PackagedSelfTest = if ($p.ExitCode -eq 0) { 'passed' } else { "FAILED (exit $($p.ExitCode))" }

$shot = Join-Path $root "shots\package-$version.png"
$p = Start-Process $exe -ArgumentList '--screenshot', "`"$shot`"" -Wait -PassThru
$summary.PackagedStartCheck = if ($p.ExitCode -eq 0 -and (Test-Path $shot) -and (Get-Item $shot).Length -gt 10000) { 'passed' } else { "FAILED (exit $($p.ExitCode))" }

foreach ($f in @('SHA256SUMS.txt', 'VERIFICATION-STATUS.txt', 'SIGNING-STATUS.txt')) { Copy-Item (Join-Path $dist $f) $ev -Force }
$build = Join-Path $logs "release-$version.log"
if (Test-Path $build) {
    (Get-Content $build | Select-String 'Passed!|Failed!|Warning\(s\)|Error\(s\)|UNSIGNED' | ForEach-Object { $_.Line.Trim() }) | Set-Content (Join-Path $ev 'release-build-summary.txt')
}
foreach ($x in $Extra) { Copy-Item $x $ev -Force }
$summary.Extra = @($Extra | ForEach-Object { Split-Path $_ -Leaf })
$summary.CleanMachineCycle = 'not run here (needs Windows Sandbox or a clean VM: scripts\sandbox\run-in-windows-sandbox.ps1)'
[pscustomobject]$summary | ConvertTo-Json | Set-Content (Join-Path $ev 'checks-summary.json') -Encoding utf8
[pscustomobject]$summary | ConvertTo-Json
if (@($summary.Values | Where-Object { "$_" -like 'FAILED*' }).Count -gt 0) { exit 1 }
