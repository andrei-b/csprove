@echo off
setlocal
pushd "%~dp0"
set "dll=Samples\bin\Release\net8.0\Samples.dll"
echo CSProve 0.8 - repair preview only
for %%M in (Everyday.BrokenShipping Everyday.BrokenPages Typed.BrokenWideSum Examples.BrokenAbs) do (
    call MiniRattle.cmd "%dll%" --method %%M --sources Samples --repair
    if errorlevel 1 goto failed
)
echo.
echo Deliberately bad proposal. Returning zero meets the weak postcondition but changes valid results.
call MiniRattle.cmd "%dll%" --method Examples.BrokenAbs --sources Samples --repair --replacement "0"
if errorlevel 2 goto failed
if not errorlevel 1 goto failed
echo.
echo No safe operator replacement can make every nonnegative sum fit in Int32.
call MiniRattle.cmd "%dll%" --method Examples.BrokenAdd --sources Samples --repair
if errorlevel 2 goto failed
if not errorlevel 1 goto failed
echo All four fixes and both rejection cases behaved as expected.
popd
if "%~1"=="" pause
exit /b 0
:failed
echo Unexpected repair outcome. Rebuild and inspect the report.
popd
if "%~1"=="" pause
exit /b 1
