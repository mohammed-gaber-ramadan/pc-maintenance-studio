# Signs files with an external code-signing certificate when one is configured; otherwise leaves them unsigned
# and says so. Configure ONE of:
#   PCMS_SIGN_THUMBPRINT      thumbprint of a certificate in the CurrentUser\My or LocalMachine\My store
#   PCMS_SIGN_PFX (+ PCMS_SIGN_PFX_PASSWORD)  path to a .pfx file
# Optional: PCMS_SIGN_TIMESTAMP_URL (default http://timestamp.digicert.com), PCMS_SIGNTOOL (path to signtool.exe)
param([Parameter(Mandatory)][string[]]$Files)
$ErrorActionPreference = "Stop"

function Find-SignTool {
    if ($env:PCMS_SIGNTOOL -and (Test-Path $env:PCMS_SIGNTOOL)) { return $env:PCMS_SIGNTOOL }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kits) {
        $found = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}

$configured = $env:PCMS_SIGN_THUMBPRINT -or $env:PCMS_SIGN_PFX
if (-not $configured) {
    Write-Host "Signing skipped: no certificate configured (set PCMS_SIGN_THUMBPRINT or PCMS_SIGN_PFX)."
    return
}
$signtool = Find-SignTool
if (-not $signtool) { throw "A signing certificate is configured but signtool.exe was not found. Install the Windows SDK or set PCMS_SIGNTOOL." }
$ts = if ($env:PCMS_SIGN_TIMESTAMP_URL) { $env:PCMS_SIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }

foreach ($f in $Files) {
    $args = @("sign", "/fd", "SHA256", "/tr", $ts, "/td", "SHA256", "/d", "PC Maintenance Studio")
    if ($env:PCMS_SIGN_THUMBPRINT) { $args += @("/sha1", $env:PCMS_SIGN_THUMBPRINT) }
    else {
        $args += @("/f", $env:PCMS_SIGN_PFX)
        if ($env:PCMS_SIGN_PFX_PASSWORD) { $args += @("/p", $env:PCMS_SIGN_PFX_PASSWORD) }
    }
    $args += $f
    & $signtool @args
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $f" }
    & $signtool verify /pa $f
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed for $f" }
}
