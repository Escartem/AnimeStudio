# Packs dist/<rid> into dist/release with a SHA256SUMS.txt. The CI runs it for a release.
#requires -Version 7.4
[CmdletBinding(DefaultParameterSetName = 'Signed')]
param(
    # Folder with the signed <rid>/<name>.exe, they replace the ones of dist.
    [Parameter(Mandatory, ParameterSetName = 'Signed')]
    [string]$Signed,

    [Parameter(ParameterSetName = 'Signed')]
    [string]$Publisher = 'SignPath Foundation',

    [Parameter(Mandatory, ParameterSetName = 'Unsigned')]
    [switch]$Unsigned
)

$ErrorActionPreference = 'Stop'
if ($Signed) { $Signed = (Resolve-Path $Signed).Path }
Set-Location $PSScriptRoot

$version = & "$PSScriptRoot\version.ps1"
$dist = Join-Path $PSScriptRoot 'dist'
$output = Join-Path $dist 'release'
$names = 'AnimeStudio', 'AnimeStudioConsole'
$rids = 'win-x64', 'win-arm64', 'linux-x64', 'linux-arm64'

function Assert-Signature([string]$file) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid') { throw "$file has no valid signature: $($signature.Status), $($signature.StatusMessage)" }
    $signer = $signature.SignerCertificate.GetNameInfo('SimpleName', $false)
    if ($signer -cne $Publisher) { throw "$file is signed by '$signer' and not by '$Publisher'" }
    if (-not $signature.TimeStamperCertificate) { throw "$file has no timestamp" }
}

$replace = @{}
foreach ($rid in $rids) {
    $suffix = if ($rid.StartsWith('win')) { '.exe' } else { '' }
    foreach ($name in $names) {
        $file = "$dist\$rid\$name$suffix"
        if (-not (Test-Path $file)) { throw "$file is missing, run build.ps1 first" }
        if ($Signed -and $suffix) {
            Assert-Signature "$Signed\$rid\$name.exe"
            $replace[$file] = "$Signed\$rid\$name.exe"
        }
    }
}
foreach ($file in $replace.Keys) { Copy-Item $replace[$file] $file -Force }

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
New-Item -ItemType Directory $output | Out-Null

# A zip made on Windows can't say that a file is executable, so Linux gets a tar.gz.
function New-TarGz([string]$folder, [string]$target) {
    $stream = [System.IO.Compression.GZipStream]::new([System.IO.File]::Create($target), [System.IO.Compression.CompressionLevel]::Optimal)
    $tar = [System.Formats.Tar.TarWriter]::new($stream)
    try {
        foreach ($file in Get-ChildItem $folder -Recurse -File) {
            $path = [System.IO.Path]::GetRelativePath($folder, $file.FullName).Replace('\', '/')
            $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $path)
            $entry.Mode = if ($names -ccontains $path) { [System.IO.UnixFileMode]0x1ED } else { [System.IO.UnixFileMode]0x1A4 } # 755, 644
            $entry.ModificationTime = $file.LastWriteTimeUtc
            $entry.DataStream = $file.OpenRead()
            try { $tar.WriteEntry($entry) } finally { $entry.DataStream.Dispose() }
        }
    } finally {
        $tar.Dispose()
        $stream.Dispose()
    }
}

foreach ($rid in $rids) {
    $target = "$output\AnimeStudio-v$version-$rid"
    if ($rid.StartsWith('win')) {
        [System.IO.Compression.ZipFile]::CreateFromDirectory("$dist\$rid", "$target.zip")
    } else {
        New-TarGz "$dist\$rid" "$target.tar.gz"
    }
}

$sums = Get-ChildItem $output -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
[System.IO.File]::WriteAllText("$output\SHA256SUMS.txt", ($sums -join "`n") + "`n")
$sums
