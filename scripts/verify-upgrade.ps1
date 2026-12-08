# Static upgrade check between two MSI packages (no installation): the newer package must share the
# UpgradeCode, have a higher version and a new ProductCode, schedule MajorUpgrade, and keep component
# GUIDs stable for files installed at the same place. Writes checks-logs\upgrade-<old>-to-<new>.json.
param(
    [Parameter(Mandatory)] [string]$OldMsi,
    [Parameter(Mandatory)] [string]$NewMsi,
    [string]$WixDll
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $WixDll) {
    $caches = @((Join-Path $root '.packages'), $env:NUGET_PACKAGES, (Join-Path $env:USERPROFILE '.nuget\packages')) | Where-Object { $_ }
    $WixDll = $caches | ForEach-Object { Join-Path $_ 'wixtoolset.sdk\5.0.2\tools\net6.0\wix.dll' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $WixDll) { throw 'WiX 5.0.2 SDK not found; pass -WixDll.' }
}
$work = Join-Path $root 'checks-logs\upgrade-check'
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null

function Read-Msi([string]$msi, [string]$name) {
    $wxs = Join-Path $work "$name.wxs"
    & dotnet $WixDll msi decompile $msi -o $wxs -intermediateFolder (Join-Path $work "$name-temp") | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not read $msi" }
    [xml]$x = Get-Content -LiteralPath $wxs
    $p = $x.SelectSingleNode("//*[local-name()='Package']")
    $components = @{}
    foreach ($c in $x.SelectNodes("//*[local-name()='Component']")) { $components[$c.GetAttribute('Id')] = $c.GetAttribute('Guid') }
    [pscustomobject]@{
        Version = $p.GetAttribute('Version'); UpgradeCode = $p.GetAttribute('UpgradeCode'); ProductCode = $p.GetAttribute('ProductCode')
        Scope = $p.GetAttribute('Scope'); Components = $components
        MajorUpgrade = [bool]($x.SelectSingleNode("//*[local-name()='MajorUpgrade' or local-name()='Upgrade']"))
    }
}

$old = Read-Msi $OldMsi 'old'
$new = Read-Msi $NewMsi 'new'
$problems = @()
if ($old.UpgradeCode -ne $new.UpgradeCode) { $problems += 'UpgradeCode differs: the new package would install side by side.' }
if ([version]$new.Version -le [version]$old.Version) { $problems += "New version $($new.Version) is not higher than $($old.Version)." }
if ($new.ProductCode -and $old.ProductCode -and $new.ProductCode -eq $old.ProductCode) { $problems += 'ProductCode was not changed.' }
if (-not $new.MajorUpgrade) { $problems += 'The new package does not schedule a major upgrade.' }
if ($new.Scope -ne $old.Scope) { $problems += "Install scope changed from $($old.Scope) to $($new.Scope)." }
$changedGuids = @($old.Components.Keys | Where-Object { $new.Components.ContainsKey($_) -and $new.Components[$_] -ne $old.Components[$_] })
if ($changedGuids.Count -gt 0) { $problems += "Component GUIDs changed: $($changedGuids -join ', ')" }

$result = [pscustomobject]@{
    Old = [pscustomobject]@{ File = (Split-Path $OldMsi -Leaf); Sha256 = (Get-FileHash -LiteralPath $OldMsi).Hash.ToLower(); Version = $old.Version; ProductCode = $old.ProductCode; UpgradeCode = $old.UpgradeCode; Scope = $old.Scope }
    New = [pscustomobject]@{ File = (Split-Path $NewMsi -Leaf); Sha256 = (Get-FileHash -LiteralPath $NewMsi).Hash.ToLower(); Version = $new.Version; ProductCode = $new.ProductCode; UpgradeCode = $new.UpgradeCode; Scope = $new.Scope }
    SharedComponents = @($old.Components.Keys | Where-Object { $new.Components.ContainsKey($_) }).Count
    Problems = $problems
    Passed = $problems.Count -eq 0
    Note = 'Static check of package metadata only. It does not install anything; run scripts\sandbox\clean-machine-test.ps1 for the install, upgrade and removal cycle.'
}
$out = Join-Path $root "checks-logs\upgrade-$($old.Version)-to-$($new.Version).json"
$result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $out -Encoding utf8
$result | ConvertTo-Json -Depth 5 | Write-Host
if (-not $result.Passed) { throw 'Upgrade check failed.' }
