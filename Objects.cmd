@echo off
setlocal
pushd "%~dp0"
echo CSProve 0.6 - objects and class invariants
for %%M in (Robot..ctor Robot.ConsumeEnergy Robot.StartCharging Robot.TryMove Station..ctor Station.Reserve Station.GetOwner Station.Release Fleet.Transfer Fleet.ChargeAlias) do (
    call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method %%M
    if errorlevel 1 goto error
)
echo.
echo Expected failures - invariant, unauthorized write, aliasing and initialization
for %%M in (Meter.Underflow Meter.RestoredWrite Meter.AliasBug Uninitialized..ctor) do (
    call MiniRattle.cmd Tests\bin\Release\net8.0\Tests.dll --method %%M
    if errorlevel 2 goto error
    if not errorlevel 1 goto error
)
echo All ten proofs and four expected failures confirmed.
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected verifier result.
popd
if "%~1"=="" pause
exit /b 1
