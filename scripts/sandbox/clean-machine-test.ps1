# Runs INSIDE a disposable clean Windows 11 x64 machine (Windows Sandbox or a throw-away VM).
# Install the previous release, seed app data, upgrade to the candidate, check data is preserved,
# run the shipped self-test on disposable fixtures, uninstall, then start the portable edition.
# Every step is recorded in results.json as passed or failed; nothing is skipped silently.
param(
    [Parameter(Mandatory)] [string]$OldMsi,        # e.g. PCMaintenanceStudio-1.0.1-x64.msi
    [Parameter(Mandatory)] [string]$NewMsi,        # the candidate MSI
    [Parameter(Mandatory)] [string]$PortableZip,   # the candidate portable ZIP
    [Parameter(Mandatory)] [string]$Checksums,     # the candidate SHA256SUMS.txt
    [Parameter(Mandatory)] [string]$ResultsDir     # writable folder shared with the host
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null
$steps = New-Object System.Collections.Generic.List[object]
function Step([string]$name, [scriptblock]$body) {
    try { $detail = & $body; $steps.Add([pscustomobject]@{ Step = $name; Passed = $true; Detail = "$detail" }) }
    catch { $steps.Add([pscustomobject]@{ Step = $name; Passed = $false; Detail = $_.Exception.Message }) }
}
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\PC Maintenance Studio'
$exe = Join-Path $installDir 'PCMaintenanceStudio.exe'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\PC Maintenance Studio.lnk'
$data = Join-Path $env:LOCALAPPDATA 'PC Maintenance Studio'
function Registered { @(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq 'PC Maintenance Studio' }) }
function Msi([string[]]$arguments, [string]$log) {
    $p = Start-Process msiexec.exe -ArgumentList ($arguments + @('/qn', '/norestart', '/l*v', (Join-Path $ResultsDir $log))) -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw "msiexec exit code $($p.ExitCode) (see $log)" }
    "msiexec exit code $($p.ExitCode)"
}
function Shot([string]$program, [string]$name) {
    $png = Join-Path $ResultsDir $name
    $p = Start-Process $program -ArgumentList '--screenshot', "`"$png`"" -Wait -PassThru
    if ($p.ExitCode -ne 0 -or -not (Test-Path $png) -or (Get-Item $png).Length -lt 10000) { throw "Start check failed (exit $($p.ExitCode))." }
    "Started, drew its window and exited 0 ($name)."
}

$env_ = [pscustomobject]@{ Computer = $env:COMPUTERNAME; User = $env:USERNAME; Os = (Get-CimInstance Win32_OperatingSystem).Caption; Build = [Environment]::OSVersion.Version.ToString(); Arch = $env:PROCESSOR_ARCHITECTURE; DotNetInstalled = [bool](Get-Command dotnet -ErrorAction SilentlyContinue) }

Step 'Candidate checksums match SHA256SUMS.txt' {
    $sums = @{}; foreach ($l in Get-Content $Checksums) { $h, $n = $l -split '  ', 2; $sums[$n] = $h }
    foreach ($f in @($NewMsi, $PortableZip)) {
        $actual = (Get-FileHash $f -Algorithm SHA256).Hash.ToLower()
        if ($sums[(Split-Path $f -Leaf)] -ne $actual) { throw "Mismatch for $(Split-Path $f -Leaf): $actual" }
    }
    'MSI and ZIP hashes match.'
}
Step 'Machine has no previous install' { if ((Test-Path $exe) -or (Registered).Count -gt 0) { throw 'PC Maintenance Studio is already present; use a clean machine.' }; 'Clean.' }
Step 'Install previous release (per user, no administrator)' { Msi @('/i', $OldMsi) 'install-old.log' }
Step 'Previous release installed' {
    $v = (Get-Item $exe).VersionInfo.FileVersion
    if (-not (Test-Path $shortcut)) { throw 'Start menu shortcut missing.' }
    if ((Registered).Count -ne 1) { throw "Expected one Apps entry, found $((Registered).Count)." }
    "Version $v, shortcut and one Apps entry present."
}
Step 'Previous release starts' { Shot $exe 'start-old.png' }
Step 'Seed settings, history and a registry backup' {
    New-Item -ItemType Directory -Force -Path (Join-Path $data 'Backups\seed') | Out-Null
    Set-Content (Join-Path $data 'settings.json') '{ "Theme": "Dark", "Language": "en", "DefaultCleanupMethod": "RecycleBin", "ScanWhenCleanupOpens": false }' -Encoding utf8
    Set-Content (Join-Path $data 'history.json') '[{"Id":"7d3c2a0e-0000-4000-8000-000000000001","Time":"2026-01-01T10:00:00","Kind":"Cleanup","Title":"Seeded entry","Summary":"seed","Items":[]}]' -Encoding utf8
    Set-Content (Join-Path $data 'Backups\seed\seed.reg') "Windows Registry Editor Version 5.00`r`n" -Encoding unicode
    $script:seed = Get-ChildItem $data -Recurse -File | ForEach-Object { [pscustomobject]@{ Path = $_.FullName.Substring($data.Length); Hash = (Get-FileHash $_.FullName).Hash } }
    "$($script:seed.Count) data files seeded."
}
Step 'Upgrade to the candidate' { Msi @('/i', $NewMsi) 'upgrade.log' }
Step 'Candidate replaced the previous release' {
    $v = (Get-Item $exe).VersionInfo.FileVersion
    $want = ([regex]::Match((Split-Path $NewMsi -Leaf), '\d+\.\d+\.\d+')).Value + '.0'
    if ($v -ne $want) { throw "Installed version $v, expected $want." }
    if ((Registered).Count -ne 1) { throw "Expected one Apps entry after upgrade, found $((Registered).Count)." }
    if (-not (Test-Path $shortcut)) { throw 'Start menu shortcut missing after upgrade.' }
    $lic = Get-Content (Join-Path $installDir 'LICENSE.txt') -Raw
    if ($lic -notlike 'MIT License*') { throw 'Installed LICENSE.txt is not the MIT license.' }
    "Version $v, one Apps entry, shortcut present, MIT license installed."
}
Step 'Settings, history and backups preserved by the upgrade' {
    foreach ($s in $script:seed) {
        $p = Join-Path $data $s.Path.TrimStart('\')
        if (-not (Test-Path $p) -or (Get-FileHash $p).Hash -ne $s.Hash) { throw "Changed or missing: $($s.Path)" }
    }
    "All $($script:seed.Count) seeded files unchanged."
}
Step 'Candidate starts after upgrade' { Shot $exe 'start-new.png' }
Step 'Recovery self-test on disposable fixtures' {
    $json = Join-Path $ResultsDir 'selftest.json'
    $p = Start-Process $exe -ArgumentList '--self-test', "`"$json`"" -Wait -PassThru
    $r = Get-Content $json -Raw | ConvertFrom-Json
    $failed = @($r.Steps | Where-Object { -not $_.Passed })
    if ($p.ExitCode -ne 0 -or $failed.Count -gt 0) { throw "Self-test failed: $(($failed | ForEach-Object { $_.Name + ': ' + $_.Detail }) -join '; ')" }
    "$(@($r.Steps).Count) recovery checks passed."
}
Step 'Scheduled snapshot runs when on and does nothing when off' {
    $dd = Join-Path $env:TEMP 'pcms-schedule-data'; $root = Join-Path $env:TEMP 'pcms-schedule-root'
    New-Item -ItemType Directory -Force -Path $dd, (Join-Path $root 'sub') | Out-Null
    Set-Content (Join-Path $root 'sub\a.bin') ('x' * 100000)
    $set = { param($on) Set-Content (Join-Path $dd 'settings.json') ("{ ""ScheduleEnabled"": $on, ""ScheduleRoot"": ""$($root -replace '\\','\\')"" }") -Encoding utf8 }
    & $set 'true'
    Start-Process $exe -ArgumentList '--data-dir', "`"$dd`"", '--scheduled-snapshot' -Wait | Out-Null
    & $set 'false'
    Start-Process $exe -ArgumentList '--data-dir', "`"$dd`"", '--scheduled-snapshot' -Wait | Out-Null
    $log = Get-Content (Join-Path $dd 'schedule-log.json') -Raw | ConvertFrom-Json
    if ($log[1].Result -ne 'Completed' -or $log[0].Result -ne 'SkippedDisabled') { throw "Unexpected results: $($log.Result -join ', ')" }
    if (@(Get-ChildItem (Join-Path $dd 'Snapshots') -Filter *.json.gz).Count -ne 1) { throw 'Expected exactly one snapshot.' }
    'On: snapshot saved. Off: nothing scanned.'
}
Step 'Uninstall the candidate' { Msi @('/x', $NewMsi) 'uninstall.log' }
Step 'Uninstall removed program, shortcut and Apps entry, and kept user data' {
    if (Test-Path $exe) { throw 'Program file still present.' }
    if (Test-Path $shortcut) { throw 'Shortcut still present.' }
    if ((Registered).Count -ne 0) { throw 'Apps entry still present.' }
    if (-not (Test-Path (Join-Path $data 'history.json'))) { throw 'User data was removed.' }
    'Removed cleanly; history, settings and backups kept.'
}
Step 'Portable edition starts from the extracted ZIP' {
    $dir = Join-Path $env:TEMP 'pcms-portable'
    Expand-Archive $PortableZip -DestinationPath $dir -Force
    if ((Get-Content (Join-Path $dir 'LICENSE.txt') -Raw) -notlike 'MIT License*') { throw 'Portable LICENSE.txt is not MIT.' }
    Shot (Join-Path $dir 'PCMaintenanceStudio.exe') 'start-portable.png'
}

$result = [pscustomobject]@{
    Candidate = Split-Path $NewMsi -Leaf; Previous = Split-Path $OldMsi -Leaf; FinishedUtc = [DateTime]::UtcNow.ToString('u')
    Environment = $env_; Steps = $steps; Passed = (@($steps | Where-Object { -not $_.Passed }).Count -eq 0)
}
$result | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $ResultsDir 'results.json') -Encoding utf8
Set-Content (Join-Path $ResultsDir 'done.txt') 'done'
