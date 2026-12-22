@echo off
setlocal
pushd "%~dp0"
echo MiniRattle 0.3 - typed contracts
echo The first group should pass.
for %%M in (CanMove Ready WideSum Increment64 Larger Countdown Combine CodeUnit IsDigit) do (
 call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Typed.%%M
 if errorlevel 1 goto error
)
echo The following six methods should fail.
for %%M in (BrokenToggle BrokenWideSum BrokenIncrement64 BrokenCounter BrokenByte CheckedByte) do (
 call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Typed.%%M
 if errorlevel 2 goto error
 if not errorlevel 1 goto error
)
echo All typed examples behaved as expected.
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected verification outcome.
popd
if "%~1"=="" pause
exit /b 1
