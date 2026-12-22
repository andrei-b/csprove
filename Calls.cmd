@echo off
setlocal
pushd "%~dp0"
echo Nested calls and a missing precondition
call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Calls.Max3
call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Calls.BrokenMagnitude
echo The second method should fail for the smallest signed integer.
echo Checking samples. All 15 failures are intentional.
call Agent.cmd verify_changes
call Agent.cmd get_dependencies Calls.Max3
popd
if "%~1"=="" pause
