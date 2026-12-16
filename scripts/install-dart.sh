#!/usr/bin/env bash
# install-dart.sh VERSION: put Dart VERSION on PATH for later steps, installing it into
# ~/.dart/VERSION when the runner has no working copy. Extracts with unzip when present,
# else with python3 (restoring the executable bits that python's zipfile drops), so a
# runner needs no extra packages. Writes the bin directory to $GITHUB_PATH when set.
set -euo pipefail
version="${1:?usage: install-dart.sh VERSION}"
dir="$HOME/.dart/$version"
bin="$dir/dart-sdk/bin"
works() { [ -x "$1/dart" ] && "$1/dart" --version 2>&1 | grep -qF "Dart SDK version: $version "; }
if ! works "$bin"; then
  tmp="$(mktemp -d)"
  trap 'rm -rf "$tmp"' EXIT
  curl --proto '=https' --tlsv1.2 -fsSL -o "$tmp/sdk.zip" \
    "https://storage.googleapis.com/dart-archive/channels/stable/release/$version/sdk/dartsdk-linux-x64-release.zip"
  mkdir -p "$tmp/x"
  if command -v unzip >/dev/null 2>&1; then
    unzip -q "$tmp/sdk.zip" -d "$tmp/x"
  else
    python3 - "$tmp/sdk.zip" "$tmp/x" <<'PY'
import os, sys, zipfile
src, dest = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(src) as z:
    for info in z.infolist():
        path = z.extract(info, dest)
        mode = (info.external_attr >> 16) & 0o777
        if mode:
            os.chmod(path, mode)
PY
  fi
  rm -rf "$dir" && mkdir -p "$dir" && mv "$tmp/x/dart-sdk" "$dir/dart-sdk"
fi
works "$bin" || { echo "Dart $version did not install correctly into $dir; delete it and rerun." >&2; exit 1; }
if [ -n "${GITHUB_PATH:-}" ]; then echo "$bin" >> "$GITHUB_PATH"; fi
"$bin/dart" --version
