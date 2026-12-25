#!/bin/bash
# Compiles shaders, embeds them, publishes dist/Snowfall.exe
set -e; cd "$(dirname "$0")"
rm -rf Snowfall/obj/shaders
dotnet build Snowfall -c Release -v q -o Snowfall/obj/stage | grep -E "error|warn" || true
Snowfall/obj/stage/Snowfall.exe --compile Snowfall/obj/shaders
# A running exe cannot be overwritten, only renamed; the old copy goes away on the next build.
rm -f dist/Snowfall.old*.exe 2>/dev/null || true
if [ -e dist/Snowfall.exe ] && ! rm -f dist/Snowfall.exe 2>/dev/null; then mv dist/Snowfall.exe "dist/Snowfall.old$RANDOM.exe"; echo "Snowfall is running: restart it to get the new version"; fi
dotnet publish Snowfall -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist -v q | grep -E "error|warn" || true
ls Snowfall/obj/shaders | wc -l; ls -la dist/Snowfall.exe
