$ErrorActionPreference = 'Stop'

# prepare patcher
dotnet build AnimeStudio.Patcher -c Release -f net10.0
if ($LASTEXITCODE -ne 0) { throw "Patcher build failed" }
$patcher = "AnimeStudio.Patcher\bin\Release\net10.0\AnimeStudio.Patcher.exe"
if (-not (Test-Path $patcher)) { throw "Patcher not found at $patcher" }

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

# The WinForms GUI only exists on Windows, the Avalonia one ships everywhere.
$targets = [ordered]@{
    'win-x64'   = @('AnimeStudio.CLI', 'AnimeStudio.GUI', 'AnimeStudio.GUI.Avalonia')
    'linux-x64' = @('AnimeStudio.CLI', 'AnimeStudio.GUI.Avalonia')
}

foreach ($rid in $targets.Keys) {
    $outputDir = ".\dist\$rid"
    $binDir = "$outputDir/bin"
    $configuration = 'Release'
    $winTarget = $rid.StartsWith('win')
    $exeSuffix = if ($winTarget) { '.exe' } else { '' }
    $separator = if ($winTarget) { '\' } else { '/' }

    if (-not $winTarget -and -not (Test-Path "AnimeStudio.Libraries\$rid")) {
        Write-Warning "No native libraries in AnimeStudio.Libraries\$rid, the $rid build will miss audio, Oodle, ACL and FBX support"
    }

    Reset-Dir $outputDir
    New-Item -ItemType Directory -Force $binDir | Out-Null

    # Publish for one runtime only, so each dist folder carries its own natives and nothing else.
    foreach ($project in $targets[$rid]) {
        dotnet publish $project -c $configuration -r $rid --self-contained false -o $binDir
        if ($LASTEXITCODE -ne 0) { throw "$project publish failed ($rid)" }

        $exe = "$project$exeSuffix"
        & $patcher "$binDir/$exe" -d bin
        if ($LASTEXITCODE -ne 0) { throw "$project patch failed ($rid)" }
        Move-Item "$binDir/$exe" $outputDir -Force
    }

    if (Test-Path "$binDir/LICENSE") {
        Move-Item "$binDir/LICENSE" $outputDir -Force
    } elseif (Test-Path ".\LICENSE") {
        Copy-Item ".\LICENSE" $outputDir -Force
    }

    Remove-EmptyDirectories $outputDir

    # sanity: apphost must point at bin\<dll>, not bin\bin\...
    foreach ($project in $targets[$rid]) {
        $bytes = [System.IO.File]::ReadAllBytes((Resolve-Path "$outputDir/$project$exeSuffix"))
        $text = [System.Text.Encoding]::UTF8.GetString($bytes)
        if ($text.Contains("bin${separator}bin${separator}")) {
            throw "$project$exeSuffix still embeds a stacked bin path, patcher failed"
        }
        if (-not $text.Contains("bin${separator}$project.dll")) {
            Write-Warning "$project$exeSuffix may not embed expected path bin${separator}$project.dll"
        }
    }

    Write-Host "Built $outputDir" -ForegroundColor Green
}
