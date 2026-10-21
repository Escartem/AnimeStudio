[CmdletBinding()]
param(
    # win-x64, linux-x64 or all
    [Parameter(Position = 0)]
    [ValidateSet('all', 'win-x64', 'linux-x64')]
    [string]$Platform = 'all',

    # Library names without the AnimeStudio. prefix (Ooz, ACL.DB, ACL.MHY, ACL.SR, ACL.ZZZ, ACL.ZZZV2,
    # Audio, HLSLDecompiler, FBXNative). Everything when empty.
    [Parameter(Position = 1)]
    [string[]]$Library = @(),

    [switch]$Clean,

    # Linux FBX SDK root, FBXNative is only built for Linux when set or found in ~/FBX SDK/2020.3.7-linux.
    [string]$FbxSdk = ''
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$libraries = Join-Path $PSScriptRoot 'AnimeStudio.Libraries'
$windowsFbxSdk = 'C:\Program Files\Autodesk\FBX\FBX SDK\2020.3.7'
if (-not $FbxSdk) {
    $defaultLinuxSdk = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'FBX SDK/2020.3.7-linux'
    if (Test-Path (Join-Path $defaultLinuxSdk 'include/fbxsdk.h')) { $FbxSdk = $defaultLinuxSdk }
}

$windowsProjects = [ordered]@{
    'Ooz'            = 'AnimeStudio.Ooz\AnimeStudio.Ooz.vcxproj'
    'ACL.DB'         = 'AnimeStudio.ACL\AnimeStudio.ACL.DB\AnimeStudio.ACL.DB.vcxproj'
    'ACL.MHY'        = 'AnimeStudio.ACL\AnimeStudio.ACL.MHY\AnimeStudio.ACL.MHY.vcxproj'
    'ACL.SR'         = 'AnimeStudio.ACL\AnimeStudio.ACL.SR\AnimeStudio.ACL.SR.vcxproj'
    'ACL.ZZZ'        = 'AnimeStudio.ACL\AnimeStudio.ACL.ZZZ\AnimeStudio.ACL.ZZZ.vcxproj'
    'ACL.ZZZV2'      = 'AnimeStudio.ACL\AnimeStudio.ACL.ZZZV2\AnimeStudio.ACL.ZZZV2.vcxproj'
    'HLSLDecompiler' = 'AnimeStudio.HLSLDecompiler\AnimeStudio.HLSLDecompiler.vcxproj'
    'FBXNative'      = 'AnimeStudio.FBXNative\AnimeStudio.FBXNative.vcxproj'
}
$linuxTargets = 'Ooz', 'ACL.DB', 'ACL.MHY', 'ACL.SR', 'ACL.ZZZ', 'ACL.ZZZV2', 'Audio', 'FBXNative'
$known = @($windowsProjects.Keys) + 'Audio'

# `pwsh -File` passes Ooz,Audio as one string.
$Library = @($Library | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($name in $Library) {
    if ($known -notcontains $name) { throw "Unknown library '$name', expected one of: $($known -join ', ')" }
}
function Wanted([string]$name) { $Library.Count -eq 0 -or $Library -contains $name }

function Require([string]$command, [string]$hint) {
    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) { throw "$command not found. $hint" }
}

$results = [System.Collections.Generic.List[object]]::new()
function Report([string]$rid, [string]$name, [string]$state) {
    $file = if ($rid -eq 'win-x64') { "AnimeStudio.$name.dll" } else { "libAnimeStudio.$name.so" }
    $path = Join-Path $libraries "$rid\$file"
    $version = if ($rid -eq 'win-x64' -and (Test-Path $path)) { (Get-Item $path).VersionInfo.FileVersion } else { '' }
    $results.Add([pscustomobject]@{ Platform = $rid; Library = $name; Result = $state; Version = $version })
}

function Build-Windows {
    if (-not $IsWindows) { throw 'win-x64 libraries can only be built on Windows (MSBuild and the MSVC toolchain)' }
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not (Test-Path $vswhere)) { throw 'Visual Studio not found, install Visual Studio 2022 with the C++ desktop workload' }
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'MSBuild not found in the Visual Studio installation' }
    $target = if ($Clean) { 'Rebuild' } else { 'Build' }

    foreach ($name in $windowsProjects.Keys) {
        if (-not (Wanted $name)) { continue }
        if ($name -eq 'FBXNative' -and -not (Test-Path (Join-Path $windowsFbxSdk 'include\fbxsdk.h'))) {
            Write-Warning "Skipping FBXNative, the FBX SDK 2020.3.7 is not installed in '$windowsFbxSdk'"
            Report 'win-x64' $name 'skipped (no FBX SDK)'
            continue
        }
        Write-Host "win-x64: $name" -ForegroundColor Cyan
        & $msbuild $windowsProjects[$name] "/t:$target" /p:Configuration=Release /p:Platform=x64 "/p:SolutionDir=$PSScriptRoot\" /v:minimal /nologo /m
        if ($LASTEXITCODE -ne 0) { throw "$name failed for win-x64" }
        Report 'win-x64' $name 'built'
    }

    if (Wanted 'Audio') {
        Require cmake 'Install CMake (https://cmake.org) or the Visual Studio CMake component'
        Write-Host 'win-x64: Audio' -ForegroundColor Cyan
        $build = Join-Path $PSScriptRoot 'AnimeStudio.Audio\build'
        git -C (Join-Path $PSScriptRoot 'AnimeStudio.Audio') submodule update --init vgmstream miniaudio
        if ($Clean -and (Test-Path $build)) { Remove-Item $build -Recurse -Force }
        cmake -S AnimeStudio.Audio -B $build -G 'Visual Studio 17 2022' -A x64
        if ($LASTEXITCODE -ne 0) { throw 'Audio configure failed for win-x64' }
        cmake --build $build --config Release
        if ($LASTEXITCODE -ne 0) { throw 'Audio failed for win-x64' }
        New-Item -ItemType Directory -Force (Join-Path $libraries 'win-x64') | Out-Null
        Copy-Item (Join-Path $build 'Release\AnimeStudio.Audio.dll') (Join-Path $libraries 'win-x64') -Force
        Report 'win-x64' 'Audio' 'built'
    }
}

function Build-Linux {
    Require cmake 'Install CMake (https://cmake.org)'
    Require ninja 'Install Ninja (https://ninja-build.org)'
    Require zig 'Install Zig (https://ziglang.org), it cross compiles the Linux libraries on any host'
    if (-not (Test-Path (Join-Path $PSScriptRoot 'AnimeStudio.Audio\vgmstream\src'))) {
        git -C (Join-Path $PSScriptRoot 'AnimeStudio.Audio') submodule update --init vgmstream miniaudio
    }

    Push-Location $libraries
    try {
        $configure = @('--preset', 'linux-x64')
        if ($Clean) { $configure += '--fresh' }
        if ($FbxSdk) { $configure += "-DAS_FBX_SDK=$FbxSdk" }
        cmake @configure
        if ($LASTEXITCODE -ne 0) { throw 'CMake configure failed for linux-x64' }

        $targets = @($linuxTargets | Where-Object { (Wanted $_) -and ($_ -ne 'FBXNative' -or $FbxSdk) })
        if ($Library -contains 'FBXNative' -and -not $FbxSdk) {
            Write-Warning 'Skipping FBXNative for linux-x64, pass -FbxSdk with the Linux FBX SDK root (or put it in ~/FBX SDK/2020.3.7-linux) to build it'
            Report 'linux-x64' 'FBXNative' 'skipped (no -FbxSdk)'
        }
        if ($Library.Count -gt 0 -and $Library -contains 'HLSLDecompiler') {
            Write-Warning 'HLSLDecompiler is Windows only (it needs d3dcompiler), skipped for linux-x64'
            Report 'linux-x64' 'HLSLDecompiler' 'skipped (Windows only)'
        }
        if ($targets.Count -eq 0) { return }

        $build = @('--build', '--preset', 'linux-x64')
        if ($Clean) { $build += '--clean-first' }
        if ($Library.Count -gt 0) { $build += '--target'; $build += ($targets | ForEach-Object { "AnimeStudio.$_" }) }
        Write-Host "linux-x64: $($targets -join ', ')" -ForegroundColor Cyan
        cmake @build
        if ($LASTEXITCODE -ne 0) { throw 'Build failed for linux-x64' }
        foreach ($name in $targets) { Report 'linux-x64' $name 'built' }
    }
    finally {
        Pop-Location
    }
}

if ($Platform -in 'all', 'win-x64') {
    if ($Platform -eq 'all' -and -not $IsWindows) {
        Write-Warning 'Not on Windows, skipping win-x64'
    } else {
        Build-Windows
    }
}
if ($Platform -in 'all', 'linux-x64') {
    Build-Linux
}

$results | Format-Table -AutoSize
