#!/bin/sh
set -eu
[ "$(uname -s)" = Darwin ] || { echo "Requires macOS and Xcode" >&2; exit 1; }
root=$(CDPATH='' cd "$(dirname "$0")/.." && pwd)
stage="$root/.cache/macos"
mkdir -p "$stage/tmp" "$stage/native" "$root/dist/macos"
export TMPDIR="$stage/tmp" npm_config_cache="$stage/npm" CLANG_MODULE_CACHE_PATH="$stage/modules"
export SWIFTPM_MODULECACHE_OVERRIDE="$stage/swift-modules"
cp -R "$root/native/upstream/cua-macos" "$root/native/upstream/app-cast" "$stage/native/"
npm install --prefix "$stage" --ignore-scripts --no-audit --no-fund --save-exact @deepseek-ai/libreoffice-kit@0.2.5
python3 "$stage/native/cua-macos/native/build_app.py" --variant dev --scratch-path "$stage/swift" --output-directory "$root/dist/macos" "$@"
