#!/bin/bash
# Compiles shaders, embeds them, publishes dist/BassBlizzard.exe
set -e; cd "$(dirname "$0")"
rm -rf Snowfall/obj/shaders
# On GitHub the number comes from the pushed tag, at home from the last tag: such a build speaks up when a newer release is out.
case "${GITHUB_REF:-}" in refs/tags/v*) tag=$GITHUB_REF_NAME;; *) tag=$(git describe --tags --abbrev=0 --match 'v*' 2>/dev/null || true);; esac
version=${tag#v}; [[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || version=0.0.0
dotnet build Snowfall -c Release -v q -o Snowfall/obj/stage | grep -E "error|warn" || true
Snowfall/obj/stage/BassBlizzard.exe --compile Snowfall/obj/shaders
# A running exe cannot be overwritten, only renamed; the old copy goes away on the next build.
rm -f dist/BassBlizzard.old*.exe 2>/dev/null || true
if [ -e dist/BassBlizzard.exe ] && ! rm -f dist/BassBlizzard.exe 2>/dev/null; then mv dist/BassBlizzard.exe "dist/BassBlizzard.old$RANDOM.exe"; echo "BassBlizzard is running: restart it to get the new version"; fi
dotnet publish Snowfall -c Release -r win-x64 --self-contained false -p:Version=$version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist -v q | grep -E "error|warn" || true
echo "version $version"; ls Snowfall/obj/shaders | wc -l; ls -la dist/BassBlizzard.exe
