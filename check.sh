#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet --version
z3 --version
dotnet restore MiniRattle.sln -m:1
for config in Debug Release; do
    dotnet build MiniRattle.sln --no-restore -m:1 -c "$config"
    dotnet "Tests/bin/$config/net8.0/Tests.dll"
    advanced="Advanced/bin/$config/net8.0/Advanced.dll"
    dotnet "Verifier/bin/$config/net8.0/Verifier.dll" "$advanced" --msbuild
    dotnet "$advanced"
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
expect_exit 0 "$samples" --sources Samples --method Everyday.BrokenShipping --repair
expect_exit 1 "$samples" --sources Samples --method Examples.BrokenAbs --repair --replacement "0"
expect_exit 2 "$samples" --sources Samples --method Examples.Max --repair
expect_exit 0 "$samples" --method Discovery.Clamp --infer
expect_exit 0 "$samples" --method Discovery.Larger --candidate "result >= a"
expect_exit 1 "$samples" --method Discovery.Larger --candidate "result == a"
expect_exit 2 "$samples" --method Discovery.Larger
for algorithm in Loops.Sum Algorithms.Factorial Algorithms.LinearSearch Algorithms.BinarySearch Algorithms.Maximum; do
    expect_exit 0 "$samples" --method "$algorithm"
done
for object_method in Robot..ctor Robot.ConsumeEnergy Robot.StartCharging Robot.TryMove Station..ctor Station.Reserve Station.GetOwner Station.Release Fleet.Transfer Fleet.ChargeAlias; do
    expect_exit 0 "$samples" --method "$object_method"
done
expect_exit 1 "$fixtures" --method Meter.RestoredWrite
expect_exit 1 "$fixtures" --method Meter.AliasBug
expect_exit 1 "$fixtures" --method Uninitialized..ctor
expect_exit 1 "$fixtures" --method ArrayTests.PastEnd
expect_exit 1 "$fixtures" --method ArrayTests.MissingNullCheck
expect_exit 1 "$fixtures" --method ArrayTests.Writes
expect_exit 1 "$fixtures" --method RecursionBugs.Stuck
expect_exit 2 "$fixtures" --method RecursionBugs.PairLeft
expect_exit 0 Advanced/bin/Release/net8.0/Advanced.dll --method Recursion.FloorHalf
expect_exit 1 "$samples" --method Examples.BrokenAbs --json
expect_exit 2 "$fixtures" --method Fixtures.Typo
expect_exit 2 "$fixtures" --method Fixtures.Loop
expect_exit 2 "$fixtures" --method Fixtures.Ignored
expect_exit 1 "$samples"
echo "All checks passed, including expected failures."
