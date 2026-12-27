#!/usr/bin/env bash
# Publishes the Linux app and checks that it starts and stays open on a virtual display.
# Needs the .NET 11 SDK and Xvfb. Uses a temporary data folder and no keyring.
set -euo pipefail
cd "$(dirname "$0")/.."

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

dotnet publish src/AchievementHelper -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -p:Version=0.0.0 \
  -o "$work/app"

export XDG_DATA_HOME="$work/data" DBUS_SESSION_BUS_ADDRESS=unix:path=/nonexistent
mkdir "$XDG_DATA_HOME"
code=0
# timeout returns 124 when it had to stop the app, which means the app was still running.
xvfb-run -a timeout 10 "$work/app/AchievementHelper" || code=$?

log="$XDG_DATA_HOME/AchievementHelper/crash.log"
if [ -f "$log" ]; then cat "$log"; echo 'App logged an error on startup'; exit 1; fi
if [ "$code" -ne 124 ]; then echo "App closed on startup with code $code"; exit 1; fi

# An update replaces the old program with the new one.
echo old > "$work/program"
"$work/app/AchievementHelper" --install-update "$work/program" 2147483647 quit
cmp "$work/program" "$work/app/AchievementHelper"
echo 'Linux app OK'
