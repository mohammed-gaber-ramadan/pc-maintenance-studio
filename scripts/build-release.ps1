# Release build. Skip switches create explicitly unverified artifacts only.
param([switch]$SkipTests, [switch]$NoRestore, [switch]$SkipInstallerValidation)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$projectXml = [xml](Get-Content -LiteralPath (Join-Path $root 'PcMaintenanceStudio.csproj'))
$version = [string]$projectXml.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version.' }
$buildArgs = @('--disable-build-servers', '-nr:false', '-m:1', '-p:TargetPlatformDisplayName=Windows')
$windowsTarget = '-p:TargetPlatformMoniker=Windows%2cVersion=7.0'
$restoreArgs = @(); if ($NoRestore) { $restoreArgs += '--no-restore' }
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist "PCMaintenanceStudio-$version-win-x64"
$msi = Join-Path $dist "installer\PCMaintenanceStudio-$version-x64.msi"
$zip = Join-Path $dist "PCMaintenanceStudio-$version-win-x64-portable.zip"
New-Item -ItemType Directory -Path $dist -Force | Out-Null
Set-Content -LiteralPath (Join-Path $dist 'VERIFICATION-STATUS.txt') -Value 'INCOMPLETE BUILD: previous checksums and release claims are not current until this script completes.'
$installerArgs = @($buildArgs)
$windowsSdk = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Windows Kits\10'
if (Test-Path -LiteralPath $windowsSdk) { $installerArgs += "-p:TargetPlatformSdkRootOverride=$windowsSdk" }
if ($SkipInstallerValidation) { $installerArgs += '-p:SuppressValidation=true' }
dotnet --version | Out-Host
if (-not $SkipTests) {
    dotnet test (Join-Path $root 'tests\PcMaintenanceStudio.Tests\PcMaintenanceStudio.Tests.csproj') -c Release $windowsTarget @buildArgs @restoreArgs --logger 'trx;LogFileName=release.trx' --results-directory (Join-Path $root 'checks-logs')
    if ($LASTEXITCODE -ne 0) { throw 'Automated tests failed; release stopped.' }
}
$resolvedDist = [IO.Path]::GetFullPath($dist).TrimEnd('\')
$resolvedPublish = [IO.Path]::GetFullPath($publish)
$stagingPublish = Join-Path $resolvedDist '.publish-staging'
foreach ($candidatePath in @($resolvedPublish, $stagingPublish, $zip)) {
    if (-not [IO.Path]::GetFullPath($candidatePath).StartsWith($resolvedDist + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must remain inside dist.' }
}
if (Test-Path -LiteralPath $stagingPublish) { Remove-Item -LiteralPath $stagingPublish -Recurse -Force }
dotnet publish (Join-Path $root 'PcMaintenanceStudio.csproj') -c Release $windowsTarget @buildArgs @restoreArgs -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $stagingPublish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; previous package retained.' }
foreach ($doc in @('LICENSE.txt', 'START-HERE.txt')) { Copy-Item -LiteralPath (Join-Path $root $doc) -Destination $stagingPublish }
Copy-Item -LiteralPath (Join-Path $root 'docs\USER_GUIDE.md') -Destination (Join-Path $stagingPublish 'USER-GUIDE.txt')
Copy-Item -LiteralPath (Join-Path $root 'Licenses') -Destination $stagingPublish -Recurse
if ((Get-Content -LiteralPath (Join-Path $root 'installer\License.rtf') -Raw) -match 'PLACEHOLDER LICENSE') { throw 'Placeholder license is not distributable.' }
if (Test-Path -LiteralPath $resolvedPublish) { Remove-Item -LiteralPath $resolvedPublish -Recurse -Force }
Move-Item -LiteralPath $stagingPublish -Destination $resolvedPublish
& (Join-Path $PSScriptRoot 'sign.ps1') -Files (Join-Path $publish 'PCMaintenanceStudio.exe')
dotnet build (Join-Path $root 'installer\Installer.wixproj') -c Release @restoreArgs @installerArgs "-p:PublishDir=$publish" "-p:ProductVersion=$version"
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
& (Join-Path $PSScriptRoot 'sign.ps1') -Files $msi
$status = foreach ($a in @((Join-Path $publish 'PCMaintenanceStudio.exe'), $msi)) {
    $sig = Get-AuthenticodeSignature -LiteralPath $a
    $state = if ($sig.Status -eq 'Valid') { "SIGNED ($($sig.SignerCertificate.Subject))" } elseif ($sig.Status -eq 'NotSigned') { 'UNSIGNED' } else { "SIGNATURE PROBLEM: $($sig.Status)" }
    '{0}: {1}' -f (Split-Path $a -Leaf), $state
}
Set-Content -LiteralPath (Join-Path $dist 'SIGNING-STATUS.txt') -Value (@("Signing status ($([DateTime]::UtcNow.ToString('u'))):") + $status)
$installerStatus = if ($SkipInstallerValidation) { 'NOT VERIFIED: MSI ICE validation skipped. An unrestricted install/removal check is required.' } else { 'MSI ICE validation passed. Exact-package install/removal verification is still required.' }
$testStatus = if ($SkipTests) { 'NOT VERIFIED: tests skipped for packaging. See checks-logs\release.trx and docs\RELEASE_CHECKLIST.md for the actual test run.' } else { 'Automated tests passed in this packaging run.' }
Set-Content -LiteralPath (Join-Path $dist 'VERIFICATION-STATUS.txt') -Value @("Artifacts built $([DateTime]::UtcNow.ToString('u'))", $testStatus, $installerStatus, 'Packaging alone does not establish publish readiness.')
foreach ($doc in @('SIGNING-STATUS.txt', 'VERIFICATION-STATUS.txt')) { Copy-Item -LiteralPath (Join-Path $dist $doc) -Destination $publish }
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip
$artifacts = @((Join-Path $publish 'PCMaintenanceStudio.exe'), $msi, $zip)
$lines = foreach ($a in $artifacts) { '{0}  {1}' -f (Get-FileHash -LiteralPath $a -Algorithm SHA256).Hash.ToLower(), (Split-Path $a -Leaf) }
Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Value $lines
# Keep each version's candidate files: the installer build clears dist\installer, so copy them aside.
$keep = Join-Path $dist "candidates\$version"
New-Item -ItemType Directory -Force -Path $keep | Out-Null
foreach ($f in @($msi, $zip, (Join-Path $dist 'SHA256SUMS.txt'), (Join-Path $dist 'SIGNING-STATUS.txt'), (Join-Path $dist 'VERIFICATION-STATUS.txt'))) { Copy-Item -LiteralPath $f -Destination $keep -Force }
Write-Host 'Release artifacts:'
$artifacts | ForEach-Object { Write-Host "  $_" }
$status | Write-Host
