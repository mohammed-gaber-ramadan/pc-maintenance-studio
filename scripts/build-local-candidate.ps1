param([switch]$SkipTests, [switch]$SkipInstallerValidation)
$ErrorActionPreference = "Stop"
$env:APPDATA = Join-Path $PSScriptRoot "..\.build-profile"
$env:MSBUILDDISABLENODEREUSE = "1"
$env:NUGET_PACKAGES = Join-Path $PSScriptRoot "..\.packages"
$env:NUGET_HTTP_CACHE_PATH = Join-Path $env:APPDATA "http-cache"
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $env:APPDATA "plugin-cache"
$env:ProgramFiles = "C:\Program Files"
${env:ProgramFiles(x86)} = "C:\Program Files (x86)"
$env:ProgramData = "C:\ProgramData"
dotnet restore (Join-Path $PSScriptRoot "..\PcMaintenanceStudio.csproj") -r win-x64 --configfile (Join-Path $PSScriptRoot "..\NuGet.Config") --source $env:NUGET_PACKAGES -p:TargetPlatformMoniker=Windows%2cVersion=7.0 -p:TargetPlatformDisplayName=Windows --disable-build-servers
if ($LASTEXITCODE -ne 0) { throw "Local restore failed." }
& (Join-Path $PSScriptRoot "build-release.ps1") -NoRestore -SkipTests:$SkipTests -SkipInstallerValidation:$SkipInstallerValidation