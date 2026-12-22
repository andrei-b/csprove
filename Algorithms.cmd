@echo off
setlocal
pushd "%~dp0"
echo CSProve 0.5 - five algorithm proofs
for %%M in (Loops.Sum Algorithms.Factorial Algorithms.LinearSearch Algorithms.BinarySearch Algorithms.Maximum) do (
    call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method %%M
    if errorlevel 1 goto error
)
echo.
echo Expected failures - bounds, null, maximum and missing sortedness
for %%M in (PastEnd MissingNullCheck FirstAsMax UnsortedBinary) do (
    call MiniRattle.cmd Tests\bin\Release\net8.0\Tests.dll --method ArrayTests.%%M
    if errorlevel 2 goto error
    if not errorlevel 1 goto error
)
echo All five proofs and four expected failures confirmed.
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected verifier result.
popd
if "%~1"=="" pause
exit /b 1
