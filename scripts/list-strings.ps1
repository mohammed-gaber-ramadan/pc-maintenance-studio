# Lists user-visible English strings (XAML attributes and C# literals) that have no Arabic translation yet.
# Usage: powershell -File scripts\list-strings.ps1 [-All]
param([switch]$All)
$root = Split-Path $PSScriptRoot -Parent
$found = New-Object System.Collections.Generic.HashSet[string]

foreach ($f in Get-ChildItem $root -Recurse -Include *.xaml -File | Where-Object { $_.FullName -notmatch '\\(bin|obj|tests|installer|dist)\\' }) {
    $t = [IO.File]::ReadAllText($f.FullName)
    foreach ($m in [regex]::Matches($t, '\b(?:Text|Content|Header|ToolTip|AutomationProperties\.Name)="([^"{][^"]*)"')) {
        $s = [System.Net.WebUtility]::HtmlDecode($m.Groups[1].Value)
        if ($s -match '[A-Za-z]{2}') { [void]$found.Add($s) }
    }
}

foreach ($f in Get-ChildItem $root -Recurse -Include *.cs -File | Where-Object { $_.FullName -notmatch '\\(bin|obj|tests|installer|dist|scripts)\\|HelpContent|Loc\.Arabic|NativeMethods|SelfTest|GlobalUsings' }) {
    $t = [IO.File]::ReadAllText($f.FullName)
    foreach ($m in [regex]::Matches($t, '(?<![@$\w])"((?:[^"\\\r\n]|\\.)*)"')) {
        $s = $m.Groups[1].Value -replace '\\"', '"' -replace '\\n', "`n" -replace '\\\\', '\'
        if ($s -notmatch '[A-Za-z]{3}' -or $s -notmatch ' |^[A-Z][a-z]+$|…$') { continue }
        if ($s -match '^(SOFTWARE|Software|HKCU|HKLM|System|Microsoft|Windows|Program|explorer|shell:|ms-settings|reg\.exe|msiexec|rundll32|cmd|powershell|Segoe|SubtleFill|TextFill|SystemFill|AccentText)') { continue }
        if ($s -match '^[a-z0-9\-]+$') { continue }
        [void]$found.Add($s)
    }
    # Interpolated strings: report so they can be converted to Loc.F templates.
    foreach ($m in [regex]::Matches($t, '\$"((?:[^"\\\r\n]|\\.)*)"')) {
        $s = $m.Groups[1].Value
        if ($s -match '[A-Za-z]{3} [A-Za-z]{2}') { [void]$found.Add("INTERPOLATED in $($f.Name): $s") }
    }
}

# Compare against the Arabic table by text: keys are the first quoted string on each table line.
$arabicFile = (Get-ChildItem (Join-Path $root "Core\Localization") -Filter 'Loc.Arabic*.cs' | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
$keys = New-Object System.Collections.Generic.HashSet[string]
foreach ($m in [regex]::Matches($arabicFile, '\["((?:[^"\\]|\\.)*)"\]')) { [void]$keys.Add(($m.Groups[1].Value -replace '\\"', '"' -replace '\\n', "`n" -replace '\\\\', '\')) }
$missing = $found | Where-Object { $All -or -not $keys.Contains($_) } | Sort-Object
$missing | ForEach-Object { $_ }
"--- $($missing.Count) of $($found.Count) strings listed"
