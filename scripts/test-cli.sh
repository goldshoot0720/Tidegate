#!/usr/bin/env bash
set -eu
cli=$1
"$cli" --help | grep -q 'snapshot'
"$cli" --version | grep -Eq '^[0-9]+\.'
TIDEGATE_HOME=$(mktemp -d)
export TIDEGATE_HOME
trap 'rm -f "$TIDEGATE_HOME/limits.json"; rmdir "$TIDEGATE_HOME"' EXIT
"$cli" set "Test App" 125 - || exit 1
"$cli" limits --json | grep -q '"DownloadBytesPerSecond":125000'
status=0
"$cli" set "Test App" NaN - 2>/dev/null || status=$?
test "$status" = 2
"$cli" limits --json | grep -q 'Test App'
"$cli" remove "Test App"
test "$("$cli" limits --json)" = '[]'
"$cli" snapshot --bad 2>/dev/null && exit 1
"$cli" apply 2>&1 | grep -q "沒有已儲存"
