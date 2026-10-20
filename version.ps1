[CmdletBinding()]
param(
    # major | minor | patch, or an explicit version like 1.2.0
    [Parameter(Position = 0)]
    [string]$Version,

    [switch]$Commit,

    [switch]$Tag
)

$ErrorActionPreference = 'Stop'

$propsPath = Join-Path $PSScriptRoot 'Directory.Build.props'
if (-not (Test-Path $propsPath)) { throw "Directory.Build.props not found at $propsPath" }

$props = Get-Content $propsPath -Raw
$pattern = '(?<open><AnimeStudioVersion>)(?<version>[^<]+)(?<close></AnimeStudioVersion>)'
$match = [regex]::Match($props, $pattern)
if (-not $match.Success) { throw "No <AnimeStudioVersion> property in Directory.Build.props" }

$current = $match.Groups['version'].Value.Trim()

if (-not $Version) {
    Write-Output $current
    return
}

function Get-Parts([string]$value) {
    $parsed = [version]::new()
    if (-not [version]::TryParse($value, [ref]$parsed) -or $parsed.Build -lt 0) {
        throw "'$value' is not a major.minor.patch version"
    }
    return @($parsed.Major, $parsed.Minor, $parsed.Build)
}

$parts = Get-Parts $current
switch ($Version.ToLowerInvariant()) {
    'major' { $next = '{0}.0.0' -f ($parts[0] + 1) }
    'minor' { $next = '{0}.{1}.0' -f $parts[0], ($parts[1] + 1) }
    'patch' { $next = '{0}.{1}.{2}' -f $parts[0], $parts[1], ($parts[2] + 1) }
    default {
        $null = Get-Parts $Version
        $next = $Version
    }
}

if ($next -eq $current) {
    Write-Host "Already at $current" -ForegroundColor Yellow
    return
}

$updated = [regex]::Replace($props, $pattern, { param($m) $m.Groups['open'].Value + $next + $m.Groups['close'].Value }, 1)
[System.IO.File]::WriteAllText($propsPath, $updated)
Write-Host "$current -> $next" -ForegroundColor Green

if (-not ($Commit -or $Tag)) { return }

git -C $PSScriptRoot add -- Directory.Build.props
if ($LASTEXITCODE -ne 0) { throw "git add failed" }
git -C $PSScriptRoot commit -m "chore: bump version to v$next"
if ($LASTEXITCODE -ne 0) { throw "git commit failed" }

if ($Tag) {
    git -C $PSScriptRoot tag -a "v$next" -m "v$next"
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
    Write-Host "Tagged v$next (not pushed; run: git push --follow-tags)" -ForegroundColor Green
}
