@echo off
setlocal
pushd "%~dp0"
echo Each broken method should show FAILED and its fix should show PROVED.
for %%M in (Shipping StockLeft NextTrack Pages Seconds) do (
 echo.
 echo ==== %%M ====
 call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Everyday.Broken%%M
 if errorlevel 2 goto error
 if not errorlevel 1 goto error
 call MiniRattle.cmd Samples\bin\Release\net8.0\Samples.dll --method Everyday.%%M
 if errorlevel 1 goto error
)
echo.
echo All five pairs behaved as expected.
popd
if "%~1"=="" pause
exit /b 0
:error
echo Unexpected result. See the report above.
popd
if "%~1"=="" pause
exit /b 1
