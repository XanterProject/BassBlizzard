#!/bin/bash
# Compiles shaders, embeds them, publishes dist/BassBlizzard.exe
set -e; cd "$(dirname "$0")"
rm -rf Snowfall/obj/shaders
dotnet build Snowfall -c Release -v q -o Snowfall/obj/stage | grep -E "error|warn" || true
Snowfall/obj/stage/BassBlizzard.exe --compile Snowfall/obj/shaders
# A running exe cannot be overwritten, only renamed; the old copy goes away on the next build.
rm -f dist/BassBlizzard.old*.exe 2>/dev/null || true
if [ -e dist/BassBlizzard.exe ] && ! rm -f dist/BassBlizzard.exe 2>/dev/null; then mv dist/BassBlizzard.exe "dist/BassBlizzard.old$RANDOM.exe"; echo "BassBlizzard is running: restart it to get the new version"; fi
dotnet publish Snowfall -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist -v q | grep -E "error|warn" || true
ls Snowfall/obj/shaders | wc -l; ls -la dist/BassBlizzard.exe
