param([string]$WixDll)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'PcMaintenanceStudio.csproj'))).Project.PropertyGroup.Version
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist "PCMaintenanceStudio-$version-win-x64"
$msi = Join-Path $dist "installer\PCMaintenanceStudio-$version-x64.msi"
$zip = Join-Path $dist "PCMaintenanceStudio-$version-win-x64-portable.zip"
$work = Join-Path $root "checks-logs\package-$version"
New-Item -ItemType Directory -Path $work -Force | Out-Null
if (-not $WixDll) { $WixDll = Join-Path $root '.packages\wixtoolset.sdk\5.0.2\tools\net6.0\wix.dll' }
$decompile = Join-Path $work 'installer.wxs'
$payload = Join-Path $work 'payload'
& dotnet $WixDll msi decompile $msi -o $decompile -x $payload -intermediateFolder (Join-Path $work 'temp')
if ($LASTEXITCODE -ne 0) { throw 'MSI extraction failed.' }
$zipExtract = Join-Path $work 'portable'
Expand-Archive -LiteralPath $zip -DestinationPath $zipExtract -Force
$map = @{
    'MainExe' = 'PCMaintenanceStudio.exe'
    'FileLicense' = 'LICENSE.txt'
    'FileReadme' = 'START-HERE.txt'
    'FileGuide' = 'USER-GUIDE.txt'
    'FileRuntimeLicense' = 'Licenses\DOTNET-LICENSE.txt'
    'FileRuntimeNotices' = 'Licenses\DOTNET-THIRD-PARTY-NOTICES.txt'
    'FileDesktopLicense' = 'Licenses\WINDOWSDESKTOP-LICENSE.txt'
    'FileLicenseReadme' = 'Licenses\README.txt'
}
$checks = foreach ($id in $map.Keys) {
    $relative = $map[$id]
    $expected = (Get-FileHash -LiteralPath (Join-Path $publish $relative) -Algorithm SHA256).Hash
    $zipHash = (Get-FileHash -LiteralPath (Join-Path $zipExtract $relative) -Algorithm SHA256).Hash
    $msiHash = (Get-FileHash -LiteralPath (Join-Path $payload "File\$id") -Algorithm SHA256).Hash
    if ($expected -ne $zipHash -or $expected -ne $msiHash) { throw "Payload mismatch: $relative" }
    [pscustomobject]@{ File=$relative; SHA256=$expected.ToLower(); ZipMatches=$true; MsiMatches=$true }
}
foreach ($line in Get-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt')) {
    $hash, $name = $line -split '  ',2
    $path = if ($name -eq 'PCMaintenanceStudio.exe') { Join-Path $publish $name } elseif ($name -like '*.msi') { Join-Path $dist "installer\$name" } else { Join-Path $dist $name }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) { throw "Checksum mismatch: $name" }
}
[xml]$xml = Get-Content -LiteralPath $decompile
$package = $xml.SelectSingleNode("//*[local-name()='Package']")
if ($package.Version -ne $version -or $package.Scope -ne 'perUser') { throw 'Unexpected MSI version or scope.' }
$exeVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $publish 'PCMaintenanceStudio.exe')).FileVersion
if ($exeVersion -ne "$version.0") { throw "Wrong executable version: $exeVersion" }
$rtf = Get-Content -LiteralPath (Join-Path $root 'installer\License.rtf') -Raw
$embedded = ($xml.SelectNodes("//*[local-name()='Control'][@Type='ScrollableText']") | ForEach-Object { $_.GetAttribute("Text") }) -join "\n"
if ($embedded.Trim() -ne $rtf.Trim() -or $embedded -notlike '*Freeware License*' -or $embedded -like '*PLACEHOLDER LICENSE*') { throw 'MSI does not embed the release license.' }
Add-Type -AssemblyName PresentationFramework
$document = New-Object Windows.Documents.FlowDocument
$range = New-Object Windows.Documents.TextRange($document.ContentStart, $document.ContentEnd)
$stream = [IO.File]::OpenRead((Join-Path $root 'installer\License.rtf'))
try { $range.Load($stream, [Windows.DataFormats]::Rtf) } finally { $stream.Dispose() }
$plainLicense = Get-Content -LiteralPath (Join-Path $root 'LICENSE.txt') -Raw
if (($range.Text -replace '\s+',' ').Trim() -ne ($plainLicense -replace '\s+',' ').Trim()) { throw 'RTF and plain license differ.' }
$report = [pscustomobject]@{ Version=$version; Files=$checks; ChecksumsMatch=$true; LicenseMatches=$true; InstallerScope=$package.Scope; ExeVersion=$exeVersion; IceValidation='Not performed by this script'; InstallCycle='Not performed by this script' }
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $work 'integrity.json')
$report | ConvertTo-Json -Depth 5 | Write-Host
