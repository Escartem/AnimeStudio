# Windows x64 build, copied to AnimeStudio.Libraries.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
git submodule update --init vgmstream miniaudio
cmake -S . -B build -G "Visual Studio 17 2022" -A x64
cmake --build build --config Release
New-Item -ItemType Directory -Force ../AnimeStudio.Libraries/win-x64 | Out-Null
Copy-Item build/Release/AnimeStudio.Audio.dll ../AnimeStudio.Libraries/win-x64/ -Force
