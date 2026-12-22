@echo off
setlocal
pushd "%~dp0"
for %%M in (Count Drain Sum ViaSum) do (
    call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Loops.%%M
    if errorlevel 1 goto error
)
echo.
echo Expected failures and inconclusive proofs follow.
for %%M in (BadInit BadStep WeakExit NegativeRank Stalled) do (
    call MiniRattle.cmd Tests\bin\Release\net8.0\Tests.dll --method LoopTests.%%M
    if not errorlevel 1 goto error
)
popd
if "%~1"=="" pause
exit /b 0
:error
popd
if "%~1"=="" pause
exit /b 1
