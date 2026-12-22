@echo off
setlocal
pushd "%~dp0"
echo CSProve 1.3 - direct, structural and mutual recursion
for %%M in (Factorial PrefixMaximum FindFirst RangeMaximum FloorHalf CeilHalf SplitCount) do (
    call MiniRattle.cmd Advanced\bin\Release\net8.0\Advanced.dll --method Recursion.%%M
    if errorlevel 1 goto error
)
echo.
echo Expected failures - termination, recursive precondition and base case
for %%M in (Stuck LeavesDomain BadBase) do (
    call MiniRattle.cmd Tests\bin\Release\net8.0\Tests.dll --method RecursionBugs.%%M
    if errorlevel 2 goto error
    if not errorlevel 1 goto error
)
echo All seven proofs and three expected failures confirmed.
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected result. Check the Release build and Z3 installation.
popd
if "%~1"=="" pause
exit /b 1
