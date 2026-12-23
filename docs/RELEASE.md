# Release packaging

Artifacts are self-contained single-file publishes with SHA256 checksums.
Code signing is a separate owner decision (certificate procurement) and is
not assumed by this process.

```bash
# Windows x64
dotnet publish src/PrintDock.App -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -o artifacts/win-x64

# Linux x64
dotnet publish src/PrintDock.App -c Release -r linux-x64 --self-contained \
  -p:PublishSingleFile=true -o artifacts/linux-x64

# Checksums
cd artifacts && sha256sum win-x64/PrintDock.App.exe linux-x64/PrintDock.App > SHA256SUMS.txt

# Smoke test (no printer, no display needed)
./linux-x64/PrintDock.App --version
```

`scripts/package.sh` runs the same steps. Release workflow automation
(tag-triggered publish + GitHub Release upload) is added through the
repository workflow settings; artifacts must never contain credentials.
