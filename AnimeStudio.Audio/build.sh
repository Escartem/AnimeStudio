#!/bin/sh
# Linux / macOS build, output copied to AnimeStudio.Libraries/<rid>/.
set -e
cd "$(dirname "$0")"
git submodule update --init vgmstream miniaudio
cmake -S . -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build -j
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) rid=linux-x64; lib=libAnimeStudio.Audio.so ;;
    Linux-aarch64) rid=linux-arm64; lib=libAnimeStudio.Audio.so ;;
    Darwin-arm64) rid=osx-arm64; lib=libAnimeStudio.Audio.dylib ;;
    Darwin-x86_64) rid=osx-x64; lib=libAnimeStudio.Audio.dylib ;;
    *) echo "unsupported platform"; exit 1 ;;
esac
mkdir -p ../AnimeStudio.Libraries/$rid
cp build/$lib ../AnimeStudio.Libraries/$rid/
