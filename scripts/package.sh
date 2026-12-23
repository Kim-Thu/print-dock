#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
for rid in win-x64 linux-x64; do
  dotnet publish src/PrintDock.App -c Release -r "$rid" --self-contained \
    -p:PublishSingleFile=true -o "artifacts/$rid"
done
cd artifacts
sha256sum win-x64/PrintDock.App.exe linux-x64/PrintDock.App > SHA256SUMS.txt
cat SHA256SUMS.txt
