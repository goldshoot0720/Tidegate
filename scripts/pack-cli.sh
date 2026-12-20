#!/usr/bin/env bash
# Usage: bash scripts/pack-cli.sh <CLI asset directory> [output directory]
set -eu
cd "$(dirname "$0")/.."
version=$(node -p 'require("./cli/package.json").version')
grep -Fq "<Version>$version</Version>" Directory.Build.props
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp cli/package.json cli/tidegate.cjs "$1/tidegate.exe" "$stage/"
unzip -q "$1/Tidegate-CLI-$version-macos-arm64.zip" tidegate -d "$stage"
chmod +x "$stage/tidegate"
npm pack "$stage" --ignore-scripts --pack-destination "${2:-cli}"
