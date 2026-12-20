#!/usr/bin/env bash
# Run from the repository root. Only the pack job may create the tarball.
set -euo pipefail
dist=${1:?Missing release directory}
node scripts/npm-version.cjs update
version=$(node -p 'require("./cli/package.json").version')
file="tidegate-cli-$version.tgz"
if [[ ${2:-} == --pack ]]; then
  bash scripts/pack-cli.sh "$dist" "$dist"
fi

# The publish job downloads these same five assets after all install tests pass.
assets=("Tidegate-$version-macos-arm64.zip" "Tidegate-CLI-$version-macos-arm64.zip"
        Tidegate.App.exe tidegate.exe "$file")
for asset in "${assets[@]}"; do
  if [[ ! -s "$dist/$asset" ]]; then
    echo "Missing or empty release asset: $asset" >&2
    exit 1
  fi
done
files=("$dist"/*)
if [[ ${#files[@]} != ${#assets[@]} ]]; then
  echo "Unexpected release assets: ${files[*]}" >&2
  exit 1
fi
ls -lh "${files[@]}"
cp "$dist/$file" "cli/$file"
git add -- README.md cli/package.json "cli/$file"
git diff --cached --check
git diff --cached -- README.md cli/package.json
