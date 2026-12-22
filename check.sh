#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet --version
z3 --version
dotnet restore MiniRattle.sln -m:1
for config in Debug Release; do
    dotnet build MiniRattle.sln --no-restore -m:1 -c "$config"
    dotnet "Tests/bin/$config/net8.0/Tests.dll"
done

verify() { dotnet Verifier/bin/Release/net8.0/Verifier.dll "$@"; }
samples=Samples/bin/Release/net8.0/Samples.dll
fixtures=Tests/bin/Release/net8.0/Tests.dll

expect_exit() {
    local expected="$1" actual=0
    shift
    verify "$@" || actual=$?
    if [[ "$actual" != "$expected" ]]; then
        echo "Expected exit $expected, got $actual for $*" >&2
        exit 1
    fi
}
expect_exit 0 "$samples" --method Examples.Clamp
expect_exit 1 "$samples" --method Examples.BrokenAbs --json
expect_exit 2 "$fixtures" --method Fixtures.Typo
expect_exit 2 "$fixtures" --method Fixtures.Loop
expect_exit 2 "$fixtures" --method Fixtures.Ignored
expect_exit 1 "$samples"
echo "All checks passed, including expected failures."
