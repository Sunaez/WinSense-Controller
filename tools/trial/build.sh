#!/bin/bash
# Builds artifacts/WinSenseController-Trial.zip for testing the service on a real PC.
set -euo pipefail
cd "$(dirname "$0")/../.."
out=artifacts/WinSenseController-Trial
rm -rf "$out" "$out.zip"
mkdir -p "$out/service"
dotnet publish src/WinSense.Service -c Release -p:DebugType=none -o "$out/service" -v quiet
sed 's/\r$//; s/$/\r/' tools/trial/WinSense-Trial.bat > "$out/WinSense-Trial.bat"
sed 's/\r$//; s/$/\r/' "tools/trial/What to test.txt" > "$out/What to test.txt"
(cd artifacts && python3 -c "import shutil; shutil.make_archive('WinSenseController-Trial', 'zip', '.', 'WinSenseController-Trial')")
ls -la "$out.zip"
