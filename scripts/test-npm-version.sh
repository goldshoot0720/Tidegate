#!/usr/bin/env bash
# Exercise an actual version transition even when main already matches the release.
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/cli"
cp cli/package.json "$tmp/cli/"
cp README.md scripts/npm-version.cjs "$tmp/"
cd "$tmp"
old=$(node -p 'require("./cli/package.json").version')
next=$(node -p 'require("./cli/package.json").version.replace(/[0-9]+$/, n => Number(n) + 1)')
printf '<Project><PropertyGroup><Version>%s</Version></PropertyGroup></Project>\n' "$next" > Directory.Build.props
printf '\nPrevious package: https://raw.githubusercontent.com/goldshoot0720/Tidegate/main/cli/tidegate-cli-%s.tgz\n' "$old" >> README.md
cp README.md original.md

if RELEASE_TAG="v$old" node npm-version.cjs update 2>error.log; then exit 1; fi
grep -q 'Tag and Directory.Build.props disagree' error.log
cmp original.md README.md
test "$(node -p 'require("./cli/package.json").version')" = "$old"

export RELEASE_TAG="v$next"
node npm-version.cjs update
node npm-version.cjs update
test "$(node -p 'require("./cli/package.json").version')" = "$next"
node npm-version.cjs current | grep -Fx "version=$next"
test "$(grep -c "^npm.*tidegate-cli-$next.tgz" README.md)" = 3
sed "/^npm/s/tidegate-cli-$next.tgz/tidegate-cli-$old.tgz/" README.md | diff -u original.md -

# A broken install command must not be hidden by an extra link elsewhere.
sed '1,/^npm/{ /^npm/d; }' README.md > broken.md
mv broken.md README.md
if node npm-version.cjs update 2>error.log; then exit 1; fi
grep -q 'Expected three matching npm install URLs' error.log
echo "README and package.json upgrade verified: $old -> $next"
