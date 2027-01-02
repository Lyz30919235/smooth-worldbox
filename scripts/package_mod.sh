#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC_DIR="$REPO_ROOT/src/SmoothWorldBox"
OUT_DIR="${1:-$REPO_ROOT/dist/SmoothWorldBox}"

rm -rf "$OUT_DIR"
mkdir -p "$OUT_DIR"

cp "$SRC_DIR/mod.json" "$OUT_DIR/"
cp "$SRC_DIR/default_config.json" "$OUT_DIR/"
cp "$SRC_DIR/guide.html" "$OUT_DIR/"
cp -r "$SRC_DIR/Locales" "$OUT_DIR/"
cp -r "$SRC_DIR/Code" "$OUT_DIR/"

echo "Packaged SmoothWorldBox v0.9.0 (NML source-load layout) -> $OUT_DIR"
find "$OUT_DIR" -type f | sort
