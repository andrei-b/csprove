@echo off
setlocal
pushd "%~dp0"
set "dll=Samples\bin\Release\net8.0\Samples.dll"
echo CSProve 0.7 - automatic contract inference
echo Suggestions are for review. No source files will be edited.
for %%M in (Discovery.Larger Discovery.Clamp Discovery.Add Discovery.Scale Discovery.Magnitude Discovery.Toggle Discovery.Size Robot.ConsumeEnergy) do (
    echo.
    call MiniRattle.cmd "%dll%" --method %%M --infer
    if errorlevel 1 goto error
)
echo.
echo Checking a deliberately false proposal for Larger. Expect a counterexample.
call MiniRattle.cmd "%dll%" --method Discovery.Larger --candidate "result == a"
if errorlevel 2 goto error
if not errorlevel 1 goto error
echo.
echo Checking a weaker property on BrokenAbs. The original contract must remain FAILED.
call MiniRattle.cmd "%dll%" --method Examples.BrokenAbs --candidate "result == x || result == -x"
if errorlevel 1 goto error
call MiniRattle.cmd "%dll%" --method Examples.BrokenAbs
if errorlevel 2 goto error
if not errorlevel 1 goto error
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected inference result. Run MiniRattle.cmd --build and check the reports.
popd
if "%~1"=="" pause
exit /b 1
