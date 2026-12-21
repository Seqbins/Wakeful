# Checks that the published Wakeful.exe includes the newest .NET 10. Run by build.yml after publishing.
#
# -Required      fail when it is outdated (release builds); otherwise only warn
# -ConfigPath    the runtimeconfig.json written by dotnet publish
# -ReleasesPath  a local copy of Microsoft's release list, for trying this script out
param(
    [switch] $Required,
    [string] $ConfigPath = 'src/Wakeful/bin/Release/net10.0-windows/win-x64/Wakeful.runtimeconfig.json',
    [string] $ReleasesPath = ''
)
$ErrorActionPreference = 'Stop'

$included = (Get-Content $ConfigPath -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
if (-not $included) { throw "No included .NET version found in $ConfigPath" }

try {
    $list = if ($ReleasesPath) {
        Get-Content $ReleasesPath -Raw | ConvertFrom-Json
    } else {
        Invoke-RestMethod 'https://raw.githubusercontent.com/dotnet/core/main/release-notes/10.0/releases.json' -MaximumRetryCount 3 -RetryIntervalSec 5
    }
    $newest = [version]$list.'latest-runtime'
    if (-not $newest) { throw 'the list has no latest-runtime' }
} catch {
    "::warning::Couldn't read Microsoft's .NET release list, so the included .NET version wasn't checked: $($_.Exception.Message)"
    exit 0
}

$outdated = @($included | Where-Object { [version]$_.version -lt $newest })
$included | ForEach-Object { "Included: $($_.name) $($_.version)" }
"Newest .NET 10: $newest"
if ($outdated.Count -eq 0) { exit 0 }

$message = "Wakeful.exe includes .NET $($outdated[0].version), but $newest is out. If this is a release, re-run the job once setup-dotnet offers the new version."
if ($Required) {
    "::error::$message"
    exit 1
}
"::warning::$message"
exit 0
