# .\build.ps1 builds every platform, .\build.ps1 --win-x64 --linux-x64 only these ones.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$allRids = @('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64')
$rids = @($args | ForEach-Object { "$_" -split '[,\s]+' } | ForEach-Object { $_.TrimStart('-').ToLowerInvariant() } | Where-Object { $_ } | Select-Object -Unique)
$unknown = @($rids | Where-Object { $allRids -notcontains $_ })
if ($unknown.Count -gt 0) { throw "Unknown platform $($unknown -join ', '), use $($allRids -join ', ')" }
if ($rids.Count -eq 0) { $rids = $allRids }

$version = & "$PSScriptRoot\version.ps1"
Write-Host "Building AnimeStudio v$version for $($rids -join ', ')" -ForegroundColor Cyan

function Reset-Dir([string]$path) {
    if (Test-Path $path) {
        try {
            Remove-Item $path -Recurse -Force -ErrorAction Stop
        } catch {
            # The folder can be locked by Explorer or a running app, only clear it then.
            Write-Warning "Could not remove '$path' wholesale; clearing contents. $_"
            Get-ChildItem $path -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    New-Item -ItemType Directory -Force $path | Out-Null
}

function Remove-EmptyDirectories([string]$path) {
    if (-not (Test-Path $path)) { return }

    while ($true) {
        $empty = @(Get-ChildItem $path -Directory -Recurse -Force |
            Where-Object { -not (Get-ChildItem $_.FullName -Force | Select-Object -First 1) })
        if ($empty.Count -eq 0) { break }

        $empty | Remove-Item -Force -ErrorAction SilentlyContinue

        $stuck = @($empty | Where-Object { Test-Path $_.FullName })
        if ($stuck.Count -eq $empty.Count) {
            Write-Warning "Could not remove empty directories: $($stuck.FullName -join ', ')"
            break
        }
    }
}

function Save-Avatars([string]$folder) {
    New-Item -ItemType Directory -Force $folder | Out-Null
    $list = (Get-Content "$PSScriptRoot\.all-contributorsrc" -Raw -Encoding UTF8 | ConvertFrom-Json).contributors
    foreach ($contributor in $list) {
        try {
            Invoke-WebRequest "$($contributor.avatar_url)&s=96" -OutFile "$folder\$($contributor.login).img" -UseBasicParsing -TimeoutSec 15
        } catch {
            Write-Warning "No avatar for $($contributor.login): $_"
        }
    }
}

Save-Avatars "$PSScriptRoot\AnimeStudio.GUI\obj\avatars"

$apps = [ordered]@{
    'AnimeStudio.GUI' = 'AnimeStudio'
    'AnimeStudio.CLI' = 'AnimeStudioConsole'
}

foreach ($rid in $rids) {
    $outputDir = ".\dist\$rid"
    $binDir = "$outputDir/bin"
    $configuration = 'Release'
    $winTarget = $rid.StartsWith('win')
    $exeSuffix = if ($winTarget) { '.exe' } else { '' }

    if (-not (Test-Path "AnimeStudio.Libraries\$rid")) {
        Write-Warning "No native libraries in AnimeStudio.Libraries\$rid, the $rid build will miss audio, Oodle, ACL and FBX support"
    }

    Reset-Dir $outputDir
    New-Item -ItemType Directory -Force $binDir | Out-Null

    # Native libraries and data files can't go in the single file, they are moved to bin/ (NativeProbing).
    foreach ($project in $apps.Keys) {
        dotnet publish $project -c $configuration -r $rid --self-contained true -o $outputDir `
            -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=embedded
        if ($LASTEXITCODE -ne 0) { throw "$project publish failed ($rid)" }
        Move-Item "$outputDir/$project$exeSuffix" "$outputDir/$($apps[$project])$exeSuffix" -Force
    }

    $keep = @($apps.Values | ForEach-Object { "$_$exeSuffix" }) + 'LICENSE', 'NOTICE.md', 'themes', 'bin'
    Get-ChildItem $outputDir -Force | Where-Object { $keep -notcontains $_.Name } | Move-Item -Destination $binDir -Force
    foreach ($file in 'LICENSE', 'NOTICE.md') {
        if (-not (Test-Path "$outputDir/$file")) { Copy-Item ".\$file" $outputDir -Force }
    }

    Remove-EmptyDirectories $outputDir

    Write-Host "Built $outputDir (v$version)" -ForegroundColor Green
}