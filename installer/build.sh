#!/bin/bash
# Builds artifacts/WinSenseController-Setup.exe on Linux.
# ISCC is the command that runs Inno Setup's compiler, for example: ISCC="wine /path/to/ISCC.exe"
set -euo pipefail
cd "$(dirname "$0")/.."
version=${VERSION:-$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props)}
driver=$PWD/artifacts/ViGEmBus_1.22.0.exe
service=$PWD/artifacts/service-$version
mkdir -p artifacts
[ -f "$driver" ] || curl -fsSL -o "$driver" https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe
echo "89220a7865076b342892f98865f3499fb7c4cfd673159e89d352c360fd014c6a  $driver" | sha256sum -c --quiet
rm -rf "$service"
# The app second: it brings the larger set of shared .NET files, which the service can use too.
for part in Service App; do
  dotnet publish "src/WinSense.$part" -c Release -p:DebugType=none -p:Version="$version" -o "$service" -v quiet
done
win() { echo "Z:${1//\//\\}"; }
$ISCC /Qp "/DVersion=$version" "/DServiceDir=$(win "$service")" "/DDriverFile=$(win "$driver")" "/O$(win "$PWD/artifacts")" "/F${OUTPUT:-WinSenseController-Setup}" "$(win "$PWD/installer/WinSenseController.iss")"
ls -la "artifacts/${OUTPUT:-WinSenseController-Setup}.exe"
